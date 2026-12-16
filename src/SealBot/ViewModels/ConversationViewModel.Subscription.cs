using System.IO;
using Microsoft.Extensions.Options;
using SimpleAgent.Hosting;

namespace SealBot;

/// <summary>Routes text chat independently of the research session and its persistent stores.</summary>
internal sealed partial class ConversationViewModel
{
    internal async Task RestoreProviderAsync()
    {
        if (!Idle)
        {
            _restored.TrySetResult();
            return;
        }

        string? saved = null;
        _restoring = true;
        Refresh();
        using var check = new CancellationTokenSource(TimeSpan.FromSeconds(CHECK_SECONDS));
        _metadata = check;
        try
        {
            if (File.Exists(_providerFile))
            {
                saved = File.ReadAllText(_providerFile).Trim();
            }
            using var probe = _createChat();
            await probe.CheckAccountAsync(check.Token);
            SetAccount(probe);
        }
        catch (Exception ex)
        {
            ConnectionHint = ex is OperationCanceledException ? "Account check timed out" : ex.Message;
        }
        finally
        {
            _metadata = null;
            _restoring = false;
            ApiMode = saved != CHATGPT_MODE && (saved == API_MODE || Account is null);
            if (!_closing)
            {
                _session.Subscription = ApiMode ? null : _provider;
                Refresh();
                ReloadCatalog();
            }
            _restored.TrySetResult();
        }
    }

    /// <summary>Selects the task provider only after the saved selection is restored and its model is known.</summary>
    internal async Task<CodexProvider?> TaskProviderAsync()
    {
        await _restored.Task;
        if (!ApiMode && Model is null)
        {
            await _loading;
        }
        if (ApiMode)
        {
            return null;
        }
        var provider = new CodexProvider(Options.Create(new CodexOptions
        {
            CodexModel = Model?.Id,
            CodexEffort = Effort
        }), _createChat);
        if (Account is { } account)
        {
            provider.BindAccount(account);
        }
        return provider;
    }

    private void RequestSwitch(bool api)
    {
        CloseMenuRequested?.Invoke();
        if (ApiMode != api && ((!Transcript.HasContent && Files.Count == 0) ||
            ConfirmSwitch?.Invoke() == true))
        {
            SwitchProvider(api);
        }
    }

    private async Task RequestAccountAsync()
    {
        if (Account is null)
        {
            RequestSwitch(false);
        }
        else
        {
            CloseMenuRequested?.Invoke();
            if (ConfirmLogout?.Invoke() != true)
            {
                return;
            }
        }
        await ChangeAccountAsync();
    }

    internal bool SwitchProvider(bool api)
    {
        if (!Idle || api == ApiMode)
        {
            return false;
        }

        string draft = Draft;
        if (Transcript.HasContent)
        {
            if (!Reset())
            {
                return false;
            }
        }
        else
        {
            ClearView();
        }
        Draft = draft;
        ApiMode = api;
        _session.Subscription = api ? null : _provider;
        SavePreference(() =>
        {
            Directory.CreateDirectory(_folder);
            File.WriteAllText(_providerFile, api ? API_MODE : CHATGPT_MODE);
        });
        ReloadCatalog();
        return true;
    }

    internal Task ChangeAccountAsync()
    {
        if (!Idle || (ApiMode && Account is null))
        {
            return Task.CompletedTask;
        }

        return RunAsync(async token =>
        {
            using var client = _createChat();
            if (Account is null)
            {
                await client.LoginAsync(token);
            }
            else
            {
                await client.LogoutAsync(token);
                if (!ApiMode)
                {
                    Reset();
                }
            }
            SetAccount(client);
            ReloadCatalog();
        });
    }

    private void SetAccount(CodexChat client)
    {
        Account = client.Account;
        Plan = client.Plan;
        ConnectionHint = Account is null ? "Not signed in" : "Signed in";
    }

    private async Task PrepareSubscriptionAsync(CancellationToken token)
    {
        if (Account is null)
        {
            using var client = _createChat();
            await client.LoginAsync(token);
            SetAccount(client);
            ReloadCatalog();
        }
        if (Model is null)
        {
            await _loading.WaitAsync(token);
        }
        _provider.BindAccount(Account!);
        _provider.Model = Model?.Id;
        _provider.Effort = Effort;
    }
    private void ReloadCatalog()
    {
        _metadata?.Cancel();
        _metadata = null;
        Models = [];
        Model = null;
        Effort = null;
        Limits = [];
        LimitsHint = "Sign in to see remaining Codex limits";
        RefreshLimits();
    }

    internal void RefreshLimits()
    {
        if (!ApiMode && !_closing && Account is not null)
        {
            _loading = LoadCatalogAsync();
        }
        Refresh();
    }

    private async Task LoadCatalogAsync()
    {
        _metadata?.Cancel();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(METADATA_SECONDS));
        _metadata = timeout;
        try
        {
            using var client = _createChat();
            await client.CheckAccountAsync(timeout.Token);
            if (client.Account != Account || _metadata != timeout)
            {
                throw new InvalidOperationException("Check ChatGPT sign-in.");
            }
            if (Models.Count == 0)
            {
                var models = await client.ModelsAsync(timeout.Token);
                if (_metadata != timeout)
                {
                    return;
                }
                ApplyModels(models);
            }
            var limits = await client.LimitsAsync(timeout.Token);
            if (_metadata == timeout)
            {
                Limits = limits;
                LimitsHint = limits.Count == 0 ? "No limits reported" : "Codex remaining · Click to refresh";
            }
        }
        catch (Exception ex)
        {
            if (_metadata == timeout)
            {
                Limits = [];
                LimitsHint = "Click to retry · " + ex.Message;
            }
        }
        finally
        {
            if (_metadata == timeout)
            {
                _metadata = null;
                Refresh();
            }
        }
    }

    internal void ApplyModels(IReadOnlyList<ChatModel> models)
    {
        Models = models;
        var model = models.FirstOrDefault(m => m.Id == _preferences.Selected)
            ?? models.FirstOrDefault(m => m.Default) ?? models.FirstOrDefault();
        Model = model;
        Effort = model is null ? null : _preferences.Resolve(model.Id, model.Efforts, model.DefaultEffort);
        Refresh();
    }

    internal void ChooseModel(ChatModel model, string? effort = null)
    {
        if (!Idle || ApiMode || !Models.Contains(model))
        {
            return;
        }
        Model = model;
        Effort = effort is not null && model.Efforts.Contains(effort)
            ? effort : _preferences.Resolve(model.Id, model.Efforts, model.DefaultEffort);
        SavePreference(() => _preferences.Save(_preferencesPath, model.Id, Effort));
        Refresh();
    }

    private void SavePreference(Action save)
    {
        try
        {
            save();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Transcript.Message("SealBot", "Could not save your preferences. Changes apply to this session only.");
        }
    }

    internal event Action? ProvidersRequested;
    internal event Action? ModelsRequested;
    internal event Action? EffortsRequested;
    internal event Action? CloseMenuRequested;
    internal event Func<bool>? ConfirmSwitch;
    internal event Func<bool>? ConfirmLogout;
    public ChatCommand OpenProviders { get; }
    public ChatCommand OpenModels { get; }
    public ChatCommand OpenEfforts { get; }
    public ChatCommand SelectProvider { get; }
    public ChatCommand ManageAccount { get; }
    public ChatCommand ReloadLimits { get; }
    public bool ApiMode { get; private set; } = true;
    internal bool ApiVerified { get; private set; }
    internal string? Account { get; private set; }
    internal string? Plan { get; private set; }
    internal string ConnectionHint { get; private set; } = "Not signed in";
    internal string LimitsHint { get; private set; } = "";
    internal bool Loading => _metadata is not null;
    internal IReadOnlyList<ChatLimit> Limits { get; private set; } = [];
    internal IReadOnlyList<ChatModel> Models { get; private set; } = [];
    internal ChatModel? Model { get; private set; }
    internal string? Effort { get; private set; }
    private const string API_MODE = "api";
    private const string CHATGPT_MODE = "chatgpt";
    private const int CHECK_SECONDS = 10;
    private const int METADATA_SECONDS = 20;
    private readonly CodexProvider _provider;
    private readonly Func<CodexChat> _createChat;
    private bool _restoring;
    private readonly TaskCompletionSource _restored = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private CancellationTokenSource? _metadata;
    private Task _loading = Task.CompletedTask;
    private readonly string _folder;
    private readonly string _providerFile;
    private readonly string _preferencesPath;
    private readonly ModelPreferences _preferences;
}

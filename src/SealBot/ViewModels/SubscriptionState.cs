using System.IO;
using Microsoft.Extensions.Options;
using SimpleAgent.Hosting;

namespace SealBot;

/// <summary>Owns provider selection, account checks, model preferences and subscription limits.</summary>
internal sealed class SubscriptionState
{
    internal SubscriptionState(IChatSession session, string? settingsFolder, Func<CodexChat>? createChat,
        Func<bool> closing, Action refresh, Action preferenceError)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(closing);
        ArgumentNullException.ThrowIfNull(refresh);
        ArgumentNullException.ThrowIfNull(preferenceError);
        _session = session;
        _closing = closing;
        _refresh = refresh;
        _preferenceError = preferenceError;
        _folder = settingsFolder ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SealBot");
        _preferencesPath = Path.Combine(_folder, "models.json");
        _providerFile = Path.Combine(_folder, "provider.txt");
        _preferences = ModelPreferences.Load(_preferencesPath);
        _createChat = createChat ?? (() => new CodexChat());
        _provider = new CodexProvider(Options.Create(new CodexOptions()), _createChat);
    }

    internal void Cancel()
    {
        _metadata?.Cancel();
        _metadata = null;
    }

    internal void InvalidateAccount()
    {
        Account = Plan = null;
        ConnectionHint = "Check ChatGPT sign-in";
        ReloadCatalog();
    }

    internal async Task RestoreProviderAsync(bool idle)
    {
        if (!idle)
        {
            _restored.TrySetResult();
            return;
        }

        string? saved = null;
        Restoring = true;
        _refresh();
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
            Restoring = false;
            ApiMode = saved != CHATGPT_MODE && (saved == API_MODE || Account is null);
            if (!_closing())
            {
                _session.Subscription = ApiMode ? null : _provider;
                _refresh();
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

    internal void Switch(bool api)
    {
        ApiMode = api;
        _session.Subscription = api ? null : _provider;
        SavePreference(() =>
        {
            Directory.CreateDirectory(_folder);
            File.WriteAllText(_providerFile, api ? API_MODE : CHATGPT_MODE);
        });
        ReloadCatalog();
    }

    internal async Task ChangeAccountAsync(Action reset, CancellationToken token)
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
                reset();
            }
        }
        SetAccount(client);
        ReloadCatalog();
    }

    private void SetAccount(CodexChat client)
    {
        Account = client.Account;
        Plan = client.Plan;
        ConnectionHint = Account is null ? "Not signed in" : "Signed in";
    }

    internal async Task PrepareSubscriptionAsync(CancellationToken token)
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
        if (!ApiMode && !_closing() && Account is not null)
        {
            _loading = LoadCatalogAsync();
        }
        _refresh();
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
                _refresh();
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
        _refresh();
    }

    internal void ChooseModel(ChatModel model, string? effort = null)
    {
        if (ApiMode || !Models.Contains(model))
        {
            return;
        }
        Model = model;
        Effort = effort is not null && model.Efforts.Contains(effort)
            ? effort : _preferences.Resolve(model.Id, model.Efforts, model.DefaultEffort);
        SavePreference(() => _preferences.Save(_preferencesPath, model.Id, Effort));
        _refresh();
    }

    private void SavePreference(Action save)
    {
        try
        {
            save();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _preferenceError();
        }
    }

    internal bool Restoring { get; private set; }
    public bool ApiMode { get; private set; } = true;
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
    private readonly IChatSession _session;
    private readonly Func<bool> _closing;
    private readonly Action _refresh;
    private readonly Action _preferenceError;
    private readonly CodexProvider _provider;
    private readonly Func<CodexChat> _createChat;
    private readonly TaskCompletionSource _restored = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private CancellationTokenSource? _metadata;
    private Task _loading = Task.CompletedTask;
    private readonly string _folder;
    private readonly string _providerFile;
    private readonly string _preferencesPath;
    private readonly ModelPreferences _preferences;
}

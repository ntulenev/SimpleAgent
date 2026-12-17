using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using SimpleAgent.Hosting;

namespace SealBot;

/// <summary>Model selection and remaining Codex usage in the window header.</summary>
internal partial class SubscriptionControl : UserControl
{
    /// <summary>Loads the provider menu and tracks the lifetime of the bound conversation.</summary>
    public SubscriptionControl()
    {
        InitializeComponent();
        Loaded += (_, _) =>
        {
            _active = true;
            Bind(DataContext as ConversationViewModel);
        };
        Unloaded += (_, _) =>
        {
            _active = false;
            Bind(null);
        };
        DataContextChanged += (_, args) =>
        {
            if (_active)
            {
                Bind(args.NewValue as ConversationViewModel);
            }
        };
    }

    private void Bind(ConversationViewModel? current)
    {
        if (_conversation is { } previous)
        {
            previous.ProvidersRequested -= OpenProviders;
            previous.ModelsRequested -= OpenModels;
            previous.EffortsRequested -= OpenEfforts;
            previous.CloseMenuRequested -= CloseProviders;
            previous.ConfirmSwitch -= ConfirmSwitch;
            previous.ConfirmLogout -= ConfirmLogout;
            previous.PropertyChanged -= Refresh;
            CloseProviders();
            ModelsMenu.IsOpen = false;
            EffortMenu.IsOpen = false;
            ModelItems.Children.Clear();
            EffortItems.Children.Clear();
        }
        _conversation = current;
        if (current is null)
        {
            Visibility = Visibility.Collapsed;
            return;
        }

        Visibility = Visibility.Visible;
        current.ProvidersRequested += OpenProviders;
        current.ModelsRequested += OpenModels;
        current.EffortsRequested += OpenEfforts;
        current.CloseMenuRequested += CloseProviders;
        current.ConfirmSwitch += ConfirmSwitch;
        current.ConfirmLogout += ConfirmLogout;
        current.PropertyChanged += Refresh;
        UpdateSubscriptionBar(current);
    }

    private void Refresh(object? sender, System.ComponentModel.PropertyChangedEventArgs args)
    {
        if (args.PropertyName is null && _conversation is { } current)
        {
            UpdateSubscriptionBar(current);
        }
    }

    private void OpenProviders() => ProviderMenu.IsOpen = true;
    private void CloseProviders() => ProviderMenu.IsOpen = false;

    private bool ConfirmSwitch() => MessageBox.Show(Window.GetWindow(this),
        "Switching providers clears this conversation and attachments. Continue?", "New chat",
        MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes;

    private bool ConfirmLogout() => MessageBox.Show(Window.GetWindow(this),
        "Sign out of ChatGPT in both SealBot and SimpleAgent CLI?", "Sign out",
        MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes;

    private static Visibility Visible(bool show) => show ? Visibility.Visible : Visibility.Collapsed;

    private void UpdateSubscriptionBar(ConversationViewModel vm)
    {
        bool signedIn = vm.Account is not null;
        string plan = vm.Plan is { Length: > 0 } value && value != "unknown"
            ? " " + char.ToUpperInvariant(value[0]) + value[1..] : "";
        string title = "ChatGPT" + plan;
        ProviderLabel.Text = vm.ChooseProvider ? "Select provider" : vm.ApiMode ? "OpenAI API" : title;
        Indicator.Fill = (vm.ApiMode ? vm.ApiVerified : signedIn)
            ? Brushes.MediumSeaGreen : (Brush)FindResource("Muted");
        ChatChoice.Content = (vm.ChooseProvider || vm.ApiMode ? "     " : "✓   ") + title;
        ApiChoice.Content = (!vm.ChooseProvider && vm.ApiMode ? "✓   " : "     ") + "OpenAI API";
        AccountLabel.Text = vm.Account ?? "ChatGPT";
        PlanLabel.Text = signedIn ? title : vm.ConnectionHint;
        Login.Content = signedIn ? "Sign out of ChatGPT" : "Sign in with ChatGPT";
        Provider.ToolTip = vm.ChooseProvider ? "Could not read the saved provider. Select it again."
            : vm.ApiMode ? "OpenAI API" : PlanLabel.Text;
        SubscriptionBar.Visibility = Visible(!vm.ApiMode);
        ModelButton.IsEnabled = vm.Models.Count > 0;
        ModelLabel.Text = vm.ChooseNewModel ? "Select model" : vm.Model?.Name ?? "Default";
        ModelButton.ToolTip = vm.ChooseNewModel ? "Could not read model settings. Select a model again." : null;
        EffortButton.Visibility = Visible(vm.Model?.Efforts.Length > 0);
        EffortLabel.Text = EffortName(vm.Effort);
        LimitsButton.IsEnabled = signedIn && !vm.Loading;
        LimitsLabel.Text = vm.Loading ? "Limits …" : vm.Limits.Count == 0 ? "Limits —"
            : string.Join("\n", vm.Limits.Select(FormatLimit));
        LimitsButton.ToolTip = vm.LimitsHint + string.Concat(vm.Limits.Select(w =>
            "\n" + FormatLimit(w) + (w.Reset is { } time ? $" · resets {time.ToLocalTime():dd MMM HH:mm}" : "")));
        ModeChanged?.Invoke();
    }

    private void OpenModels()
    {
        if (_conversation is not { } conversation)
        {
            return;
        }
        ModelItems.Children.Clear();
        foreach (var model in conversation.Models)
        {
            var button = new Button
            {
                Content = (model == conversation.Model ? "✓  " : "") + model.Name,
                ToolTip = model.Default ? "Default · " + model.Id : model.Id
            };
            button.Click += (_, _) =>
            {
                ModelsMenu.IsOpen = false;
                conversation.ChooseModel(model);
            };
            ModelItems.Children.Add(button);
        }

        ModelsMenu.IsOpen = true;
    }

    private static string EffortName(string? level) => level switch
    {
        null or "" => "Default",
        "xhigh" => "Extra high",
        _ => char.ToUpperInvariant(level[0]) + level[1..]
    };

    private void OpenEfforts()
    {
        if (_conversation is not { Model: { } model, Idle: true } conversation)
        {
            return;
        }

        EffortItems.Children.Clear();
        foreach (var level in model.Efforts)
        {
            var button = new Button
            {
                Content = (level == conversation.Effort ? "✓  " : "") + EffortName(level)
                    + (level == model.DefaultEffort ? " · Default" : "")
            };
            button.Click += (_, _) =>
            {
                EffortMenu.IsOpen = false;
                conversation.ChooseModel(model, level);
            };
            EffortItems.Children.Add(button);
        }

        EffortMenu.IsOpen = true;
    }

    private static string FormatLimit(ChatLimit window)
    {
        string period = window.Minutes switch
        {
            null => "Left",
            WEEK => "7d",
            int m when m % HOUR == 0 => $"{m / HOUR}h",
            int m => $"{m}m"
        };
        return $"{period}   {window.Remaining:0.#}%";
    }

    internal event Action? ModeChanged;

    private const int HOUR = 60;
    private const int DAY = 24 * HOUR;
    private const int WEEK = 7 * DAY;
    private ConversationViewModel? _conversation;
    private bool _active;
}

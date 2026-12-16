using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using SimpleAgent.Hosting;

namespace SealBot;

/// <summary>Model selection and remaining Codex usage in the window header.</summary>
internal partial class MainWindow
{
    private void ArrangeHeader()
    {
        bool chat = SubscriptionBar.Visibility == Visibility.Visible;
        Brand.Visibility = Visible(!chat || ActualWidth >= BRAND_WIDTH);
        DisplayModes.Visibility = Visible(ActualWidth >= (chat ? CHAT_HEADER_WIDTH : FULL_HEADER_WIDTH));
    }

    private static Visibility Visible(bool show) => show ? Visibility.Visible : Visibility.Collapsed;

    private void UpdateSubscriptionBar()
    {
        var vm = _conversation;
        bool signedIn = vm.Account is not null;
        string plan = vm.Plan is { Length: > 0 } value && value != "unknown"
            ? " " + char.ToUpperInvariant(value[0]) + value[1..] : "";
        string title = "ChatGPT" + plan;
        ProviderLabel.Text = vm.ApiMode ? "OpenAI API" : title;
        Indicator.Fill = (vm.ApiMode ? vm.ApiVerified : signedIn)
            ? Brushes.MediumSeaGreen : (Brush)FindResource("Muted");
        ChatChoice.Content = (vm.ApiMode ? "     " : "✓   ") + title;
        ApiChoice.Content = (vm.ApiMode ? "✓   " : "     ") + "OpenAI API";
        AccountLabel.Text = vm.Account ?? "ChatGPT";
        PlanLabel.Text = signedIn ? title : vm.ConnectionHint;
        Login.Content = signedIn ? "Sign out of ChatGPT" : "Sign in with ChatGPT";
        Provider.ToolTip = vm.ApiMode ? "OpenAI API" : PlanLabel.Text;
        SubscriptionBar.Visibility = Visible(!vm.ApiMode);
        ModelButton.IsEnabled = vm.Models.Count > 0;
        ModelLabel.Text = vm.Model?.Name ?? "Default";
        EffortButton.Visibility = Visible(vm.Model?.Efforts.Length > 0);
        EffortLabel.Text = EffortName(vm.Effort);
        LimitsButton.IsEnabled = signedIn && !vm.Loading;
        LimitsLabel.Text = vm.Loading ? "Limits …" : vm.Limits.Count == 0 ? "Limits —"
            : string.Join("\n", vm.Limits.Select(FormatLimit));
        LimitsButton.ToolTip = vm.LimitsHint + string.Concat(vm.Limits.Select(w =>
            "\n" + FormatLimit(w) + (w.Reset is { } time ? $" · resets {time.ToLocalTime():dd MMM HH:mm}" : "")));
        ArrangeHeader();
    }

    private void BindSubscriptionMenus(ConversationViewModel conversation)
    {
        conversation.ProvidersRequested += () => ProviderMenu.IsOpen = true;
        conversation.ModelsRequested += OpenModels;
        conversation.EffortsRequested += OpenEfforts;
        conversation.CloseMenuRequested += () => ProviderMenu.IsOpen = false;
        conversation.ConfirmSwitch += () => MessageBox.Show(this,
            "Switching providers clears this conversation and attachments. Continue?", "New chat",
            MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes;
        conversation.ConfirmLogout += () => MessageBox.Show(this,
            "Sign out of ChatGPT in both SealBot and SimpleAgent CLI?", "Sign out",
            MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes;
    }
    private void OpenModels()
    {
        ModelItems.Children.Clear();
        foreach (var model in _conversation.Models)
        {
            var button = new Button
            {
                Content = (model == _conversation.Model ? "✓  " : "") + model.Name,
                ToolTip = model.Default ? "Default · " + model.Id : model.Id
            };
            button.Click += (_, _) =>
            {
                ModelsMenu.IsOpen = false;
                _conversation.ChooseModel(model);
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
        if (_conversation.Model is not { } model || !_conversation.Idle)
        {
            return;
        }

        EffortItems.Children.Clear();
        foreach (var level in model.Efforts)
        {
            var button = new Button
            {
                Content = (level == _conversation.Effort ? "✓  " : "") + EffortName(level)
                    + (level == model.DefaultEffort ? " · Default" : "")
            };
            button.Click += (_, _) =>
            {
                EffortMenu.IsOpen = false;
                _conversation.ChooseModel(model, level);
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

    private const int WEEK = 10080;
    private const int HOUR = 60;
    private const int FULL_HEADER_WIDTH = 900;
    private const int CHAT_HEADER_WIDTH = 1160;
    private const int BRAND_WIDTH = 875;
}

using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Input;
using System.Xml.Linq;
using Xunit;

namespace SealBot.Tests;

[Trait("Category", "Architecture")]
public sealed class BindingTests
{
    [Fact]
    public Task WindowsRequireModelsBeforeInitializingControlsAsync() => AnswerViewTests.OnDesktopAsync(() =>
    {
        var session = new ChatFixture();
        Assert.Throws<ArgumentNullException>("conversation", () => new MainWindow(null!));
        Assert.Throws<ArgumentNullException>("model", () => new LibraryWindow(null!));
        Assert.Throws<ArgumentNullException>("model", () => new MemoryWindow(null!));
        Assert.Throws<ArgumentNullException>("model",
            () => new TasksWindow(null!, session.Skills, session.Attachments, session.Inputs));
    });

    [Fact]
    public void EveryChatCommandIsBoundAndOnlyCaptionButtonsUseWindowHandlers()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root != null && !File.Exists(Path.Combine(root.FullName, "SimpleAgent.slnx")))
        {
            root = root.Parent;
        }

        Assert.NotNull(root);
        var desktop = Path.Combine(root.FullName, "src", "SealBot");
        var window = XDocument.Load(Path.Combine(desktop, "MainWindow.xaml"));
        Assert.Single(window.Descendants(), node => node.Name.LocalName == nameof(SubscriptionControl));
        var subscription = XDocument.Load(Path.Combine(desktop, "Views", "SubscriptionControl.xaml"));
        var transcript = XDocument.Load(Path.Combine(desktop, "Views", "TranscriptView.xaml"));
        var context = XDocument.Load(Path.Combine(desktop, "ContextWindow.xaml"));
        var close = Assert.Single(context.Descendants(), node => node.Name.LocalName == "Button"
            && (string?)node.Attribute("IsCancel") == "True");
        Assert.Equal("Close", (string?)close.Attribute("Content"));
        Assert.Null(close.Attribute("Click"));
        var buttons = window.Descendants().Concat(subscription.Descendants()).Concat(transcript.Descendants())
            .Concat(context.Descendants().Where(node => node != close))
            .Where(node => node.Name.LocalName == "Button").ToArray();
        var commands = typeof(ConversationViewModel).GetProperties()
            .Where(property => typeof(ICommand).IsAssignableFrom(property.PropertyType))
            .Select(property => property.Name).Order();
        var bindings = buttons.Attributes("Command").Select(attr => attr.Value)
            .Select(value => value.Split([' ', ',', '}'])[1].Replace("DataContext.", ""))
            .Distinct().Order();
        Assert.Equal(commands, bindings);
        var history = XDocument.Load(Path.Combine(desktop, "Views", "HistoryPane.xaml"));
        var historyCommands = typeof(HistoryViewModel).GetProperties()
            .Where(property => typeof(ICommand).IsAssignableFrom(property.PropertyType))
            .Select(property => property.Name).Order();
        var historyBindings = history.Descendants().Where(node => node.Name.LocalName == "Button")
            .Select(node => Assert.IsType<XAttribute>(node.Attribute("Command")).Value)
            .Select(value => value.Split([' ', ',', '}'])[1])
            .Where(name => !name.StartsWith("DataContext.", StringComparison.Ordinal))
            .Distinct().Order();
        Assert.Equal(historyCommands, historyBindings);
        Assert.Equal(["CloseWindow", "MinimizeWindow", "ToggleMaximized"],
            buttons.Attributes("Click").Select(attr => attr.Value).Order());
        Assert.All(buttons, button => Assert.True(button.Attribute("Command") != null
            || button.Attribute("Click") != null));
    }

    [Fact]
    public void ConversationReceivesSubscriptionAdaptersFromComposition()
    {
        var parameters = Assert.Single(typeof(ConversationViewModel)
            .GetConstructors(BindingFlags.Instance | BindingFlags.NonPublic)).GetParameters();
        Assert.Contains(parameters, p => p.ParameterType == typeof(ISubscriptionPreferences) && !p.IsOptional);
        Assert.Contains(parameters, p => p.ParameterType == typeof(SimpleAgent.Hosting.ISubscriptionAccess)
            && !p.IsOptional);
    }

    [Fact]
    public void ViewModelsDoNotOwnVisualElementsAndWindowDoesNotOwnSessionState()
    {
        const BindingFlags fields = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public
            | BindingFlags.DeclaredOnly;
        var models = typeof(ConversationViewModel).Assembly.GetTypes()
            .Where(type => type.Name.EndsWith("ViewModel", StringComparison.Ordinal));
        Assert.All(models, model =>
        {
            Assert.False(typeof(DependencyObject).IsAssignableFrom(model));
            Assert.DoesNotContain(model.GetFields(fields), field =>
                typeof(DependencyObject).IsAssignableFrom(field.FieldType));
        });
        var window = typeof(MainWindow).GetFields(fields);
        Assert.Single(window, field => field.FieldType == typeof(ConversationViewModel));
        Assert.DoesNotContain(window, field => typeof(IChatSession).IsAssignableFrom(field.FieldType)
            || field.FieldType == typeof(CancellationTokenSource) || field.FieldType == typeof(ConversationState));
    }
}

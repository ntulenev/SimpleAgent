using System.Windows;
using System.Windows.Controls;
using Xunit;

namespace SealBot.Tests;

public sealed class MascotTests
{
    [Fact]
    public Task ThinkingCreatesOneOverlayAndRestoresTheRestingStateAsync() => AnswerViewTests.OnDesktopAsync(() =>
    {
        var mascot = new SealMascot();
        var portrait = Assert.IsType<Grid>(mascot.Content);
        Assert.Single(portrait.Children.OfType<Image>());
        Assert.Empty(portrait.Children.OfType<SealVisor>());
        mascot.IsThinking = true;
        var visor = Assert.Single(portrait.Children.OfType<SealVisor>());
        var group = Assert.Single(VisualStateManager.GetVisualStateGroups(visor.Artwork).OfType<VisualStateGroup>());
        Assert.Equal(SystemParameters.ClientAreaAnimation ? "Thinking" : "ThinkingStill", group.CurrentState.Name);
        mascot.IsThinking = false;
        Assert.Equal("Resting", group.CurrentState.Name);
        mascot.IsThinking = true;
        Assert.Same(visor, Assert.Single(portrait.Children.OfType<SealVisor>()));
        mascot.IsThinking = false;
    });
}

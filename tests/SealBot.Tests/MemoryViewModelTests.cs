using Xunit;

namespace SealBot.Tests;

public sealed class MemoryViewModelTests
{
    [Fact]
    public async Task EditFilterAndDeleteOnlyAfterConfirmationAsync()
    {
        var store = new MemoryFixture();
        var model = new MemoryViewModel(store, () => true) { Confirm = _ => true, Profile = "work" };
        Assert.False(model.Enabled);
        Assert.False(model.Save.CanExecute(null));
        await model.Activate.ExecuteAsync();
        model.Editor = "Use spreadsheets";
        model.Kind = "episode";
        await model.Save.ExecuteAsync();
        var first = Assert.Single(model.Items);
        Assert.Equal("episode", first.Kind);
        model.Selected = first;
        Assert.False(model.Save.CanExecute(null));
        model.Editor = "Use a CSV";
        await model.Save.ExecuteAsync();
        model.Query = "sheets";
        Assert.Empty(model.Items);
        model.Query = "csv";
        model.Selected = Assert.Single(model.Items);
        Assert.Equal(first with { Text = "Use a CSV" }, model.Selected);
        model.Confirm = _ => false;
        await model.Delete.ExecuteAsync();
        Assert.Single(store.Notes());
        model.Confirm = _ => true;
        await model.Delete.ExecuteAsync();
        Assert.Empty(store.Notes());
        Assert.Empty(model.Items);
    }

    [Fact]
    public async Task SwitchingClearsSelectionAndDoesNotDeleteOtherProfilesAsync()
    {
        var store = new MemoryFixture();
        store.SelectProfile("work");
        store.Add("fact", "private");
        bool reset = false;
        var model = new MemoryViewModel(store, () => reset) { Confirm = _ => true, Profile = "travel" };
        model.Selected = Assert.Single(model.Items);
        await model.Activate.ExecuteAsync();
        Assert.Equal("work", store.ActiveProfile);
        reset = true;
        await model.Activate.ExecuteAsync();
        Assert.Empty(model.Items);
        Assert.Empty(model.Editor);
        Assert.Null(model.Selected);
        await model.Disable.ExecuteAsync();
        Assert.False(model.Enabled);
        model.Profile = "../work";
        await model.Activate.ExecuteAsync();
        Assert.Null(store.ActiveProfile);
        model.Profile = "work";
        await model.Activate.ExecuteAsync();
        Assert.Equal("private", Assert.Single(model.Items).Text);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ChatResetsOnlyAfterProfileConfirmationAsync(bool confirm)
    {
        var chat = new ChatFixture();
        chat.Memory.SelectProfile("travel");
        await using var model = chat.CreateModel(new DesktopFixture());
        Assert.True(model.MemoryEnabled);
        model.Draft = "next";
        model.MemoryRequested += memory =>
        {
            memory.Confirm = _ => confirm;
            memory.Disable.Execute(null);
        };
        await model.ManageMemory.ExecuteAsync();
        Assert.Equal(!confirm, model.MemoryEnabled);
        Assert.Equal(confirm ? "" : "next", model.Draft);
        Assert.Equal(confirm ? 1 : 0, chat.Resets);
    }
}

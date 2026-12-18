using Xunit;

namespace SealBot.Tests;

public sealed class MemoryViewModelTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ReviewUserStatementsBeforeSavingAsync(bool confirm)
    {
        var chat = new ChatFixture();
        chat.Memory.SelectProfile("work");
        await using var model = chat.CreateModel(new DesktopFixture());
        model.Draft = "I prefer trains";
        await model.Send.ExecuteAsync();
        Assert.True(model.HasSuggestion);
        Assert.Empty(chat.Memory.Notes());
        MemoryViewModel? review = null;
        model.MemoryRequested += editor => review = editor;
        await model.ReviewMemory.ExecuteAsync();
        Assert.False(model.HasSuggestion);
        Assert.NotNull(review);
        Assert.Equal("preference", review.Kind);
        Assert.Equal("I prefer trains", review.Editor);
        review.Editor = "I prefer trains in Europe";
        review.Confirm = _ => confirm;
        await review.Save.ExecuteAsync();
        if (confirm)
        {
            var note = Assert.Single(chat.Memory.Notes());
            Assert.Equal("I prefer trains in Europe", note.Text);
            Assert.Contains("SealBot", note.Source);
        }
        else
        {
            Assert.Empty(chat.Memory.Notes());
        }
    }

    [Fact]
    public async Task DismissAndIgnoreDuplicatesAsync()
    {
        var chat = new ChatFixture();
        await using var model = chat.CreateModel(new DesktopFixture());
        model.Draft = "We decided to use SQLite";
        await model.Send.ExecuteAsync();
        Assert.False(model.HasSuggestion);
        chat.Memory.SelectProfile("work");
        await model.ManageMemory.ExecuteAsync();
        model.Draft = "We decided to use SQLite";
        await model.Send.ExecuteAsync();
        Assert.True(model.HasSuggestion);
        await model.DismissMemory.ExecuteAsync();
        Assert.False(model.HasSuggestion);
        Assert.Empty(chat.Memory.Notes());
        chat.Memory.Add("decision", "We decided to use SQLite");
        model.Draft = "We decided to use SQLite";
        await model.Send.ExecuteAsync();
        Assert.False(model.HasSuggestion);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ConflictsRequireSeparateApprovalAsync(bool keep)
    {
        var store = new MemoryFixture();
        store.SelectProfile("work");
        store.Add("preference", "I prefer trains");
        var editor = new MemoryViewModel(store, () => true);
        editor.Propose(new("work", "preference", "I prefer flights", null, 2));
        var prompts = new List<string>();
        editor.Confirm = prompt =>
        {
            prompts.Add(prompt);
            return keep;
        };
        await editor.Save.ExecuteAsync();
        Assert.Contains("I prefer trains", prompts[0]);
        Assert.Equal(keep ? 2 : 1, prompts.Count);
        Assert.Equal(keep ? 2 : 1, store.Notes().Count);
        Assert.Equal("I prefer trains", store.Notes().Last().Text);
    }

    [Fact]
    public async Task RankedSearchIsExplicitAndClearsWhenQueryChangesAsync()
    {
        var store = new MemoryFixture();
        store.SelectProfile("travel");
        store.Add("decision", "Berlin by train");
        store.Add("episode", "Berlin museum");
        var editor = new MemoryViewModel(store, () => true);
        Assert.False(editor.Find.CanExecute(null));
        editor.Query = "train Berlin";
        Assert.Empty(editor.Items);
        await editor.Find.ExecuteAsync();
        Assert.Equal("Berlin by train", editor.Items.First().Text);
        editor.Selected = editor.Items.First();
        editor.Query = "museum";
        Assert.Null(editor.Selected);
        Assert.Equal("Berlin museum", Assert.Single(editor.Items).Text);
    }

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

using System.IO;
using Xunit;

namespace SealBot.Tests;

public sealed class ModelPreferencesTests
{
    [Fact]
    public void FailedReplacementDoesNotPublishModelOrLeaveTemporaryFiles()
    {
        var folder = Directory.CreateTempSubdirectory();
        try
        {
            var store = SubscriptionPreferences.Local(folder.FullName);
            Assert.Null(store.ReadApiMode());
            store.SaveApiMode(true);
            Assert.True(SubscriptionPreferences.Local(folder.FullName).ReadApiMode());
            File.WriteAllText(Path.Combine(folder.FullName, "provider.txt"), "");
            Assert.Throws<IOException>(() => store.ReadApiMode());
            Directory.CreateDirectory(Path.Combine(folder.FullName, "models.json"));
            var error = Record.Exception(() => store.SaveModel("new", "high"));
            Assert.True(error is IOException or UnauthorizedAccessException);
            Assert.Null(store.Selected);
            Assert.Null(store.Resolve("new", ["high"], null));
            Assert.Empty(folder.GetFiles("models.json.*"));
        }
        finally
        {
            folder.Delete(true);
        }
    }

    [Fact]
    public void RestoresLastModelAndIndependentLevels()
    {
        string path = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
        try
        {
            var preferences = ModelPreferences.Load(path);
            preferences.Save(path, "a", "high");
            preferences.Save(path, "b", "max");
            var loaded = ModelPreferences.Load(path);
            Assert.Equal("b", loaded.Selected);
            Assert.Equal("high", loaded.Resolve("a", ["low", "high"], "low"));
            Assert.Equal("max", loaded.Resolve("b", ["medium", "max"], "medium"));
            Assert.Equal("medium", loaded.Resolve("b", ["medium"], "medium"));
            Assert.Null(loaded.Resolve("a", [], "low"));
            File.WriteAllText(path, "{");
            Assert.Null(ModelPreferences.Load(path).Selected);
        }
        finally
        {
            File.Delete(path);
        }
    }
}

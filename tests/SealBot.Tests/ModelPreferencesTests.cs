using System.IO;
using Xunit;

namespace SealBot.Tests;

public sealed class ModelPreferencesTests
{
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

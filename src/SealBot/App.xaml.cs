using System.IO;
using System.Windows;

namespace SealBot;

/// <summary>Starts the single-window SealBot chat.</summary>
internal partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        try
        {
            if (File.Exists(_preference) && File.ReadAllText(_preference).Trim() == DARK_THEME)
            {
                ApplyTheme(true);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The default palette also works with a read-only profile.
        }
        base.OnStartup(e);
    }

    internal void ToggleTheme()
    {
        ApplyTheme(!IsDark);
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_preference)!);
            File.WriteAllText(_preference, IsDark ? DARK_THEME : LIGHT_THEME);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Keep the selected palette available for this session.
        }
    }

    private void ApplyTheme(bool dark)
    {
        Resources.MergedDictionaries[0] = new ResourceDictionary
        {
            Source = new Uri(dark ? "/SealBot;component/Themes/Dark.xaml" : "/SealBot;component/Themes/Light.xaml",
                UriKind.Relative)
        };
        IsDark = dark;
    }

    internal bool IsDark { get; private set; }
    private const string DARK_THEME = "dark";
    private const string LIGHT_THEME = "light";
    private static readonly string _preference = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SealBot", "theme.txt");
}

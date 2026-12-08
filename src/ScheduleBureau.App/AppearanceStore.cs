using System.Text.Json;
using ScheduleBureau.Contracts;

namespace ScheduleBureau.App;

internal static class AppearanceStore
{
    internal static string FilePath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ScheduleBureau", "appearance.json");

    public static DesktopPreferences Load(string? path = null)
    {
        try
        {
            var value = JsonSerializer.Deserialize<DesktopPreferences>(File.ReadAllText(path ?? FilePath));
            if (value is not null && Enum.IsDefined(value.Theme) && Enum.IsDefined(value.Language) && Enum.IsDefined(value.TextSize)) { return value; }
        }
        catch (Exception problem) when (problem is IOException or UnauthorizedAccessException or JsonException) { }
        return new DesktopPreferences();
    }

    public static void Save(DesktopPreferences preferences, string? path = null)
    {
        var target = path ?? FilePath;
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        var temporary = target + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temporary, JsonSerializer.Serialize(preferences));
            File.Move(temporary, target, overwrite: true);
        }
        finally
        {
            if (File.Exists(temporary)) { File.Delete(temporary); }
        }
    }
}

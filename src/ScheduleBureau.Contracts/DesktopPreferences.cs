namespace ScheduleBureau.Contracts;

public enum DesktopTheme { Light, Dark }
public enum DesktopLanguage { Russian, English }
public enum DesktopTextSize { Compact, Standard, Large }

public sealed record DesktopPreferences(
    DesktopTheme Theme = DesktopTheme.Light,
    DesktopLanguage Language = DesktopLanguage.Russian,
    DesktopTextSize TextSize = DesktopTextSize.Standard)
{
    public float TextScale => TextSize switch { DesktopTextSize.Compact => 0.9f, DesktopTextSize.Large => 1.2f, _ => 1f };
}

public sealed record SupportAccess(Action<DesktopPreferences>? SaveAppearance);

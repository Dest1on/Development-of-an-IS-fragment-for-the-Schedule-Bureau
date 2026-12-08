using System.Text.RegularExpressions;

namespace ScheduleBureau.Contracts;

public static class DesktopText
{
    private static readonly Lazy<IReadOnlyDictionary<string, string>> English = new(LoadEnglish);
    private static readonly Regex Slots = new(@"\{(\d+)\}", RegexOptions.CultureInvariant);
    private static readonly Lazy<IReadOnlyList<(Regex Pattern, string Result)>> Templates = new(() =>
        English.Value.Where(pair => Slots.IsMatch(pair.Key)).Select(pair =>
        {
            var pattern = Regex.Escape(pair.Key);
            foreach (Match slot in Slots.Matches(pair.Key))
            {
                var name = slot.Groups[1].Value;
                pattern = pattern.Replace(Regex.Escape(slot.Value), $"(?<v{name}>.+?)");
            }
            return (new Regex("^" + pattern + "$", RegexOptions.CultureInvariant), pair.Value);
        }).ToArray());

    public static string Get(string text)
    {
        if (DesktopStyle.Appearance.Language != DesktopLanguage.English || string.IsNullOrEmpty(text)) { return text; }
        if (English.Value.TryGetValue(text, out var translated)) { return translated; }
        foreach (var (pattern, template) in Templates.Value)
        {
            var match = pattern.Match(text);
            if (match.Success) { return Slots.Replace(template, slot => Get(match.Groups["v" + slot.Groups[1].Value].Value)); }
        }
        if (text.Contains(" · ", StringComparison.Ordinal))
        {
            return string.Join(" · ", text.Split(" · ").Select(Get));
        }
        return text;
    }

    public static string Filter(string filter) =>
        string.Join('|', filter.Split('|').Select((part, index) => index % 2 == 0 ? Get(part) : part));

    private static IReadOnlyDictionary<string, string> LoadEnglish()
    {
        using var resource = typeof(DesktopText).Assembly.GetManifestResourceStream("ScheduleBureau.English.tsv")!;
        using var reader = new StreamReader(resource);
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        while (reader.ReadLine() is { } line)
        {
            var tab = line.IndexOf('\t');
            if (tab > 0) { result.Add(line[..tab], line[(tab + 1)..]); }
        }
        return result;
    }
}

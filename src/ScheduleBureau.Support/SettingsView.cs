using ScheduleBureau.Contracts;

namespace ScheduleBureau.Support;

internal sealed class SettingsView : UserControl
{
    private readonly ComboBox theme = Choice("ThemeChoice");
    private readonly ComboBox language = Choice("LanguageChoice");
    private readonly ComboBox size = Choice("SizeChoice");
    private readonly Label status = DesktopStyle.Caption("");
    private readonly Action<DesktopPreferences>? saveAppearance;

    public SettingsView(Action<DesktopPreferences>? saveAppearance)
    {
        this.saveAppearance = saveAppearance;
        AutoScaleMode = AutoScaleMode.Dpi;
        BackColor = DesktopStyle.Canvas;
        Font = DesktopStyle.BodyFont;
        var layout = new TableLayoutPanel { ColumnCount = 2, AutoSize = true, Dock = DockStyle.Top, Padding = new(0, 0, 0, 15) };
        layout.ColumnStyles.Add(new(SizeType.AutoSize));
        layout.ColumnStyles.Add(new(SizeType.Percent, 100));
        var heading = DesktopStyle.Heading("Настройки");
        layout.Controls.Add(heading, 0, 0);
        layout.SetColumnSpan(heading, 2);
        AddField(layout, "Тема", theme, 1);
        AddField(layout, "Язык интерфейса", language, 2);
        AddField(layout, "Размер текста", size, 3);
        var actions = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, Margin = new(0, 12, 0, 6) };
        var apply = DesktopStyle.Button("Применить", primary: true);
        apply.Name = "ApplyAppearance";
        var reset = DesktopStyle.Button("По умолчанию");
        reset.Name = "ResetAppearance";
        actions.Controls.AddRange([apply, reset]);
        layout.Controls.Add(actions, 0, 4);
        layout.SetColumnSpan(actions, 2);
        layout.Controls.Add(status, 0, 5);
        layout.SetColumnSpan(status, 2);
        Controls.Add(layout);

        apply.Enabled = reset.Enabled = theme.Enabled = language.Enabled = size.Enabled = saveAppearance is not null;
        Fill(DesktopStyle.Appearance);
        apply.Click += (_, _) => Save(new DesktopPreferences((DesktopTheme)theme.SelectedIndex,
            (DesktopLanguage)language.SelectedIndex, (DesktopTextSize)size.SelectedIndex));
        reset.Click += (_, _) => Save(new DesktopPreferences());
    }

    private void Save(DesktopPreferences preferences)
    {
        if (saveAppearance is null) { return; }
        try
        {
            saveAppearance(preferences);
            Fill(preferences);
            status.ForeColor = DesktopStyle.Foreground(DesktopStyle.Muted);
            status.Text = "Настройки сохранены.";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            status.ForeColor = DesktopStyle.Foreground(DesktopStyle.Error);
            status.Text = "Не удалось сохранить настройки.";
        }
    }

    private void Fill(DesktopPreferences preferences)
    {
        SetChoices(theme, (int)preferences.Theme, "Светлая", "Тёмная");
        SetChoices(language, (int)preferences.Language, "Русский", "English");
        SetChoices(size, (int)preferences.TextSize, "Компактный", "Обычный", "Крупный");
    }

    private static void SetChoices(ComboBox input, int selection, params string[] labels)
    {
        input.Items.Clear();
        input.Items.AddRange(labels.Select(DesktopText.Get).ToArray());
        input.SelectedIndex = selection;
    }

    private static ComboBox Choice(string name) =>
        new() { Name = name, Width = 230, DropDownStyle = ComboBoxStyle.DropDownList, Margin = new(12, 0, 0, 10) };

    private static void AddField(TableLayoutPanel layout, string label, Control input, int row)
    {
        var caption = DesktopStyle.Caption(label);
        caption.Anchor = AnchorStyles.Left;
        caption.Margin = new(0, 0, 10, 10);
        input.AccessibleName = label;
        layout.Controls.Add(caption, 0, row);
        layout.Controls.Add(input, 1, row);
    }
}

using ScheduleBureau.Contracts;

namespace ScheduleBureau.Schedule;

internal sealed class CalendarDialog : Form
{
    private readonly IScheduleCatalog catalog;
    private readonly IReadOnlyList<ScheduleTerm> terms;
    private readonly CancellationToken token;
    private readonly NumericUpDown year = new() { Minimum = 1, Maximum = 9999, Value = DateTime.Today.Year };
    private readonly NumericUpDown semester = new() { Minimum = 1, Maximum = 12 };
    private readonly DateTimePicker start = DatePicker();
    private readonly DateTimePicker end = DatePicker();
    private readonly Label notice = DesktopStyle.Caption("");
    private readonly Button save = DesktopStyle.Button("Сохранить период", primary: true);
    private readonly Button cancel = DesktopStyle.Button("Отмена");
    private ScheduleTerm? previous;

    public CalendarDialog(IScheduleCatalog catalog, IReadOnlyList<ScheduleTerm> terms, CancellationToken token)
    {
        this.catalog = catalog;
        this.terms = terms;
        this.token = token;
        Name = "ScheduleCalendar";
        Text = "Учебные периоды";
        Font = DesktopStyle.BodyFont;
        BackColor = DesktopStyle.Surface;
        ForeColor = DesktopStyle.Text;
        StartPosition = FormStartPosition.CenterParent;
        ClientSize = new(495, 415);
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        AutoScaleMode = AutoScaleMode.Dpi;
        year.Name = "TermCohort";
        semester.Name = "TermSemester";
        start.Name = "TermStart";
        end.Name = "TermEnd";
        if (terms.FirstOrDefault() is { } mostRecent)
        {
            year.Value = mostRecent.Cohort;
            semester.Value = mostRecent.Semester;
        }

        var layout = new TableLayoutPanel { ColumnCount = 1, Dock = DockStyle.Top, AutoSize = true, Padding = new(22) };
        layout.ColumnStyles.Add(new(SizeType.Percent, 100));
        layout.Controls.Add(DesktopStyle.Heading(Text));
        AddField(layout, "Год набора", year);
        AddField(layout, "Семестр", semester);
        AddField(layout, "Первый день семестра", start);
        AddField(layout, "Последний день семестра", end);
        notice.MaximumSize = new(420, 0);
        layout.Controls.Add(notice);
        var actions = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, Margin = Padding.Empty };
        save.Name = "TermSave";
        cancel.DialogResult = DialogResult.Cancel;
        actions.Controls.AddRange([save, cancel]);
        layout.Controls.Add(actions);
        Controls.Add(layout);
        DesktopStyle.SizeDialogToContent(this);
        AcceptButton = save;
        CancelButton = cancel;
        year.ValueChanged += (_, _) => SelectTerm();
        semester.ValueChanged += (_, _) => SelectTerm();
        save.Click += async (_, _) => await SaveAsync();
        FormClosing += (_, e) => { if (!save.Enabled) { e.Cancel = true; } };
        SelectTerm();
    }

    private void SelectTerm()
    {
        previous = terms.FirstOrDefault(term => term.Cohort == (int)year.Value && term.Semester == (int)semester.Value);
        start.Value = previous?.Start.ToDateTime(TimeOnly.MinValue) ?? DateTime.Today;
        end.Value = previous?.End.ToDateTime(TimeOnly.MinValue) ?? DateTime.Today;
        start.Checked = end.Checked = previous is not null;
        notice.ForeColor = DesktopStyle.Muted;
        notice.Text = previous is null ? "Для этого семестра даты ещё не заданы." : "Показаны сохранённые даты семестра.";
    }

    private async Task SaveAsync()
    {
        if (!start.Checked || !end.Checked || start.Value.Date > end.Value.Date || end.Value.Year >= 9999)
        {
            ShowError("Укажите обе даты. Последний день должен быть позже первого или совпадать с ним.");
            return;
        }
        var term = new ScheduleTerm((int)year.Value, (int)semester.Value,
            DateOnly.FromDateTime(start.Value), DateOnly.FromDateTime(end.Value));
        save.Enabled = cancel.Enabled = year.Enabled = semester.Enabled = start.Enabled = end.Enabled = false;
        var saved = false;
        try
        {
            await catalog.SaveTermAsync(previous, term, token);
            saved = true;
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (ScheduleOperationException problem) { ShowError(problem.Message); }
        catch (Exception) { ShowError("Не удалось сохранить даты. Откройте периоды заново, чтобы проверить результат."); }
        finally { save.Enabled = cancel.Enabled = year.Enabled = semester.Enabled = start.Enabled = end.Enabled = true; }
        if (saved) { DialogResult = DialogResult.OK; }
    }

    private void ShowError(string message)
    {
        notice.ForeColor = DesktopStyle.Error;
        notice.Text = message;
    }

    private static DateTimePicker DatePicker() => new()
        { Format = DateTimePickerFormat.Custom, CustomFormat = "dd.MM.yyyy", ShowCheckBox = true };

    private static void AddField(TableLayoutPanel layout, string title, Control input)
    {
        layout.Controls.Add(DesktopStyle.Caption(title));
        input.AccessibleName = title;
        input.Dock = DockStyle.Top;
        input.Margin = new(0, 0, 0, 9);
        layout.Controls.Add(input);
    }
}

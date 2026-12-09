using System.Globalization;
using ScheduleBureau.Contracts;

namespace ScheduleBureau.Schedule;

internal sealed class LessonEditorDialog : Form
{
    private readonly ScheduleAccess access;
    private readonly LessonRow? existing;
    private readonly CancellationToken token;
    private readonly DateTimePicker day = new() { Format = DateTimePickerFormat.Custom, CustomFormat = "dd.MM.yyyy" };
    private readonly DateTimePicker start = TimePicker();
    private readonly DateTimePicker end = TimePicker();
    private readonly ComboBox discipline = Choice();
    private readonly ComboBox kind = Choice();
    private readonly ComboBox room = Choice();
    private readonly AssignmentPicker groups;
    private readonly AssignmentPicker teachers;
    private readonly Label error = DesktopStyle.Caption("");
    private readonly Button save = DesktopStyle.Button("Сохранить занятие", primary: true);
    public int? SavedId { get; private set; }

    public LessonEditorDialog(ScheduleAccess access, LessonRow? existing, DateOnly suggestedDay,
        IReadOnlyList<LessonOption> options, CancellationToken token)
    {
        this.access = access;
        this.existing = existing;
        this.token = token;
        Name = "LessonEditor";
        Text = existing is null ? "Новое занятие" : "Изменение занятия";
        Font = DesktopStyle.BodyFont;
        BackColor = DesktopStyle.Surface;
        ForeColor = DesktopStyle.Text;
        StartPosition = FormStartPosition.CenterParent;
        ClientSize = new(790, 560);
        MinimumSize = new(660, 490);
        MaximizeBox = false;
        MinimizeBox = false;
        AutoScaleMode = AutoScaleMode.Dpi;

        if (existing is null && suggestedDay.DayOfWeek == DayOfWeek.Sunday) { suggestedDay = suggestedDay.AddDays(1); }
        day.Value = (existing?.Day ?? suggestedDay).ToDateTime(TimeOnly.MinValue);
        start.Value = DateOnly.FromDateTime(DateTime.Today).ToDateTime(existing?.Start ?? new TimeOnly(8, 30));
        end.Value = DateOnly.FromDateTime(DateTime.Today).ToDateTime(existing?.End ?? new TimeOnly(10, 5));
        FillChoice(discipline, options, "discipline", IdText(existing?.DisciplineId), "Выберите дисциплину");
        FillChoice(kind, options, "kind", existing?.Kind ?? "лекция");
        FillChoice(room, options, "room", IdText(existing?.RoomId), "Выберите аудиторию");
        groups = new AssignmentPicker(options, "group", existing?.GroupIds ?? [], access.Groups,
            existing?.Kind == "лабораторная работа", existing?.GroupParts);
        teachers = new AssignmentPicker(options, "teacher", existing?.TeacherIds ?? [], access.Teachers);
        if (existing is null)
        {
            start.ValueChanged += (_, _) => SuggestEnd();
        }
        kind.SelectedIndexChanged += (_, _) =>
        {
            groups.ShowSubgroups((kind.SelectedItem as LessonOption)?.Value == "лабораторная работа");
            SuggestEnd();
        };

        day.Name = "LessonDate";
        start.Name = "LessonStart";
        end.Name = "LessonEnd";
        discipline.Name = "LessonDiscipline";
        kind.Name = "LessonKind";
        room.Name = "LessonRoom";
        groups.Name = "LessonGroups";
        teachers.Name = "LessonTeachers";
        save.Name = "LessonSave";
        error.Name = "LessonError";

        var layout = new TableLayoutPanel
        {
            ColumnCount = 1, RowCount = 6, Dock = DockStyle.Fill, Padding = new(22)
        };
        layout.ColumnStyles.Add(new(SizeType.Percent, 100));
        for (var i = 0; i < 3; i++) { layout.RowStyles.Add(new(SizeType.AutoSize)); }
        layout.RowStyles.Add(new(SizeType.Percent, 100));
        layout.RowStyles.Add(new(SizeType.AutoSize));
        layout.RowStyles.Add(new(SizeType.AutoSize));
        layout.Controls.Add(DesktopStyle.Heading(Text), 0, 0);

        var times = Line(3);
        times.Controls.Add(Field("Дата", day), 0, 0);
        times.Controls.Add(Field("Начало", start), 1, 0);
        times.Controls.Add(Field("Конец", end), 2, 0);
        layout.Controls.Add(times, 0, 1);
        var catalogs = Line(3);
        catalogs.Controls.Add(Field("Дисциплина", discipline), 0, 0);
        catalogs.Controls.Add(Field("Вид занятия", kind), 1, 0);
        catalogs.Controls.Add(Field("Аудитория", room), 2, 0);
        layout.Controls.Add(catalogs, 0, 2);

        var assignments = Line(2);
        assignments.AutoSize = false;
        assignments.Dock = DockStyle.Fill;
        assignments.RowStyles.Add(new(SizeType.Percent, 100));
        assignments.Controls.Add(AssignmentField("Группы", groups), 0, 0);
        assignments.Controls.Add(AssignmentField("Преподаватели", teachers), 1, 0);
        layout.Controls.Add(assignments, 0, 3);
        error.ForeColor = DesktopStyle.Error;
        error.MaximumSize = new(670, 0);
        layout.Controls.Add(error, 0, 4);

        var cancel = DesktopStyle.Button("Отмена");
        cancel.DialogResult = DialogResult.Cancel;
        var actions = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, Margin = Padding.Empty };
        actions.Controls.AddRange([save, cancel]);
        layout.Controls.Add(actions, 0, 5);
        Controls.Add(layout);
        AcceptButton = save;
        CancelButton = cancel;
        save.Click += async (_, _) => await SaveAsync(cancel);
        FormClosing += (_, e) => { if (!save.Enabled) { e.Cancel = true; } };
        Shown += (_, _) => discipline.Focus();
    }

    private async Task SaveAsync(Button cancel)
    {
        var selectedDay = DateOnly.FromDateTime(day.Value);
        var startsAt = TimeOnly.FromDateTime(start.Value);
        var endsAt = TimeOnly.FromDateTime(end.Value);
        var selectedGroups = groups.SelectedIds();
        var selectedTeachers = teachers.SelectedIds();
        if (discipline.SelectedItem is not LessonOption { Value.Length: > 0 } selectedDiscipline ||
            room.SelectedItem is not LessonOption { Value.Length: > 0 } selectedRoom || kind.SelectedItem is not LessonOption selectedKind)
        {
            error.Text = "Выберите дисциплину, вид занятия и аудиторию.";
            return;
        }
        if (selectedDay.DayOfWeek == DayOfWeek.Sunday || startsAt < new TimeOnly(8, 30) || endsAt <= startsAt)
        {
            error.Text = "Выберите день с понедельника по субботу и интервал с 08:30, где конец позже начала.";
            return;
        }
        if (selectedGroups.Length == 0 || selectedTeachers.Length == 0)
        {
            error.Text = "Отметьте хотя бы одну группу и одного преподавателя.";
            return;
        }
        var values = new LessonValues(selectedDay, startsAt, endsAt, selectedKind.Value, ParseId(selectedRoom),
            ParseId(selectedDiscipline), selectedGroups, selectedTeachers, groups.SelectedParts());
        save.Enabled = cancel.Enabled = false;
        error.Text = "Проверка и сохранение…";
        try { SavedId = await access.Catalog.SaveAsync(existing, values, token); }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (ScheduleOperationException problem) { error.Text = problem.Message; }
        catch (Exception) { error.Text = "Проверьте подключение и обновите список занятий перед повторной попыткой."; }
        finally { save.Enabled = cancel.Enabled = true; }
        if (SavedId.HasValue) { DialogResult = DialogResult.OK; }
    }

    private void SuggestEnd()
    {
        var minutes = (kind.SelectedItem as LessonOption)?.Value == "лабораторная работа" ? 190 : 95;
        var suggested = start.Value.AddMinutes(minutes);
        if (suggested.Date == start.Value.Date) { end.Value = suggested; }
    }

    private static void FillChoice(ComboBox input, IReadOnlyList<LessonOption> options, string field, string? value,
        string? hint = null)
    {
        var choices = options.Where(option => option.Field == field).ToArray();
        input.Items.AddRange(choices);
        if (choices.FirstOrDefault(option => option.Value == value) is { } selected) { input.SelectedItem = selected; }
        else if (choices.Length == 1) { input.SelectedItem = choices[0]; }
        else if (hint is not null)
        {
            var prompt = new LessonOption(field, "", DesktopText.Get(hint));
            input.Items.Insert(0, prompt);
            input.SelectedItem = prompt;
        }
    }

    private static int ParseId(LessonOption option) => int.Parse(option.Value, CultureInfo.InvariantCulture);
    private static string? IdText(int? id) => id?.ToString(CultureInfo.InvariantCulture);

    private static DateTimePicker TimePicker() =>
        new() { Format = DateTimePickerFormat.Custom, CustomFormat = "HH:mm", ShowUpDown = true };

    private static ComboBox Choice() => new()
    {
        DropDownStyle = ComboBoxStyle.DropDownList, DisplayMember = nameof(LessonOption.Label), DropDownWidth = 340
    };

    private static TableLayoutPanel Line(int columns)
    {
        var panel = new TableLayoutPanel { ColumnCount = columns, RowCount = 1, Dock = DockStyle.Top, AutoSize = true };
        for (var i = 0; i < columns; i++) { panel.ColumnStyles.Add(new(SizeType.Percent, 100f / columns)); }
        return panel;
    }

    private static TableLayoutPanel Field(string title, Control input)
    {
        var panel = new TableLayoutPanel { ColumnCount = 1, RowCount = 2, Dock = DockStyle.Top, AutoSize = true, Margin = new(0, 0, 12, 8) };
        panel.ColumnStyles.Add(new(SizeType.Percent, 100));
        panel.Controls.Add(DesktopStyle.Caption(title), 0, 0);
        input.Dock = DockStyle.Top;
        input.AccessibleName = title;
        panel.Controls.Add(input, 0, 1);
        return panel;
    }

    private static TableLayoutPanel AssignmentField(string title, CheckedListBox list)
    {
        var panel = Field(title, list);
        panel.AutoSize = false;
        panel.Dock = DockStyle.Fill;
        panel.RowStyles.Add(new(SizeType.AutoSize));
        panel.RowStyles.Add(new(SizeType.Percent, 100));
        list.Dock = DockStyle.Fill;
        return panel;
    }
}

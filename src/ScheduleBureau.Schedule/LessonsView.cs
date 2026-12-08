using System.Globalization;
using ScheduleBureau.Contracts;

namespace ScheduleBureau.Schedule;

internal sealed class LessonsView : UserControl
{
    private readonly string route;
    private readonly ScheduleAccess access;
    private readonly DataGridView grid = DesktopStyle.Grid();
    private readonly Label status = DesktopStyle.Caption("");
    private readonly TextBox search = new()
    {
        Name = "LessonSearch", Width = 225, PlaceholderText = "Поиск по расписанию", Margin = new(0, 7, 8, 0)
    };
    private readonly CheckBox usePeriod = new() { Text = "По датам", AutoSize = true, Margin = new(0, 8, 12, 0) };
    private readonly DateTimePicker from = DatePicker();
    private readonly DateTimePicker to = DatePicker();
    private readonly Button add = DesktopStyle.Button("Добавить", primary: true);
    private readonly Button edit = DesktopStyle.Button("Изменить");
    private readonly Button delete = DesktopStyle.Button("Удалить");
    private CancellationTokenSource? active;

    private LessonsView(string route, ScheduleAccess access)
    {
        this.route = route;
        this.access = access;
        AutoScaleMode = AutoScaleMode.Dpi;
        Font = DesktopStyle.BodyFont;
        BackColor = DesktopStyle.Canvas;
        LayoutChildren();
        SetActions();
    }

    private bool IsAssignment => route != "schedule.lessons";
    private bool IsGroup => route == "schedule.groups";

    public static async Task<Control> OpenAsync(string route, ScheduleAccess access, CancellationToken token)
    {
        var view = new LessonsView(route, access);
        try
        {
            await view.ReloadAsync(token);
            return view;
        }
        catch
        {
            view.Dispose();
            throw;
        }
    }

    private LessonRow? Selected => LessonFrom(grid.CurrentRow);

    private static LessonRow? LessonFrom(DataGridViewRow? row) => row?.Tag switch
    {
        LessonAssignment assignment => assignment.Lesson,
        LessonRow lesson => lesson,
        _ => null
    };

    private void LayoutChildren()
    {
        var layout = new TableLayoutPanel { ColumnCount = 1, RowCount = 5, Dock = DockStyle.Fill };
        layout.ColumnStyles.Add(new(SizeType.Percent, 100));
        layout.RowStyles.Add(new(SizeType.AutoSize));
        layout.RowStyles.Add(new(SizeType.AutoSize));
        layout.RowStyles.Add(new(SizeType.AutoSize));
        layout.RowStyles.Add(new(SizeType.Percent, 100));
        layout.RowStyles.Add(new(SizeType.AutoSize));
        layout.Controls.Add(DesktopStyle.Heading(route switch
        {
            "schedule.groups" => "Назначения групп",
            "schedule.teachers" => "Назначения преподавателей",
            _ => "Расписание занятий"
        }), 0, 0);

        var actions = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, Margin = new(0, 0, 0, 6) };
        add.Name = "LessonAdd";
        edit.Name = "LessonEdit";
        delete.Name = "LessonDelete";
        if (!IsAssignment && access.CanCreate) { actions.Controls.Add(add); }
        var assignmentRights = IsGroup ? access.Groups : access.Teachers;
        if (access.CanEdit && (!IsAssignment || assignmentRights.CanAdd || assignmentRights.CanRemove || assignmentRights.CanChangePart))
        {
            if (IsAssignment) { edit.Text = "Изменить состав"; }
            actions.Controls.Add(edit);
        }
        if (!IsAssignment && access.CanDelete) { actions.Controls.Add(delete); }
        if (!IsAssignment && access.CanManageTerms)
        {
            var calendar = DesktopStyle.Button("Учебные периоды");
            calendar.Name = "LessonCalendar";
            calendar.Click += async (_, _) => await RunAsync(EditCalendarAsync);
            actions.Controls.Add(calendar);
            var closedDays = DesktopStyle.Button("Свободные дни");
            closedDays.Name = "LessonClosedDays";
            closedDays.Click += async (_, _) => await RunAsync(EditClosedDaysAsync);
            actions.Controls.Add(closedDays);
        }
        layout.Controls.Add(actions, 0, 1);
        add.Click += async (_, _) => await EditAsync(null);
        edit.Click += async (_, _) => { if (Selected is { Editable: true } lesson) { await EditAsync(lesson); } };
        delete.Click += async (_, _) => await DeleteAsync();

        var filters = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, Margin = new(0, 0, 0, 10) };
        var find = DesktopStyle.Button("Поиск");
        find.Name = "LessonFind";
        var refresh = DesktopStyle.Button("Обновить");
        refresh.Name = "LessonRefresh";
        filters.Controls.AddRange([usePeriod, PeriodLabel("с"), from, PeriodLabel("по"), to, search, find, refresh]);
        layout.Controls.Add(filters, 0, 2);
        from.Value = DateTime.Today.AddDays(-((int)DateTime.Today.DayOfWeek + 6) % 7);
        to.Value = from.Value.AddDays(6);
        from.Enabled = to.Enabled = false;
        usePeriod.CheckedChanged += (_, _) => from.Enabled = to.Enabled = usePeriod.Checked;
        find.Click += async (_, _) => await RunAsync(token => ReloadAsync(token));
        refresh.Click += async (_, _) => await RunAsync(token => ReloadAsync(token));
        search.KeyDown += async (_, e) =>
        {
            if (e.KeyCode != Keys.Enter) { return; }
            e.SuppressKeyPress = true;
            await RunAsync(token => ReloadAsync(token));
        };

        grid.Name = IsAssignment ? "AssignmentGrid" : "LessonsGrid";
        if (IsAssignment) { AddColumn(IsGroup ? "Учебная группа" : "Преподаватель", 0); }
        AddColumn("Дата", 103, typeof(DateTime), "dd.MM.yyyy");
        AddColumn("Начало", 78, typeof(TimeSpan), @"hh\:mm");
        AddColumn("Конец", 76, typeof(TimeSpan), @"hh\:mm");
        AddColumn("Дисциплина", 0);
        AddColumn("Аудитория", 100);
        if (!IsAssignment)
        {
            AddColumn("Вид", 130);
            AddColumn("Группы", 0);
            AddColumn("Преподаватели", 0);
        }
        grid.CurrentCellChanged += (_, _) => SetActions();
        grid.CellDoubleClick += async (_, e) =>
        {
            if (e.RowIndex >= 0 && edit.Parent is not null && LessonFrom(grid.Rows[e.RowIndex]) is { Editable: true } lesson)
            {
                await EditAsync(lesson);
            }
        };
        layout.Controls.Add(grid, 0, 3);
        layout.Controls.Add(status, 0, 4);
        Controls.Add(layout);
    }

    private void AddColumn(string caption, int width, Type? type = null, string? format = null)
    {
        var column = new DataGridViewTextBoxColumn
        {
            HeaderText = caption, SortMode = DataGridViewColumnSortMode.Automatic, ValueType = type ?? typeof(string)
        };
        if (format is not null) { column.DefaultCellStyle.Format = format; }
        if (width > 0) { column.Width = width; }
        else { column.AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill; column.MinimumWidth = 115; }
        grid.Columns.Add(column);
    }

    private async Task ReloadAsync(CancellationToken token, int? savedId = null, string? notice = null)
    {
        DateOnly? start = usePeriod.Checked ? DateOnly.FromDateTime(from.Value) : null;
        DateOnly? end = usePeriod.Checked ? DateOnly.FromDateTime(to.Value) : null;
        if (start > end)
        {
            status.Text = notice ?? "Начальная дата должна быть меньше или равна конечной.";
            return;
        }
        var lessons = IsAssignment ? [] : await access.Catalog.ListAsync(start, end, token);
        var assignments = IsAssignment ? await access.Catalog.AssignmentsAsync(route, start, end, token) : [];
        token.ThrowIfCancellationRequested();
        var selectedId = savedId ?? Selected?.Id;
        var previousAssignment = grid.CurrentRow?.Tag as LessonAssignment;
        var column = grid.SortedColumn;
        var direction = grid.SortOrder == SortOrder.Descending
            ? System.ComponentModel.ListSortDirection.Descending : System.ComponentModel.ListSortDirection.Ascending;
        var term = search.Text.Trim();
        grid.Rows.Clear();
        foreach (var lesson in lessons)
        {
            if (term.Length > 0 && !Matches(lesson, null, term)) { continue; }
            var index = grid.Rows.Add(lesson.Day.ToDateTime(TimeOnly.MinValue), lesson.Start.ToTimeSpan(), lesson.End.ToTimeSpan(),
                lesson.Discipline, lesson.Room, lesson.Kind, lesson.Groups, lesson.Teachers);
            grid.Rows[index].Tag = lesson;
        }
        foreach (var assignment in assignments)
        {
            var lesson = assignment.Lesson;
            if (term.Length > 0 && !Matches(lesson, assignment.Assignee, term)) { continue; }
            var index = grid.Rows.Add(assignment.Assignee, lesson.Day.ToDateTime(TimeOnly.MinValue),
                lesson.Start.ToTimeSpan(), lesson.End.ToTimeSpan(), lesson.Discipline, lesson.Room);
            grid.Rows[index].Tag = assignment;
        }
        if (column is not null) { grid.Sort(column, direction); }
        var matching = grid.Rows.Cast<DataGridViewRow>().Where(row => LessonFrom(row)?.Id == selectedId);
        var selected = matching.FirstOrDefault(row => (row.Tag as LessonAssignment)?.AssigneeId == previousAssignment?.AssigneeId)
            ?? matching.FirstOrDefault();
        if (grid.Rows.Count > 0) { grid.CurrentCell = (selected ?? grid.Rows[0]).Cells[0]; }
        status.Text = notice ?? (grid.Rows.Count == 0 ? "Записи не найдены." :
            $"Найдено {(IsAssignment ? "назначений" : "занятий")}: {grid.Rows.Count}");
        if (savedId.HasValue && selected is null) { status.Text += " Запись вне текущего фильтра."; }
        SetActions();
    }

    private static bool Matches(LessonRow lesson, string? assignee, string term)
    {
        string[] fields = [lesson.Day.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture), lesson.Start.ToString("HH:mm"),
            lesson.End.ToString("HH:mm"), lesson.Room, lesson.Discipline,
            .. (assignee is null ? new[] { lesson.Kind, lesson.Groups, lesson.Teachers } : new[] { assignee })];
        return fields.Any(field => field.Contains(term, StringComparison.CurrentCultureIgnoreCase));
    }

    private Task EditAsync(LessonRow? existing)
    {
        if (existing is null ? !access.CanCreate : !access.CanEdit || !existing.Editable) { return Task.CompletedTask; }
        var day = Selected?.Day ?? DateOnly.FromDateTime(DateTime.Today);
        return RunAsync(async token =>
        {
            var options = await access.Catalog.OptionsAsync(token);
            token.ThrowIfCancellationRequested();
            if (IsAssignment && existing is not null)
            {
                using var assignment = new AssignmentEditorDialog(access, existing, IsGroup, options, token);
                if (DesktopStyle.ShowDialog(assignment, FindForm()) == DialogResult.OK)
                {
                    await RefreshAfterChangeAsync(token, existing.Id, "Состав занятия сохранён.");
                }
                else { status.Text = "Выберите назначение."; }
                return;
            }
            using var dialog = new LessonEditorDialog(access, existing, day, options, token);
            if (DesktopStyle.ShowDialog(dialog, FindForm()) == DialogResult.OK)
            {
                await RefreshAfterChangeAsync(token, dialog.SavedId, "Занятие сохранено.");
            }
            else { status.Text = "Выберите занятие или добавьте новое."; }
        });
    }

    private Task DeleteAsync()
    {
        if (!access.CanDelete || active is not null || Selected is not { Editable: true } lesson ||
            DesktopStyle.Confirm(FindForm(), $"Удалить занятие «{lesson.Discipline}» {lesson.Day:dd.MM.yyyy} в {lesson.Start:HH:mm}?",
                "Удаление занятия", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes)
        {
            return Task.CompletedTask;
        }
        return RunAsync(async token =>
        {
            await access.Catalog.DeleteAsync(lesson, token);
            await RefreshAfterChangeAsync(token, null, "Занятие удалено.");
        });
    }

    private async Task EditCalendarAsync(CancellationToken token)
    {
        var terms = await access.Catalog.TermsAsync(token);
        token.ThrowIfCancellationRequested();
        using var dialog = new CalendarDialog(access.Catalog, terms, token);
        var saved = DesktopStyle.ShowDialog(dialog, FindForm()) == DialogResult.OK;
        status.Text = saved ? "Учебный период сохранён." : "Выберите занятие или добавьте новое.";
    }

    private async Task EditClosedDaysAsync(CancellationToken token)
    {
        var days = await access.Catalog.ClosedDaysAsync(token);
        token.ThrowIfCancellationRequested();
        using var dialog = new ClosedDaysDialog(access.Catalog, days, token);
        DesktopStyle.ShowDialog(dialog, FindForm());
        status.Text = "Выберите занятие или добавьте новое.";
    }

    private async Task RefreshAfterChangeAsync(CancellationToken token, int? id, string notice)
    {
        try { await ReloadAsync(token, id, notice); }
        catch (Exception) when (!token.IsCancellationRequested)
        {
            status.Text = notice + " Не удалось обновить список.";
        }
    }

    private async Task RunAsync(Func<CancellationToken, Task> action)
    {
        if (active is not null) { return; }
        using var request = new CancellationTokenSource();
        active = request;
        SetActions();
        status.Text = "Загрузка…";
        try { await action(request.Token); }
        catch (Exception) when (request.IsCancellationRequested) { }
        catch (ScheduleOperationException problem) when (!request.IsCancellationRequested) { status.Text = problem.Message; }
        catch (Exception) when (!request.IsCancellationRequested) { status.Text = "Не удалось выполнить запрос. Проверьте подключение."; }
        finally
        {
            active = null;
            if (!IsDisposed) { SetActions(); }
        }
    }

    private void SetActions()
    {
        var ready = active is null;
        add.Enabled = ready && access.CanCreate;
        edit.Enabled = ready && access.CanEdit && Selected?.Editable == true;
        delete.Enabled = ready && access.CanDelete && Selected?.Editable == true;
    }

    private static DateTimePicker DatePicker() => new()
        { Format = DateTimePickerFormat.Custom, CustomFormat = "dd.MM.yyyy", Width = 115, Margin = new(0, 5, 6, 0) };

    private static Label PeriodLabel(string text)
    {
        var label = DesktopStyle.Caption(text);
        label.Margin = new(0, 8, 6, 0);
        return label;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            active?.Cancel();
            if (add.Parent is null) { add.Dispose(); }
            if (edit.Parent is null) { edit.Dispose(); }
            if (delete.Parent is null) { delete.Dispose(); }
        }
        base.Dispose(disposing);
    }
}

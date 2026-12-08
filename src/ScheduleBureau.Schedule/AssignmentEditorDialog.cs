using ScheduleBureau.Contracts;

namespace ScheduleBureau.Schedule;

internal sealed class AssignmentEditorDialog : Form
{
    private readonly ScheduleAccess access;
    private readonly LessonRow lesson;
    private readonly bool groups;
    private readonly CancellationToken token;
    private readonly AssignmentPicker picker;
    private readonly Button save = DesktopStyle.Button("Сохранить состав", primary: true);
    private readonly Button cancel = DesktopStyle.Button("Отмена");
    private readonly Label status = DesktopStyle.Caption("");

    public AssignmentEditorDialog(ScheduleAccess access, LessonRow lesson, bool groups,
        IReadOnlyList<LessonOption> options, CancellationToken token)
    {
        this.access = access;
        this.lesson = lesson;
        this.groups = groups;
        this.token = token;
        Name = "AssignmentEditor";
        Text = groups ? "Группы занятия" : "Преподаватели занятия";
        Font = DesktopStyle.BodyFont;
        StartPosition = FormStartPosition.CenterParent;
        ClientSize = new(570, 465);
        MinimumSize = new(460, 360);
        BackColor = DesktopStyle.Surface;
        MaximizeBox = false;
        MinimizeBox = false;
        AutoScaleMode = AutoScaleMode.Dpi;

        var layout = new TableLayoutPanel
        {
            ColumnCount = 1, RowCount = 5, Dock = DockStyle.Fill, Padding = new(22)
        };
        layout.ColumnStyles.Add(new(SizeType.Percent, 100));
        layout.RowStyles.Add(new(SizeType.AutoSize));
        layout.RowStyles.Add(new(SizeType.AutoSize));
        layout.RowStyles.Add(new(SizeType.Percent, 100));
        layout.RowStyles.Add(new(SizeType.AutoSize));
        layout.RowStyles.Add(new(SizeType.AutoSize));
        layout.Controls.Add(DesktopStyle.Heading(Text), 0, 0);
        var summary = DesktopStyle.Caption($"{lesson.Day:dd.MM.yyyy}  ·  {lesson.Start:HH:mm} - {lesson.End:HH:mm}\n{lesson.Discipline}  ·  {lesson.Room}");
        summary.MaximumSize = new(490, 0);
        layout.Controls.Add(summary, 0, 1);
        picker = new AssignmentPicker(options, groups ? "group" : "teacher",
            groups ? lesson.GroupIds : lesson.TeacherIds, groups ? access.Groups : access.Teachers,
            groups && lesson.Kind == "лабораторная работа", groups ? lesson.GroupParts : null)
        {
            Name = "AssignmentPicker", AccessibleName = Text, Margin = new(0, 0, 0, 10)
        };
        layout.Controls.Add(picker, 0, 2);
        status.MaximumSize = new(500, 0);
        layout.Controls.Add(status, 0, 3);
        var actions = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, Margin = Padding.Empty };
        save.Name = "AssignmentSave";
        cancel.DialogResult = DialogResult.Cancel;
        actions.Controls.AddRange([save, cancel]);
        layout.Controls.Add(actions, 0, 4);
        Controls.Add(layout);
        AcceptButton = save;
        CancelButton = cancel;
        save.Click += async (_, _) => await SaveAsync();
        FormClosing += (_, e) => { if (!save.Enabled) { e.Cancel = true; } };
        Shown += (_, _) => picker.Focus();
    }

    private async Task SaveAsync()
    {
        var selected = picker.SelectedIds();
        if (selected.Length == 0)
        {
            ShowProblem(groups ? "Отметьте хотя бы одну группу." : "Отметьте хотя бы одного преподавателя.");
            return;
        }
        var parts = groups ? picker.SelectedParts() : lesson.GroupParts;
        var unchanged = groups
            ? selected.Zip(parts!).ToHashSet().SetEquals(lesson.GroupIds.Zip(lesson.GroupParts ?? new int[lesson.GroupIds.Length]))
            : selected.ToHashSet().SetEquals(lesson.TeacherIds);
        if (unchanged) { DialogResult = DialogResult.Cancel; return; }
        var values = new LessonValues(lesson.Day, lesson.Start, lesson.End, lesson.Kind, lesson.RoomId, lesson.DisciplineId,
            groups ? selected : lesson.GroupIds, groups ? lesson.TeacherIds : selected, parts);
        save.Enabled = cancel.Enabled = picker.Enabled = false;
        status.ForeColor = DesktopStyle.Muted;
        status.Text = "Сохранение…";
        var saved = false;
        try
        {
            await access.Catalog.SaveAsync(lesson, values, token);
            saved = true;
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (ScheduleOperationException problem) { ShowProblem(problem.Message); }
        catch (Exception) { ShowProblem("Не удалось сохранить состав. Обновите список перед повторной попыткой."); }
        finally { save.Enabled = cancel.Enabled = picker.Enabled = true; }
        if (saved) { DialogResult = DialogResult.OK; }
    }

    private void ShowProblem(string message)
    {
        status.ForeColor = DesktopStyle.Error;
        status.Text = message;
    }
}

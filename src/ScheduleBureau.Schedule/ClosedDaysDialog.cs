using ScheduleBureau.Contracts;

namespace ScheduleBureau.Schedule;

internal sealed class ClosedDaysDialog : Form
{
    private readonly IScheduleCatalog catalog;
    private readonly CancellationToken token;
    private readonly DataGridView grid = DesktopStyle.Grid();
    private readonly DateTimePicker date = new() { Format = DateTimePickerFormat.Custom, CustomFormat = "dd.MM.yyyy", Width = 125 };
    private readonly TextBox reason = new() { Width = 250, MaxLength = 160, PlaceholderText = "Например, праздничный день" };
    private readonly Label status = DesktopStyle.Caption("");
    private readonly Button save = DesktopStyle.Button("Сохранить", primary: true);
    private readonly Button remove = DesktopStyle.Button("Снять ограничение");
    private IReadOnlyList<ClosedDay> days;
    private bool busy;

    public ClosedDaysDialog(IScheduleCatalog catalog, IReadOnlyList<ClosedDay> days, CancellationToken token)
    {
        this.catalog = catalog;
        this.days = days;
        this.token = token;
        Name = "ClosedDays";
        Text = "Свободные дни";
        StartPosition = FormStartPosition.CenterParent;
        ClientSize = new(650, 435);
        MinimumSize = new(590, 390);
        BackColor = DesktopStyle.Surface;
        Font = DesktopStyle.BodyFont;
        AutoScaleMode = AutoScaleMode.Dpi;
        grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Дата", Width = 135 });
        grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Причина", AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill });
        grid.CurrentCellChanged += (_, _) =>
        {
            if (grid.CurrentRow?.Tag is ClosedDay selected) { date.Value = selected.Day.ToDateTime(TimeOnly.MinValue); }
        };
        date.AccessibleName = "Дата";
        reason.AccessibleName = "Причина";
        date.ValueChanged += (_, _) => SetReason();
        save.Click += async (_, _) => await ChangeAsync(removeDay: false);
        remove.Click += async (_, _) => await ChangeAsync(removeDay: true);
        var actions = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, Margin = new(0, 9, 0, 5) };
        actions.Controls.AddRange([date, reason, save, remove]);
        var layout = new TableLayoutPanel { ColumnCount = 1, RowCount = 4, Dock = DockStyle.Fill, Padding = new(18) };
        layout.ColumnStyles.Add(new(SizeType.Percent, 100));
        layout.RowStyles.Add(new(SizeType.AutoSize));
        layout.RowStyles.Add(new(SizeType.Percent, 100));
        layout.RowStyles.Add(new(SizeType.AutoSize));
        layout.RowStyles.Add(new(SizeType.AutoSize));
        layout.Controls.Add(DesktopStyle.Heading(Text), 0, 0);
        layout.Controls.Add(grid, 0, 1);
        layout.Controls.Add(actions, 0, 2);
        layout.Controls.Add(status, 0, 3);
        Controls.Add(layout);
        FormClosing += (_, e) => { if (busy) { e.Cancel = true; } };
        ShowDays();
    }

    private ClosedDay? Entry => days.FirstOrDefault(entry => entry.Day == DateOnly.FromDateTime(date.Value));

    private void SetReason()
    {
        reason.Text = Entry?.Reason ?? "";
        remove.Enabled = !busy && Entry is not null;
    }

    private void ShowDays()
    {
        grid.Rows.Clear();
        foreach (var day in days)
        {
            grid.Rows[grid.Rows.Add(day.Day.ToString("dd.MM.yyyy"), day.Reason)].Tag = day;
        }
        SetReason();
    }

    private async Task ChangeAsync(bool removeDay)
    {
        var selected = DateOnly.FromDateTime(date.Value);
        var previous = Entry;
        var text = removeDay ? null : reason.Text.Trim();
        if (text == "")
        {
            status.Text = "Введите причину закрытия учебного дня.";
            return;
        }
        if (removeDay && (previous is null || MessageBox.Show(this, DesktopText.Get("Открыть эту дату для занятий?"),
                DesktopText.Get(Text), MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2)
            != DialogResult.Yes)) { return; }
        busy = true;
        save.Enabled = remove.Enabled = date.Enabled = reason.Enabled = false;
        try
        {
            await catalog.ChangeClosedDayAsync(selected, text, previous?.Reason, token);
            days = await catalog.ClosedDaysAsync(token);
            ShowDays();
            status.Text = "Календарь обновлён.";
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (ScheduleOperationException problem) { status.Text = problem.Message; }
        catch (Exception) { status.Text = "Не удалось обновить календарь. Откройте список заново."; }
        finally
        {
            busy = false;
            save.Enabled = date.Enabled = reason.Enabled = true;
            remove.Enabled = Entry is not null;
        }
    }
}

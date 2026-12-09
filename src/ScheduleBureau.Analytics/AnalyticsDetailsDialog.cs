using ScheduleBureau.Contracts;

namespace ScheduleBureau.Analytics;

internal sealed class AnalyticsDetailsDialog : Form
{
    private readonly Func<string, CancellationToken, Task<IReadOnlyList<AnalyticsLesson>>> load;
    private readonly CancellationTokenSource lifetime = new();
    private readonly DataGridView grid = DesktopStyle.Grid();
    private readonly Label status = DesktopStyle.Caption("");
    private readonly ComboBox point = new()
    {
        Name = "AnalyticsDetailPoint", DropDownStyle = ComboBoxStyle.DropDownList,
        Width = 235, DisplayMember = nameof(AnalyticsPoint.Label)
    };

    public AnalyticsDetailsDialog(string title, AnalyticsSeries series, IReadOnlyList<AnalyticsPoint> points,
        Func<string, CancellationToken, Task<IReadOnlyList<AnalyticsLesson>>> load)
    {
        this.load = load;
        Name = "AnalyticsDetails";
        Text = $"Детализация · {title}";
        ClientSize = new(850, 495);
        MinimumSize = new(675, 385);
        BackColor = DesktopStyle.Canvas;
        Font = DesktopStyle.BodyFont;
        AutoScaleMode = AutoScaleMode.Dpi;
        StartPosition = FormStartPosition.CenterParent;
        grid.Name = "AnalyticsDetailGrid";
        string[] columns = ["Дата", "Начало", "Конец", "Дисциплина", "Вид занятия", "Аудитория"];
        foreach (var column in columns)
        {
            grid.Columns.Add(new DataGridViewTextBoxColumn
            {
                HeaderText = column, MinimumWidth = 72,
                AutoSizeMode = column == "Дисциплина" ? DataGridViewAutoSizeColumnMode.Fill : DataGridViewAutoSizeColumnMode.DisplayedCells
            });
        }
        var field = series switch { AnalyticsSeries.Weeks => "Неделя", AnalyticsSeries.Kinds => "Вид занятия", _ => "Аудитория" };
        point.AccessibleName = field;
        point.Items.AddRange(points.Select(item => item with { Label = DesktopText.Get(item.Label), Key = item.Key ?? item.Label }).ToArray());
        point.SelectedIndex = 0;
        var filters = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, Margin = new(0, 0, 0, 8) };
        filters.Controls.AddRange([DesktopStyle.Caption(field), point]);
        var layout = new TableLayoutPanel { ColumnCount = 1, RowCount = 4, Dock = DockStyle.Fill, Padding = new(16) };
        layout.ColumnStyles.Add(new(SizeType.Percent, 100));
        layout.RowStyles.Add(new(SizeType.AutoSize));
        layout.RowStyles.Add(new(SizeType.AutoSize));
        layout.RowStyles.Add(new(SizeType.Percent, 100));
        layout.RowStyles.Add(new(SizeType.AutoSize));
        layout.Controls.Add(DesktopStyle.Heading(title), 0, 0);
        layout.Controls.Add(filters, 0, 1);
        layout.Controls.Add(grid, 0, 2);
        layout.Controls.Add(status, 0, 3);
        Controls.Add(layout);
        Shown += async (_, _) => await LoadAsync();
        point.SelectedIndexChanged += async (_, _) => await LoadAsync();
    }

    private async Task LoadAsync()
    {
        if (!point.Enabled || point.SelectedItem is not AnalyticsPoint { Key: { } key }) { return; }
        point.Enabled = false;
        grid.Rows.Clear();
        status.Text = "Загрузка показателей…";
        var token = lifetime.Token;
        try
        {
            var rows = await load(key, token);
            token.ThrowIfCancellationRequested();
            foreach (var row in rows.Take(500))
            {
                grid.Rows.Add($"{row.Day:dd.MM.yyyy}", $"{row.Start:HH:mm}", $"{row.End:HH:mm}", row.Discipline,
                    DesktopText.Get(row.Kind), row.Room);
            }
            status.Text = rows.Count == 0 ? "За выбранный период занятий нет." : rows.Count > 500
                ? "Показано 500 занятий. Сузьте период для полного списка." : $"Занятий - {rows.Count}";
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception) { if (!IsDisposed) { status.Text = "Не удалось загрузить детализацию."; } }
        finally { if (!IsDisposed) { point.Enabled = true; } }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing && !IsDisposed) { lifetime.Cancel(); lifetime.Dispose(); }
        base.Dispose(disposing);
    }
}

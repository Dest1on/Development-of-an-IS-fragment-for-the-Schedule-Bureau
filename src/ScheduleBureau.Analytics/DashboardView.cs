using LiveChartsCore;
using LiveChartsCore.Kernel.Sketches;
using LiveChartsCore.Measure;
using LiveChartsCore.SkiaSharpView;
using LiveChartsCore.SkiaSharpView.Painting;
using LiveChartsCore.SkiaSharpView.SKCharts;
using LiveChartsCore.SkiaSharpView.WinForms;
using ScheduleBureau.Contracts;
using SkiaSharp;

namespace ScheduleBureau.Analytics;

internal sealed class DashboardView : UserControl
{
    private const int MinimumCardHeight = 224;
    private const int StackedCardHeight = 244;
    private const int TwoColumnWidth = 880;

    private static readonly SKColor Blue = new(35, 91, 219);
    private static readonly SKColor Green = new(4, 130, 116);
    private static readonly SKColor[] Palette =
        [Blue, Green, new(149, 79, 181), new(210, 111, 30), new(33, 134, 180), new(116, 128, 149)];

    private readonly IAnalyticsCatalog catalog;
    private readonly DateTimePicker from = MakeDatePicker("Начало периода");
    private readonly DateTimePicker to = MakeDatePicker("Конец периода");
    private readonly ComboBox faculty = new()
    {
        Name = "AnalyticsFaculty", DropDownStyle = ComboBoxStyle.DropDownList, DisplayMember = nameof(FacultyRow.Name),
        Width = 190, AccessibleName = "Факультет", Margin = new(0, 5, 10, 0)
    };
    private readonly Button refresh = DesktopStyle.Button("Обновить", primary: true);
    private readonly Label appliedPeriod = DesktopStyle.Caption("");
    private readonly Label summary = DesktopStyle.Caption("");
    private readonly Label status = DesktopStyle.Caption("");
    private readonly List<Button> snapshotButtons = [];
    private readonly System.Windows.Forms.Timer timer = new() { Interval = 30_000 };
    private readonly CartesianChart weeksChart = new()
    {
        Name = "WeeksChart", AnimationsSpeed = TimeSpan.Zero, ZoomMode = ZoomAndPanMode.X
    };
    private readonly PieChart kindsChart = new()
    {
        Name = "KindsChart", LegendPosition = LegendPosition.Right, AnimationsSpeed = TimeSpan.Zero
    };
    private readonly CartesianChart roomsChart = new()
    {
        Name = "RoomsChart", AnimationsSpeed = TimeSpan.Zero, ZoomMode = ZoomAndPanMode.Y
    };
    private readonly Panel chartArea = new()
    {
        Name = "AnalyticsChartArea", AutoScroll = true, Dock = DockStyle.Fill,
        BackColor = DesktopStyle.Canvas, Margin = Padding.Empty, Visible = false
    };
    private readonly TableLayoutPanel cards = new()
    {
        ColumnCount = 2, RowCount = 3, Dock = DockStyle.Top, Margin = Padding.Empty
    };
    private readonly TableLayoutPanel kindsCard;
    private readonly TableLayoutPanel roomsCard;
    private CancellationTokenSource? activeRequest;
    private AnalyticsSnapshot? displayed;
    private AnalyticsFilters? appliedFilters;

    public DashboardView(IAnalyticsCatalog catalog, IReadOnlyList<FacultyRow> faculties)
    {
        this.catalog = catalog;
        AutoScaleMode = AutoScaleMode.Dpi;
        BackColor = DesktopStyle.Canvas;
        Font = DesktopStyle.BodyFont;
        from.Value = DateTime.Today.AddMonths(-3);
        to.Value = DateTime.Today;
        from.Name = "AnalyticsFrom";
        to.Name = "AnalyticsTo";
        refresh.Name = "AnalyticsRefresh";
        if (faculties.Count > 0)
        {
            faculty.DataSource = new[] { new FacultyRow(0, DesktopText.Get("Все факультеты")) }.Concat(faculties).ToList();
        }

        var layout = new TableLayoutPanel { ColumnCount = 1, RowCount = 5, Dock = DockStyle.Fill };
        layout.ColumnStyles.Add(new(SizeType.Percent, 100));
        layout.RowStyles.Add(new(SizeType.AutoSize));
        layout.RowStyles.Add(new(SizeType.AutoSize));
        layout.RowStyles.Add(new(SizeType.AutoSize));
        layout.RowStyles.Add(new(SizeType.AutoSize));
        layout.RowStyles.Add(new(SizeType.Percent, 100));
        layout.Controls.Add(DesktopStyle.Heading("Аналитика расписания"), 0, 0);

        var filters = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, Margin = new(0, 1, 0, 8) };
        filters.Controls.Add(DesktopStyle.Caption("С"));
        filters.Controls.Add(from);
        filters.Controls.Add(DesktopStyle.Caption("по"));
        filters.Controls.Add(to);
        if (faculty.DataSource is not null) { filters.Controls.Add(faculty); }
        filters.Controls.Add(refresh);
        var auto = new CheckBox { Text = "Автообновление (30 с)", AutoSize = true, Margin = new(8, 8, 0, 0) };
        filters.Controls.Add(auto);
        layout.Controls.Add(filters, 0, 1);

        var resultInfo = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, Margin = Padding.Empty };
        appliedPeriod.Name = "AnalyticsAppliedPeriod";
        appliedPeriod.Font = DesktopStyle.LabelFont;
        appliedPeriod.ForeColor = DesktopStyle.Text;
        appliedPeriod.Margin = new(0, 0, 16, 8);
        resultInfo.Controls.AddRange([appliedPeriod, summary]);
        layout.Controls.Add(resultInfo, 0, 2);
        status.Name = "AnalyticsStatus";
        status.Visible = false;
        layout.Controls.Add(status, 0, 3);

        cards.ColumnStyles.Add(new(SizeType.Percent, 48));
        cards.ColumnStyles.Add(new(SizeType.Percent, 52));
        cards.RowStyles.Add(new(SizeType.Percent, 1));
        cards.RowStyles.Add(new(SizeType.Percent, 1));
        cards.RowStyles.Add(new(SizeType.Absolute, 0));
        weeksChart.ContextMenuStrip = ZoomMenu(() => weeksChart.XAxes);
        roomsChart.ContextMenuStrip = ZoomMenu(() => roomsChart.YAxes);
        var weeks = Card("Занятия по неделям", weeksChart, "Занятия по неделям", AnalyticsSeries.Weeks,
            () => new SKCartesianChart(weeksChart));
        cards.Controls.Add(weeks, 0, 0);
        cards.SetColumnSpan(weeks, 2);
        kindsCard = Card("Виды занятий", kindsChart, "Виды занятий", AnalyticsSeries.Kinds, () => new SKPieChart(kindsChart));
        roomsCard = Card("Часы занятий по аудиториям", roomsChart, "Часы по аудиториям",
            AnalyticsSeries.Rooms, () => new SKCartesianChart(roomsChart));
        cards.Controls.Add(kindsCard, 0, 1);
        cards.Controls.Add(roomsCard, 1, 1);
        chartArea.Controls.Add(cards);
        chartArea.SizeChanged += (_, _) =>
        {
            // Let the panel finish its current layout before changing its scroll range.
            if (chartArea.IsHandleCreated) { chartArea.BeginInvoke(ResizeCharts); }
            else { ResizeCharts(); }
        };
        layout.Controls.Add(chartArea, 0, 4);
        Controls.Add(layout);

        refresh.Click += async (_, _) => await RefreshAsync();
        from.ValueChanged += (_, _) => FiltersChanged();
        to.ValueChanged += (_, _) => FiltersChanged();
        faculty.SelectedIndexChanged += (_, _) => FiltersChanged();
        auto.CheckedChanged += (_, _) => timer.Enabled = auto.Checked;
        timer.Tick += async (_, _) => await RefreshAsync();
        DesktopStyle.AppearanceChanged += RefreshAppearance;
    }

    public async Task InitializeAsync(CancellationToken cancellationToken)
    {
        var filters = SelectedFilters();
        var snapshot = await QueryAsync(filters, cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        Display(snapshot, filters);
        UpdateButtons();
    }

    private async Task RefreshAsync()
    {
        if (activeRequest is not null) { return; }
        var filters = SelectedFilters();
        if (filters.From > filters.To)
        {
            FiltersChanged();
            return;
        }

        using var request = new CancellationTokenSource();
        activeRequest = request;
        SetStatus("Загрузка показателей…");
        UpdateButtons();
        try
        {
            var snapshot = await QueryAsync(filters, request.Token);
            if (!request.IsCancellationRequested)
            {
                Display(snapshot, filters);
            }
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested) { }
        catch (Exception)
        {
            if (!request.IsCancellationRequested)
            {
                SetStatus("Показатели не обновились. Проверьте соединение и доступ к аналитике.");
            }
        }
        finally
        {
            activeRequest = null;
            if (!IsDisposed) { UpdateButtons(); }
        }
    }

    private AnalyticsFilters SelectedFilters() => new(DateOnly.FromDateTime(from.Value), DateOnly.FromDateTime(to.Value),
        faculty.SelectedItem is FacultyRow { Id: > 0 } selected ? selected : null);

    private Task<AnalyticsSnapshot> QueryAsync(AnalyticsFilters filters, CancellationToken token) =>
        catalog.LoadAsync(filters.From, filters.To, filters.Faculty?.Id, token);

    private void FiltersChanged()
    {
        if (activeRequest is not null) { return; }
        UpdateFilterStatus();
        UpdateButtons();
    }

    private void UpdateFilterStatus()
    {
        var filters = SelectedFilters();
        if (filters.From > filters.To)
        {
            SetStatus("Дата начала должна быть раньше даты окончания или совпадать с ней.");
        }
        else if (appliedFilters != filters)
        {
            SetStatus("Фильтры изменены. Нажмите «Обновить».");
        }
        else
        {
            SetStatus(displayed is { Weeks.Count: 0 } ? "За выбранный период занятий нет." : "");
        }
    }

    private void SetStatus(string text)
    {
        status.Text = text;
        status.Visible = text.Length > 0;
    }

    private void UpdateButtons()
    {
        refresh.Enabled = activeRequest is null;
        var canUseSnapshot = CanUseSnapshot();
        foreach (var button in snapshotButtons) { button.Enabled = canUseSnapshot; }
    }

    private bool CanUseSnapshot() => activeRequest is null && displayed is { Weeks.Count: > 0 } && appliedFilters == SelectedFilters();

    private void Display(AnalyticsSnapshot snapshot, AnalyticsFilters filters)
    {
        appliedFilters = filters;
        displayed = snapshot;
        DrawCharts(snapshot);
        var scope = faculty.DataSource is null ? "" : $" · {filters.Faculty?.Name ?? "Все факультеты"}";
        appliedPeriod.Text = $"Данные с {filters.From:dd.MM.yyyy} по {filters.To:dd.MM.yyyy}{scope}";
        var updated = $"Обновлено в {DateTime.Now:HH:mm}";
        summary.Text = snapshot.Weeks.Count == 0
            ? updated : $"Занятий за период - {snapshot.Weeks.Sum(point => point.Value):0} · {updated}";
        UpdateFilterStatus();
    }

    private void DrawCharts(AnalyticsSnapshot snapshot)
    {
        var muted = DesktopStyle.Foreground(DesktopStyle.Muted);
        var axisText = new SKColor(muted.R, muted.G, muted.B);
        var textSize = 12 * DesktopStyle.Appearance.TextScale;
        weeksChart.Series = [new ColumnSeries<double>
        {
            Name = DesktopText.Get("Занятия"), Values = snapshot.Weeks.Select(point => point.Value).ToArray(),
            Fill = new SolidColorPaint(Blue), MaxBarWidth = 32
        }];
        weeksChart.XAxes = [new Axis
        {
            Name = DesktopText.Get("Неделя"), NameTextSize = textSize, NamePaint = new SolidColorPaint(axisText),
            Labels = snapshot.Weeks.Select(point => point.Label).ToArray(), LabelsRotation = snapshot.Weeks.Count > 8 ? -35 : 0,
            TextSize = textSize, LabelsPaint = new SolidColorPaint(axisText)
        }];
        weeksChart.YAxes = [new Axis
        {
            Name = DesktopText.Get("Количество занятий"), NameTextSize = textSize, NamePaint = new SolidColorPaint(axisText),
            MinLimit = 0, MinStep = 1, TextSize = textSize, LabelsPaint = new SolidColorPaint(axisText)
        }];

        kindsChart.LegendTextPaint = new SolidColorPaint(axisText);
        kindsChart.LegendTextSize = textSize;
        kindsChart.Series = snapshot.Kinds.Select((point, index) => (ISeries)new PieSeries<double>
        {
            Name = DesktopText.Get(point.Label), Values = [point.Value], InnerRadius = 45,
            Fill = new SolidColorPaint(Palette[index % Palette.Length])
        }).ToArray();

        var rooms = snapshot.Rooms.Reverse().ToArray();
        roomsChart.Series = [new RowSeries<double>
        {
            Name = DesktopText.Get("Часы"), Values = rooms.Select(point => point.Value).ToArray(),
            Fill = new SolidColorPaint(Green), MaxBarWidth = 18
        }];
        roomsChart.YAxes = [new Axis
        {
            Name = DesktopText.Get("Аудитория"), NameTextSize = textSize, NamePaint = new SolidColorPaint(axisText),
            Labels = rooms.Select(point => point.Label).ToArray(), TextSize = textSize, LabelsPaint = new SolidColorPaint(axisText)
        }];
        roomsChart.XAxes = [new Axis
        {
            Name = DesktopText.Get("Часы занятий"), NameTextSize = textSize, NamePaint = new SolidColorPaint(axisText),
            MinLimit = 0, TextSize = textSize, LabelsPaint = new SolidColorPaint(axisText)
        }];

        chartArea.Visible = snapshot.Weeks.Count > 0;
        ResizeCharts();
    }

    private void ResizeCharts()
    {
        if (chartArea.IsDisposed) { return; }
        var stacked = chartArea.Width < LogicalToDeviceUnits(TwoColumnWidth);
        cards.SuspendLayout();
        try
        {
            cards.SetCellPosition(roomsCard, stacked ? new(0, 2) : new(1, 1));
            cards.SetColumnSpan(kindsCard, stacked ? 2 : 1);
            cards.SetColumnSpan(roomsCard, stacked ? 2 : 1);
            cards.RowStyles[2].SizeType = stacked ? SizeType.Percent : SizeType.Absolute;
            cards.RowStyles[2].Height = stacked ? 1 : 0;
            var minimumHeight = LogicalToDeviceUnits(stacked ? 3 * StackedCardHeight : 2 * MinimumCardHeight);
            cards.Height = Math.Max(chartArea.ClientSize.Height, minimumHeight);
            chartArea.AutoScrollMinSize = new(0, minimumHeight);
        }
        finally { cards.ResumeLayout(performLayout: true); }
    }

    private void RefreshAppearance()
    {
        if (displayed is not null) { DrawCharts(displayed); }
    }

    private TableLayoutPanel Card(string title, Control chart, string fileName, AnalyticsSeries series,
        Func<InMemorySkiaSharpChart> snapshot)
    {
        var card = new TableLayoutPanel
        {
            ColumnCount = 2, RowCount = 2, Dock = DockStyle.Fill, BackColor = DesktopStyle.Surface,
            Padding = new(14, 10, 14, 10), Margin = new(0, 0, 8, 8)
        };
        card.ColumnStyles.Add(new(SizeType.Percent, 100));
        card.ColumnStyles.Add(new(SizeType.AutoSize));
        card.RowStyles.Add(new(SizeType.AutoSize));
        card.RowStyles.Add(new(SizeType.Percent, 100));
        var heading = DesktopStyle.Caption(title);
        heading.Font = DesktopStyle.LabelFont;
        heading.ForeColor = DesktopStyle.Text;
        heading.Anchor = AnchorStyles.Left;
        card.Controls.Add(heading, 0, 0);
        var export = DesktopStyle.Button("Экспорт");
        export.Name = "AnalyticsExport";
        export.MinimumSize = new(60, 32);
        export.AccessibleName = $"Экспорт · {title}";
        export.Click += (_, _) => Export(fileName, snapshot);
        var details = DesktopStyle.Button("Детали");
        details.Name = $"AnalyticsDetails{series}";
        details.AccessibleName = $"Детали · {title}";
        details.Click += (_, _) => ShowDetails(title, series);
        snapshotButtons.AddRange([export, details]);
        var actions = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = Padding.Empty };
        actions.Controls.AddRange([details, export]);
        card.Controls.Add(actions, 1, 0);
        chart.Dock = DockStyle.Fill;
        chart.BackColor = DesktopStyle.Surface;
        card.Controls.Add(chart, 0, 1);
        card.SetColumnSpan(chart, 2);
        return card;
    }

    private void ShowDetails(string title, AnalyticsSeries series)
    {
        if (!CanUseSnapshot() || displayed is not { } snapshot || appliedFilters is not { } filters) { return; }
        var points = series switch
        {
            AnalyticsSeries.Weeks => snapshot.Weeks,
            AnalyticsSeries.Kinds => snapshot.Kinds,
            _ => snapshot.Rooms
        };
        if (points.Count == 0) { return; }
        using var dialog = new AnalyticsDetailsDialog(title, series, points,
            (key, token) => catalog.DetailsAsync(filters.From, filters.To, filters.Faculty?.Id, series, key, token));
        DesktopStyle.ShowDialog(dialog, this);
    }

    private static ContextMenuStrip ZoomMenu(Func<IEnumerable<ICartesianAxis>> axes)
    {
        var menu = new ContextMenuStrip();
        var reset = menu.Items.Add(DesktopText.Get("Сбросить масштаб"));
        menu.Opening += (_, _) => reset.Text = DesktopText.Get("Сбросить масштаб");
        reset.Click += (_, _) =>
        {
            foreach (var axis in axes()) { axis.MinLimit = axis.MaxLimit = null; }
        };
        return menu;
    }

    private void Export(string fileName, Func<InMemorySkiaSharpChart> snapshot)
    {
        if (!CanUseSnapshot()) { return; }
        using var dialog = new SaveFileDialog
        {
            Filter = DesktopText.Filter("Изображение PNG|*.png|Документ PDF|*.pdf"),
            FileName = DesktopText.Get(fileName), DefaultExt = "png", AddExtension = true
        };
        if (dialog.ShowDialog(this) != DialogResult.OK) { return; }
        try
        {
            WriteChart(snapshot(), dialog.FileName);
            SetStatus($"Сохранено - {Path.GetFileName(dialog.FileName)}");
        }
        catch (Exception)
        {
            SetStatus("Не удалось сохранить график. Проверьте выбранную папку.");
        }
    }

    internal static void WriteChart(InMemorySkiaSharpChart chart, string path)
    {
        if (!Path.GetExtension(path).Equals(".pdf", StringComparison.OrdinalIgnoreCase))
        {
            chart.SaveImage(path);
            return;
        }
        using var output = SKDocument.CreatePdf(path);
        var canvas = output.BeginPage(chart.Width, chart.Height);
        var surface = DesktopStyle.Background(DesktopStyle.Surface);
        canvas.Clear(new SKColor(surface.R, surface.G, surface.B));
        chart.SaveImage(canvas);
        output.EndPage();
        output.Close();
    }

    private static DateTimePicker MakeDatePicker(string name) =>
        new() { Format = DateTimePickerFormat.Short, Width = 115, AccessibleName = name, Margin = new(0, 5, 10, 0) };

    private sealed record AnalyticsFilters(DateOnly From, DateOnly To, FacultyRow? Faculty);

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            timer.Dispose();
            weeksChart.ContextMenuStrip?.Dispose();
            roomsChart.ContextMenuStrip?.Dispose();
            DesktopStyle.AppearanceChanged -= RefreshAppearance;
            activeRequest?.Cancel();
        }
        base.Dispose(disposing);
    }
}

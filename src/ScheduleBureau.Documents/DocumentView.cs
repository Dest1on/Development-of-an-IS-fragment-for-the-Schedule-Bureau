using System.Collections;
using ScheduleBureau.Contracts;

namespace ScheduleBureau.Documents;

internal sealed class DocumentView : UserControl
{
    private const string ScheduleExample = """
        SELECT дата, начало, дисциплина, группы, аудитория
        FROM расписание
        ORDER BY дата, начало;
        """;
    private static readonly Font SqlFont = new("Consolas", 11);
    private readonly DocumentAccess access;
    private readonly bool manual;
    private readonly string title;
    private readonly DataGridView grid = DesktopStyle.Grid();
    private readonly Label status = DesktopStyle.Caption("");
    private readonly Button run = DesktopStyle.Button("Сформировать", primary: true);
    private readonly Button export = DesktopStyle.Button("Экспорт");
    private readonly ComboBox target = new()
    {
        Name = "DocumentTarget", DropDownStyle = ComboBoxStyle.DropDownList,
        DisplayMember = nameof(DocumentTarget.Label), Width = 335, DropDownWidth = 480
    };
    private readonly ComboBox period = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 150 };
    private readonly ComboBox savedPeriod = new()
        { DropDownStyle = ComboBoxStyle.DropDownList, DisplayMember = nameof(DocumentPeriod.Label), Width = 200, Visible = false };
    private readonly DateTimePicker from = DatePicker();
    private readonly DateTimePicker to = DatePicker();
    private readonly TextBox sql = new()
    {
        Name = "DocumentSql", Dock = DockStyle.Fill, Multiline = true, ScrollBars = ScrollBars.Vertical,
        Font = SqlFont, Height = 115, MaxLength = 6000, Text = ScheduleExample.ReplaceLineEndings()
    };
    private DocumentResult? result;
    private CancellationTokenSource? active;

    private DocumentView(string code, DocumentAccess access)
    {
        this.access = access;
        manual = code == "documents.sql";
        title = code switch
        {
            "documents.group" => "Расписание группы",
            "documents.faculty" => "Расписание факультета",
            "documents.teacher" => "Расписание преподавателя",
            "documents.sql" => "SQL-запрос",
            _ => throw new ArgumentOutOfRangeException(nameof(code))
        };
        Font = DesktopStyle.BodyFont;
        AutoScaleMode = AutoScaleMode.Dpi;
        BackColor = DesktopStyle.Canvas;
        grid.Name = "DocumentGrid";
        grid.SortCompare += CompareRows;
        run.Name = "DocumentRun";
        export.Name = "DocumentExport";
        LayoutPage(code);
        run.Click += async (_, _) => await LoadAsync();
        export.Click += async (_, _) => await ExportAsync();
        UpdateButtons();
    }

    public static async Task<Control> OpenAsync(string code, DocumentAccess access, CancellationToken token)
    {
        var view = new DocumentView(code, access);
        try
        {
            if (!view.manual)
            {
                var targets = await access.Catalog.TargetsAsync(token);
                token.ThrowIfCancellationRequested();
                view.target.Items.AddRange(targets.ToArray());
                if (targets.Count > 0) { view.target.SelectedIndex = 0; }
                else { view.status.Text = "Для этой роли записи недоступны."; }
                view.UpdateButtons();
            }
            return view;
        }
        catch
        {
            view.Dispose();
            throw;
        }
    }

    private void LayoutPage(string code)
    {
        var layout = new TableLayoutPanel { ColumnCount = 1, RowCount = 5, Dock = DockStyle.Fill };
        layout.ColumnStyles.Add(new(SizeType.Percent, 100));
        layout.RowStyles.Add(new(SizeType.AutoSize));
        layout.RowStyles.Add(new(SizeType.AutoSize));
        layout.RowStyles.Add(new(SizeType.AutoSize));
        layout.RowStyles.Add(new(SizeType.Percent, 100));
        layout.RowStyles.Add(new(SizeType.AutoSize));
        layout.Controls.Add(DesktopStyle.Heading(title), 0, 0);

        var actions = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, Margin = new(0, 0, 0, 8) };
        actions.Controls.Add(run);
        if (access.CanExport) { actions.Controls.Add(export); }
        if (manual)
        {
            run.Text = "Выполнить";
            var input = new TableLayoutPanel { ColumnCount = 1, RowCount = 2, Dock = DockStyle.Top, AutoSize = true };
            input.ColumnStyles.Add(new(SizeType.Percent, 100));
            input.RowStyles.Add(new(SizeType.AutoSize));
            input.RowStyles.Add(new(SizeType.Absolute, 115));
            input.Controls.Add(DesktopStyle.Caption(
                "Таблица «расписание» · дата, начало, конец, дисциплина, вид, аудитория, группы, преподаватели"), 0, 0);
            input.Controls.Add(sql, 0, 1);
            layout.Controls.Add(input, 0, 1);
            actions.Controls.Add(Example("Список занятий", ScheduleExample));
            actions.Controls.Add(Example("По видам", """
                SELECT вид, COUNT(*) AS занятий
                FROM расписание
                GROUP BY вид
                ORDER BY занятий DESC;
                """));
            actions.Controls.Add(Example("По аудиториям", """
                SELECT аудитория, COUNT(*) AS занятий
                FROM расписание
                GROUP BY аудитория
                ORDER BY занятий DESC;
                """));
            sql.TextChanged += (_, _) => InvalidatePreview();
        }
        else
        {
            var filters = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, Margin = new(0, 0, 0, 4) };
            var targetLabel = code switch
            {
                "documents.group" => "Группа",
                "documents.faculty" => "Факультет",
                _ => "Преподаватель"
            };
            target.AccessibleName = targetLabel;
            period.AccessibleName = "Период отчёта";
            string[] choices = ["Все даты", "Текущая неделя", "Семестр", "Учебный год", "Диапазон дат"];
            period.Items.AddRange(choices.Select(DesktopText.Get).ToArray());
            period.SelectedIndex = 0;
            var today = DateTime.Today;
            from.Value = today.AddDays(-((int)today.DayOfWeek + 6) % 7);
            to.Value = from.Value.AddDays(6);
            from.Enabled = to.Enabled = false;
            filters.Controls.AddRange([FieldLabel(targetLabel), target, FieldLabel("Период"), period,
                savedPeriod, FieldLabel("с"), from, FieldLabel("по"), to]);
            layout.Controls.Add(filters, 0, 1);
            target.SelectedIndexChanged += async (_, _) => await PeriodChangedAsync();
            period.SelectedIndexChanged += async (_, _) => await PeriodChangedAsync();
            savedPeriod.SelectedIndexChanged += (_, _) => InvalidatePreview();
            from.ValueChanged += (_, _) => InvalidatePreview();
            to.ValueChanged += (_, _) => InvalidatePreview();
        }
        layout.Controls.Add(actions, 0, 2);
        layout.Controls.Add(grid, 0, 3);
        layout.Controls.Add(status, 0, 4);
        Controls.Add(layout);
    }

    private bool UsesSavedPeriod => period.SelectedIndex is 2 or 3;

    private Task PeriodChangedAsync()
    {
        InvalidatePreview();
        savedPeriod.Visible = UsesSavedPeriod;
        savedPeriod.Items.Clear();
        if (!UsesSavedPeriod || target.SelectedItem is not DocumentTarget choice) { return Task.CompletedTask; }
        var kind = period.SelectedIndex == 2 ? "term" : "year";
        return RunAsync(async token =>
        {
            var settings = (await access.Catalog.PeriodsAsync(choice.Id, token)).Where(item => item.Kind == kind).ToArray();
            token.ThrowIfCancellationRequested();
            savedPeriod.Items.AddRange(settings);
            var today = DateOnly.FromDateTime(DateTime.Today);
            var current = Array.FindIndex(settings, item => item.From <= today && today <= item.To);
            if (settings.Length > 0) { savedPeriod.SelectedIndex = current < 0 ? 0 : current; }
            else { status.Text = "Учебные периоды ещё не заданы. Выберите диапазон дат."; }
        });
    }

    private Button Example(string label, string query)
    {
        var button = DesktopStyle.Button(label);
        button.Click += async (_, _) =>
        {
            if (active is not null) { return; }
            sql.Text = query.ReplaceLineEndings();
            await LoadAsync();
        };
        return button;
    }

    private Task LoadAsync()
    {
        if (active is not null) { return Task.CompletedTask; }
        InvalidatePreview();
        if (manual) { return RunAsync(async token => Render(await access.Catalog.QueryAsync(sql.Text, token), token)); }
        if (target.SelectedItem is not DocumentTarget choice) { return Task.CompletedTask; }
        DateOnly? start = null;
        DateOnly? end = null;
        if (period.SelectedIndex == 1)
        {
            var today = DateOnly.FromDateTime(DateTime.Today);
            start = today.AddDays(-((int)today.DayOfWeek + 6) % 7);
            end = start.Value.AddDays(6);
        }
        if (UsesSavedPeriod)
        {
            if (savedPeriod.SelectedItem is not DocumentPeriod selected) { return Task.CompletedTask; }
            start = selected.From;
            end = selected.To;
        }
        if (period.SelectedIndex == 4)
        {
            start = DateOnly.FromDateTime(from.Value);
            end = DateOnly.FromDateTime(to.Value);
            if (start > end)
            {
                status.Text = "Начало периода должно быть раньше окончания или совпадать с ним.";
                return Task.CompletedTask;
            }
        }
        return RunAsync(async token => Render(await access.Catalog.PreviewAsync(choice.Id, start, end, token), token));
    }

    private void Render(DocumentResult loaded, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        foreach (var column in loaded.Columns)
        {
            grid.Columns.Add(new DataGridViewTextBoxColumn
            {
                HeaderText = column, MinimumWidth = 110, AutoSizeMode = DataGridViewAutoSizeColumnMode.DisplayedCells,
                SortMode = DataGridViewColumnSortMode.Automatic
            });
        }
        for (var i = 0; i < loaded.Rows.Count; i++)
        {
            var index = grid.Rows.Add(loaded.Rows[i]);
            grid.Rows[index].Tag = loaded.SortKeys?[i];
        }
        result = loaded;
        status.Text = loaded.Rows.Count == 0 ? "Записи не найдены." : $"Строк в результате: {loaded.Rows.Count}";
        if (loaded.Truncated) { status.Text += ". Показаны первые строки. Уточните фильтр для полного результата."; }
    }

    private void CompareRows(object? sender, DataGridViewSortCompareEventArgs e)
    {
        if (grid.Rows[e.RowIndex1].Tag is not object[] first || grid.Rows[e.RowIndex2].Tag is not object[] second) { return; }
        var left = first[e.Column.Index];
        var right = second[e.Column.Index];
        if (left is string || right is string) { return; }
        e.SortResult = Comparer.Default.Compare(left is DBNull ? null : left, right is DBNull ? null : right);
        e.Handled = true;
    }

    private Task ExportAsync()
    {
        if (!access.CanExport || result is null || result.Columns.Count == 0) { return Task.CompletedTask; }
        var shown = new DocumentResult(result.Columns, grid.Rows.Cast<DataGridViewRow>()
            .Select(row => row.Cells.Cast<DataGridViewCell>().Select(cell => cell.Value?.ToString() ?? "").ToArray()).ToArray(),
            result.Truncated);
        return RunAsync(async token =>
        {
            await access.Catalog.AuthorizeExportAsync(token);
            token.ThrowIfCancellationRequested();
            var useOffice = ExcelAutomation.Available;
            using var dialog = new SaveFileDialog
            {
                Title = DesktopText.Get("Сохранить результат"),
                Filter = DesktopText.Filter(useOffice
                    ? "Через Microsoft Excel (*.xlsx)|*.xlsx|Книга Excel (*.xlsx)|*.xlsx|CSV (*.csv)|*.csv"
                    : "Книга Excel (*.xlsx)|*.xlsx|CSV (*.csv)|*.csv"),
                DefaultExt = "xlsx",
                AddExtension = true, FileName = DesktopText.Get(title), OverwritePrompt = true
            };
            if (dialog.ShowDialog(FindForm()) == DialogResult.OK)
            {
                var path = dialog.FileName;
                if (useOffice && dialog.FilterIndex == 1) { await ExcelAutomation.SaveAsync(path, shown, token); }
                else { await Task.Run(() => DocumentExport.Save(path, shown), token); }
                token.ThrowIfCancellationRequested();
                status.Text = shown.Truncated ? "Показанные строки сохранены." : "Результат сохранён.";
            }
            else { status.Text = $"Строк в результате: {shown.Rows.Count}"; }
        });
    }

    private void InvalidatePreview()
    {
        result = null;
        grid.Columns.Clear();
        status.Text = "";
        UpdateButtons();
    }

    private async Task RunAsync(Func<CancellationToken, Task> action)
    {
        if (active is not null) { return; }
        using var request = new CancellationTokenSource();
        active = request;
        status.Text = "Выполняется запрос…";
        UpdateButtons();
        try { await action(request.Token); }
        catch (Exception) when (request.IsCancellationRequested) { }
        catch (DocumentOperationException error) { status.Text = error.Message; }
        catch (IOException) { status.Text = "Не удалось записать файл. Проверьте папку и доступ к файлу."; }
        catch (UnauthorizedAccessException) { status.Text = "Нет доступа к выбранной папке."; }
        catch (Exception) { status.Text = "Не удалось выполнить операцию. Проверьте подключение."; }
        finally
        {
            active = null;
            if (!IsDisposed) { UpdateButtons(); }
        }
    }

    private void UpdateButtons()
    {
        var ready = active is null;
        run.Enabled = ready && (manual ? !string.IsNullOrWhiteSpace(sql.Text) :
            target.SelectedItem is DocumentTarget && (!UsesSavedPeriod || savedPeriod.SelectedItem is DocumentPeriod));
        export.Enabled = ready && access.CanExport && result is not null;
        sql.ReadOnly = !ready;
        target.Enabled = period.Enabled = ready;
        savedPeriod.Enabled = ready && UsesSavedPeriod;
        from.Enabled = to.Enabled = ready && period.SelectedIndex == 4;
    }

    private static Label FieldLabel(string label)
    {
        var caption = DesktopStyle.Caption(label);
        caption.Margin = new(0, 6, 4, 0);
        return caption;
    }

    private static DateTimePicker DatePicker() => new()
        { Format = DateTimePickerFormat.Custom, CustomFormat = "dd.MM.yyyy", Width = 112 };

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            active?.Cancel();
            if (export.Parent is null) { export.Dispose(); }
            if (sql.Parent is null) { sql.Dispose(); }
            if (manual) { target.Dispose(); period.Dispose(); savedPeriod.Dispose(); from.Dispose(); to.Dispose(); }
        }
        base.Dispose(disposing);
    }
}

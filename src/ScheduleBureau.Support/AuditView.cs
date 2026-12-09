using ScheduleBureau.Contracts;

namespace ScheduleBureau.Support;

internal sealed class AuditView : UserControl
{
    private readonly IAuditCatalog catalog;
    private readonly CancellationTokenSource lifetime = new();
    private readonly DateTimePicker from = new() { Format = DateTimePickerFormat.Short, Width = 120, Value = DateTime.Today.AddDays(-7) };
    private readonly DateTimePicker to = new() { Format = DateTimePickerFormat.Short, Width = 120, Value = DateTime.Today };
    private readonly Button refresh = DesktopStyle.Button("Обновить", primary: true);
    private readonly TextBox search = new() { Name = "AuditSearch", Width = 240, PlaceholderText = "Поиск по всем столбцам" };
    private readonly Label status = DesktopStyle.Caption("");
    private readonly DataGridView grid = DesktopStyle.Grid();
    private IReadOnlyList<AuditEvent> events = [];

    private AuditView(IAuditCatalog catalog)
    {
        this.catalog = catalog;
        BackColor = DesktopStyle.Canvas;
        Font = DesktopStyle.BodyFont;
        AutoScaleMode = AutoScaleMode.Dpi;
        grid.Name = "AuditGrid";
        string[] columns = ["Время события", "Пользователь", "Действие", "Объект", "Ключ записи", "Результат", "Код ошибки"];
        foreach (var column in columns)
        {
            grid.Columns.Add(new DataGridViewTextBoxColumn
            {
                HeaderText = column, MinimumWidth = 100, SortMode = DataGridViewColumnSortMode.Automatic,
                AutoSizeMode = DataGridViewAutoSizeColumnMode.DisplayedCells
            });
        }
        grid.Columns[0].ValueType = typeof(DateTime);
        grid.Columns[0].DefaultCellStyle.Format = "dd.MM.yyyy HH:mm:ss";

        var filters = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, Margin = new(0, 0, 0, 10) };
        filters.Controls.AddRange([DesktopStyle.Caption("С"), from, DesktopStyle.Caption("по"), to, refresh, search]);
        from.AccessibleName = "Начало периода";
        to.AccessibleName = "Конец периода";
        search.AccessibleName = "Поиск по всем столбцам";
        var layout = new TableLayoutPanel { ColumnCount = 1, RowCount = 4, Dock = DockStyle.Fill };
        layout.ColumnStyles.Add(new(SizeType.Percent, 100));
        layout.RowStyles.Add(new(SizeType.AutoSize));
        layout.RowStyles.Add(new(SizeType.AutoSize));
        layout.RowStyles.Add(new(SizeType.Percent, 100));
        layout.RowStyles.Add(new(SizeType.AutoSize));
        layout.Controls.Add(DesktopStyle.Heading("Журнал действий"), 0, 0);
        layout.Controls.Add(filters, 0, 1);
        layout.Controls.Add(grid, 0, 2);
        layout.Controls.Add(status, 0, 3);
        Controls.Add(layout);
        refresh.Click += async (_, _) => await RefreshAsync();
        search.TextChanged += (_, _) => Render();
    }

    internal static async Task<Control> OpenAsync(IAuditCatalog catalog, CancellationToken token)
    {
        var view = new AuditView(catalog);
        try
        {
            await view.LoadAsync(token);
            return view;
        }
        catch { view.Dispose(); throw; }
    }

    private async Task RefreshAsync()
    {
        refresh.Enabled = false;
        try { await LoadAsync(lifetime.Token); }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
        catch (Exception) { if (!IsDisposed) { status.Text = "Не удалось обновить журнал действий."; } }
        finally { if (!IsDisposed) { refresh.Enabled = true; } }
    }

    private async Task LoadAsync(CancellationToken token)
    {
        var first = DateOnly.FromDateTime(from.Value);
        var last = DateOnly.FromDateTime(to.Value);
        if (first > last)
        {
            status.Text = "Дата начала должна быть раньше даты окончания или совпадать с ней.";
            return;
        }
        var loaded = await catalog.ListAsync(first, last, token);
        token.ThrowIfCancellationRequested();
        events = loaded;
        Render();
    }

    private void Render()
    {
        var filter = search.Text.Trim();
        grid.Rows.Clear();
        foreach (var entry in events)
        {
            var localTime = entry.HappenedAt.ToLocalTime();
            var actor = entry.Actor ?? DesktopText.Get(entry.Action == "login" ? "Неизвестный пользователь" : "Система");
            var action = DesktopText.Get(entry.Action switch
            {
                "login" => "Вход в систему", "logout" => "Выход", "password" => "Смена пароля",
                "insert" => "Добавление", "update" => "Редактирование", "delete" => "Удаление",
                "export" => "Запрос экспорта", _ => "Попытка операции"
            });
            var resource = DesktopText.Get(entry.Resource);
            var result = DesktopText.Get(entry.Result == "success" ? "Успешно" : "Отказ");
            string[] searchable = [localTime.ToString("dd.MM.yyyy HH:mm:ss"), actor, action, resource,
                entry.RecordKey ?? "", result, entry.ErrorCode ?? ""];
            if (searchable.Any(value => value.Contains(filter, StringComparison.CurrentCultureIgnoreCase)))
            {
                grid.Rows.Add(localTime, actor, action, resource, entry.RecordKey ?? "", result, entry.ErrorCode ?? "");
            }
        }
        status.Text = events.Count == 1000 ? "Показано до 1000 последних событий. Для ранних событий сузьте период."
            : grid.Rows.Count == 0 ? "За выбранный период события не найдены." : $"Событий - {grid.Rows.Count}";
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing && !IsDisposed) { lifetime.Cancel(); lifetime.Dispose(); }
        base.Dispose(disposing);
    }
}

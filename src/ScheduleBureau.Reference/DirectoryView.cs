using System.Globalization;
using ScheduleBureau.Contracts;

namespace ScheduleBureau.Reference;

internal sealed class DirectoryView : UserControl
{
    private readonly DirectoryAccess access;
    private readonly DirectoryDefinition definition;
    private readonly TextBox search = new()
    {
        Name = "DirectorySearchInput", Width = 260, PlaceholderText = "Поиск по всем столбцам",
        AccessibleName = "Поиск по справочнику", Margin = new(0, 6, 8, 0)
    };
    private readonly DataGridView grid = DesktopStyle.Grid();
    private readonly Label status = DesktopStyle.Caption("");
    private readonly Button add = DesktopStyle.Button("Добавить", primary: true);
    private readonly Button edit = DesktopStyle.Button("Изменить");
    private readonly Button delete = DesktopStyle.Button("Удалить");
    private IReadOnlyList<DirectoryRow> rows = [];
    private CancellationTokenSource? activeRequest;
    private int sortColumn = 1;
    private bool descending;

    private DirectoryView(DirectoryDefinition definition, DirectoryAccess access)
    {
        this.access = access;
        this.definition = definition;
        AutoScaleMode = AutoScaleMode.Dpi;
        Font = DesktopStyle.BodyFont;
        BackColor = DesktopStyle.Canvas;
        var layout = new TableLayoutPanel { ColumnCount = 1, RowCount = 4, Dock = DockStyle.Fill };
        layout.ColumnStyles.Add(new(SizeType.Percent, 100));
        layout.RowStyles.Add(new(SizeType.AutoSize));
        layout.RowStyles.Add(new(SizeType.AutoSize));
        layout.RowStyles.Add(new(SizeType.Percent, 100));
        layout.RowStyles.Add(new(SizeType.AutoSize));
        layout.Controls.Add(DesktopStyle.Heading(definition.Title), 0, 0);

        var toolbar = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, Margin = new(0, 0, 0, 12) };
        add.Name = "DirectoryAddButton";
        edit.Name = "DirectoryEditButton";
        delete.Name = "DirectoryDeleteButton";
        if (access.CanCreate) { toolbar.Controls.Add(add); }
        if (access.CanEdit) { toolbar.Controls.Add(edit); }
        if (access.CanDelete) { toolbar.Controls.Add(delete); }
        toolbar.Controls.Add(search);
        var find = DesktopStyle.Button("Поиск", primary: !access.CanCreate);
        find.Name = "DirectorySearchButton";
        toolbar.Controls.Add(find);
        var refresh = DesktopStyle.Button("Обновить");
        toolbar.Controls.Add(refresh);
        layout.Controls.Add(toolbar, 0, 1);

        grid.Name = "DirectoryGrid";
        grid.Margin = new(0, 0, 0, 8);
        AddColumn("Код", 80);
        foreach (var field in definition.Fields) { AddColumn(field.Title, field.Width); }
        layout.Controls.Add(grid, 0, 2);
        layout.Controls.Add(status, 0, 3);
        Controls.Add(layout);

        find.Click += (_, _) => DisplayRows();
        search.KeyDown += (_, e) =>
        {
            if (e.KeyCode != Keys.Enter) { return; }
            e.SuppressKeyPress = true;
            DisplayRows();
        };
        refresh.Click += async (_, _) => await RunAsync(async token => await ReloadAsync(token));
        add.Click += async (_, _) => await EditAsync(null);
        edit.Click += async (_, _) =>
        {
            if (SelectedRow is { } row) { await EditAsync(row); }
        };
        delete.Click += async (_, _) => await DeleteAsync();
        grid.ColumnHeaderMouseClick += (_, e) =>
        {
            descending = sortColumn == e.ColumnIndex && !descending;
            sortColumn = e.ColumnIndex;
            DisplayRows();
        };
        grid.SelectionChanged += (_, _) => UpdateActions();
        UpdateActions();
    }

    private DirectoryRow? SelectedRow => grid.CurrentRow?.Tag as DirectoryRow;

    public static async Task<Control> OpenAsync(DirectoryDefinition definition, DirectoryAccess access, CancellationToken token)
    {
        var view = new DirectoryView(definition, access);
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

    private void AddColumn(string title, int width)
    {
        var column = new DataGridViewTextBoxColumn
        {
            HeaderText = title, SortMode = DataGridViewColumnSortMode.Programmatic
        };
        if (width > 0) { column.Width = width; }
        else { column.AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill; }
        grid.Columns.Add(column);
    }

    private async Task ReloadAsync(CancellationToken token, int? savedId = null, string? message = null)
    {
        var loaded = await access.Catalog.ListAsync(token);
        token.ThrowIfCancellationRequested();
        rows = loaded;
        DisplayRows(savedId, message);
    }

    private void DisplayRows(int? savedId = null, string? message = null)
    {
        var selectedId = savedId ?? SelectedRow?.Id;
        var term = search.Text.Trim();
        var filtered = rows.Where(row => term.Length == 0 ||
            row.Id.ToString(CultureInfo.InvariantCulture).Contains(term, StringComparison.Ordinal) ||
            definition.Fields.Any(field => CellText(row, field).Contains(term, StringComparison.CurrentCultureIgnoreCase)));
        var sortField = sortColumn > 0 ? definition.Fields[sortColumn - 1] : null;
        var ordered = sortColumn switch
        {
            0 => filtered.OrderBy(row => row.Id),
            _ when sortField?.Kind == DirectoryFieldKind.Number => filtered.OrderBy(row =>
                int.Parse(CellText(row, sortField), CultureInfo.InvariantCulture)),
            _ => filtered.OrderBy(row => CellText(row, sortField!), StringComparer.CurrentCultureIgnoreCase)
        };
        var stable = ordered.ThenBy(row => row.Id);
        var displayed = (descending ? stable.Reverse() : stable).ToList();
        grid.Rows.Clear();
        foreach (var row in displayed)
        {
            var cells = new object[definition.Fields.Count + 1];
            cells[0] = row.Id;
            for (var field = 0; field < definition.Fields.Count; field++) { cells[field + 1] = CellText(row, definition.Fields[field]); }
            grid.Rows[grid.Rows.Add(cells)].Tag = row;
        }
        foreach (DataGridViewColumn column in grid.Columns)
        {
            column.HeaderCell.SortGlyphDirection = column.Index != sortColumn
                ? SortOrder.None
                : descending ? SortOrder.Descending : SortOrder.Ascending;
        }
        var position = displayed.FindIndex(row => row.Id == selectedId);
        if (displayed.Count > 0) { grid.CurrentCell = grid.Rows[Math.Max(0, position)].Cells[0]; }
        status.Text = message ??
            (displayed.Count == 0 ? "Записи не найдены." : $"Найдено: {displayed.Count}");
        if (savedId.HasValue && position < 0 && message is not null) { status.Text += " Запись вне текущего фильтра."; }
        UpdateActions();
    }

    private static string CellText(DirectoryRow row, DirectoryField field) => row.Display(field.Key) ?? "-";

    private Task EditAsync(DirectoryRow? existing)
    {
        if (!(existing is null ? access.CanCreate : access.CanEdit)) { return Task.CompletedTask; }
        var selected = SelectedRow;
        return RunAsync(async token =>
        {
            IReadOnlyDictionary<string, List<DirectoryOption>> options = new Dictionary<string, List<DirectoryOption>>();
            if (definition.Fields.Any(field => field.Kind == DirectoryFieldKind.Choice))
            {
                options = await access.Catalog.OptionsAsync(token);
            }
            token.ThrowIfCancellationRequested();
            var unfilled = definition.Fields.FirstOrDefault(field => field.Kind == DirectoryFieldKind.Choice &&
                field.Required && options.GetValueOrDefault(field.Key) is not { Count: > 0 });
            if (unfilled is not null)
            {
                status.Text = $"Добавьте значение для поля «{unfilled.Title}» в соответствующем справочнике.";
                return;
            }
            using var dialog = new DirectoryRecordDialog(definition, existing, selected, options);
            if (DesktopStyle.ShowDialog(dialog, FindForm()) != DialogResult.OK || dialog.Values is not { } values)
            {
                DisplayRows();
                return;
            }
            var savedId = await access.Catalog.SaveAsync(existing, values, token);
            await ReloadAfterChangeAsync(token, savedId, "Запись сохранена.");
        });
    }

    private Task DeleteAsync()
    {
        if (!access.CanDelete || activeRequest is not null || SelectedRow is not { } row)
        {
            return Task.CompletedTask;
        }
        if (DesktopStyle.Confirm(FindForm(), $"Удалить «{CellText(row, definition.Fields[0])}» (код {row.Id})?", "Удаление записи",
                MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2)
            != DialogResult.Yes)
        {
            return Task.CompletedTask;
        }
        return RunAsync(async token =>
        {
            await access.Catalog.DeleteAsync(row, token);
            await ReloadAfterChangeAsync(token, null, "Запись удалена.");
        }, deleting: true);
    }

    private async Task ReloadAfterChangeAsync(CancellationToken token, int? id, string message)
    {
        try { await ReloadAsync(token, id, message); }
        catch (Exception) when (!token.IsCancellationRequested)
        {
            status.Text = message + " Не удалось обновить список.";
        }
    }

    private async Task RunAsync(Func<CancellationToken, Task> action, bool deleting = false)
    {
        if (activeRequest is not null) { return; }
        using var request = new CancellationTokenSource();
        activeRequest = request;
        UpdateActions();
        status.Text = "Выполняется запрос…";
        try
        {
            await action(request.Token);
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested) { }
        catch (ReferenceChangeException exception) when (!request.IsCancellationRequested)
        {
            status.Text = exception.Error switch
            {
                ReferenceChangeError.InvalidInput => "Проверьте значения полей и повторите сохранение.",
                ReferenceChangeError.Duplicate => "Такая запись уже существует.",
                ReferenceChangeError.LinkedRecords => deleting
                    ? "Запись используется в других данных. Удаление невозможно."
                    : "Одно из выбранных значений недоступно. Откройте форму заново.",
                ReferenceChangeError.FacultyInUse => "У специальности есть учебный план. Факультет должен остаться прежним.",
                ReferenceChangeError.PlanYear => "Год набора должен совпадать с годом в учебном плане группы.",
                ReferenceChangeError.GroupFaculty => "Группа может быть привязана к планам только одного факультета.",
                ReferenceChangeError.PlanInUse => deleting
                    ? "Позиция плана используется в расписании. Сначала измените связанные занятия."
                    : "Проверьте связанные группы и занятия. Для нового содержания создайте отдельную позицию плана.",
                ReferenceChangeError.Capacity => "После этой правки группа не поместится в аудитории по расписанию.",
                ReferenceChangeError.RecordChanged => "Запись уже изменилась. Обновите список и повторите действие.",
                ReferenceChangeError.AccessDenied => "Недостаточно прав для этой операции.",
                ReferenceChangeError.SessionEnded => "Сеанс завершён. Выполните выход и войдите снова.",
                _ => "Не удалось выполнить операцию."
            };
        }
        catch (Exception)
        {
            if (!request.IsCancellationRequested) { status.Text = "Не удалось выполнить запрос. Проверьте подключение и обновите список."; }
        }
        finally
        {
            activeRequest = null;
            if (!IsDisposed) { UpdateActions(); }
        }
    }

    private void UpdateActions()
    {
        var ready = activeRequest is null;
        var selected = SelectedRow is not null;
        add.Enabled = ready && access.CanCreate;
        edit.Enabled = ready && selected && access.CanEdit;
        delete.Enabled = ready && selected && access.CanDelete;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            activeRequest?.Cancel();
            if (add.Parent is null) { add.Dispose(); }
            if (edit.Parent is null) { edit.Dispose(); }
            if (delete.Parent is null) { delete.Dispose(); }
        }
        base.Dispose(disposing);
    }
}

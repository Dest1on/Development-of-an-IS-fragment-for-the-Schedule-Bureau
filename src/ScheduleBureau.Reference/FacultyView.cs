using ScheduleBureau.Contracts;

namespace ScheduleBureau.Reference;

internal sealed class FacultyView : UserControl
{
    private readonly IFacultyCatalog catalog;
    private readonly FacultyEditing? editing;
    private readonly TextBox search = new()
    {
        Width = 310, PlaceholderText = "Название или код факультета", AccessibleName = "Поиск факультетов"
    };
    private readonly DataGridView grid = DesktopStyle.Grid();
    private readonly Label status = DesktopStyle.Caption("");
    private readonly Button add = DesktopStyle.Button("Добавить", primary: true);
    private readonly Button edit = DesktopStyle.Button("Изменить");
    private readonly Button delete = DesktopStyle.Button("Удалить");
    private FacultySort sort = FacultySort.NameAscending;
    private CancellationTokenSource? activeRequest;
    private CancellationTokenSource? activeChange;

    public FacultyView(IFacultyCatalog catalog, FacultyEditing? editing)
    {
        this.catalog = catalog;
        this.editing = editing;
        AutoScaleMode = AutoScaleMode.Dpi;
        Font = DesktopStyle.BodyFont;
        BackColor = DesktopStyle.Canvas;
        var layout = new TableLayoutPanel
        {
            ColumnCount = 1, RowCount = 4, Dock = DockStyle.Fill, Padding = new(0, 0, 0, 4)
        };
        layout.ColumnStyles.Add(new(SizeType.Percent, 100));
        layout.RowStyles.Add(new(SizeType.AutoSize));
        layout.RowStyles.Add(new(SizeType.AutoSize));
        layout.RowStyles.Add(new(SizeType.Percent, 100));
        layout.RowStyles.Add(new(SizeType.AutoSize));
        layout.Controls.Add(DesktopStyle.Heading("Факультеты"), 0, 0);

        var toolbar = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, Margin = new(0, 0, 0, 12) };
        add.Name = "FacultyAddButton";
        edit.Name = "FacultyEditButton";
        delete.Name = "FacultyDeleteButton";
        if (editing?.CanCreate == true) { toolbar.Controls.Add(add); }
        if (editing?.CanEdit == true) { toolbar.Controls.Add(edit); }
        if (editing?.CanDelete == true) { toolbar.Controls.Add(delete); }
        search.Margin = new(0, 6, 8, 0);
        toolbar.Controls.Add(search);
        var find = DesktopStyle.Button("Поиск", primary: editing?.CanCreate != true);
        find.Name = "FacultySearchButton";
        toolbar.Controls.Add(find);
        var refresh = DesktopStyle.Button("Обновить");
        toolbar.Controls.Add(refresh);
        layout.Controls.Add(toolbar, 0, 1);

        grid.Name = "FacultyGrid";
        grid.Margin = new(0, 0, 0, 8);
        grid.Columns.Add(new DataGridViewTextBoxColumn
        {
            DataPropertyName = nameof(FacultyRow.Id), HeaderText = "Код", Width = 110,
            SortMode = DataGridViewColumnSortMode.Programmatic
        });
        grid.Columns.Add(new DataGridViewTextBoxColumn
        {
            DataPropertyName = nameof(FacultyRow.Name), HeaderText = "Факультет",
            AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill,
            SortMode = DataGridViewColumnSortMode.Programmatic
        });
        layout.Controls.Add(grid, 0, 2);
        layout.Controls.Add(status, 0, 3);
        Controls.Add(layout);

        add.Click += async (_, _) => await EditAsync(null);
        edit.Click += async (_, _) =>
        {
            if (grid.CurrentRow?.DataBoundItem is FacultyRow row) { await EditAsync(row); }
        };
        delete.Click += async (_, _) => await DeleteAsync();
        grid.SelectionChanged += (_, _) => UpdateActions();
        UpdateActions();

        find.Click += async (_, _) => await RefreshAsync();
        refresh.Click += async (_, _) => await RefreshAsync();
        search.KeyDown += async (_, e) =>
        {
            if (e.KeyCode != Keys.Enter) { return; }
            e.SuppressKeyPress = true;
            await RefreshAsync();
        };
        grid.ColumnHeaderMouseClick += async (_, e) =>
        {
            sort = grid.Columns[e.ColumnIndex].DataPropertyName == nameof(FacultyRow.Id)
                ? (sort == FacultySort.IdAscending ? FacultySort.IdDescending : FacultySort.IdAscending)
                : (sort == FacultySort.NameAscending ? FacultySort.NameDescending : FacultySort.NameAscending);
            await RefreshAsync();
        };
    }

    internal async Task InitializeAsync(CancellationToken cancellationToken)
    {
        var rows = await catalog.ListAsync("", sort, cancellationToken);
        DisplayRows(rows, sort);
    }

    private async Task RefreshAsync(string? success = null, int? savedId = null)
    {
        if (activeChange is not null && success is null) { return; }
        activeRequest?.Cancel();
        using var request = new CancellationTokenSource();
        activeRequest = request;
        UpdateActions();
        var requestedOrder = sort;
        status.Text = "Загрузка…";
        try
        {
            var rows = await catalog.ListAsync(search.Text.Trim(), requestedOrder, request.Token);
            if (!request.IsCancellationRequested)
            {
                DisplayRows(rows, requestedOrder);
                if (success is not null)
                {
                    status.Text = success;
                    if (savedId is int id && !SelectRow(id))
                    {
                        status.Text += " Запись вне текущего фильтра.";
                    }
                }
            }
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested) { }
        catch (Exception)
        {
            if (!request.IsCancellationRequested)
            {
                status.Text = success is null
                    ? "Не удалось получить список факультетов. Повторите запрос."
                    : success + " Не удалось обновить список.";
            }
        }
        finally
        {
            if (ReferenceEquals(activeRequest, request))
            {
                activeRequest = null;
                if (!IsDisposed) { UpdateActions(); }
            }
        }
    }

    private async Task EditAsync(FacultyRow? existing)
    {
        if (editing is null || activeChange is not null || activeRequest is not null ||
            !(existing is null ? editing.CanCreate : editing.CanEdit)) { return; }
        using var dialog = new FacultyNameDialog(existing);
        if (DesktopStyle.ShowDialog(dialog, FindForm()) != DialogResult.OK) { return; }
        await ChangeAsync(async token => await editing.Editor.SaveAsync(existing, dialog.FacultyName, token),
            "Факультет сохранён.");
    }

    private async Task DeleteAsync()
    {
        if (editing?.CanDelete != true || activeChange is not null || activeRequest is not null ||
            grid.CurrentRow?.DataBoundItem is not FacultyRow row) { return; }
        if (DesktopStyle.Confirm(FindForm(), $"Удалить факультет «{row.Name}»?", "Удаление факультета",
                MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2)
            != DialogResult.Yes) { return; }
        await ChangeAsync(async token =>
        {
            await editing.Editor.DeleteAsync(row, token);
            return null;
        }, "Факультет удалён.");
    }

    private async Task ChangeAsync(Func<CancellationToken, Task<int?>> change, string success)
    {
        using var request = new CancellationTokenSource();
        activeChange = request;
        UpdateActions();
        status.Text = "Сохранение изменений…";
        try
        {
            var savedId = await change(request.Token);
            if (!request.IsCancellationRequested) { await RefreshAsync(success, savedId); }
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested) { }
        catch (ReferenceChangeException exception) when (!request.IsCancellationRequested)
        {
            status.Text = exception.Error switch
            {
                ReferenceChangeError.InvalidInput => "Введите название от 1 до 200 символов.",
                ReferenceChangeError.Duplicate => "Факультет с таким названием уже есть.",
                ReferenceChangeError.LinkedRecords => "Факультет используется в других записях. Удаление невозможно.",
                ReferenceChangeError.RecordChanged => "Запись уже изменилась. Обновите список и повторите действие.",
                ReferenceChangeError.AccessDenied => "Недостаточно прав для изменения факультета.",
                ReferenceChangeError.SessionEnded => "Сеанс завершён. Выполните выход и войдите снова.",
                _ => "Не удалось выполнить операцию."
            };
        }
        catch (Exception)
        {
            if (!request.IsCancellationRequested)
            {
                status.Text = "Не удалось выполнить операцию. Обновите список, чтобы проверить результат.";
            }
        }
        finally
        {
            activeChange = null;
            if (!IsDisposed) { UpdateActions(); }
        }
    }

    private bool SelectRow(int id)
    {
        foreach (DataGridViewRow item in grid.Rows)
        {
            if (item.DataBoundItem is not FacultyRow row || row.Id != id) { continue; }
            grid.CurrentCell = item.Cells[1];
            return true;
        }
        return false;
    }

    private void UpdateActions()
    {
        var ready = activeRequest is null && activeChange is null;
        var selected = grid.CurrentRow?.DataBoundItem is FacultyRow;
        add.Enabled = ready && editing?.CanCreate == true;
        edit.Enabled = ready && selected && editing?.CanEdit == true;
        delete.Enabled = ready && selected && editing?.CanDelete == true;
    }

    private void DisplayRows(IReadOnlyList<FacultyRow> rows, FacultySort order)
    {
        grid.DataSource = rows.ToList();
        var sortIndex = order is FacultySort.IdAscending or FacultySort.IdDescending ? 0 : 1;
        grid.Columns[1 - sortIndex].HeaderCell.SortGlyphDirection = SortOrder.None;
        grid.Columns[sortIndex].HeaderCell.SortGlyphDirection =
            order is FacultySort.IdDescending or FacultySort.NameDescending ? SortOrder.Descending : SortOrder.Ascending;
        status.Text = rows.Count == 0 ? "Факультеты не найдены." : $"Найдено: {rows.Count}";
        UpdateActions();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            activeRequest?.Cancel();
            activeChange?.Cancel();
            if (add.Parent is null) { add.Dispose(); }
            if (edit.Parent is null) { edit.Dispose(); }
            if (delete.Parent is null) { delete.Dispose(); }
        }
        base.Dispose(disposing);
    }
}

using System.Runtime.InteropServices;
using ScheduleBureau.Contracts;

namespace ScheduleBureau.Documents;

internal static class ExcelAutomation
{
    private const int XlsxFormat = 51;

    public static bool Available => Type.GetTypeFromProgID("Excel.Application", throwOnError: false) is not null;

    public static Task SaveAsync(string path, DocumentResult result, CancellationToken token)
    {
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var worker = new Thread(() =>
        {
            try
            {
                token.ThrowIfCancellationRequested();
                Save(path, result, token);
                completion.SetResult();
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { completion.SetCanceled(token); }
            catch (Exception problem) { completion.SetException(problem); }
        }) { IsBackground = true, Name = "Excel export" };
        worker.SetApartmentState(ApartmentState.STA);
        worker.Start();
        return completion.Task;
    }

    private static void Save(string path, DocumentResult result, CancellationToken token)
    {
        var type = Type.GetTypeFromProgID("Excel.Application", throwOnError: false)
            ?? throw new DocumentOperationException("Для этого формата нужен установленный Microsoft Excel.");
        var target = Path.GetFullPath(path);
        var temporary = Path.Combine(Path.GetDirectoryName(target)!, $".schedule-{Guid.NewGuid():N}.xlsx");
        dynamic? excel = null, books = null, book = null, sheet = null, range = null, header = null, font = null, columns = null;
        try
        {
            excel = Activator.CreateInstance(type)!;
            excel.DisplayAlerts = false;
            books = excel.Workbooks;
            book = books.Add();
            sheet = book.ActiveSheet;
            sheet.Name = DesktopText.Get("Расписание");

            var cells = new string[result.Rows.Count + 1, result.Columns.Count];
            for (var c = 0; c < result.Columns.Count; c++) { cells[0, c] = result.Columns[c]; }
            for (var r = 0; r < result.Rows.Count; r++)
            {
                for (var c = 0; c < result.Columns.Count; c++) { cells[r + 1, c] = AsText(result.Rows[r][c]); }
            }
            range = sheet.Range["A1"].Resize[cells.GetLength(0), cells.GetLength(1)];
            range.NumberFormat = "@";
            range.Value2 = cells;
            header = range.Rows[1];
            font = header.Font;
            font.Bold = true;
            columns = range.Columns;
            columns.AutoFit();
            if (result.Rows.Count > 0) { range.AutoFilter(); }
            token.ThrowIfCancellationRequested();
            book.SaveAs(temporary, XlsxFormat, AddToMru: false);
            book.Close(false);
            File.Move(temporary, target, overwrite: true);
        }
        catch (COMException problem)
        {
            throw new DocumentOperationException("Excel не сохранил файл. Проверьте, что приложение доступно, и повторите.", problem);
        }
        finally
        {
            if (book is not null) { TryClose(() => book.Close(false)); }
            if (excel is not null) { TryClose(() => excel.Quit()); }
            foreach (var item in new object?[] { columns, font, header, range, sheet, book, books, excel })
            {
                if (item is not null && Marshal.IsComObject(item)) { Marshal.FinalReleaseComObject(item); }
            }
            if (File.Exists(temporary)) { File.Delete(temporary); }
        }
    }

    private static string AsText(string value)
    {
        var trimmed = value.AsSpan().TrimStart();
        return !trimmed.IsEmpty && "=+-@".Contains(trimmed[0]) ? "'" + value : value;
    }

    private static void TryClose(Action close)
    {
        try { close(); }
        catch (COMException) { }
    }
}

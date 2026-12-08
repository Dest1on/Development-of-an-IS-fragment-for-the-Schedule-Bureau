namespace ScheduleBureau.Contracts;

public sealed record DocumentTarget(int Id, string Label);
public sealed record DocumentPeriod(string Kind, string Label, DateOnly From, DateOnly To);
public sealed record DocumentResult(IReadOnlyList<string> Columns, IReadOnlyList<string[]> Rows, bool Truncated = false)
{
    public IReadOnlyList<object[]>? SortKeys { get; init; }
}

public interface IDocumentCatalog
{
    Task<IReadOnlyList<DocumentTarget>> TargetsAsync(CancellationToken token);
    Task<IReadOnlyList<DocumentPeriod>> PeriodsAsync(int targetId, CancellationToken token);
    Task<DocumentResult> PreviewAsync(int targetId, DateOnly? from, DateOnly? to, CancellationToken token);
    Task<DocumentResult> QueryAsync(string sql, CancellationToken token);
    Task AuthorizeExportAsync(CancellationToken token);
}

public sealed record DocumentAccess(IDocumentCatalog Catalog, bool CanExport);

public sealed class DocumentOperationException(string message, Exception? cause = null) : Exception(message, cause);

namespace ScheduleBureau.Contracts;

public sealed record AuditEvent(DateTime HappenedAt, string? Actor, string Action, string Resource,
    string? RecordKey, string Result, string? ErrorCode);

public interface IAuditCatalog
{
    Task<IReadOnlyList<AuditEvent>> ListAsync(DateOnly from, DateOnly to, CancellationToken token);
}

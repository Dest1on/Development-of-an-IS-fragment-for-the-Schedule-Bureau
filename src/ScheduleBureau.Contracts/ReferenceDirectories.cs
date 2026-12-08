namespace ScheduleBureau.Contracts;

public sealed record DirectoryRow(int Id, IReadOnlyDictionary<string, string?> Values,
    IReadOnlyDictionary<string, string?>? Labels = null)
{
    public string? Display(string field) =>
        Labels is not null && Labels.TryGetValue(field, out var label) ? label : Values.GetValueOrDefault(field);
}

public sealed record DirectoryOption(string? Value, string Label);

public interface IDirectoryCatalog
{
    Task<IReadOnlyList<DirectoryRow>> ListAsync(CancellationToken cancellationToken);
    Task<IReadOnlyDictionary<string, List<DirectoryOption>>> OptionsAsync(CancellationToken cancellationToken);
    Task<int> SaveAsync(DirectoryRow? existing, IReadOnlyDictionary<string, string?> values, CancellationToken cancellationToken);
    Task DeleteAsync(DirectoryRow existing, CancellationToken cancellationToken);
}

public sealed record DirectoryAccess(IDirectoryCatalog Catalog, bool CanCreate, bool CanEdit, bool CanDelete);

public enum ReferenceChangeError
{
    InvalidInput, Duplicate, LinkedRecords, FacultyInUse, PlanYear, GroupFaculty, PlanInUse, Capacity,
    RecordChanged, AccessDenied, SessionEnded
}

public sealed class ReferenceChangeException(ReferenceChangeError error, Exception innerException)
    : Exception(error.ToString(), innerException)
{
    public ReferenceChangeError Error { get; } = error;
}

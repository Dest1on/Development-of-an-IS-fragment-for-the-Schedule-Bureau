namespace ScheduleBureau.Contracts;

public sealed record FacultyRow(int Id, string Name);

public enum FacultySort
{
    NameAscending,
    NameDescending,
    IdAscending,
    IdDescending
}

public interface IFacultyCatalog
{
    Task<IReadOnlyList<FacultyRow>> ListAsync(string search, FacultySort sort, CancellationToken cancellationToken);
}

public interface IFacultyEditor
{
    Task<int> SaveAsync(FacultyRow? existing, string name, CancellationToken cancellationToken);
    Task DeleteAsync(FacultyRow existing, CancellationToken cancellationToken);
}

public sealed record FacultyEditing(IFacultyEditor Editor, bool CanCreate, bool CanEdit, bool CanDelete);

public sealed record AnalyticsPoint(string Label, double Value);

public sealed record AnalyticsSnapshot(IReadOnlyList<AnalyticsPoint> Weeks,
    IReadOnlyList<AnalyticsPoint> Kinds, IReadOnlyList<AnalyticsPoint> Rooms);

public interface IAnalyticsCatalog
{
    Task<AnalyticsSnapshot> LoadAsync(DateOnly from, DateOnly to, int? facultyId,
        CancellationToken cancellationToken);
}

public sealed record ModuleContext(IFacultyCatalog Faculties, IAnalyticsCatalog? Analytics = null,
    bool CanChooseFaculty = false, FacultyEditing? FacultyEditing = null, DirectoryAccess? Directory = null,
    ScheduleAccess? Schedule = null, DocumentAccess? Documents = null, SupportAccess? Support = null);

public interface IFunctionalModule
{
    string Id { get; }

    Task<Control> CreateViewAsync(ModuleContext context, CancellationToken cancellationToken);
}

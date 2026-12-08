namespace ScheduleBureau.Contracts;

public sealed record LessonRow(int Id, long Revision, DateOnly Day, TimeOnly Start, TimeOnly End, string Kind,
    int RoomId, string Room, int DisciplineId, string Discipline,
    int[] GroupIds, string Groups, int[] TeacherIds, string Teachers, bool Editable, int[]? GroupParts = null);

public sealed record LessonAssignment(LessonRow Lesson, int AssigneeId, string Assignee);

public sealed record LessonValues(DateOnly Day, TimeOnly Start, TimeOnly End, string Kind,
    int RoomId, int DisciplineId, int[] GroupIds, int[] TeacherIds, int[]? GroupParts = null);

public sealed record LessonOption(string Field, string Value, string Label);
public sealed record ScheduleTerm(int Cohort, int Semester, DateOnly Start, DateOnly End);
public sealed record ClosedDay(DateOnly Day, string Reason);

public interface IScheduleCatalog
{
    Task<IReadOnlyList<LessonRow>> ListAsync(DateOnly? from, DateOnly? to, CancellationToken token);
    Task<IReadOnlyList<LessonAssignment>> AssignmentsAsync(string code, DateOnly? from, DateOnly? to, CancellationToken token);
    Task<IReadOnlyList<LessonOption>> OptionsAsync(CancellationToken token);
    Task<int> SaveAsync(LessonRow? existing, LessonValues values, CancellationToken token);
    Task DeleteAsync(LessonRow existing, CancellationToken token);
    Task<IReadOnlyList<ScheduleTerm>> TermsAsync(CancellationToken token);
    Task SaveTermAsync(ScheduleTerm? existing, ScheduleTerm term, CancellationToken token);
    Task<IReadOnlyList<ClosedDay>> ClosedDaysAsync(CancellationToken token);
    Task ChangeClosedDayAsync(DateOnly day, string? reason, string? originalReason, CancellationToken token);
}

public sealed record AssignmentAccess(bool CanAdd, bool CanRemove, bool CanChangePart = false);

public sealed record ScheduleAccess(IScheduleCatalog Catalog, bool CanCreate, bool CanEdit, bool CanDelete,
    AssignmentAccess Groups, AssignmentAccess Teachers, bool CanManageTerms);

public sealed class ScheduleOperationException(string message, Exception cause) : Exception(message, cause);

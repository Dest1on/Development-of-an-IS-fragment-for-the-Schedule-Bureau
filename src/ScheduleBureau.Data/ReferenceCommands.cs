using Npgsql;
using ScheduleBureau.Contracts;

namespace ScheduleBureau.Data;

internal static class ReferenceCommands
{
    public static async Task<object?> ExecuteAsync(NpgsqlCommand command, NpgsqlDataSource source,
        ApplicationSession session, string menu, CancellationToken cancellationToken)
    {
        try
        {
            return await command.ExecuteScalarAsync(cancellationToken);
        }
        catch (PostgresException exception)
        {
            await PostgresAuditCatalog.RecordFailureAsync(source, session, menu, exception, cancellationToken);
            var error = exception.SqlState switch
            {
                "22023" or "22P02" or "22003" or "22001" => ReferenceChangeError.InvalidInput,
                "23505" when exception.ConstraintName is "faculty_name_duplicate" or
                    "directory_department_name" or "directory_specialty_code" or "reference_code_duplicate" => ReferenceChangeError.Duplicate,
                "23505" when exception.ConstraintName == "Обучение групп_Код группы_Код пл_key" => ReferenceChangeError.Duplicate,
                "23505" when exception.ConstraintName is "uq_control_discipline_form" or "uq_room_department" or
                    "uq_teacher_degree" => ReferenceChangeError.Duplicate,
                "23503" when exception.ConstraintName == "directory_specialty_faculty" => ReferenceChangeError.FacultyInUse,
                "23503" => ReferenceChangeError.LinkedRecords,
                "23514" when exception.ConstraintName == "reference_group_plan_year" => ReferenceChangeError.PlanYear,
                "23514" when exception.ConstraintName == "reference_group_plan_faculty" => ReferenceChangeError.GroupFaculty,
                "23514" when exception.ConstraintName is "linked_study_plan" or "scheduled_study_plan" => ReferenceChangeError.PlanInUse,
                "23514" when exception.ConstraintName == "reference_lesson_capacity" => ReferenceChangeError.Capacity,
                "23514" => ReferenceChangeError.InvalidInput,
                "40001" => ReferenceChangeError.RecordChanged,
                "42501" => ReferenceChangeError.AccessDenied,
                "28000" => ReferenceChangeError.SessionEnded,
                _ => (ReferenceChangeError?)null
            };
            if (error is { } known) { throw new ReferenceChangeException(known, exception); }
            throw;
        }
    }
}

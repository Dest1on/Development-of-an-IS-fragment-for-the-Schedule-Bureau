using Npgsql;
using NpgsqlTypes;
using ScheduleBureau.Contracts;

namespace ScheduleBureau.Data;

internal sealed class PostgresScheduleCatalog(NpgsqlDataSource dataSource, ApplicationSession session) : IScheduleCatalog
{
    public async Task<IReadOnlyList<LessonRow>> ListAsync(DateOnly? from, DateOnly? to, CancellationToken token)
    {
        await using var command = Command("SELECT * FROM app_api.list_schedule_details($1,$2,$3)",
            (NpgsqlDbType.Date, from), (NpgsqlDbType.Date, to));
        await using var reader = await command.ExecuteReaderAsync(token);
        var lessons = new List<LessonRow>();
        while (await reader.ReadAsync(token)) { lessons.Add(ReadLesson(reader)); }
        return lessons;
    }

    public async Task<IReadOnlyList<LessonAssignment>> AssignmentsAsync(string code, DateOnly? from, DateOnly? to,
        CancellationToken token)
    {
        await using var command = Command("SELECT * FROM app_api.list_assignment_details($1,$2,$3,$4)",
            (NpgsqlDbType.Text, code), (NpgsqlDbType.Date, from), (NpgsqlDbType.Date, to));
        await using var reader = await command.ExecuteReaderAsync(token);
        var assignments = new List<LessonAssignment>();
        while (await reader.ReadAsync(token))
        {
            assignments.Add(new LessonAssignment(ReadLesson(reader), reader.GetInt32(16), reader.GetString(17)));
        }
        return assignments;
    }

    private static LessonRow ReadLesson(NpgsqlDataReader reader) =>
        new(reader.GetInt32(0), reader.GetInt64(1), reader.GetFieldValue<DateOnly>(2),
            reader.GetFieldValue<TimeOnly>(3), reader.GetFieldValue<TimeOnly>(4), reader.GetString(5),
            reader.GetInt32(6), reader.GetString(7), reader.GetInt32(8), reader.GetString(9),
            reader.GetFieldValue<int[]>(10), reader.GetString(11), reader.GetFieldValue<int[]>(12),
            reader.GetString(13), reader.GetBoolean(14), reader.GetFieldValue<int[]>(15));

    public async Task<IReadOnlyList<LessonOption>> OptionsAsync(CancellationToken token)
    {
        await using var command = Command("SELECT * FROM app_api.lesson_part_options($1)");
        await using var reader = await command.ExecuteReaderAsync(token);
        var options = new List<LessonOption>();
        while (await reader.ReadAsync(token))
        {
            options.Add(new LessonOption(reader.GetString(0), reader.GetString(1), reader.GetString(2)));
        }
        return options;
    }

    public async Task<int> SaveAsync(LessonRow? existing, LessonValues values, CancellationToken token)
    {
        await using var command = Command("""
            SELECT lesson_id FROM app_api.save_lesson_parts($1,$2,$3,$4,$5,$6,$7::text::public."вид_занятия",$8,$9,$10,$11,$12)
            """,
            (NpgsqlDbType.Integer, existing?.Id), (NpgsqlDbType.Bigint, existing?.Revision),
            (NpgsqlDbType.Date, values.Day), (NpgsqlDbType.Time, values.Start), (NpgsqlDbType.Time, values.End),
            (NpgsqlDbType.Text, values.Kind), (NpgsqlDbType.Integer, values.RoomId), (NpgsqlDbType.Integer, values.DisciplineId),
            (NpgsqlDbType.Array | NpgsqlDbType.Integer, values.GroupIds), (NpgsqlDbType.Array | NpgsqlDbType.Integer, values.TeacherIds),
            (NpgsqlDbType.Array | NpgsqlDbType.Integer, values.GroupParts));
        return (int)(await ExecuteAsync(command, token))!;
    }

    public async Task DeleteAsync(LessonRow existing, CancellationToken token)
    {
        await using var command = Command("SELECT app_api.delete_lesson($1,$2,$3)",
            (NpgsqlDbType.Integer, existing.Id), (NpgsqlDbType.Bigint, existing.Revision));
        await ExecuteAsync(command, token);
    }

    public async Task<IReadOnlyList<ScheduleTerm>> TermsAsync(CancellationToken token)
    {
        await using var command = Command("SELECT * FROM app_api.list_schedule_terms($1)");
        await using var reader = await command.ExecuteReaderAsync(token);
        var terms = new List<ScheduleTerm>();
        while (await reader.ReadAsync(token))
        {
            terms.Add(new ScheduleTerm(reader.GetInt32(0), reader.GetInt32(1), reader.GetFieldValue<DateOnly>(2),
                reader.GetFieldValue<DateOnly>(3).AddDays(-1)));
        }
        return terms;
    }

    public async Task SaveTermAsync(ScheduleTerm? existing, ScheduleTerm term, CancellationToken token)
    {
        await using var command = Command("SELECT app_api.save_schedule_term($1,$2,$3,$4,$5,$6,$7)",
            (NpgsqlDbType.Integer, term.Cohort), (NpgsqlDbType.Integer, term.Semester),
            (NpgsqlDbType.Date, term.Start), (NpgsqlDbType.Date, term.End.AddDays(1)),
            (NpgsqlDbType.Date, existing?.Start), (NpgsqlDbType.Date, existing?.End.AddDays(1)));
        await ExecuteAsync(command, token);
    }

    public async Task<IReadOnlyList<ClosedDay>> ClosedDaysAsync(CancellationToken token)
    {
        await using var command = Command("SELECT * FROM app_api.list_closed_days($1)");
        await using var reader = await command.ExecuteReaderAsync(token);
        var days = new List<ClosedDay>();
        while (await reader.ReadAsync(token))
        {
            days.Add(new ClosedDay(reader.GetFieldValue<DateOnly>(0), reader.GetString(1)));
        }
        return days;
    }

    public async Task ChangeClosedDayAsync(DateOnly day, string? reason, string? originalReason, CancellationToken token)
    {
        await using var command = Command("SELECT app_api.change_closed_day($1,$2,$3,$4)",
            (NpgsqlDbType.Date, day), (NpgsqlDbType.Text, reason), (NpgsqlDbType.Text, originalReason));
        await ExecuteAsync(command, token);
    }

    private NpgsqlCommand Command(string sql, params (NpgsqlDbType Type, object? Value)[] parameters)
    {
        var command = dataSource.CreateCommand(sql);
        command.Parameters.AddWithValue(NpgsqlDbType.Text, session.Token);
        foreach (var (type, value) in parameters) { command.Parameters.AddWithValue(type, value ?? DBNull.Value); }
        return command;
    }

    private async Task<object?> ExecuteAsync(NpgsqlCommand command, CancellationToken token)
    {
        try { return await command.ExecuteScalarAsync(token); }
        catch (PostgresException problem)
        {
            await PostgresAuditCatalog.RecordFailureAsync(dataSource, session, "schedule.lessons", problem, token);
            var message = problem.SqlState switch
            {
                "23P01" when problem.MessageText.StartsWith("The term", StringComparison.Ordinal) =>
                    "Этот период пересекается с другим семестром того же года набора.",
                "23P01" => "Аудитория, группа или преподаватель заняты в это время.",
                "23514" when problem.ConstraintName == "term_has_lessons" => "В новый период перестанут попадать уже назначенные занятия.",
                "23514" when problem.ConstraintName == "closed_day_has_lessons" => "На эту дату уже назначены занятия. Сначала перенесите их.",
                "23514" when problem.ConstraintName == "laboratory_assignments" =>
                    "Для лабораторной выберите подгруппу с одним преподавателем или целую группу с двумя.",
                "23514" when problem.ConstraintName == "subgroup_laboratory_only" => "Подгруппы используются на лабораторных работах.",
                "23514" when problem.ConstraintName == "subgroup_minimum_size" => "Для подгрупп в группе должно быть хотя бы два студента.",
                "23514" when problem.MessageText.StartsWith("No matching curriculum", StringComparison.Ordinal) =>
                    "Проверьте учебный период и наличие этой дисциплины и вида занятия в плане каждой группы.",
                "23514" when problem.MessageText.StartsWith("Room capacity", StringComparison.Ordinal) =>
                    "В аудитории не хватает мест для выбранных групп.",
                "23514" when problem.MessageText.StartsWith("Duration", StringComparison.Ordinal) =>
                    "Лекция и семинар длятся 95 минут. Лабораторная занимает 190 минут.",
                "23514" when problem.MessageText.Contains("six pairs", StringComparison.Ordinal) =>
                    "У группы или преподавателя будет больше шести пар за день.",
                "23514" when problem.MessageText.StartsWith("A lecture stream", StringComparison.Ordinal) =>
                    "Для потока лекций выберите группы одного факультета.",
                "23514" when problem.MessageText.Contains("date is closed", StringComparison.Ordinal) =>
                    "В учебном календаре эта дата закрыта.",
                "40001" or "P0002" => "Запись изменилась. Закройте форму и обновите список.",
                "23503" => "Одно из выбранных значений недоступно. Откройте форму заново.",
                "42501" => "Недостаточно прав для этой операции или выбранной группы.",
                "28000" => "Сеанс завершён. Выйдите и войдите снова.",
                "22023" or "22P02" or "23514" => "Проверьте дату, время и остальные поля.",
                _ => "Не удалось выполнить операцию. Обновите список, чтобы проверить результат."
            };
            throw new ScheduleOperationException(message, problem);
        }
    }
}

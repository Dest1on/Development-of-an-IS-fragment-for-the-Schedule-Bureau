using System.Globalization;
using Npgsql;
using NpgsqlTypes;
using ScheduleBureau.Contracts;

namespace ScheduleBureau.Data;

internal sealed class PostgresDocumentCatalog(NpgsqlDataSource dataSource, ApplicationSession session, string code)
    : IDocumentCatalog
{
    private const int PreviewLimit = 2000;
    private static readonly string[] ScheduleColumns =
        ["Дата", "Начало", "Конец", "Дисциплина", "Вид занятия", "Аудитория", "Группы", "Преподаватели"];

    public async Task<IReadOnlyList<DocumentTarget>> TargetsAsync(CancellationToken token)
    {
        await using var command = dataSource.CreateCommand("SELECT * FROM app_api.document_targets($1,$2)");
        BindSession(command, includeCode: true);
        try
        {
            await using var reader = await command.ExecuteReaderAsync(token);
            var targets = new List<DocumentTarget>();
            while (await reader.ReadAsync(token))
            {
                targets.Add(new DocumentTarget(reader.GetInt32(0), reader.GetString(1)));
            }
            return targets;
        }
        catch (PostgresException problem) { throw Explain(problem); }
    }

    public async Task<DocumentResult> PreviewAsync(int targetId, DateOnly? from, DateOnly? to, CancellationToken token)
    {
        await using var command = dataSource.CreateCommand("SELECT * FROM app_api.document_schedule($1,$2,$3,$4,$5) LIMIT 2001");
        BindSession(command, includeCode: true);
        command.Parameters.AddWithValue(NpgsqlDbType.Integer, targetId);
        command.Parameters.AddWithValue(NpgsqlDbType.Date, (object?)from ?? DBNull.Value);
        command.Parameters.AddWithValue(NpgsqlDbType.Date, (object?)to ?? DBNull.Value);
        return await ReadResultAsync(command, ScheduleColumns, token);
    }

    public async Task<IReadOnlyList<DocumentPeriod>> PeriodsAsync(int targetId, CancellationToken token)
    {
        await using var command = dataSource.CreateCommand("SELECT * FROM app_api.document_periods($1,$2,$3)");
        BindSession(command, includeCode: true);
        command.Parameters.AddWithValue(NpgsqlDbType.Integer, targetId);
        try
        {
            await using var reader = await command.ExecuteReaderAsync(token);
            var periods = new List<DocumentPeriod>();
            while (await reader.ReadAsync(token))
            {
                periods.Add(new DocumentPeriod(reader.GetString(0), reader.GetString(1),
                    reader.GetFieldValue<DateOnly>(2), reader.GetFieldValue<DateOnly>(3)));
            }
            return periods;
        }
        catch (PostgresException problem) { throw Explain(problem); }
    }

    public async Task<DocumentResult> QueryAsync(string sql, CancellationToken token)
    {
        if (code != "documents.sql") { throw new DocumentOperationException("Откройте раздел «SQL-запрос»."); }
        var prepared = ReportSelect.Parse(sql);
        await using var connection = await dataSource.OpenConnectionAsync(token);
        await using var transaction = await connection.BeginTransactionAsync(token);
        await using (var settings = new NpgsqlCommand("""
            SET TRANSACTION READ ONLY;
            SET LOCAL statement_timeout = '5s';
            SET LOCAL search_path = pg_catalog,pg_temp
            """, connection, transaction))
        {
            await settings.ExecuteNonQueryAsync(token);
        }
        await using var command = new NpgsqlCommand($"""
            WITH "расписание" AS MATERIALIZED (SELECT * FROM app_api.document_sql_rows($1))
            SELECT * FROM ({prepared.Sql}) AS report LIMIT 2001
            """, connection, transaction);
        BindSession(command, includeCode: false);
        foreach (var (type, value) in prepared.Parameters) { command.Parameters.AddWithValue(type, value); }
        var result = await ReadResultAsync(command, null, token);
        await transaction.CommitAsync(token);
        return result;
    }

    public async Task AuthorizeExportAsync(CancellationToken token)
    {
        await using var command = dataSource.CreateCommand("SELECT app_api.authorize_document_export($1,$2)");
        BindSession(command, includeCode: true);
        try { await command.ExecuteNonQueryAsync(token); }
        catch (PostgresException problem)
        {
            await PostgresAuditCatalog.RecordFailureAsync(dataSource, session, code, problem, token);
            throw Explain(problem);
        }
    }

    private void BindSession(NpgsqlCommand command, bool includeCode)
    {
        command.Parameters.AddWithValue(NpgsqlDbType.Text, session.Token);
        if (includeCode) { command.Parameters.AddWithValue(NpgsqlDbType.Text, code); }
    }

    private async Task<DocumentResult> ReadResultAsync(NpgsqlCommand command,
        IReadOnlyList<string>? headings, CancellationToken token)
    {
        try
        {
            await using var reader = await command.ExecuteReaderAsync(token);
            var columns = headings ?? Enumerable.Range(0, reader.FieldCount).Select(reader.GetName).ToArray();
            var rows = new List<string[]>();
            var sortKeys = new List<object[]>();
            while (rows.Count < PreviewLimit && await reader.ReadAsync(token))
            {
                var values = new object[reader.FieldCount];
                reader.GetValues(values);
                rows.Add(Array.ConvertAll(values, Format));
                sortKeys.Add(values);
            }
            var truncated = rows.Count == PreviewLimit && await reader.ReadAsync(token);
            return new DocumentResult(columns, rows, truncated) { SortKeys = sortKeys };
        }
        catch (PostgresException problem)
        {
            await PostgresAuditCatalog.RecordFailureAsync(dataSource, session, code, problem, token);
            throw Explain(problem);
        }
    }

    private static string Format(object value) => value switch
    {
        DBNull => "",
        DateOnly day => day.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture),
        DateTime day => day.ToString("dd.MM.yyyy HH:mm", CultureInfo.InvariantCulture),
        TimeOnly time => time.ToString("HH:mm", CultureInfo.InvariantCulture),
        TimeSpan time => time.ToString(@"hh\:mm", CultureInfo.InvariantCulture),
        _ => Convert.ToString(value, CultureInfo.CurrentCulture) ?? ""
    };

    private static DocumentOperationException Explain(PostgresException problem) => new(problem.SqlState switch
    {
        "28000" => "Сеанс завершён. Выйдите и войдите снова.",
        "42501" => "У вашей роли нет доступа к выбранному отчёту или действию.",
        "57014" => "Запрос работал слишком долго. Уточните фильтр и повторите.",
        "22023" => "Проверьте даты и параметры отчёта.",
        "42601" or "42803" or "42883" or "42703" or "42P18" or "22P02" or "22007" or "22008" =>
            "Проверьте синтаксис SELECT, условия и типы значений.",
        _ => "Не удалось получить данные. Проверьте подключение и запрос."
    }, problem);
}

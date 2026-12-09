using Npgsql;
using NpgsqlTypes;
using ScheduleBureau.Contracts;

namespace ScheduleBureau.Data;

internal sealed class PostgresAuditCatalog(NpgsqlDataSource dataSource, ApplicationSession session) : IAuditCatalog
{
    public async Task<IReadOnlyList<AuditEvent>> ListAsync(DateOnly from, DateOnly to, CancellationToken token)
    {
        await using var command = dataSource.CreateCommand("SELECT * FROM app_api.list_audit($1,$2,$3)");
        command.Parameters.AddWithValue(NpgsqlDbType.Text, session.Token);
        command.Parameters.AddWithValue(NpgsqlDbType.TimestampTz, LocalMidnightUtc(from));
        command.Parameters.AddWithValue(NpgsqlDbType.TimestampTz, LocalMidnightUtc(to.AddDays(1)));
        await using var reader = await command.ExecuteReaderAsync(token);
        var events = new List<AuditEvent>();
        while (await reader.ReadAsync(token))
        {
            events.Add(new AuditEvent(reader.GetDateTime(0), OptionalText(reader, 1), reader.GetString(2),
                reader.GetString(3), OptionalText(reader, 4), reader.GetString(5), OptionalText(reader, 6)));
        }
        return events;
    }

    // A failed command has rolled back. Record only its category and SQLSTATE in a new command.
    internal static async Task RecordFailureAsync(NpgsqlDataSource source, ApplicationSession session,
        string menu, PostgresException problem, CancellationToken token)
    {
        if (token.IsCancellationRequested) { return; }
        try
        {
            await using var command = source.CreateCommand("SELECT app_api.record_failed_operation($1,$2,$3)");
            command.CommandTimeout = 2;
            command.Parameters.AddWithValue(NpgsqlDbType.Text, session.Token);
            command.Parameters.AddWithValue(NpgsqlDbType.Text, menu);
            command.Parameters.AddWithValue(NpgsqlDbType.Text, problem.SqlState);
            await command.ExecuteNonQueryAsync(token);
        }
        catch (NpgsqlException) { }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
    }

    private static DateTime LocalMidnightUtc(DateOnly day) => day.ToDateTime(TimeOnly.MinValue, DateTimeKind.Local).ToUniversalTime();
    private static string? OptionalText(NpgsqlDataReader reader, int index) => reader.IsDBNull(index) ? null : reader.GetString(index);
}

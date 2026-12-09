using Npgsql;
using NpgsqlTypes;
using ScheduleBureau.Contracts;

namespace ScheduleBureau.Data;

internal sealed class PostgresAnalyticsCatalog(NpgsqlDataSource dataSource, ApplicationSession session) : IAnalyticsCatalog
{
    public async Task<AnalyticsSnapshot> LoadAsync(DateOnly from, DateOnly to, int? facultyId,
        CancellationToken cancellationToken)
    {
        await using var command = Command("SELECT * FROM app_api.schedule_analytics($1,$2,$3,$4)", from, to, facultyId);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var weeks = new List<AnalyticsPoint>();
        var kinds = new List<AnalyticsPoint>();
        var rooms = new List<AnalyticsPoint>();
        while (await reader.ReadAsync(cancellationToken))
        {
            var destination = reader.GetString(0) switch
            {
                "weeks" => weeks,
                "kinds" => kinds,
                "rooms" => rooms,
                _ => throw new InvalidOperationException("Unknown analytics series.")
            };
            var key = reader.FieldCount > 3 ? reader.GetString(3) : null;
            destination.Add(new AnalyticsPoint(reader.GetString(1), (double)reader.GetDecimal(2), key));
        }
        return new AnalyticsSnapshot(weeks, kinds, rooms);
    }

    public async Task<IReadOnlyList<AnalyticsLesson>> DetailsAsync(DateOnly from, DateOnly to, int? facultyId,
        AnalyticsSeries series, string key, CancellationToken cancellationToken)
    {
        await using var command = Command("SELECT * FROM app_api.analytics_details($1,$2,$3,$4,$5,$6)", from, to, facultyId);
        command.Parameters.AddWithValue(NpgsqlDbType.Text, series.ToString().ToLowerInvariant());
        command.Parameters.AddWithValue(NpgsqlDbType.Text, key);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var lessons = new List<AnalyticsLesson>();
        while (await reader.ReadAsync(cancellationToken))
        {
            lessons.Add(new AnalyticsLesson(reader.GetFieldValue<DateOnly>(0), reader.GetFieldValue<TimeOnly>(1),
                reader.GetFieldValue<TimeOnly>(2), reader.GetString(3), reader.GetString(4), reader.GetString(5)));
        }
        return lessons;
    }

    private NpgsqlCommand Command(string sql, DateOnly from, DateOnly to, int? facultyId)
    {
        var command = dataSource.CreateCommand(sql);
        command.Parameters.AddWithValue(NpgsqlDbType.Text, session.Token);
        command.Parameters.AddWithValue(NpgsqlDbType.Date, from);
        command.Parameters.AddWithValue(NpgsqlDbType.Date, to);
        command.Parameters.AddWithValue(NpgsqlDbType.Integer, (object?)facultyId ?? DBNull.Value);
        return command;
    }
}

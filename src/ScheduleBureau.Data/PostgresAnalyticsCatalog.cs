using Npgsql;
using NpgsqlTypes;
using ScheduleBureau.Contracts;

namespace ScheduleBureau.Data;

internal sealed class PostgresAnalyticsCatalog(NpgsqlDataSource dataSource, ApplicationSession session) : IAnalyticsCatalog
{
    public async Task<AnalyticsSnapshot> LoadAsync(DateOnly from, DateOnly to, int? facultyId,
        CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand("SELECT * FROM app_api.schedule_analytics($1,$2,$3,$4)");
        command.Parameters.AddWithValue(NpgsqlDbType.Text, session.Token);
        command.Parameters.AddWithValue(NpgsqlDbType.Date, from);
        command.Parameters.AddWithValue(NpgsqlDbType.Date, to);
        command.Parameters.AddWithValue(NpgsqlDbType.Integer, (object?)facultyId ?? DBNull.Value);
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
            destination.Add(new AnalyticsPoint(reader.GetString(1), (double)reader.GetDecimal(2)));
        }
        return new AnalyticsSnapshot(weeks, kinds, rooms);
    }
}

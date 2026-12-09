using System.Text.Json;
using Npgsql;
using NpgsqlTypes;
using ScheduleBureau.Contracts;

namespace ScheduleBureau.Data;

internal sealed class PostgresResourceCatalog(
    NpgsqlDataSource dataSource, ApplicationSession session, string code) : IDirectoryCatalog
{
    public async Task<IReadOnlyList<DirectoryRow>> ListAsync(CancellationToken cancellationToken)
    {
        await using var command = CreateCommand("SELECT * FROM app_api.list_reference($1,$2)");
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var rows = new List<DirectoryRow>();
        while (await reader.ReadAsync(cancellationToken))
        {
            rows.Add(new DirectoryRow(reader.GetInt32(0),
                JsonSerializer.Deserialize<Dictionary<string, string?>>(reader.GetString(1))!,
                JsonSerializer.Deserialize<Dictionary<string, string?>>(reader.GetString(2))!));
        }
        return rows;
    }

    public async Task<IReadOnlyDictionary<string, List<DirectoryOption>>> OptionsAsync(CancellationToken cancellationToken)
    {
        await using var command = CreateCommand("SELECT * FROM app_api.reference_options($1,$2)");
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var options = new Dictionary<string, List<DirectoryOption>>();
        while (await reader.ReadAsync(cancellationToken))
        {
            var field = reader.GetString(0);
            if (!options.TryGetValue(field, out var choices)) { options.Add(field, choices = []); }
            choices.Add(new DirectoryOption(reader.GetString(1), reader.GetString(2)));
        }
        return options;
    }

    public Task<int> SaveAsync(DirectoryRow? existing, IReadOnlyDictionary<string, string?> values,
        CancellationToken cancellationToken) => ChangeAsync(existing is null ? "W" : "E", existing, values, cancellationToken);

    public async Task DeleteAsync(DirectoryRow existing, CancellationToken cancellationToken) =>
        await ChangeAsync("D", existing, null, cancellationToken);

    private async Task<int> ChangeAsync(string action, DirectoryRow? existing, IReadOnlyDictionary<string, string?>? values,
        CancellationToken cancellationToken)
    {
        await using var command = CreateCommand("SELECT app_api.change_reference($1,$2,$3,$4,$5,$6)");
        command.Parameters.AddWithValue(NpgsqlDbType.Text, action);
        command.Parameters.AddWithValue(NpgsqlDbType.Integer, (object?)existing?.Id ?? DBNull.Value);
        command.Parameters.AddWithValue(NpgsqlDbType.Jsonb, existing is null ? DBNull.Value : JsonSerializer.Serialize(existing.Values));
        command.Parameters.AddWithValue(NpgsqlDbType.Jsonb, values is null ? DBNull.Value : JsonSerializer.Serialize(values));
        return (int)(await ReferenceCommands.ExecuteAsync(command, dataSource, session, code, cancellationToken))!;
    }

    private NpgsqlCommand CreateCommand(string sql)
    {
        var command = dataSource.CreateCommand(sql);
        command.Parameters.AddWithValue(NpgsqlDbType.Text, session.Token);
        command.Parameters.AddWithValue(NpgsqlDbType.Text, code);
        return command;
    }
}

using System.Globalization;
using Npgsql;
using NpgsqlTypes;
using ScheduleBureau.Contracts;

namespace ScheduleBureau.Data;

internal sealed class PostgresDirectoryCatalog(
    NpgsqlDataSource dataSource, ApplicationSession session, string directoryCode) : IDirectoryCatalog
{
    private const string FacultyField = "Код факультета";

    public async Task<IReadOnlyList<DirectoryRow>> ListAsync(CancellationToken cancellationToken)
    {
        await using var command = CreateCommand("SELECT * FROM app_api.list_directory($1,$2)");
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var rows = new List<DirectoryRow>();
        while (await reader.ReadAsync(cancellationToken))
        {
            var values = new Dictionary<string, string?>
            {
                ["Название"] = reader.GetString(1),
                [FacultyField] = reader.GetInt32(3).ToString(CultureInfo.InvariantCulture)
            };
            if (directoryCode == "specialties") { values["Шифр"] = reader.GetString(2); }
            rows.Add(new DirectoryRow(reader.GetInt32(0), values,
                new Dictionary<string, string?> { [FacultyField] = reader.GetString(4) }));
        }
        return rows;
    }

    public async Task<IReadOnlyDictionary<string, List<DirectoryOption>>> OptionsAsync(CancellationToken cancellationToken)
    {
        var faculties = await new PostgresFacultyCatalog(dataSource, session)
            .ListAsync("", FacultySort.NameAscending, cancellationToken);
        return new Dictionary<string, List<DirectoryOption>>
        {
            [FacultyField] = faculties.Select(row => new DirectoryOption(
                row.Id.ToString(CultureInfo.InvariantCulture), row.Name)).ToList()
        };
    }

    public async Task<int> SaveAsync(DirectoryRow? existing, IReadOnlyDictionary<string, string?> values,
        CancellationToken cancellationToken)
    {
        await using var command = CreateCommand("SELECT app_api.save_directory($1,$2,$3,$4,$5,$6,$7,$8,$9)");
        AddOriginalValues(command, existing);
        command.Parameters.AddWithValue(NpgsqlDbType.Text, values["Название"]!);
        command.Parameters.AddWithValue(NpgsqlDbType.Text, (object?)values.GetValueOrDefault("Шифр") ?? DBNull.Value);
        command.Parameters.AddWithValue(NpgsqlDbType.Integer, int.Parse(values[FacultyField]!, CultureInfo.InvariantCulture));
        return (int)(await ReferenceCommands.ExecuteAsync(command, dataSource, session, directoryCode, cancellationToken))!;
    }

    public async Task DeleteAsync(DirectoryRow existing, CancellationToken cancellationToken)
    {
        await using var command = CreateCommand("SELECT app_api.delete_directory($1,$2,$3,$4,$5,$6)");
        AddOriginalValues(command, existing);
        await ReferenceCommands.ExecuteAsync(command, dataSource, session, directoryCode, cancellationToken);
    }

    private NpgsqlCommand CreateCommand(string sql)
    {
        var command = dataSource.CreateCommand(sql);
        command.Parameters.AddWithValue(NpgsqlDbType.Text, session.Token);
        command.Parameters.AddWithValue(NpgsqlDbType.Text, directoryCode);
        return command;
    }

    private static void AddOriginalValues(NpgsqlCommand command, DirectoryRow? existing)
    {
        command.Parameters.AddWithValue(NpgsqlDbType.Integer, (object?)existing?.Id ?? DBNull.Value);
        command.Parameters.AddWithValue(NpgsqlDbType.Text, (object?)existing?.Values["Название"] ?? DBNull.Value);
        command.Parameters.AddWithValue(NpgsqlDbType.Text, (object?)existing?.Values.GetValueOrDefault("Шифр") ?? DBNull.Value);
        command.Parameters.AddWithValue(NpgsqlDbType.Integer, existing is null ? DBNull.Value
            : int.Parse(existing.Values[FacultyField]!, CultureInfo.InvariantCulture));
    }
}

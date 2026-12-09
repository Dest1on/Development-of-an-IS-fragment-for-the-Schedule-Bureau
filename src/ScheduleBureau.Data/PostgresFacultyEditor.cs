using Npgsql;
using NpgsqlTypes;
using ScheduleBureau.Contracts;

namespace ScheduleBureau.Data;

internal sealed class PostgresFacultyEditor(NpgsqlDataSource dataSource, ApplicationSession session) : IFacultyEditor
{
    public async Task<int> SaveAsync(FacultyRow? existing, string name, CancellationToken cancellationToken)
    {
        await using var command = CreateCommand("SELECT app_api.save_faculty($1,$2,$3,$4)", existing);
        command.Parameters.AddWithValue(NpgsqlDbType.Text, name);
        return (int)(await ReferenceCommands.ExecuteAsync(command, dataSource, session, "reference.faculties", cancellationToken))!;
    }

    public async Task DeleteAsync(FacultyRow existing, CancellationToken cancellationToken)
    {
        await using var command = CreateCommand("SELECT app_api.delete_faculty($1,$2,$3)", existing);
        await ReferenceCommands.ExecuteAsync(command, dataSource, session, "reference.faculties", cancellationToken);
    }

    private NpgsqlCommand CreateCommand(string sql, FacultyRow? existing)
    {
        var command = dataSource.CreateCommand(sql);
        command.Parameters.AddWithValue(NpgsqlDbType.Text, session.Token);
        command.Parameters.AddWithValue(NpgsqlDbType.Integer, (object?)existing?.Id ?? DBNull.Value);
        command.Parameters.AddWithValue(NpgsqlDbType.Text, (object?)existing?.Name ?? DBNull.Value);
        return command;
    }

}

using Npgsql;
using NpgsqlTypes;
using ScheduleBureau.Contracts;

namespace ScheduleBureau.Data;

public sealed class PostgresFacultyCatalog : IFacultyCatalog
{
    private readonly NpgsqlDataSource dataSource;
    private readonly ApplicationSession? session;

    internal PostgresFacultyCatalog(NpgsqlDataSource dataSource, ApplicationSession session)
    {
        this.dataSource = dataSource;
        this.session = session;
    }

#if SCHEDULEBUREAU_DIAGNOSTICS
    public PostgresFacultyCatalog(NpgsqlDataSource dataSource) => this.dataSource = dataSource;
#endif

    public async Task<IReadOnlyList<FacultyRow>> ListAsync(
        string search, FacultySort sort, CancellationToken cancellationToken)
    {
        var order = sort switch
        {
            FacultySort.NameAscending => "lower(name), id",
            FacultySort.NameDescending => "lower(name) DESC, id DESC",
            FacultySort.IdAscending => "id",
            FacultySort.IdDescending => "id DESC",
            _ => throw new ArgumentOutOfRangeException(nameof(sort))
        };

        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        await using (var readOnly = new NpgsqlCommand("SET TRANSACTION READ ONLY", connection, transaction))
        {
            await readOnly.ExecuteNonQueryAsync(cancellationToken);
        }

        var operation = "app_api.list_faculties($2)";
#if SCHEDULEBUREAU_DIAGNOSTICS
        if (session is null) { operation = "app_api.list_faculties()"; }
#endif
        var sql = $"""
            SELECT id, name
            FROM {operation}
            WHERE $1 = '' OR strpos(lower(name), lower($1)) > 0 OR strpos(id::text, $1) > 0
            ORDER BY
            """ + " " + order;
        await using var command = new NpgsqlCommand(sql, connection, transaction);
        command.Parameters.Add(new NpgsqlParameter<string> { NpgsqlDbType = NpgsqlDbType.Text, TypedValue = search.Trim() });
        if (session is not null)
        {
            command.Parameters.Add(new NpgsqlParameter<string> { NpgsqlDbType = NpgsqlDbType.Text, TypedValue = session.Token });
        }

        var rows = new List<FacultyRow>();
        await using (var reader = await command.ExecuteReaderAsync(cancellationToken))
        {
            while (await reader.ReadAsync(cancellationToken))
            {
                rows.Add(new FacultyRow(reader.GetInt32(0), reader.GetString(1)));
            }
        }

        await transaction.CommitAsync(cancellationToken);
        return rows;
    }
}

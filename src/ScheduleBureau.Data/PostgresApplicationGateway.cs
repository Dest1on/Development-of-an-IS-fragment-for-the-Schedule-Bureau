using Npgsql;
using NpgsqlTypes;
using ScheduleBureau.Contracts;

namespace ScheduleBureau.Data;

public sealed class ApplicationSession
{
    internal ApplicationSession(string token, string login, string displayName, string roleCode,
        string roleLabel, int? facultyId, bool mustChangePassword)
    {
        Token = token;
        Login = login;
        DisplayName = displayName;
        RoleCode = roleCode;
        RoleLabel = roleLabel;
        FacultyId = facultyId;
        MustChangePassword = mustChangePassword;
    }

    internal string Token { get; }
    public string Login { get; }
    public string DisplayName { get; }
    public string RoleCode { get; }
    public string RoleLabel { get; }
    public int? FacultyId { get; }
    public bool MustChangePassword { get; }
}

public sealed record MenuItemAccess(int Id, int? ParentId, string Code, string Caption, int SortOrder,
    string TargetKind, string? ModuleDll, string? EntryPoint, bool IsImplemented,
    bool CanRead, bool CanCreate, bool CanEdit, bool CanDelete);

public enum PasswordChangeResult { Changed, InvalidOld, InvalidNew }

public sealed class PostgresApplicationGateway : IAsyncDisposable
{
    private readonly NpgsqlDataSource source;

    public PostgresApplicationGateway(string connectionPassword)
    {
        var settings = new NpgsqlConnectionStringBuilder
        {
            Host = "127.0.0.1", Port = 5432, Database = "schedule_bureau_course_dev",
            Username = "schedule_bureau_client", Password = connectionPassword,
            ApplicationName = "ScheduleBureau", PersistSecurityInfo = false,
            IncludeErrorDetail = false, LogParameters = false, Timeout = 5, CommandTimeout = 15
        };
        source = NpgsqlDataSource.Create(settings.ConnectionString);
    }

    public async Task CheckConnectionAsync(CancellationToken cancellationToken)
    {
        await using var connection = await source.OpenConnectionAsync(cancellationToken);
    }

    public async Task<ApplicationSession?> SignInAsync(string login, string password, CancellationToken cancellationToken)
    {
        await using var command = Command("SELECT * FROM app_api.sign_in($1,$2)", login, password);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken))
        {
            return null;
        }

        return new ApplicationSession(reader.GetString(0), reader.GetString(1), reader.GetString(2),
            reader.GetString(3), reader.GetString(4), reader.IsDBNull(5) ? null : reader.GetInt32(5), reader.GetBoolean(6));
    }

    public async Task<IReadOnlyList<MenuItemAccess>> GetMenuAsync(ApplicationSession session, CancellationToken cancellationToken)
    {
        await using var command = Command("SELECT * FROM app_api.get_menu($1)", session.Token);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var rows = new List<MenuItemAccess>();
        while (await reader.ReadAsync(cancellationToken))
        {
            rows.Add(new MenuItemAccess(reader.GetInt32(0), reader.IsDBNull(1) ? null : reader.GetInt32(1),
                reader.GetString(2), reader.GetString(3), reader.GetInt32(4), reader.GetString(5),
                reader.IsDBNull(6) ? null : reader.GetString(6), reader.IsDBNull(7) ? null : reader.GetString(7),
                reader.GetBoolean(8), reader.GetBoolean(9), reader.GetBoolean(10), reader.GetBoolean(11), reader.GetBoolean(12)));
        }
        return rows;
    }

    public async Task<PasswordChangeResult> ChangePasswordAsync(ApplicationSession session, string oldPassword,
        string newPassword, CancellationToken cancellationToken)
    {
        await using var command = Command("SELECT app_api.change_password($1,$2,$3)", session.Token, oldPassword, newPassword);
        var result = await command.ExecuteScalarAsync(cancellationToken);
        return result switch
        {
            "changed" => PasswordChangeResult.Changed,
            "invalid_old" => PasswordChangeResult.InvalidOld,
            "invalid_new" => PasswordChangeResult.InvalidNew,
            _ => throw new InvalidOperationException("Unexpected password change result.")
        };
    }

    public async Task SignOutAsync(ApplicationSession session, CancellationToken cancellationToken)
    {
        await using var command = Command("SELECT app_api.sign_out($1)", session.Token);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    public IFacultyCatalog Faculties(ApplicationSession session) => new PostgresFacultyCatalog(source, session);

    public async Task<IFacultyEditor?> FacultyEditorAsync(ApplicationSession session, CancellationToken cancellationToken)
    {
        await using var command = source.CreateCommand("""
            SELECT COALESCE(pg_catalog.has_function_privilege(
                pg_catalog.to_regprocedure('app_api.save_faculty(text,integer,text,text)'), 'EXECUTE'), false)
                AND COALESCE(pg_catalog.has_function_privilege(
                pg_catalog.to_regprocedure('app_api.delete_faculty(text,integer,text)'), 'EXECUTE'), false)
            """);
        return await command.ExecuteScalarAsync(cancellationToken) is true
            ? new PostgresFacultyEditor(source, session)
            : null;
    }

    public IAnalyticsCatalog Analytics(ApplicationSession session) => new PostgresAnalyticsCatalog(source, session);
    public IAuditCatalog Audit(ApplicationSession session) => new PostgresAuditCatalog(source, session);
    public IScheduleCatalog Schedule(ApplicationSession session) => new PostgresScheduleCatalog(source, session);
    public IDocumentCatalog Documents(ApplicationSession session, string code) => new PostgresDocumentCatalog(source, session, code);
    public IDirectoryCatalog Directory(ApplicationSession session, string code) => code switch
    {
        "reference.departments" => new PostgresDirectoryCatalog(source, session, "departments"),
        "reference.specialties" => new PostgresDirectoryCatalog(source, session, "specialties"),
        _ => new PostgresResourceCatalog(source, session, code)
    };
    public ValueTask DisposeAsync() => source.DisposeAsync();

    private NpgsqlCommand Command(string sql, params string[] values)
    {
        var command = source.CreateCommand(sql);
        foreach (var value in values)
        {
            command.Parameters.Add(new NpgsqlParameter<string> { NpgsqlDbType = NpgsqlDbType.Text, TypedValue = value });
        }
        return command;
    }
}

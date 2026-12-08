using System.IO;
using System.Text.Json;
using Npgsql;
using ScheduleBureau.Contracts;
using ScheduleBureau.Data;

namespace ScheduleBureau.App.Diagnostics;

internal static class LocalDiagnostic
{
    private const string Database = "schedule_bureau_course_dev";
    private const string Login = "schedule_bureau_faculty_diag";
    private const string SecretVariable = "SCHEDULEBUREAU_LOCAL_DIAGNOSTIC_SECRET";

    public static async Task<int> RunAsync(string[] args)
    {
        var evidence = args is ["--verify-faculties", var file] ? file : null;
        var secret = Environment.GetEnvironmentVariable(SecretVariable);
        Environment.SetEnvironmentVariable(SecretVariable, null);
        if (string.IsNullOrEmpty(secret))
        {
            if (evidence is not null) { WriteEvidence(evidence, new { success = false, error = "MissingDiagnosticSecret" }); }
            else { MessageBox.Show("Запустите оболочку через скрипт локального чтения."); }
            return 2;
        }

        try
        {
            await using var dataSource = NpgsqlDataSource.Create(new NpgsqlConnectionStringBuilder
            {
                Host = "127.0.0.1",
                Port = 5432,
                Database = Database,
                Username = Login,
                Password = secret,
                PersistSecurityInfo = false,
                Options = "-c default_transaction_read_only=on",
                ApplicationName = "ScheduleBureau Faculty Diagnostics",
                Timeout = 5,
                CommandTimeout = 15
            }.ConnectionString);
            secret = null;
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            await VerifyReadOnlyRoleAsync(dataSource, timeout.Token);
            var catalog = new PostgresFacultyCatalog(dataSource);
            using var view = await ModuleLoader.LoadFaculties().CreateViewAsync(new(catalog), timeout.Token);
            if (evidence is not null)
            {
                await VerifyFacultyViewAsync(view, catalog, evidence, timeout.Token);
                return 0;
            }

            using var form = new Form
            {
                Text = "Факультеты · проверка чтения", ClientSize = new(960, 600), StartPosition = FormStartPosition.CenterScreen,
                BackColor = DesktopStyle.Canvas, Padding = new(24)
            };
            view.Dock = DockStyle.Fill;
            form.Controls.Add(view);
            form.ShowDialog();
            return 0;
        }
        catch (Exception exception)
        {
            if (evidence is not null)
            {
                WriteEvidence(evidence, new
                {
                    success = false,
                    error = exception.GetType().Name,
                    sqlState = (exception as PostgresException)?.SqlState
                });
            }
            else { MessageBox.Show("Не удалось открыть список факультетов. Проверьте пароль и рабочую БД."); }
            return 3;
        }
    }

    private static async Task VerifyReadOnlyRoleAsync(NpgsqlDataSource source, CancellationToken cancellationToken)
    {
        const string sql = """
            SELECT current_database() = 'schedule_bureau_course_dev'
              AND session_user = 'schedule_bureau_faculty_diag' AND current_user = session_user
              AND current_setting('transaction_read_only') = 'on'
              AND EXISTS (SELECT 1 FROM pg_catalog.pg_roles r WHERE r.rolname = current_user
                AND NOT (r.rolsuper OR r.rolcreatedb OR r.rolcreaterole OR r.rolreplication OR r.rolbypassrls))
              AND has_function_privilege(current_user, 'app_api.list_faculties()', 'EXECUTE')
              AND NOT EXISTS (
                SELECT 1 FROM pg_catalog.pg_proc p JOIN pg_catalog.pg_namespace n ON n.oid = p.pronamespace
                WHERE n.nspname = 'app_api' AND p.proname <> 'list_faculties'
                  AND has_function_privilege(current_user, p.oid, 'EXECUTE'))
              AND NOT EXISTS (
                SELECT 1 FROM pg_catalog.pg_class c JOIN pg_catalog.pg_namespace n ON n.oid = c.relnamespace
                WHERE n.nspname IN ('public', 'app', 'app_api') AND c.relkind IN ('r','p','v','m','f')
                  AND (has_table_privilege(current_user, c.oid, 'INSERT,UPDATE,DELETE,TRUNCATE')
                    OR has_any_column_privilege(current_user, c.oid, 'INSERT,UPDATE')))
              AND NOT EXISTS (
                SELECT 1 FROM pg_catalog.pg_namespace n WHERE n.nspname IN ('public', 'app', 'app_api')
                  AND has_schema_privilege(current_user, n.oid, 'CREATE'))
            """;
        await using var command = source.CreateCommand(sql);
        if (await command.ExecuteScalarAsync(cancellationToken) is not true)
        {
            throw new InvalidOperationException("The diagnostic connection does not meet its read-only policy.");
        }
    }

    private static async Task VerifyFacultyViewAsync(
        Control view, IFacultyCatalog catalog, string evidence, CancellationToken cancellationToken)
    {
        if (typeof(Program).Assembly.GetReferencedAssemblies().Any(a => a.Name == ModuleLoader.FacultyAssemblyName))
        {
            throw new InvalidOperationException("The host has a static reference to the functional module.");
        }

        if (view.GetType().Assembly.GetName().Name != ModuleLoader.FacultyAssemblyName
            || view.Controls.Find("FacultyGrid", true).SingleOrDefault() is not DataGridView
                { ReadOnly: true, DataSource: IEnumerable<FacultyRow> items })
        {
            throw new InvalidOperationException("The functional view could not be opened.");
        }

        var displayed = items.ToArray();
        var descending = await catalog.ListAsync("", FacultySort.NameDescending, cancellationToken);
        var ids = await catalog.ListAsync("", FacultySort.IdAscending, cancellationToken);
        var idsDescending = await catalog.ListAsync("", FacultySort.IdDescending, cancellationToken);
        if (displayed.Length < 2 || !displayed.SequenceEqual(descending.Reverse())
            || !ids.Select(row => row.Id).SequenceEqual(ids.Select(row => row.Id).Order())
            || !ids.SequenceEqual(idsDescending.Reverse()))
        {
            throw new InvalidOperationException("Faculty sorting verification failed.");
        }

        var sample = displayed[0];
        var matches = await catalog.ListAsync(sample.Name.ToUpperInvariant(), FacultySort.NameAscending, cancellationToken);
        var missing = await catalog.ListAsync("␟", FacultySort.NameAscending, cancellationToken);
        if (!matches.Any(row => row.Id == sample.Id) || matches.Count >= displayed.Length || missing.Count != 0)
        {
            throw new InvalidOperationException("Faculty filtering verification failed.");
        }

        WriteEvidence(evidence, new
        {
            success = true,
            database = Database,
            role = Login,
            readOnly = true,
            dynamicModule = true,
            noStaticReference = true,
            rows = displayed.Length,
            search = true,
            nameSort = true,
            idSort = true
        });
    }

    private static void WriteEvidence(string path, object content) =>
        File.WriteAllText(path, JsonSerializer.Serialize(content, new JsonSerializerOptions { WriteIndented = true }));

}

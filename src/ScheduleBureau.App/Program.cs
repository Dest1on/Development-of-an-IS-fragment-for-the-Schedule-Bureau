using Npgsql;
using ScheduleBureau.Data;
using ScheduleBureau.Contracts;

namespace ScheduleBureau.App;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        ApplicationConfiguration.Initialize();
        DesktopStyle.SetAppearance(AppearanceStore.Load());
#if SCHEDULEBUREAU_DIAGNOSTICS
        if (args is ["--verify-faculties", _] ||
            Environment.GetEnvironmentVariable("SCHEDULEBUREAU_LOCAL_DIAGNOSTIC_SECRET") is not null)
        {
            return DesktopLoop.Run(() => Diagnostics.LocalDiagnostic.RunAsync(args));
        }
#endif
        const string secretVariable = "SCHEDULEBUREAU_CLIENT_SECRET";
        var credential = Environment.GetEnvironmentVariable(secretVariable);
        Environment.SetEnvironmentVariable(secretVariable, null);
        if (string.IsNullOrEmpty(credential))
        {
            MessageBox.Show(DesktopText.Get("Запустите приложение через scripts/start-schedule-bureau.ps1."),
                DesktopText.Get("Бюро расписаний ВУЗа"), MessageBoxButtons.OK, MessageBoxIcon.Information);
            return 2;
        }

        return DesktopLoop.Run(async () =>
        {
            try
            {
                await using var gateway = new PostgresApplicationGateway(credential);
                credential = null;
                await gateway.CheckConnectionAsync(CancellationToken.None);
                await ApplicationWorkflow.RunAsync(gateway);
                return 0;
            }
            catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.InvalidPassword)
            {
                ShowError("PostgreSQL не принял пароль соединения schedule_bureau_client. Запустите приложение заново и проверьте пароль в PowerShell.");
                return 4;
            }
            catch (NpgsqlException)
            {
                ShowError("Не удалось подключиться к рабочей базе PostgreSQL. Проверьте, что сервер запущен и база доступна.");
                return 3;
            }
            catch (Exception)
            {
                ShowError("Приложение не смогло завершить операцию.");
                return 3;
            }
        });
    }

    private static void ShowError(string message) => MessageBox.Show(DesktopText.Get(message),
        DesktopText.Get("Бюро расписаний ВУЗа"), MessageBoxButtons.OK, MessageBoxIcon.Error);
}

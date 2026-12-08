using Npgsql;
using ScheduleBureau.Contracts;
using ScheduleBureau.Data;

namespace ScheduleBureau.App;

internal static class ApplicationWorkflow
{
    internal static async Task RunAsync(PostgresApplicationGateway gateway)
    {
        var notice = "";
        while (true)
        {
            var login = new LoginViewModel(gateway, notice);
            using var loginWindow = new LoginWindow(login);
            if (DesktopStyle.ShowDialog(loginWindow) != DialogResult.OK || login.Session is not { } session)
            {
                return;
            }

            var returnToLogin = false;
            try
            {
                WorkspaceWindow? window = null;
                using var model = new WorkspaceViewModel(gateway, session, login.Menu, () =>
                {
                    using var password = new PasswordWindow(new(gateway, session));
                    if (DesktopStyle.ShowDialog(password, window) == DialogResult.OK) { return PasswordDialogResult.Changed; }
                    return password.SessionEnded ? PasswordDialogResult.SessionEnded : PasswordDialogResult.Cancelled;
                });
                using var workspace = new WorkspaceWindow(model);
                window = workspace;
                DesktopStyle.ShowDialog(workspace);
                returnToLogin = model.ReturnToLogin;
                notice = model.LoginNotice;
            }
            finally
            {
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
                try
                {
                    await gateway.SignOutAsync(session, timeout.Token);
                }
                catch (Exception ex) when (ex is NpgsqlException or OperationCanceledException)
                {
                    notice = "Вы вышли из приложения. Сервер недоступен, отзыв сеанса не подтверждён.";
                }
            }
            if (!returnToLogin) { return; }
        }
    }
}

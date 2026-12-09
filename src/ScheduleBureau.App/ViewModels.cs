using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows.Input;
using Npgsql;
using ScheduleBureau.Contracts;
using ScheduleBureau.Data;

namespace ScheduleBureau.App;

internal abstract class ViewModel : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    protected void Set<T>(ref T field, T value, [CallerMemberName] string? propertyName = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) { return; }
        field = value;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }
}

internal sealed class LoginViewModel(PostgresApplicationGateway gateway, string initialStatus) : ViewModel
{
    private string login = "";
    private string status = initialStatus;
    private bool busy;
    public string Login { get => login; set => Set(ref login, value); }
    public string Status { get => status; private set => Set(ref status, value); }
    public bool IsBusy { get => busy; private set => Set(ref busy, value); }
    public ApplicationSession? Session { get; private set; }
    public IReadOnlyList<MenuItemAccess> Menu { get; private set; } = [];

    public async Task<bool> SubmitAsync(string password, CancellationToken cancellationToken)
    {
        if (IsBusy) { return false; }
        if (string.IsNullOrWhiteSpace(Login) || string.IsNullOrWhiteSpace(password))
        {
            Status = "Введите логин и пароль.";
            return false;
        }

        IsBusy = true;
        Status = "";
        ApplicationSession? candidate = null;
        try
        {
            candidate = await gateway.SignInAsync(Login, password, cancellationToken);
            if (candidate is null)
            {
                Status = "Вход недоступен. Проверьте логин и пароль.";
                return false;
            }
            Menu = await gateway.GetMenuAsync(candidate, cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            Session = candidate;
            return true;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return false;
        }
        catch (NpgsqlException)
        {
            Status = "Не удалось выполнить вход. Проверьте подключение к рабочей базе.";
            return false;
        }
        finally
        {
            if (candidate is not null && Session is null)
            {
                try { await gateway.SignOutAsync(candidate, CancellationToken.None); }
                catch (NpgsqlException) { }
            }
            IsBusy = false;
        }
    }
}

internal sealed class PasswordViewModel(PostgresApplicationGateway gateway, ApplicationSession session) : ViewModel
{
    private string status = "";
    private bool busy;
    public string Status { get => status; private set => Set(ref status, value); }
    public bool IsBusy { get => busy; private set => Set(ref busy, value); }
    public bool SessionEnded { get; private set; }

    public async Task<bool> SubmitAsync(string oldPassword, string newPassword, string confirmation, CancellationToken token)
    {
        if (IsBusy) { return false; }
        if (string.IsNullOrWhiteSpace(oldPassword) || string.IsNullOrWhiteSpace(newPassword))
        {
            Status = "Введите текущий и новый пароль.";
            return false;
        }
        if (newPassword != confirmation)
        {
            Status = "Подтверждение нового пароля не совпадает.";
            return false;
        }
        if (!ApplicationPassword.IsValid(newPassword))
        {
            Status = ApplicationPassword.Requirements;
            return false;
        }

        IsBusy = true;
        Status = "";
        try
        {
            var result = await gateway.ChangePasswordAsync(session, oldPassword, newPassword, token);
            Status = result switch
            {
                PasswordChangeResult.InvalidOld => "Текущий пароль не принят.",
                PasswordChangeResult.InvalidNew => ApplicationPassword.Requirements,
                _ => ""
            };
            return result == PasswordChangeResult.Changed;
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { return false; }
        catch (PostgresException ex) when (ex.SqlState == "28000")
        {
            SessionEnded = true;
            return false;
        }
        catch (NpgsqlException)
        {
            Status = "Не удалось сменить пароль. Повторите попытку.";
            return false;
        }
        finally { IsBusy = false; }
    }
}

internal sealed record MenuEntry(string Caption, bool Enabled, ICommand? Command, IReadOnlyList<MenuEntry> Children);

internal sealed class MenuCommand(Func<Task> execute) : ICommand
{
    private bool busy;
    public event EventHandler? CanExecuteChanged;
    public bool CanExecute(object? parameter) => !busy;
    public async void Execute(object? parameter)
    {
        if (busy) { return; }
        busy = true;
        CanExecuteChanged?.Invoke(this, EventArgs.Empty);
        try { await execute(); }
        finally
        {
            busy = false;
            CanExecuteChanged?.Invoke(this, EventArgs.Empty);
        }
    }
}

internal sealed class WorkspaceViewModel : ViewModel, IDisposable
{
    private readonly PostgresApplicationGateway gateway;
    private readonly ApplicationSession session;
    private readonly CancellationTokenSource lifetime = new();
    private readonly Func<PasswordDialogResult> changePassword;
    private readonly IReadOnlyList<MenuItemAccess> menuItems;
    private Control? content;
    private string status;

    public WorkspaceViewModel(PostgresApplicationGateway gateway, ApplicationSession session,
        IReadOnlyList<MenuItemAccess> items, Func<PasswordDialogResult> changePassword)
    {
        this.gateway = gateway;
        this.session = session;
        this.changePassword = changePassword;
        menuItems = items;
        status = session.MustChangePassword ? "Для продолжения смените пароль." : "Выберите пункт меню.";
        var children = items.Where(item => item.ParentId.HasValue && item.CanRead && item.IsImplemented)
            .ToLookup(item => item.ParentId);
        Menu = items.Where(item => item.ParentId is null && item.TargetKind == "group" && children[item.Id].Any())
            .OrderBy(item => item.SortOrder).ThenBy(item => item.Id)
            .Select(root => new MenuEntry(root.Caption, true, null, children[root.Id].OrderBy(item => item.SortOrder)
                .ThenBy(item => item.Id).Select(BuildLeaf).ToArray())).ToArray();
    }

    public IReadOnlyList<MenuEntry> Menu { get; }
    public string UserDescription => session.FacultyId is int faculty
        ? $"{session.DisplayName} · {session.RoleLabel} · факультет №{faculty}"
        : $"{session.DisplayName} · {session.RoleLabel}";
    public Control? Content { get => content; private set => Set(ref content, value); }
    public string Status { get => status; private set => Set(ref status, value); }
    public bool ReturnToLogin { get; private set; }
    public string LoginNotice { get; private set; } = "";
    public event Action? CloseRequested;

    private MenuEntry BuildLeaf(MenuItemAccess item)
    {
        var permitted = ModuleLoader.IsAllowed(item)
            && (item.Code != "account.password" || item.CanEdit)
            && (!ModuleLoader.IsSchedule(item.Code) || MenuItem("schedule.lessons")?.CanRead == true);
        return new MenuEntry(item.Caption, permitted, permitted ? new MenuCommand(() => OpenAsync(item)) : null, []);
    }

    internal async Task OpenAsync(MenuItemAccess item)
    {
        if (!item.CanRead || !item.IsImplemented || !ModuleLoader.IsAllowed(item)) { return; }
        try
        {
            switch (item.Code)
            {
                case "reference.faculties":
                case "analytics.dashboard":
                case var code when ModuleLoader.IsDirectory(code):
                case var scheduleCode when ModuleLoader.IsSchedule(scheduleCode):
                case var documentCode when ModuleLoader.IsDocument(documentCode):
                case var supportCode when ModuleLoader.IsSupport(supportCode):
                    await OpenModuleAsync(item);
                    break;
                case "account.password" when item.CanEdit:
                    var result = changePassword();
                    if (result == PasswordDialogResult.Changed)
                    {
                        EndSession("Пароль изменён. Войдите с новым паролем.");
                    }
                    else if (result == PasswordDialogResult.SessionEnded)
                    {
                        EndSession("Сеанс завершён. Войдите снова.");
                    }
                    break;
                case "account.logout":
                    EndSession("");
                    break;
            }
        }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
        catch (PostgresException ex) when (ex.SqlState == "28000")
        {
            EndSession("Сеанс завершён. Войдите снова.");
        }
        catch (PostgresException ex) when (ex.SqlState == "42501")
        {
            Content = null;
            Status = "Для этой операции недостаточно прав.";
        }
        catch (Exception)
        {
            Status = "Не удалось выполнить команду. Проверьте подключение и наличие модуля.";
        }
    }

    private async Task OpenModuleAsync(MenuItemAccess item)
    {
        var token = lifetime.Token;
        var administrator = session.RoleCode == "administrator";
        var context = new ModuleContext(gateway.Faculties(session));
        IFunctionalModule module;
        switch (item.Code)
        {
            case "reference.faculties":
                module = ModuleLoader.LoadFaculties();
                if (administrator && (item.CanCreate || item.CanEdit || item.CanDelete) &&
                    await gateway.FacultyEditorAsync(session, token) is { } editor)
                {
                    context = context with { FacultyEditing = new FacultyEditing(editor, item.CanCreate, item.CanEdit, item.CanDelete) };
                }
                break;
            case var code when ModuleLoader.IsDirectory(code):
                module = ModuleLoader.LoadDirectory(code);
                context = context with
                {
                    Directory = new DirectoryAccess(gateway.Directory(session, code),
                        administrator && item.CanCreate, administrator && item.CanEdit, administrator && item.CanDelete)
                };
                break;
            case "analytics.dashboard":
                module = ModuleLoader.LoadAnalytics();
                context = context with { Analytics = gateway.Analytics(session), CanChooseFaculty = administrator };
                break;
            case var scheduleCode when ModuleLoader.IsSchedule(scheduleCode):
                module = ModuleLoader.LoadSchedule(scheduleCode);
                var lessons = MenuItem("schedule.lessons");
                var groups = MenuItem("schedule.groups");
                var teachers = MenuItem("schedule.teachers");
                var hasAssignments = groups?.CanRead == true && teachers?.CanRead == true;
                var canEditSchedule = administrator || session.RoleCode == "inspector";
                context = context with
                {
                    Schedule = new ScheduleAccess(gateway.Schedule(session),
                        CanCreate: canEditSchedule && hasAssignments && lessons?.CanCreate == true &&
                            groups?.CanCreate == true && teachers?.CanCreate == true,
                        CanEdit: canEditSchedule && hasAssignments && lessons?.CanEdit == true,
                        CanDelete: administrator && hasAssignments && lessons?.CanDelete == true &&
                            groups?.CanDelete == true && teachers?.CanDelete == true,
                        Groups: new AssignmentAccess(groups?.CanCreate == true, groups?.CanDelete == true, groups?.CanEdit == true),
                        Teachers: new AssignmentAccess(teachers?.CanCreate == true, teachers?.CanDelete == true),
                        CanManageTerms: administrator && lessons?.CanCreate == true)
                };
                break;
            case var documentCode when ModuleLoader.IsDocument(documentCode):
                module = ModuleLoader.LoadDocuments(documentCode);
                context = context with { Documents = new DocumentAccess(gateway.Documents(session, documentCode), item.CanCreate) };
                break;
            case "account.audit":
                module = ModuleLoader.LoadSupport(item.Code);
                context = context with { Audit = gateway.Audit(session) };
                break;
            case var supportCode when ModuleLoader.IsSupport(supportCode):
                module = ModuleLoader.LoadSupport(supportCode);
                context = context with { Support = new SupportAccess(item.CanEdit ? SaveAppearance : null) };
                break;
            default:
                throw new InvalidOperationException("Неизвестный модуль.");
        }

        var view = await module.CreateViewAsync(context, token);
        if (token.IsCancellationRequested)
        {
            view.Dispose();
            return;
        }
        Content = view;
        Status = "";
    }

    private MenuItemAccess? MenuItem(string code) => menuItems.FirstOrDefault(item => item.Code == code);

    private static void SaveAppearance(DesktopPreferences preferences)
    {
        AppearanceStore.Save(preferences);
        DesktopStyle.SetAppearance(preferences);
    }

    private void EndSession(string notice)
    {
        LoginNotice = notice;
        ReturnToLogin = true;
        CloseRequested?.Invoke();
    }

    public void Dispose()
    {
        lifetime.Cancel();
        lifetime.Dispose();
        Content?.Dispose();
    }
}

internal enum PasswordDialogResult { Cancelled, Changed, SessionEnded }

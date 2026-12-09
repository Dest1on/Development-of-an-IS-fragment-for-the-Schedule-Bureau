using System.IO;
using System.Runtime.Loader;
using ScheduleBureau.Contracts;
using ScheduleBureau.Data;

namespace ScheduleBureau.App;

internal static class ModuleLoader
{
    internal const string FacultyAssemblyName = "ScheduleBureau.Reference";
    internal const string AnalyticsAssemblyName = "ScheduleBureau.Analytics";
    internal const string ScheduleAssemblyName = "ScheduleBureau.Schedule";
    internal const string DocumentsAssemblyName = "ScheduleBureau.Documents";
    internal const string SupportAssemblyName = "ScheduleBureau.Support";
    private static readonly IReadOnlyDictionary<string, string> DirectoryPages = new Dictionary<string, string>
    {
        ["reference.departments"] = "DepartmentsPage",
        ["reference.specialties"] = "SpecialtiesPage",
        ["reference.groups"] = "GroupsPage",
        ["reference.teachers"] = "TeachersPage",
        ["reference.positions"] = "PositionsPage",
        ["reference.degrees"] = "DegreesPage",
        ["reference.disciplines"] = "DisciplinesPage",
        ["reference.control-forms"] = "ControlFormsPage",
        ["reference.rooms"] = "RoomsPage",
        ["reference.study-plans"] = "StudyPlansPage",
        ["reference.group-plans"] = "GroupPlansPage",
        ["reference.discipline-controls"] = "DisciplineControlsPage",
        ["reference.room-departments"] = "RoomDepartmentsPage",
        ["reference.teacher-degrees"] = "TeacherDegreesPage"
    };
    private static readonly IReadOnlyDictionary<string, string> SchedulePages = new Dictionary<string, string>
    {
        ["schedule.lessons"] = "LessonsPage",
        ["schedule.groups"] = "LessonGroupsPage",
        ["schedule.teachers"] = "LessonTeachersPage"
    };
    private static readonly IReadOnlyDictionary<string, string> DocumentPages = new Dictionary<string, string>
    {
        ["documents.group"] = "GroupSchedulePage",
        ["documents.faculty"] = "FacultySchedulePage",
        ["documents.teacher"] = "TeacherSchedulePage",
        ["documents.sql"] = "QueryPage"
    };
    private static readonly IReadOnlyDictionary<string, string> SupportPages = new Dictionary<string, string>
    {
        ["account.settings"] = "SettingsPage",
        ["account.audit"] = "AuditPage",
        ["help.guide"] = "UserGuidePage",
        ["help.about"] = "AboutPage"
    };

    public static bool IsDirectory(string code) => DirectoryPages.ContainsKey(code);
    public static bool IsSchedule(string code) => SchedulePages.ContainsKey(code);
    public static bool IsDocument(string code) => DocumentPages.ContainsKey(code);
    public static bool IsSupport(string code) => SupportPages.ContainsKey(code);

    internal static bool IsAllowed(MenuItemAccess item) => item switch
    {
        { Code: "reference.faculties", TargetKind: "module", ModuleDll: "ScheduleBureau.Reference.dll", EntryPoint: "FacultiesPage" } => true,
        { TargetKind: "module", ModuleDll: "ScheduleBureau.Reference.dll", EntryPoint: { } entry }
            when DirectoryPages.TryGetValue(item.Code, out var expected) && entry == expected => true,
        { TargetKind: "module", ModuleDll: "ScheduleBureau.Schedule.dll", EntryPoint: { } entry }
            when SchedulePages.TryGetValue(item.Code, out var expected) && entry == expected => true,
        { TargetKind: "module", ModuleDll: "ScheduleBureau.Documents.dll", EntryPoint: { } entry }
            when DocumentPages.TryGetValue(item.Code, out var expected) && entry == expected => true,
        { TargetKind: "module", ModuleDll: "ScheduleBureau.Support.dll", EntryPoint: { } entry }
            when SupportPages.TryGetValue(item.Code, out var expected) && entry == expected => true,
        { Code: "analytics.dashboard", TargetKind: "module", ModuleDll: "ScheduleBureau.Analytics.dll", EntryPoint: "DashboardPage" } => true,
        { Code: "account.password", TargetKind: "host", ModuleDll: null, EntryPoint: "ChangePassword" } => true,
        { Code: "account.logout", TargetKind: "host", ModuleDll: null, EntryPoint: "SignOut" } => true,
        _ => false
    };

    public static IFunctionalModule LoadFaculties() =>
        Load(FacultyAssemblyName, "FacultyModule", "reference.faculties");

    public static IFunctionalModule LoadDirectory(string code) => IsDirectory(code)
        ? Load(FacultyAssemblyName, "DirectoryModule", code, code)
        : throw new ArgumentOutOfRangeException(nameof(code));

    public static IFunctionalModule LoadAnalytics() =>
        Load(AnalyticsAssemblyName, "DashboardModule", "analytics.dashboard");

    public static IFunctionalModule LoadSchedule(string code) => IsSchedule(code)
        ? Load(ScheduleAssemblyName, "LessonsModule", code, code)
        : throw new ArgumentOutOfRangeException(nameof(code));

    public static IFunctionalModule LoadDocuments(string code) => IsDocument(code)
        ? Load(DocumentsAssemblyName, "DocumentsModule", code, code)
        : throw new ArgumentOutOfRangeException(nameof(code));

    public static IFunctionalModule LoadSupport(string code) => IsSupport(code)
        ? Load(SupportAssemblyName, "SupportModule", code, code)
        : throw new ArgumentOutOfRangeException(nameof(code));

    private static IFunctionalModule Load(string assemblyName, string className, string moduleId, params object[] arguments)
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Modules", assemblyName + ".dll");
        var assembly = AssemblyLoadContext.Default.LoadFromAssemblyPath(path);
        var entry = assembly.GetType(assemblyName + "." + className, throwOnError: true)!;

        if (Activator.CreateInstance(entry, arguments) is not IFunctionalModule module || module.Id != moduleId)
        {
            throw new InvalidOperationException("Точка входа модуля не реализует контракт.");
        }

        return module;
    }
}

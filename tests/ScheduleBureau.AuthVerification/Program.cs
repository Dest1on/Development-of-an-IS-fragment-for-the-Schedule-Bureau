using System.ComponentModel;
using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using LiveChartsCore.SkiaSharpView.SKCharts;
using LiveChartsCore.SkiaSharpView.WinForms;
using Npgsql;
using NpgsqlTypes;
using ScheduleBureau.App;
using ScheduleBureau.Contracts;
using ScheduleBureau.Data;

namespace ScheduleBureau.AuthVerification;

internal static partial class Program
{
    private const string Database = "schedule_bureau_course_dev";

    [STAThread]
    private static int Main(string[] args)
    {
        Application.EnableVisualStyles();
        if (args is ["--local-check"]) { return VerifyReleaseModule(null); }
        if (args is ["--local-check", var previewFile]) { return VerifyReleaseModule(previewFile); }
        if (args is ["--guide-screens", var guideFolder]) { return DesktopLoop.Run(() => CaptureGuideAsync(guideFolder)); }
        if (args is ["--excel-check"]) { return DesktopLoop.Run(VerifyExcelAutomationAsync); }
        if (args is ["--verify-profile", var profileLogin])
        {
            var connectionSecret = TakeSecret("SB_VERIFY_CLIENT");
            var profileSecret = TakeSecret("SB_VERIFY_PROFILE_SECRET");
            return connectionSecret is null || profileSecret is null ? 2
                : VerifyProfileAsync(profileLogin, profileSecret, connectionSecret).GetAwaiter().GetResult();
        }
        var adminPassword = TakeSecret("SB_VERIFY_ADMIN");
        if (adminPassword is null) { return 2; }

        if (args is ["--provision", var login, var name, var role, var faculty, var teacher])
        {
            return ProvisionAsync(adminPassword, login, name, role, faculty, teacher).GetAwaiter().GetResult();
        }

        var clientPassword = TakeSecret("SB_VERIFY_CLIENT");
        if (clientPassword is null || args.Length != 0) { return 2; }
        return DesktopLoop.Run(() => VerifyAsync(adminPassword, clientPassword));
    }

    private static int VerifyReleaseModule(string? previewFile)
    {
        return DesktopLoop.Run(async () =>
        {
            try
            {
                var item = new MenuItemAccess(2, 1, "reference.faculties", "Факультеты", 10, "module",
                    "ScheduleBureau.Reference.dll", "FacultiesPage", true, true, false, false, false);
                Assert(ModuleLoader.IsAllowed(item), "Approved module route");
                Assert(!ModuleLoader.IsAllowed(item with { ModuleDll = "../ScheduleBureau.Reference.dll" })
                    && !ModuleLoader.IsAllowed(item with { EntryPoint = "Unknown" })
                    && !ModuleLoader.IsAllowed(item with { Code = "reference.departments" }), "Unapproved database routes");
                var assembly = typeof(WorkspaceWindow).Assembly;
                Assert(assembly.GetType("ScheduleBureau.App.Diagnostics.LocalDiagnostic") is null
                    && !assembly.GetReferencedAssemblies().Any(a => a.Name == ModuleLoader.FacultyAssemblyName),
                    "Release has no diagnostic entry and no link to the functional DLL");
                var module = ModuleLoader.LoadFaculties();
                using var view = await module.CreateViewAsync(new(new FixtureCatalog()), CancellationToken.None);
                await using var gateway = new PostgresApplicationGateway("");
                var login = new LoginViewModel(gateway, "");
                Assert(!await login.SubmitAsync("", CancellationToken.None) && login.Status.Length > 0,
                    "Empty credentials are rejected before any connection");
                Assert(!ApplicationPassword.IsValid(new string('a', 11))
                    && ApplicationPassword.IsValid(new string('a', 12))
                    && ApplicationPassword.IsValid(new string('я', 36))
                    && !ApplicationPassword.IsValid(new string('я', 37)), "Password limits match PostgreSQL");
                Assert(view.Controls.Find("FacultyGrid", true).SingleOrDefault() is DataGridView
                    { ReadOnly: true, DataSource: IEnumerable<FacultyRow> rows }
                    && rows.Single().Id == 1, "Release DLL rendered its read-only grid");
                Assert(view.Controls.Find("FacultyAddButton", true).Length == 0 &&
                    view.Controls.Find("FacultyDeleteButton", true).Length == 0, "Read permission leaves write actions hidden");
                await VerifyFacultyEditingAsync();
                await VerifyDirectoriesAsync();
                await VerifyResourceCatalogsAsync();
                await VerifyScheduleAsync();
                await VerifyDocumentsAsync();
                await VerifyAnalyticsModuleAsync(previewFile);
                await VerifyAuditViewAsync();
                await VerifyPreferencesAsync();
                await VerifyGuideAsync(previewFile);
                await VerifyWorkspaceEmblemAsync(previewFile);
                await VerifyAdaptiveLayoutAsync(previewFile);
                Console.WriteLine("RELEASE_FINAL_APPLICATION_VALIDATION_PASSED");
                return 0;
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"Local release check failed: {ex.GetType().Name}: {ex.Message}");
                return 3;
            }
        });
    }

    private sealed class FixtureCatalog : IFacultyCatalog
    {
        public Task<IReadOnlyList<FacultyRow>> ListAsync(string search, FacultySort sort, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<FacultyRow>>([new(1, "Проверочный факультет")]);
    }

    private sealed class FacultyEditFixture : IFacultyCatalog, IFacultyEditor
    {
        private readonly List<FacultyRow> rows = [new(1, "Исходный факультет")];

        public Task<IReadOnlyList<FacultyRow>> ListAsync(string search, FacultySort sort, CancellationToken token) =>
            Task.FromResult<IReadOnlyList<FacultyRow>>(rows.ToArray());

        public Task<int> SaveAsync(FacultyRow? existing, string name, CancellationToken cancellationToken)
        {
            if (existing is null)
            {
                rows.Add(new FacultyRow(2, name));
                return Task.FromResult(2);
            }
            rows[rows.FindIndex(row => row.Id == existing.Id)] = new FacultyRow(existing.Id, name);
            return Task.FromResult(existing.Id);
        }

        public Task DeleteAsync(FacultyRow existing, CancellationToken cancellationToken)
        {
            rows.Remove(existing);
            return Task.CompletedTask;
        }
    }

    private static async Task VerifyFacultyEditingAsync()
    {
        var fixture = new FacultyEditFixture();
        using var view = await ModuleLoader.LoadFaculties().CreateViewAsync(
            new(fixture, FacultyEditing: new FacultyEditing(fixture, true, true, true)), CancellationToken.None);
        using var window = new Form { ClientSize = new(1000, 620), ShowInTaskbar = false, Opacity = 0 };
        view.Dock = DockStyle.Fill;
        window.Controls.Add(view);
        window.Show();
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(8));
        var token = deadline.Token;
        var grid = (DataGridView)window.Controls.Find("FacultyGrid", true).Single();
        Assert(window.Controls.Find("FacultyDeleteButton", true).Length == 1, "Administrator sees the delete action");

        var dialog = await OpenFacultyDialogAsync(window, "FacultyAddButton", token);
        Click(dialog, "FacultySaveButton");
        Assert(dialog.Visible && grid.Rows.Count == 1, "Empty name leaves the dialog open");
        Fill(dialog, "FacultyNameInput", "Новый факультет");
        Click(dialog, "FacultySaveButton");
        await WaitUntilAsync(() => grid.Rows.Count == 2 &&
            grid.CurrentRow?.DataBoundItem is FacultyRow { Id: 2, Name: "Новый факультет" }, token);

        dialog = await OpenFacultyDialogAsync(window, "FacultyEditButton", token);
        Assert(((TextBox)dialog.Controls.Find("FacultyNameInput", true).Single()).Text == "Новый факультет",
            "The editor uses the selected name");
        Fill(dialog, "FacultyNameInput", "Переименованный факультет");
        Click(dialog, "FacultySaveButton");
        await WaitUntilAsync(() => grid.CurrentRow?.DataBoundItem is FacultyRow { Name: "Переименованный факультет" }, token);
    }

    private static async Task<Form> OpenFacultyDialogAsync(Form window, string button, CancellationToken token)
    {
        window.BeginInvoke(new Action(() => Click(window, button)));
        Form? dialog = null;
        await WaitUntilAsync(() => (dialog = Application.OpenForms.Cast<Form>()
            .FirstOrDefault(form => form.Name == "FacultyNameDialog" && form.Visible)) is not null, token);
        return dialog!;
    }

    private sealed class DirectoryFixture(IReadOnlyList<DirectoryRow> initial,
        Dictionary<string, List<DirectoryOption>>? options = null) : IDirectoryCatalog
    {
        private readonly List<DirectoryRow> rows = initial.ToList();

        public Task<IReadOnlyList<DirectoryRow>> ListAsync(CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<DirectoryRow>>(rows.ToArray());

        public Task<IReadOnlyDictionary<string, List<DirectoryOption>>> OptionsAsync(CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyDictionary<string, List<DirectoryOption>>>(options ?? []);

        public Task<int> SaveAsync(DirectoryRow? existing, IReadOnlyDictionary<string, string?> values,
            CancellationToken cancellationToken)
        {
            var id = existing?.Id ?? 3;
            var labels = (options ?? []).ToDictionary(pair => pair.Key,
                pair => pair.Value.FirstOrDefault(choice => choice.Value == values.GetValueOrDefault(pair.Key))?.Label);
            var row = new DirectoryRow(id, values, labels);
            if (existing is null) { rows.Add(row); }
            else { rows[rows.FindIndex(item => item.Id == id)] = row; }
            return Task.FromResult(id);
        }

        public Task DeleteAsync(DirectoryRow existing, CancellationToken cancellationToken)
        {
            rows.Remove(existing);
            return Task.CompletedTask;
        }
    }

    private static Task<Control> OpenDirectoryAsync(string code, DirectoryFixture fixture, bool canEdit)
    {
        var catalog = new DirectoryAccess(fixture, canEdit, canEdit, canEdit);
        return ModuleLoader.LoadDirectory(code).CreateViewAsync(new(new FixtureCatalog(), Directory: catalog), CancellationToken.None);
    }

    private static async Task VerifyDirectoriesAsync()
    {
        var initial = new DirectoryRow[]
        {
            new(1, new Dictionary<string, string?> { ["Название"] = "Первая запись", ["Шифр"] = "09.01", ["Код факультета"] = "1" },
                new Dictionary<string, string?> { ["Код факультета"] = "Первый факультет" }),
            new(2, new Dictionary<string, string?> { ["Название"] = "Вторая запись", ["Шифр"] = "10.02", ["Код факультета"] = "2" },
                new Dictionary<string, string?> { ["Код факультета"] = "Второй факультет" })
        };
        var fixture = new DirectoryFixture(initial, new() { ["Код факультета"] = [new("1", "Первый факультет"), new("2", "Второй факультет")] });
        using var departmentView = await OpenDirectoryAsync("reference.departments", fixture, false);
        Assert(departmentView.Controls.Find("DirectoryAddButton", true).Length == 0 &&
            departmentView.Controls.Find("DirectoryEditButton", true).Length == 0 &&
            departmentView.Controls.Find("DirectoryDeleteButton", true).Length == 0, "Read permission hides directory change actions");
        var departmentGrid = (DataGridView)departmentView.Controls.Find("DirectoryGrid", true).Single();
        Assert(departmentGrid.Columns.Count == 3 && departmentGrid.Rows.Cast<DataGridViewRow>()
            .Any(row => Equals(row.Cells[2].Value, "Второй факультет")),
            "The department grid displays the faculty name");

        using var specialtyView = await OpenDirectoryAsync("reference.specialties", fixture, true);
        using var window = new Form { ClientSize = new(1000, 620), ShowInTaskbar = false, Opacity = 0 };
        specialtyView.Dock = DockStyle.Fill;
        window.Controls.Add(specialtyView);
        window.Show();
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(8));
        var token = deadline.Token;
        var grid = (DataGridView)window.Controls.Find("DirectoryGrid", true).Single();
        Assert(grid.Columns.Count == 4 && grid.Columns[1].HeaderText == "Шифр", "The specialty grid includes a code");
        Fill(window, "DirectorySearchInput", "первый ФАКУЛЬТЕТ");
        Click(window, "DirectorySearchButton");
        Assert(grid.Rows.Count == 1 && grid.Rows[0].Tag is DirectoryRow { Id: 1 }, "Search includes displayed faculty names");
        Fill(window, "DirectorySearchInput", "10.02");
        Click(window, "DirectorySearchButton");
        Assert(grid.Rows.Count == 1 && grid.Rows[0].Tag is DirectoryRow { Id: 2 }, "Search includes the specialty code");
        Fill(window, "DirectorySearchInput", "");
        Click(window, "DirectorySearchButton");

        var recordDialog = await OpenDirectoryDialogAsync(window, token);
        Assert(recordDialog.Controls.Find("Шифр", true).Single() is TextBox { TextLength: 0, PlaceholderText: "Например, 09.03.01" },
            "A new specialty shows an example without entering it as data");
        Fill(recordDialog, "Название", "Новая специальность");
        Click(recordDialog, "DirectorySaveButton");
        Assert(recordDialog.Visible && grid.Rows.Count == 2, "The form requires a specialty code");
        Fill(recordDialog, "Шифр", "11.03");
        var faculty = (ComboBox)recordDialog.Controls.Find("Код факультета", true).Single();
        faculty.SelectedItem = faculty.Items.OfType<DirectoryOption>().First(option => option.Value is not null);
        Click(recordDialog, "DirectorySaveButton");
        await WaitUntilAsync(() => grid.Rows.Count == 3 && grid.CurrentRow?.Tag is DirectoryRow { Id: 3 } saved
            && saved.Values["Шифр"] == "11.03" && saved.Display("Код факультета") == "Первый факультет", token,
            "The saved specialty is selected in the grid");
    }

    private static async Task<Form> OpenDirectoryDialogAsync(Form window, CancellationToken token)
    {
        window.BeginInvoke(new Action(() => Click(window, "DirectoryAddButton")));
        Form? dialog = null;
        await WaitUntilAsync(() => (dialog = Application.OpenForms.Cast<Form>().FirstOrDefault(
            form => form.Name == "DirectoryRecordDialog" && form.Visible)) is not null, token, "The directory editor opens");
        return dialog!;
    }

    private static async Task VerifyResourceCatalogsAsync()
    {
        var fixture = new DirectoryFixture([]);
        var columns = new (string Code, string LastColumn)[]
        {
            ("reference.teachers", "Должность"), ("reference.disciplines", "Название"),
            ("reference.rooms", "Назначение"), ("reference.positions", "Название"),
            ("reference.degrees", "Название"), ("reference.control-forms", "Название")
        };
        foreach (var (code, lastColumn) in columns)
        {
            using var view = await OpenDirectoryAsync(code, fixture, false);
            var viewGrid = (DataGridView)view.Controls.Find("DirectoryGrid", true).Single();
            Assert(viewGrid.Columns[^1].HeaderText == lastColumn && viewGrid.ReadOnly, $"The expected columns are shown in {code}");
        }

        using var groups = await OpenDirectoryAsync("reference.groups", fixture, true);
        using var window = new Form { ClientSize = new(1000, 620), ShowInTaskbar = false, Opacity = 0 };
        groups.Dock = DockStyle.Fill;
        window.Controls.Add(groups);
        window.Show();
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(8));
        var dialog = await OpenDirectoryDialogAsync(window, deadline.Token);
        Assert(((TextBox)dialog.Controls.Find("Год набора", true).Single()).Text == DateTime.Today.Year.ToString() &&
            dialog.Controls.Find("Факультет", true).Length == 0, "Group form shows the current year and derives the faculty");
        Fill(dialog, "Шифр группы", "ПРОВ-01");
        Fill(dialog, "Количество студентов", "-5");
        Click(dialog, "DirectorySaveButton");
        Assert(dialog.Visible, "The group form rejects invalid enrollment");
        Fill(dialog, "Количество студентов", "27");
        Click(dialog, "DirectorySaveButton");
        var grid = (DataGridView)groups.Controls.Find("DirectoryGrid", true).Single();
        await WaitUntilAsync(() => grid.CurrentRow?.Tag is DirectoryRow { Id: 3 } row
            && row.Values["Количество студентов"] == "27", deadline.Token, "The group is saved with the corrected size");
        window.Controls.Remove(groups);
        await VerifyDirectoryDefaultsAsync(window, deadline.Token);
    }

    private static async Task VerifyDirectoryDefaultsAsync(Form window, CancellationToken token)
    {
        using var rooms = await OpenDirectoryAsync("reference.rooms", new DirectoryFixture([new(1,
            new Dictionary<string, string?>
            {
                ["Шифр аудитории"] = "4-404", ["Количество посадочных мест"] = "45", ["Назначение"] = "Лаборатория"
            })]), true);
        rooms.Dock = DockStyle.Fill;
        window.Controls.Add(rooms);
        using (var dialog = await OpenDialogAsync(window, "DirectoryAddButton", "DirectoryRecordDialog", token))
        {
            Assert(dialog.Controls.Find("Количество посадочных мест", true).Single().Text == "30" &&
                dialog.Controls.Find("Назначение", true).Single().Text == "Учебная аудитория" &&
                dialog.Controls.Find("Шифр аудитории", true).Single().Text.Length == 0, "New rooms suggest capacity and purpose");
            dialog.Close();
        }
        using (var dialog = await OpenDialogAsync(window, "DirectoryEditButton", "DirectoryRecordDialog", token))
        {
            Assert(dialog.Controls.Find("Количество посадочных мест", true).Single().Text == "45" &&
                dialog.Controls.Find("Назначение", true).Single().Text == "Лаборатория", "Editing keeps the room's recorded values");
            dialog.Close();
        }
        window.Controls.Remove(rooms);

        var choices = new Dictionary<string, List<DirectoryOption>>
        {
            ["Код дисциплины"] = [new("1", "Алгоритмы"), new("2", "Базы данных")],
            ["Код специальности"] = [new("1", "Информатика"), new("2", "Информационные системы")],
            ["Вид занятия"] = [new("лекция", "лекция"), new("семинар", "семинар")]
        };
        var selected = new DirectoryRow(1, new Dictionary<string, string?>
        {
            ["Код дисциплины"] = "1", ["Код специальности"] = "1", ["Год набора"] = "2025",
            ["Курс"] = "2", ["Семестр"] = "3", ["Вид занятия"] = "семинар", ["Количество часов"] = "24"
        });
        foreach (var rows in new DirectoryRow[][] { [], [selected] })
        {
            using var plans = await OpenDirectoryAsync("reference.study-plans", new DirectoryFixture(rows, choices), true);
            plans.Dock = DockStyle.Fill;
            window.Controls.Add(plans);
            using var dialog = await OpenDialogAsync(window, "DirectoryAddButton", "DirectoryRecordDialog", token);
            var expected = rows.FirstOrDefault()?.Values;
            var year = DateTime.Today.Year.ToString(CultureInfo.InvariantCulture);
            var kind = (ComboBox)dialog.Controls.Find("Вид занятия", true).Single();
            Assert(dialog.Controls.Find("Год набора", true).Single().Text == (expected?["Год набора"] ?? year) &&
                dialog.Controls.Find("Курс", true).Single().Text == (expected?["Курс"] ?? "1") &&
                dialog.Controls.Find("Семестр", true).Single().Text == (expected?["Семестр"] ?? "1") &&
                dialog.Controls.Find("Количество часов", true).Single().Text == (expected?["Количество часов"] ?? "18") &&
                kind.SelectedItem is DirectoryOption option && option.Value == (expected?["Вид занятия"] ?? "лекция") &&
                ((ComboBox)dialog.Controls.Find("Код дисциплины", true).Single()).SelectedItem is DirectoryOption { Value: null },
                "Plan defaults come from the selected position or the starter values");
            dialog.Close();
            window.Controls.Remove(plans);
        }
    }

    private sealed class ScheduleFixture : IScheduleCatalog
    {
        private readonly List<LessonRow> lessons =
        [
            new(1, 0, new(2026, 12, 7), new(8, 30), new(10, 5), "лекция", 1, "1-201", 1,
                "Алгоритмы", [1], "ПРОВ-01", [1], "Тестовый преподаватель", true),
            new(3, 0, new(2026, 12, 7), new(12, 0), new(13, 35), "лекция", 1, "1-201", 1,
                "Алгоритмы", [1], "ПРОВ-01", [1], "Тестовый преподаватель", false)
        ];
        public ScheduleTerm? SavedTerm { get; private set; }
        public LessonValues? SavedAssignment { get; private set; }

        public Task<IReadOnlyList<LessonRow>> ListAsync(DateOnly? from, DateOnly? to, CancellationToken token) =>
            Task.FromResult<IReadOnlyList<LessonRow>>(lessons.ToArray());

        public Task<IReadOnlyList<LessonAssignment>> AssignmentsAsync(string code, DateOnly? from, DateOnly? to,
            CancellationToken token) => Task.FromResult<IReadOnlyList<LessonAssignment>>(lessons.SelectMany(lesson =>
                (code == "schedule.groups" ? lesson.GroupIds : lesson.TeacherIds).Select(id =>
                    new LessonAssignment(lesson, id, code == "schedule.groups" ? $"ПРОВ-0{id}" : "Тестовый преподаватель"))).ToArray());

        public Task<IReadOnlyList<LessonOption>> OptionsAsync(CancellationToken token) =>
            Task.FromResult<IReadOnlyList<LessonOption>>([
                new("group", "1", "ПРОВ-01"), new("group", "2", "ПРОВ-02"), new("teacher", "1", "Тестовый преподаватель"),
                new("group1", "1", "ПРОВ-01 (1-я подгруппа)"), new("group2", "1", "ПРОВ-01 (2-я подгруппа)"),
                new("teacher", "2", "Второй преподаватель"),
                new("room", "1", "1-201"), new("discipline", "1", "Алгоритмы"), new("kind", "лекция", "лекция"),
                new("kind", "лабораторная работа", "лабораторная работа")
            ]);

        public Task<int> SaveAsync(LessonRow? existing, LessonValues values, CancellationToken token)
        {
            if (existing is not null)
            {
                SavedAssignment = values;
                lessons[lessons.FindIndex(row => row.Id == existing.Id)] = existing with { GroupIds = values.GroupIds };
                return Task.FromResult(existing.Id);
            }
            if (values.Start == new TimeOnly(8, 30))
            {
                throw new ScheduleOperationException("Аудитория занята.", new InvalidOperationException("Test conflict"));
            }
            var sample = lessons[0];
            lessons.Add(sample with
            {
                Id = 2, Day = values.Day, Start = values.Start, End = values.End,
                GroupIds = values.GroupIds, TeacherIds = values.TeacherIds
            });
            return Task.FromResult(2);
        }

        public Task DeleteAsync(LessonRow existing, CancellationToken token)
        {
            lessons.Remove(existing);
            return Task.CompletedTask;
        }

        public Task<IReadOnlyList<ScheduleTerm>> TermsAsync(CancellationToken token) =>
            Task.FromResult<IReadOnlyList<ScheduleTerm>>([new(2026, 1, new(2026, 9, 1), new(2026, 12, 20))]);

        public Task SaveTermAsync(ScheduleTerm? existing, ScheduleTerm term, CancellationToken token)
        {
            SavedTerm = term;
            return Task.CompletedTask;
        }

        public Task<IReadOnlyList<ClosedDay>> ClosedDaysAsync(CancellationToken token) =>
            Task.FromResult<IReadOnlyList<ClosedDay>>([]);

        public Task ChangeClosedDayAsync(DateOnly day, string? reason, string? originalReason, CancellationToken token) =>
            Task.CompletedTask;
    }

    private static async Task VerifyScheduleAsync()
    {
        var fixture = new ScheduleFixture();
        var reader = new ScheduleAccess(fixture, false, false, false, new(false, false), new(false, false), false);
        using var readOnly = await ModuleLoader.LoadSchedule("schedule.teachers").CreateViewAsync(
            new(new FixtureCatalog(), Schedule: reader), CancellationToken.None);
        Assert(readOnly.Controls.Find("AssignmentGrid", true).SingleOrDefault() is DataGridView { ReadOnly: true }
            && readOnly.Controls.Find("LessonAdd", true).Length == 0, "Readers see the lesson grid without editing actions");

        using var window = new Form { ClientSize = new(1110, 650), ShowInTaskbar = false, Opacity = 0 };
        window.Show();
        var editor = new ScheduleAccess(fixture, true, true, true, new(true, true, true), new(true, true), true);
        using var view = await ModuleLoader.LoadSchedule("schedule.lessons").CreateViewAsync(
            new(new FixtureCatalog(), Schedule: editor), CancellationToken.None);
        view.Dock = DockStyle.Fill;
        window.Controls.Add(view);
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(12));
        var token = deadline.Token;
        var grid = (DataGridView)view.Controls.Find("LessonsGrid", true).Single();
        var editButton = (Button)view.Controls.Find("LessonEdit", true).Single();
        Assert(grid.CurrentRow?.Tag is LessonRow { Id: 1 } && editButton.Enabled,
            "The first lesson can be edited immediately after opening the schedule");
        grid.CurrentCell = grid.Rows[1].Cells[0];
        Assert(!editButton.Enabled, "The edit button follows the rights for the current row");
        grid.CurrentCell = grid.Rows[0].Cells[0];
        var existingLesson = await OpenDialogAsync(window, "LessonEdit", "LessonEditor", token);
        Assert(existingLesson.Controls.Find("LessonDiscipline", true).Single() is ComboBox { SelectedItem: LessonOption },
            "The editor preselects the current lesson subject");
        existingLesson.Close();
        await WaitUntilAsync(() => editButton.Enabled, token, "Schedule actions are available after closing the editor");
        var lesson = await OpenDialogAsync(window, "LessonAdd", "LessonEditor", token);
        ChooseLessonOption(lesson, "LessonDiscipline");
        ChooseLessonOption(lesson, "LessonRoom");
        ((CheckedListBox)lesson.Controls.Find("LessonGroups", true).Single()).SetItemChecked(0, true);
        ((CheckedListBox)lesson.Controls.Find("LessonTeachers", true).Single()).SetItemChecked(0, true);
        Click(lesson, "LessonSave");
        Assert(lesson.Visible && lesson.Controls.Find("LessonError", true).Single().Text == "Аудитория занята.",
            "A scheduling conflict keeps the editor open");
        ((DateTimePicker)lesson.Controls.Find("LessonStart", true).Single()).Value = DateTime.Today.AddHours(10).AddMinutes(5);
        Click(lesson, "LessonSave");
        await WaitUntilAsync(() => grid.CurrentRow?.Tag is LessonRow { Id: 2 } row &&
            row.Start == new TimeOnly(10, 5) && row.End == new TimeOnly(11, 40) &&
            row.GroupIds.SequenceEqual(new[] { 1 }) && row.TeacherIds.SequenceEqual(new[] { 1 }), token,
            "The saved lesson keeps the corrected time and assignments");

        var calendar = await OpenDialogAsync(window, "LessonCalendar", "ScheduleCalendar", token);
        var lastDay = (DateTimePicker)calendar.Controls.Find("TermEnd", true).Single();
        Assert(DateOnly.FromDateTime(lastDay.Value) == new DateOnly(2026, 12, 20) && lastDay.Checked,
            "The calendar displays the stored end date");
        lastDay.Value = new DateTime(2026, 12, 25);
        Click(calendar, "TermSave");
        await WaitUntilAsync(() => fixture.SavedTerm?.End == new DateOnly(2026, 12, 25), token, "The calendar saves the selected date");

        using var assignments = await ModuleLoader.LoadSchedule("schedule.groups").CreateViewAsync(
            new(new FixtureCatalog(), Schedule: editor), token);
        window.Controls.Remove(view);
        assignments.Dock = DockStyle.Fill;
        window.Controls.Add(assignments);
        var assignmentGrid = (DataGridView)assignments.Controls.Find("AssignmentGrid", true).Single();
        Assert(assignmentGrid.Columns[0].HeaderText == "Учебная группа" &&
            assignments.Controls.Find("LessonAdd", true).Length == 0 && assignments.Controls.Find("LessonDelete", true).Length == 0,
            "The group assignment list shows relationship rows and its own actions");
        var assignment = await OpenDialogAsync(window, "LessonEdit", "AssignmentEditor", token);
        var picker = (CheckedListBox)assignment.Controls.Find("AssignmentPicker", true).Single();
        Assert(picker.GetItemChecked(0) && assignment.Controls.Find("LessonDate", true).Length == 0,
            "The assignment editor shows the current group composition");
        picker.SetItemChecked(1, true);
        Click(assignment, "AssignmentSave");
        await WaitUntilAsync(() => assignmentGrid.Rows.Count == 4 &&
            fixture.SavedAssignment is { Day: { Year: 2026 }, RoomId: 1 } saved &&
            saved.GroupIds.SequenceEqual(new[] { 1, 2 }) && saved.TeacherIds.SequenceEqual(new[] { 1 }), token,
            "Saving group assignments retains the date, room and teachers");
    }

    private static async Task<Form> OpenDialogAsync(Form window, string button, string dialogName, CancellationToken token)
    {
        await WaitUntilAsync(() => window.Controls.Find(button, true).SingleOrDefault() is Button { CanSelect: true }, token,
            $"The button {button} is available");
        window.BeginInvoke(new Action(() => Click(window, button)));
        Form? result = null;
        await WaitUntilAsync(() => (result = Application.OpenForms.Cast<Form>().FirstOrDefault(
            form => form.Name == dialogName && form.Visible)) is not null, token, $"The {dialogName} dialog opens");
        return result!;
    }

    private sealed class DocumentFixture : IDocumentCatalog
    {
        public static DocumentResult Preview { get; } = new(["Дисциплина", "Группа"], [["Алгоритмы", "ПРОВ-01"]]);
        public DocumentResult Report { get; init; } = Preview;
        public DocumentResult QueryResult { get; init; } = Preview;
        public string? LastQuery { get; private set; }

        public Task<IReadOnlyList<DocumentTarget>> TargetsAsync(CancellationToken token) =>
            Task.FromResult<IReadOnlyList<DocumentTarget>>([new(1, "ПРОВ-01")]);

        public Task<IReadOnlyList<DocumentPeriod>> PeriodsAsync(int targetId, CancellationToken token) =>
            Task.FromResult<IReadOnlyList<DocumentPeriod>>([
                new("term", "2026 · 1 семестр", new DateOnly(2026, 9, 1), new DateOnly(2026, 12, 31))
            ]);

        public Task<DocumentResult> PreviewAsync(int targetId, DateOnly? from, DateOnly? to, CancellationToken token) =>
            Task.FromResult(Report);

        public Task<DocumentResult> QueryAsync(string sql, CancellationToken token)
        {
            LastQuery = sql;
            return Task.FromResult(QueryResult);
        }

        public Task AuthorizeExportAsync(CancellationToken token) => Task.CompletedTask;
    }

    private static async Task VerifyDocumentsAsync()
    {
        var parsed = ReportSelect.Parse("SELECT вид, COUNT(*) AS занятий FROM расписание WHERE дата >= '2026-01-01' GROUP BY вид ORDER BY занятий DESC LIMIT 10;");
        Assert(parsed.Parameters.Count == 2 && Equals(parsed.Parameters[0].Value, "2026-01-01") &&
            !parsed.Sql.Contains("2026-01-01", StringComparison.Ordinal), "Manual SQL uses parameters for data values");
        foreach (var invalid in new[] { "UPDATE расписание SET дата = NULL;", "SELECT дата FROM преподаватели;",
                     "SELECT дата FROM расписание; SELECT вид FROM расписание;", "SELECT version() FROM расписание" })
        {
            try { ReportSelect.Parse(invalid); throw new InvalidOperationException("The manual SELECT allowlist accepted an unsupported query"); }
            catch (DocumentOperationException) { }
        }

        var fixture = new DocumentFixture
        {
            Report = new DocumentResult(["Дата"], [["01.10.2026"], ["30.09.2026"]])
                { SortKeys = [[new DateOnly(2026, 10, 1)], [new DateOnly(2026, 9, 30)]] },
            QueryResult = new DocumentResult(["Занятий"], [["12"], ["2"], [""]])
                { SortKeys = [[12L], [2L], [DBNull.Value]] }
        };
        using var window = new Form { ClientSize = new(1100, 620), ShowInTaskbar = false, Opacity = 0 };
        var context = new ModuleContext(new FixtureCatalog(), Documents: new DocumentAccess(fixture, true));
        using var report = await ModuleLoader.LoadDocuments("documents.group").CreateViewAsync(context, CancellationToken.None);
        report.Dock = DockStyle.Fill;
        window.Controls.Add(report);
        window.Show();
        Click(window, "DocumentRun");
        var reportGrid = (DataGridView)report.Controls.Find("DocumentGrid", true).Single();
        Assert(reportGrid.Rows.Count == 2, "The document template displays the generated rows");
        reportGrid.Sort(reportGrid.Columns[0], ListSortDirection.Ascending);
        Assert(Equals(reportGrid.Rows[0].Cells[0].Value, "30.09.2026"), "Documents sort dates chronologically across months");
        reportGrid.Sort(reportGrid.Columns[0], ListSortDirection.Descending);
        Assert(Equals(reportGrid.Rows[0].Cells[0].Value, "01.10.2026"), "Dates can also be sorted descending");
        VerifyReportFiles(report.GetType().Assembly);

        using var query = await ModuleLoader.LoadDocuments("documents.sql").CreateViewAsync(context, CancellationToken.None);
        window.Controls.Remove(report);
        query.Dock = DockStyle.Fill;
        window.Controls.Add(query);
        Click(window, "DocumentRun");
        Assert(fixture.LastQuery?.StartsWith("SELECT", StringComparison.Ordinal) == true &&
            window.Controls.Find("DocumentExport", true).Single().Enabled, "Manual SQL returns a preview available for export");
        var queryGrid = (DataGridView)query.Controls.Find("DocumentGrid", true).Single();
        queryGrid.Sort(queryGrid.Columns[0], ListSortDirection.Ascending);
        Assert(queryGrid.Rows.Cast<DataGridViewRow>().Select(row => row.Cells[0].Value).SequenceEqual(new[] { "", "2", "12" }),
            "Manual SQL sorts numeric results by value, including nulls");
        queryGrid.Sort(queryGrid.Columns[0], ListSortDirection.Descending);
        Assert(Equals(queryGrid.Rows[0].Cells[0].Value, "12"), "Numeric results can also be sorted descending");
        var editor = (TextBox)query.Controls.Find("DocumentSql", true).Single();
        Assert(editor.GetLineFromCharIndex(editor.TextLength - 1) == 2, "The default SQL query is displayed on three lines");
        var buttons = query.Controls[0].Controls.OfType<FlowLayoutPanel>().Single().Controls.OfType<Button>().ToArray();
        foreach (var (caption, lines) in new (string, string[])[]
        {
            ("Список занятий", ["SELECT дата, начало, дисциплина, группы, аудитория", "FROM расписание", "ORDER BY дата, начало;"]),
            ("По видам", ["SELECT вид, COUNT(*) AS занятий", "FROM расписание", "GROUP BY вид", "ORDER BY занятий DESC;"]),
            ("По аудиториям", ["SELECT аудитория, COUNT(*) AS занятий", "FROM расписание", "GROUP BY аудитория", "ORDER BY занятий DESC;"])
        })
        {
            buttons.Single(button => button.Text == caption).PerformClick();
            Assert(editor.Text == string.Join(Environment.NewLine, lines) && fixture.LastQuery == editor.Text &&
                editor.GetLineFromCharIndex(editor.TextLength - 1) == lines.Length - 1,
                $"SQL template {caption} is shown on separate lines and sent to the catalog");
            _ = ReportSelect.Parse(editor.Text);
        }
        Fill(window, "DocumentSql", "SELECT вид FROM расписание");
        Assert(!window.Controls.Find("DocumentExport", true).Single().Enabled, "Editing SQL clears the previous export result");
    }

    private static void VerifyReportFiles(System.Reflection.Assembly documents)
    {
        var export = documents.GetType("ScheduleBureau.Documents.DocumentExport", throwOnError: true)!.GetMethod("Save")!;
        var path = Path.Combine(AppContext.BaseDirectory, "report-verification-" + Guid.NewGuid().ToString("N"));
        var fixture = new DocumentResult(["Дисциплина", "Текст"], [["Алгоритмы", "=2+2"]]);
        try
        {
            export.Invoke(null, [path + ".csv", fixture]);
            export.Invoke(null, [path + ".xlsx", fixture]);
            Assert(File.ReadAllText(path + ".csv").Contains("\"'=2+2\"", StringComparison.Ordinal), "CSV treats formula-like values as text");
            using var workbook = System.IO.Compression.ZipFile.OpenRead(path + ".xlsx");
            Assert(workbook.GetEntry("xl/workbook.xml") is not null && workbook.GetEntry("xl/styles.xml") is not null,
                "The workbook contains the expected parts");
            using var xml = workbook.GetEntry("xl/worksheets/sheet1.xml")!.Open();
            var sheet = System.Xml.Linq.XDocument.Load(xml);
            Assert(sheet.Descendants().Any(element => element.Name.LocalName == "t" && element.Value == "=2+2") &&
                sheet.Descendants().All(element => element.Name.LocalName != "f"), "The workbook stores text cells without formulas");
        }
        finally
        {
            File.Delete(path + ".csv");
            File.Delete(path + ".xlsx");
        }
    }

    private sealed class AnalyticsFixture : IAnalyticsCatalog
    {
        public static AnalyticsSnapshot Sample { get; } = new(
            Enumerable.Range(0, 12).Select(index => new AnalyticsPoint(
                new DateOnly(2026, 9, 21).AddDays(index * 7).ToString("dd.MM.yy"), 42 + (index * 13) % 31)).ToArray(),
            [new("лекция", 298), new("семинар", 210), new("лабораторная работа", 172)],
            [new("1-201", 176), new("2-410", 154), new("1-304", 149), new("2-210", 140),
                new("2-214", 131), new("3-105", 117), new("1-101", 96), new("2-309", 92)]);
        public int Loads { get; private set; }
        public (DateOnly From, DateOnly To, int? Faculty) LastFilters { get; private set; }
        public AnalyticsSeries? LastDetailSeries { get; private set; }
        public Task<AnalyticsSnapshot>? NextLoad { get; set; }

        public Task<AnalyticsSnapshot> LoadAsync(DateOnly from, DateOnly to, int? facultyId,
            CancellationToken cancellationToken)
        {
            Loads++;
            LastFilters = (from, to, facultyId);
            var next = NextLoad;
            NextLoad = null;
            return next?.WaitAsync(cancellationToken) ?? Task.FromResult(Sample);
        }

        public Task<IReadOnlyList<AnalyticsLesson>> DetailsAsync(DateOnly from, DateOnly to, int? facultyId,
            AnalyticsSeries series, string key, CancellationToken cancellationToken)
        {
            LastDetailSeries = series;
            return Task.FromResult<IReadOnlyList<AnalyticsLesson>>(
                [new(from, new TimeOnly(8, 30), new TimeOnly(10, 5), "лекция", "1-201", "Алгоритмы")]);
        }
    }

    private static void ChooseLessonOption(Form lesson, string controlName)
    {
        var choices = (ComboBox)lesson.Controls.Find(controlName, true).Single();
        choices.SelectedItem = choices.Items.OfType<LessonOption>().First(option => option.Value.Length > 0);
    }

    private static async Task VerifyAnalyticsModuleAsync(string? previewFile)
    {
        var catalog = new AnalyticsFixture();
        using var dashboard = await ModuleLoader.LoadAnalytics().CreateViewAsync(
            new(new FixtureCatalog(), catalog, CanChooseFaculty: true), CancellationToken.None);
        using var form = new Form
        {
            ClientSize = new(1120, 680), ShowInTaskbar = false, Opacity = 0,
            StartPosition = FormStartPosition.Manual
        };
        dashboard.Dock = DockStyle.Fill;
        form.Controls.Add(dashboard);
        form.Show();
        await Task.Delay(150);
        var from = (DateTimePicker)dashboard.Controls.Find("AnalyticsFrom", true).Single();
        var to = (DateTimePicker)dashboard.Controls.Find("AnalyticsTo", true).Single();
        var faculty = (ComboBox)dashboard.Controls.Find("AnalyticsFaculty", true).Single();
        var applied = dashboard.Controls.Find("AnalyticsAppliedPeriod", true).Single();
        var status = dashboard.Controls.Find("AnalyticsStatus", true).Single();
        var refresh = dashboard.Controls.Find("AnalyticsRefresh", true).Single();
        var exports = dashboard.Controls.Find("AnalyticsExport", true);
        var initial = applied.Text;
        Assert(initial.Contains($"{from.Value:dd.MM.yyyy}") && exports.Length == 3 && exports.All(button => button.Enabled),
            "The initial snapshot shows the applied range and can be exported");

        from.Value = from.Value.AddDays(7);
        faculty.SelectedIndex = 1;
        Assert(catalog.Loads == 1 && applied.Text == initial && status.Visible && status.Text.Contains("Обновить") &&
            exports.All(button => !button.Enabled), "New filter values mark the previous snapshot and block exporting it by mistake");
        var inFlight = new TaskCompletionSource<AnalyticsSnapshot>(TaskCreationOptions.RunContinuationsAsynchronously);
        catalog.NextLoad = inFlight.Task;
        Click(form, "AnalyticsRefresh");
        var requestedEnd = to.Value;
        Assert(catalog.Loads == 2 && catalog.LastFilters == (DateOnly.FromDateTime(from.Value), DateOnly.FromDateTime(requestedEnd), 1),
            "Dashboard refresh captures both dates and the selected faculty");
        to.Value = to.Value.AddDays(-1);
        inFlight.SetResult(AnalyticsFixture.Sample);
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(4));
        await WaitUntilAsync(() => refresh.Enabled, deadline.Token);
        Assert(applied.Text.Contains($"{requestedEnd:dd.MM.yyyy}") && status.Text.Contains("Обновить") &&
            exports.All(button => !button.Enabled), "A late response is labelled with the filters it actually used");
        Click(form, "AnalyticsRefresh");
        Assert(catalog.Loads == 3 && applied.Text.Contains($"{to.Value:dd.MM.yyyy}") &&
            applied.Text.Contains("Проверочный факультет") && !status.Visible && exports.All(button => button.Enabled),
            "Applying all selected filters updates the labels and enables export again");
        var weeks = (CartesianChart)dashboard.Controls.Find("WeeksChart", true).Single();
        var kinds = (PieChart)dashboard.Controls.Find("KindsChart", true).Single();
        var rooms = (CartesianChart)dashboard.Controls.Find("RoomsChart", true).Single();
        Assert(weeks.Series.Count() == 1 && kinds.Series.Count() == 3 && rooms.Series.Count() == 1,
            "All three charts received fixture data");
        Assert(weeks.XAxes.Single().Name == "Неделя" && weeks.YAxes.Single().Name == "Количество занятий" &&
            rooms.XAxes.Single().Name == "Часы занятий" && rooms.YAxes.Single().Name == "Аудитория",
            "Both Cartesian charts label their axes");
        Assert(weeks.ZoomMode == LiveChartsCore.Measure.ZoomAndPanMode.X &&
            rooms.ZoomMode == LiveChartsCore.Measure.ZoomAndPanMode.Y, "Both categorical axes allow zooming");
        weeks.XAxes.Single().MinLimit = 1;
        weeks.XAxes.Single().MaxLimit = 4;
        weeks.ContextMenuStrip!.Items[0].PerformClick();
        Assert(weeks.XAxes.Single().MinLimit is null && weeks.XAxes.Single().MaxLimit is null, "Zoom resets to the full range");
        using (var detailsDeadline = new CancellationTokenSource(TimeSpan.FromSeconds(4)))
        {
            var details = await OpenDialogAsync(form, "AnalyticsDetailsKinds", "AnalyticsDetails", detailsDeadline.Token);
            var rows = (DataGridView)details.Controls.Find("AnalyticsDetailGrid", true).Single();
            await WaitUntilAsync(() => catalog.LastDetailSeries == AnalyticsSeries.Kinds && rows.Rows.Count == 1 &&
                Equals(rows.Rows[0].Cells[3].Value, "Алгоритмы"), detailsDeadline.Token,
                "The breakdown lists the selected category's lessons");
            details.Close();
        }
        AssertPng(stream => new SKCartesianChart(weeks).SaveImage(stream));
        AssertPng(stream => new SKPieChart(kinds).SaveImage(stream));
        AssertPng(stream => new SKCartesianChart(rooms).SaveImage(stream));
        VerifyChartPdf(dashboard, new SKCartesianChart(weeks));
        if (previewFile is not null)
        {
            using var preview = new Bitmap(dashboard.Width, dashboard.Height);
            dashboard.DrawToBitmap(preview, new Rectangle(0, 0, preview.Width, preview.Height));
            preview.Save(previewFile, System.Drawing.Imaging.ImageFormat.Png);
        }

        var chartArea = (Panel)dashboard.Controls.Find("AnalyticsChartArea", true).Single();
        var weeksCard = weeks.Parent!;
        var kindsCard = kinds.Parent!;
        var roomsCard = rooms.Parent!;
        try
        {
            DesktopStyle.SetAppearance(new(DesktopTheme.Dark, DesktopLanguage.Russian, DesktopTextSize.Large));
            form.ClientSize = new(776, 400);
            await Task.Delay(150);
            var chartMinimum = 145 * dashboard.DeviceDpi / 96;
            Assert(weeks.Height >= chartMinimum && kinds.Height >= chartMinimum && rooms.Height >= chartMinimum,
                "All three plots remain readable in a short window with large text");
            Assert(chartArea.VerticalScroll.Visible && !chartArea.HorizontalScroll.Visible &&
                kindsCard.Top > weeksCard.Top && roomsCard.Top > kindsCard.Top,
                "Narrow charts are stacked inside a vertically scrollable area");
            var folder = previewFile is null ? null : Path.GetDirectoryName(Path.GetFullPath(previewFile));
            if (folder is not null) { await SaveScreenAsync(form, folder, "dashboard-compact", CancellationToken.None); }

            var roomsTop = chartArea.PointToClient(rooms.PointToScreen(Point.Empty)).Y - chartArea.AutoScrollPosition.Y;
            chartArea.AutoScrollPosition = new(0, roomsTop);
            if (folder is not null) { await SaveScreenAsync(form, folder, "dashboard-compact-scrolled", CancellationToken.None); }
            var roomsPlot = chartArea.RectangleToClient(rooms.RectangleToScreen(rooms.ClientRectangle));
            Assert(chartArea.AutoScrollPosition.Y < 0 && chartArea.ClientRectangle.Contains(roomsPlot),
                $"Scrolling reveals the full rooms plot (viewport {chartArea.ClientRectangle}, plot {roomsPlot})");

            DesktopStyle.SetAppearance(new DesktopPreferences());
            form.ClientSize = new(1080, 580);
            await Task.Delay(150);
            Assert(!chartArea.VerticalScroll.Visible && !chartArea.HorizontalScroll.Visible &&
                kindsCard.Top == roomsCard.Top && kindsCard.Left < roomsCard.Left,
                "A wide window restores both lower charts side by side without scrollbars");
        }
        finally { DesktopStyle.SetAppearance(new DesktopPreferences()); }
    }

    private static void AssertPng(Action<Stream> save)
    {
        using var stream = new MemoryStream();
        save(stream);
        ReadOnlySpan<byte> signature = [137, 80, 78, 71, 13, 10, 26, 10];
        Assert(stream.Length > signature.Length && stream.ToArray().AsSpan().StartsWith(signature),
            "Chart export produced a PNG");
    }


    private static string? TakeSecret(string name)
    {
        var value = Environment.GetEnvironmentVariable(name);
        Environment.SetEnvironmentVariable(name, null);
        return string.IsNullOrEmpty(value) ? null : value;
    }

    private static NpgsqlDataSource Admin(string password) => NpgsqlDataSource.Create(new NpgsqlConnectionStringBuilder
    {
        Host = "127.0.0.1", Port = 5432, Database = Database, Username = "postgres", Password = password,
        IncludeErrorDetail = false, LogParameters = false, Timeout = 5, CommandTimeout = 15,
        Options = "-c log_parameter_max_length=0 -c log_parameter_max_length_on_error=0"
    }.ConnectionString);

    private static async Task ValidateDatabaseAsync(NpgsqlDataSource admin, CancellationToken token)
    {
        await using var command = admin.CreateCommand("""
            WITH applied AS (
                SELECT max(version) AS latest,array_agg(version ORDER BY version) AS versions FROM app.schema_migrations
            )
            SELECT current_database()='schedule_bureau_course_dev' AND latest BETWEEN 4 AND 17
                AND versions=ARRAY(SELECT generate_series(1,latest)) FROM applied
            """);
        Assert(await command.ExecuteScalarAsync(token) is true, "Only an up-to-date development database can be used");
    }

    private static async Task<long> AddUserAsync(NpgsqlDataSource admin, string login, string name, string password,
        string role, int? faculty, int? teacher, bool mustChange, CancellationToken token)
    {
        await using var command = admin.CreateCommand("SELECT app.provision_user($1,$2,$3,$4,$5,$6,$7)");
        command.Parameters.AddWithValue(NpgsqlDbType.Text, login);
        command.Parameters.AddWithValue(NpgsqlDbType.Text, name);
        command.Parameters.AddWithValue(NpgsqlDbType.Text, password);
        command.Parameters.AddWithValue(NpgsqlDbType.Text, role);
        command.Parameters.AddWithValue(NpgsqlDbType.Integer, (object?)faculty ?? DBNull.Value);
        command.Parameters.AddWithValue(NpgsqlDbType.Integer, (object?)teacher ?? DBNull.Value);
        command.Parameters.AddWithValue(NpgsqlDbType.Boolean, mustChange);
        return (long)(await command.ExecuteScalarAsync(token))!;
    }

    private static async Task<int> ProvisionAsync(string adminPassword, string login, string name,
        string role, string faculty, string teacher)
    {
        var password = TakeSecret("SB_PROVISION_PASSWORD");
        if (password is null || !ApplicationPassword.IsValid(password))
        {
            Console.Error.WriteLine("Use at least 12 characters and at most 72 UTF-8 bytes for the initial application password.");
            return 4;
        }
        try
        {
            await using var admin = Admin(adminPassword);
            await ValidateDatabaseAsync(admin, CancellationToken.None);
            await AddUserAsync(admin, login, name, password, role,
                faculty == "-" ? null : int.Parse(faculty), teacher == "-" ? null : int.Parse(teacher),
                true, CancellationToken.None);
            Console.WriteLine("Application profile created. Password change required at first sign-in.");
            return 0;
        }
        catch (PostgresException ex) when (ex.SqlState == "22023")
        {
            Console.Error.WriteLine("Profile parameters were rejected. Check the login, display name and scope for the chosen role.");
            return 3;
        }
        catch (PostgresException ex) when (ex.SqlState == "23505")
        {
            Console.Error.WriteLine("This login or assigned teacher already has an application profile.");
            return 3;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"Profile creation failed: {ex.GetType().Name} {(ex as PostgresException)?.SqlState}");
            return 3;
        }
    }

    private static async Task<int> VerifyAsync(string adminPassword, string clientPassword)
    {
        var login = "verification_" + RandomNumberGenerator.GetHexString(12, lowercase: true);
        var initial = RandomNumberGenerator.GetHexString(40);
        var replacement = RandomNumberGenerator.GetHexString(40);
        await using var admin = Admin(adminPassword);
        await using var client = new PostgresApplicationGateway(clientPassword);
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(65));
        var token = deadline.Token;
        long? userId = null;
        int count = 0;
        var directoriesOpened = 0;
        var scheduleOpened = 0;
        var lessonRows = 0;
        var documentsOpened = 0;
        var supportOpened = 0;
        var manualSqlVerified = false;
        string step = "fixture";
        Task? workflow = null;
        var verified = false;
        try
        {
            await ValidateDatabaseAsync(admin, token);
            userId = await AddUserAsync(admin, login, "Temporary verification", initial, "administrator",
                null, null, false, token);
            await using (var command = admin.CreateCommand("""SELECT count(*) FROM public."Факультет" """))
            {
                count = Convert.ToInt32(await command.ExecuteScalarAsync(token));
            }
            step = "first sign-in";
            workflow = StartWorkflowAsync(client);
            var first = await WaitForWindowAsync<LoginWindow>(token);
            var firstModel = first.Model;
            Click(first, "SignInButton");
            Assert(firstModel.Status == "Введите логин и пароль.", "Empty fields");
            FillLogin(first, login, replacement);
            await WaitUntilAsync(() => !firstModel.IsBusy && firstModel.Status.Contains("Проверьте логин", StringComparison.Ordinal), token);
            FillLogin(first, login, initial);
            var workspace = await WaitForWindowAsync<WorkspaceWindow>(token);
            var previous = firstModel.Session!;
            var model = workspace.Model;
            step = "dynamic menu and faculty module";
            Assert(workspace.ApplicationMenu.Items.Count == 6 &&
                workspace.ApplicationMenu.Items[0] is ToolStripMenuItem,
                "Menu has six rendered sections");
            var leaves = model.Menu.SelectMany(section => section.Children).ToArray();
            Assert(leaves.Length == 28 && leaves.All(item => item.Enabled), "Active menu from PostgreSQL");
            Assert(!typeof(WorkspaceWindow).Assembly.GetReferencedAssemblies().Any(a => a.Name == ModuleLoader.FacultyAssemblyName),
                "Functional DLL cannot be statically referenced");
            InvokeMenu(model, "Факультеты");
            await WaitUntilAsync(() => model.Content is not null || model.Status.StartsWith("Не удалось", StringComparison.Ordinal), token);
            var grid = model.Content?.Controls.Find("FacultyGrid", true).SingleOrDefault() as DataGridView;
            Assert(grid is { ReadOnly: true, DataSource: IEnumerable<FacultyRow> rows } && rows.Count() == count
                && model.Content!.GetType().Assembly.GetName().Name == ModuleLoader.FacultyAssemblyName, "Real faculty rows in DLL");

            step = "resource directory menus";
            var referenceCaptions = new[] { "Кафедры", "Специальности", "Учебные группы", "Преподаватели", "Должности",
                "Учёные степени", "Дисциплины", "Формы контроля", "Аудитории", "Учебные планы", "Обучение групп",
                "Формы контроля дисциплин", "Закрепление аудиторий", "Степени преподавателей" };
            foreach (var caption in referenceCaptions)
            {
                var previousView = model.Content;
                InvokeMenu(model, caption);
                await WaitUntilAsync(() => model.Content != previousView ||
                    model.Status.StartsWith("Не удалось", StringComparison.Ordinal), token);
                Assert(model.Content != previousView &&
                    model.Content?.Controls.Find("DirectoryGrid", true).SingleOrDefault() is DataGridView { ReadOnly: true },
                    $"A live directory did not open: {caption}");
                directoriesOpened++;
            }
            if (model.Menu.SelectMany(section => section.Children)
                .Any(item => item.Caption == "Преподаватели" && item.Enabled))
            {
                var options = await client.Directory(previous, "reference.teachers").OptionsAsync(token);
                Assert(options.Keys.Order().SequenceEqual(new[] { "Код должности", "Код кафедры", "Учёное звание" }.Order()),
                    "Teacher field options from PostgreSQL");
            }

            foreach (var caption in new[] { "Занятия", "Назначения групп", "Назначения преподавателей" }
                         .Where(caption => model.Menu.SelectMany(section => section.Children)
                             .Any(item => item.Caption == caption && item.Enabled)))
            {
                step = $"schedule menu «{caption}»";
                var previousView = model.Content;
                InvokeMenu(model, caption);
                await WaitUntilAsync(() => model.Content != previousView ||
                    model.Status.StartsWith("Не удалось", StringComparison.Ordinal), token);
                var lessonsPage = caption == "Занятия";
                var scheduleGrid = model.Content?.Controls.Find(lessonsPage ? "LessonsGrid" : "AssignmentGrid", true)
                    .SingleOrDefault() as DataGridView;
                Assert(model.Content != previousView && scheduleGrid is { ReadOnly: true }, $"A schedule page did not open: {caption}");
                if (lessonsPage) { lessonRows = scheduleGrid!.Rows.Count; }
                else
                {
                    Assert(scheduleGrid!.Columns[0].HeaderText == (caption == "Назначения групп" ? "Учебная группа" : "Преподаватель"),
                        "A schedule assignment page has its own fields");
                }
                scheduleOpened++;
            }
            if (scheduleOpened > 0)
            {
                step = "schedule editor options";
                var schedule = client.Schedule(previous);
                var options = await schedule.OptionsAsync(token);
                Assert(options.Any(option => option is { Field: "kind", Value: "лекция" }), "Lesson type options from PostgreSQL");
                Assert(options.Any(option => option.Field == "group1") && options.Any(option => option.Field == "group2"),
                    "Both subgroup options are loaded from PostgreSQL");
                await schedule.TermsAsync(token);
                await schedule.ClosedDaysAsync(token);
                if (lessonRows > 0)
                {
                    step = "opening the assignment editor";
                    var assignment = await OpenDialogAsync(workspace, "LessonEdit", "AssignmentEditor", token);
                    Assert(assignment.Controls.Find("AssignmentPicker", true).SingleOrDefault() is CheckedListBox,
                        "The assignment editor opens with its own picker");
                    assignment.Close();
                    step = "opening the lesson editor";
                    var previousView = model.Content;
                    InvokeMenu(model, "Занятия");
                    await WaitUntilAsync(() => model.Content != previousView, token, "The lesson list reopens");
                    var editor = await OpenDialogAsync(workspace, "LessonEdit", "LessonEditor", token);
                    Assert(editor.Controls.Find("LessonDiscipline", true).SingleOrDefault() is ComboBox
                        { SelectedItem: LessonOption }, "Lesson editor loads the selected subject");
                    editor.Close();
                    step = "opening the closed-days calendar";
                    using var closedDays = await OpenDialogAsync(workspace, "LessonClosedDays", "ClosedDays", token);
                    closedDays.Close();
                }
            }

            foreach (var caption in new[] { "Расписание группы", "Расписание факультета", "Расписание преподавателя", "SQL-запрос" }
                         .Where(caption => leaves.Any(item => item.Caption == caption && item.Enabled)))
            {
                step = $"document «{caption}»";
                var previousView = model.Content;
                InvokeMenu(model, caption);
                await WaitUntilAsync(() => model.Content != previousView || model.Status.StartsWith("Не удалось", StringComparison.Ordinal),
                    token, $"The document page opens: {caption}");
                var documentGrid = model.Content?.Controls.Find("DocumentGrid", true).SingleOrDefault() as DataGridView;
                Assert(model.Content != previousView && documentGrid is { ReadOnly: true }, $"A document page did not open: {caption}");
                Click(workspace, "DocumentRun");
                await WaitUntilAsync(() => documentGrid!.Columns.Count > 0, token, $"The document preview loads: {caption}");
                documentsOpened++;
            }
            if (leaves.Any(item => item.Caption == "SQL-запрос" && item.Enabled))
            {
                step = "manual SQL with bound values";
                var result = await client.Documents(previous, "documents.sql").QueryAsync(
                    "SELECT вид, COUNT(*) AS занятий FROM расписание WHERE дата >= '2000-01-01' GROUP BY вид ORDER BY занятий DESC LIMIT 4;", token);
                Assert(result.Columns.SequenceEqual(new[] { "вид", "занятий" }) && result.Rows.Count <= 4,
                    "The manual SELECT uses PostgreSQL grouping and date parameters");
                manualSqlVerified = true;
            }

            step = "opening settings and help";
            supportOpened = await VerifyLiveSupportAsync(client, previous, model, token);

            step = "analytics";
            if (model.Menu.SelectMany(section => section.Children)
                .Any(item => item.Caption == "Панель расписания" && item.Enabled))
            {
                var previousView = model.Content;
                InvokeMenu(model, "Панель расписания");
                await WaitUntilAsync(() => model.Content != previousView ||
                    model.Status.StartsWith("Не удалось", StringComparison.Ordinal), token);
                Assert(model.Content?.Controls.Find("WeeksChart", true).SingleOrDefault() is CartesianChart,
                    "Analytics opened through the live catalog");
            }

            step = "change password and return";
            workspace.BeginInvoke(new Action(() => InvokeMenu(model, "Сменить пароль")));
            var password = await WaitForWindowAsync<PasswordWindow>(token);
            Fill(password, "OldPassword", initial);
            Fill(password, "NewPassword", replacement);
            Fill(password, "Confirmation", replacement);
            Click(password, "SaveButton");
            var second = await WaitForWindowAsync<LoginWindow>(token, first);
            await AssertRevokedAsync(client, previous, token);
            FillLogin(second, login, replacement);
            var following = await WaitForWindowAsync<WorkspaceWindow>(token, workspace);
            var latest = second.Model.Session!;

            step = "sign out and revoke session";
            InvokeMenu(following.Model, "Выход");
            var end = await WaitForWindowAsync<LoginWindow>(token, second);
            await AssertRevokedAsync(client, latest, token);
            end.Close();
            await workflow.WaitAsync(token);
            step = "access for inspector, methodist and teacher";
            await VerifyScopedRolesAsync(admin, client, token);
            verified = true;
        }
        catch (Exception ex)
        {
            var detail = ex is TimeoutException or InvalidOperationException ? ex.Message : (ex as PostgresException)?.SqlState;
            Console.Error.WriteLine($"Verification failed at {step}: {ex.GetType().Name} {detail}");
        }
        finally
        {
            foreach (Form window in Application.OpenForms.Cast<Form>().Reverse().ToArray()) { window.Close(); }
            if (workflow is { IsCompleted: false })
            {
                try { await workflow.WaitAsync(TimeSpan.FromSeconds(6)); }
                catch (Exception) { verified = false; }
            }
            if (userId is long id)
            {
                try
                {
                    await RemoveVerificationUserAsync(admin, id, login);
                }
                catch (Exception)
                {
                    Console.Error.WriteLine("Temporary profile cleanup could not be confirmed.");
                    verified = false;
                }
            }
        }
        if (!verified) { return 3; }
        Console.WriteLine(JsonSerializer.Serialize(new
        {
            success = true, database = Database, configuration = "Release", facultyRows = count, directoriesOpened,
            scheduleOpened, lessonRows, documentsOpened, manualSqlVerified, supportOpened, rolesVerified = 4,
            menu = true, dynamicModule = true, passwordChange = true, sessionRevocation = true, fixtureCleanup = true
        }));
        return 0;
    }

    private static void InvokeMenu(WorkspaceViewModel model, string caption)
    {
        var item = model.Menu.SelectMany(section => section.Children).Single(entry => entry.Caption == caption);
        Assert(item.Enabled && item.Command?.CanExecute(null) == true, "Menu command not available");
        item.Command!.Execute(null);
    }

    private static void FillLogin(LoginWindow window, string login, string password)
    {
        Fill(window, "LoginInput", login);
        Fill(window, "PasswordInput", password);
        Click(window, "SignInButton");
    }

    private static void Click(Form window, string name)
    {
        var button = (Button)window.Controls.Find(name, true).Single();
        button.PerformClick();
    }

    private static void Fill(Form window, string name, string value) =>
        ((TextBox)window.Controls.Find(name, true).Single()).Text = value;

    private static async Task<T> WaitForWindowAsync<T>(CancellationToken token, T? previous = null) where T : Form
    {
        T? found = null;
        await WaitUntilAsync(() => (found = Application.OpenForms.OfType<T>().LastOrDefault(w => w.Visible && w != previous)) is not null, token);
        return found!;
    }

    private static async Task StartWorkflowAsync(PostgresApplicationGateway client)
    {
        await Task.Yield();
        await ApplicationWorkflow.RunAsync(client);
    }

    private static async Task WaitUntilAsync(Func<bool> predicate, CancellationToken token, string? expectation = null)
    {
        try { while (!predicate()) { await Task.Delay(30, token); } }
        catch (OperationCanceledException) when (expectation is not null) { throw new TimeoutException(expectation); }
    }

    private static async Task AssertRevokedAsync(PostgresApplicationGateway client, ApplicationSession session, CancellationToken token)
    {
        try { await client.GetMenuAsync(session, token); }
        catch (PostgresException ex) when (ex.SqlState == "28000") { return; }
        throw new InvalidOperationException("Session survives revocation");
    }

    private static void Assert(bool condition, string reason)
    {
        if (!condition) { throw new InvalidOperationException(reason); }
    }
}

using System.Drawing.Imaging;
using System.Reflection;
using System.Security.Cryptography;
using LiveChartsCore.SkiaSharpView.SKCharts;
using Npgsql;
using NpgsqlTypes;
using ScheduleBureau.App;
using ScheduleBureau.Contracts;
using ScheduleBureau.Data;

namespace ScheduleBureau.AuthVerification;

internal static partial class Program
{
    private static async Task<int> VerifyProfileAsync(string login, string password, string clientPassword)
    {
        await using var gateway = new PostgresApplicationGateway(clientPassword);
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var stage = "PostgreSQL connection";
        try
        {
            await gateway.CheckConnectionAsync(deadline.Token);
            stage = "application login";
            var session = await gateway.SignInAsync(login, password, deadline.Token);
            if (session is null)
            {
                Console.WriteLine("PROFILE_PASSWORD_NOT_ACCEPTED");
                return 5;
            }
            try
            {
                var menu = await gateway.GetMenuAsync(session, deadline.Token);
                var passwordMenu = menu.Any(item => item.Code == "account.password" && item.CanEdit);
                var scheduleMenu = menu.Any(item => item.Code == "schedule.lessons" && item.CanRead);
                Assert(passwordMenu && (session.MustChangePassword ? !scheduleMenu : scheduleMenu),
                    "The application profile has the expected menu");
                Console.WriteLine($"PROFILE_SIGN_IN_OK role={session.RoleCode} password_change_required={session.MustChangePassword.ToString().ToLowerInvariant()}");
                return 0;
            }
            finally { await gateway.SignOutAsync(session, CancellationToken.None); }
        }
        catch (PostgresException problem)
        {
            Console.WriteLine($"PROFILE_CHECK_FAILED {stage} SQLSTATE {problem.SqlState}");
            return 3;
        }
        catch (Exception problem)
        {
            Console.WriteLine($"PROFILE_CHECK_FAILED {stage} {problem.GetType().Name}");
            return 3;
        }
    }

    private static async Task VerifyAdaptiveLayoutAsync(string? previewFile)
    {
        try
        {
            DesktopStyle.SetAppearance(new DesktopPreferences(DesktopTheme.Dark, DesktopLanguage.Russian, DesktopTextSize.Large));
            await using var gateway = new PostgresApplicationGateway("");
            var message = "Не удалось выполнить вход. Проверьте подключение к рабочей базе.";
            using (var login = new LoginWindow(new LoginViewModel(gateway, message)))
            {
                login.ShowInTaskbar = false;
                login.Opacity = 0;
                DesktopStyle.Apply(login);
                login.Show();
                AssertDialogFits(login, "LoginInput", "PasswordInput", "SignInButton");
                var heightWithError = login.ClientSize.Height;
                if (previewFile is not null)
                {
                    var folder = Path.GetDirectoryName(Path.GetFullPath(previewFile))!;
                    await SaveScreenAsync(login, folder, "login-large", CancellationToken.None);
                }
                Click(login, "SignInButton");
                AssertDialogFits(login, "PasswordInput", "SignInButton");
                Assert(login.ClientSize.Height <= heightWithError, "The form adapts when the message becomes shorter");
            }

            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(8));
            var token = timeout.Token;
            var schedule = new ScheduleAccess(new ScheduleFixture(), true, true, true, new(true, true, true), new(true, true), true);
            using var lessons = await ModuleLoader.LoadSchedule("schedule.lessons").CreateViewAsync(
                new ModuleContext(new FixtureCatalog(), Schedule: schedule), token);
            using var window = TestWindow(lessons);
            window.ClientSize = new(840, 620);
            window.Show();
            using (var calendar = await OpenDialogAsync(window, "LessonCalendar", "ScheduleCalendar", token))
            {
                AssertDialogFits(calendar, "TermCohort", "TermStart", "TermEnd", "TermSave");
                calendar.Close();
            }
            using (var lesson = await OpenDialogAsync(window, "LessonAdd", "LessonEditor", token))
            {
                AssertDialogFits(lesson, "LessonDiscipline", "LessonGroups", "LessonTeachers", "LessonSave");
                lesson.Close();
            }

            using var faculties = await ModuleLoader.LoadFaculties().CreateViewAsync(
                new ModuleContext(new FixtureCatalog(), FacultyEditing: new FacultyEditing(new FacultyEditFixture(), true, true, true)), token);
            using var facultyWindow = TestWindow(faculties);
            facultyWindow.Show();
            using var faculty = await OpenDialogAsync(facultyWindow, "FacultyAddButton", "FacultyNameDialog", token);
            AssertDialogFits(faculty, "FacultyNameInput", "FacultySaveButton");
            Assert(faculty.Controls.Find("FacultyNameInput", true).Single() is TextBox { TextLength: 0, PlaceholderText.Length: > 0 } name &&
                faculty.ActiveControl != name,
                "A new faculty shows an example in its empty name field");
            faculty.Close();
        }
        finally { DesktopStyle.SetAppearance(new DesktopPreferences()); }
    }

    private static void AssertDialogFits(Form dialog, params string[] controlNames)
    {
        var heading = dialog.Controls[0].Controls.OfType<Label>().First();
        var controls = controlNames.Select(name => dialog.Controls.Find(name, true).Single()).Prepend(heading);
        Assert(!dialog.VerticalScroll.Visible && !dialog.HorizontalScroll.Visible,
            $"{dialog.Text} has unnecessary scroll bars at {dialog.ClientSize}");
        foreach (var control in controls)
        {
            var bounds = dialog.RectangleToClient(control.RectangleToScreen(control.ClientRectangle));
            Assert(control.Visible && dialog.ClientRectangle.Contains(bounds),
                $"{dialog.Text}: {control.Name} is outside the visible area at {bounds} in {dialog.ClientSize}");
        }
    }

    private static void VerifyChartPdf(Control dashboard, InMemorySkiaSharpChart chart)
    {
        var path = Path.Combine(AppContext.BaseDirectory, "chart-check-" + Guid.NewGuid().ToString("N") + ".pdf");
        try
        {
            var write = dashboard.GetType().GetMethod("WriteChart", BindingFlags.NonPublic | BindingFlags.Static)!;
            write.Invoke(null, [chart, path]);
            var bytes = File.ReadAllBytes(path);
            Assert(bytes.AsSpan().StartsWith("%PDF-"u8) && bytes.AsSpan().IndexOf("%%EOF"u8) > 0,
                "Chart export produced a finished PDF");
        }
        finally { File.Delete(path); }
    }

    private static async Task<int> VerifyLiveSupportAsync(PostgresApplicationGateway client, ApplicationSession session,
        WorkspaceViewModel workspace, CancellationToken token)
    {
        var menu = await client.GetMenuAsync(session, token);
        var supportRoutes = new (string Code, string ControlName)[]
        {
            ("account.settings", "ApplyAppearance"), ("help.about", "AboutCard"), ("help.guide", "GuidePicture")
        };
        foreach (var (code, controlName) in supportRoutes)
        {
            var previous = workspace.Content;
            await workspace.OpenAsync(menu.Single(item => item.Code == code));
            Assert(workspace.Content != previous && workspace.Content?.Controls.Find(controlName, true).Length == 1,
                $"Live support route {code}");
        }
        return supportRoutes.Length;
    }

    private static async Task VerifyScopedRolesAsync(NpgsqlDataSource admin, PostgresApplicationGateway client,
        CancellationToken token)
    {
        await using var findScope = admin.CreateCommand("""
            SELECT (SELECT min(id) FROM public."Факультет"),
                (SELECT min(t.id) FROM public."Преподаватель" t
                 WHERE NOT EXISTS (SELECT FROM app.users u WHERE u.teacher_id=t.id))
            """);
        int faculty;
        int teacher;
        await using (var scope = await findScope.ExecuteReaderAsync(token))
        {
            Assert(await scope.ReadAsync(token) && !scope.IsDBNull(0) && !scope.IsDBNull(1), "Available role fixtures");
            faculty = scope.GetInt32(0);
            teacher = scope.GetInt32(1);
        }
        foreach (var role in new[] { "inspector", "methodist", "teacher" })
        {
            var login = $"verification_{role}_{RandomNumberGenerator.GetHexString(12, lowercase: true)}";
            var password = RandomNumberGenerator.GetHexString(40);
            var isTeacher = role == "teacher";
            var canEdit = role == "inspector";
            var id = await AddUserAsync(admin, login, "Temporary verification", password, role,
                isTeacher ? null : faculty, isTeacher ? teacher : null, false, token);
            try
            {
                var session = await client.SignInAsync(login, password, token);
                Assert(session is not null && session.RoleCode == role && session.FacultyId == (isTeacher ? null : faculty),
                    $"Role sign-in for {role}");
                var menu = await client.GetMenuAsync(session!, token);
                Assert(menu.Any(item => item.Code == "documents.faculty" && item.CanRead) != isTeacher &&
                    menu.Any(item => item.Code == "reference.faculties" && item.CanRead) != isTeacher,
                    $"Role-specific sections for {role}");
                var lessons = menu.Single(item => item.Code == "schedule.lessons");
                using var workspace = new WorkspaceViewModel(client, session!, menu, () => PasswordDialogResult.Cancelled);
                await workspace.OpenAsync(lessons);
                using var page = workspace.Content;
                Assert(page?.Controls.Find("LessonsGrid", true).SingleOrDefault() is DataGridView &&
                    (page.Controls.Find("LessonAdd", true).Length == 1) == canEdit &&
                    (page.Controls.Find("LessonEdit", true).Length == 1) == canEdit &&
                    page.Controls.Find("LessonDelete", true).Length == 0, $"Schedule actions for {role}");
                await client.SignOutAsync(session!, token);
            }
            finally { await RemoveVerificationUserAsync(admin, id, login); }
        }
    }

    private static async Task RemoveVerificationUserAsync(NpgsqlDataSource admin, long id, string login)
    {
        await using var cleanup = admin.CreateCommand("DELETE FROM app.users WHERE user_id=$1 AND login=$2");
        cleanup.Parameters.AddWithValue(NpgsqlDbType.Bigint, id);
        cleanup.Parameters.AddWithValue(NpgsqlDbType.Text, login);
        Assert(await cleanup.ExecuteNonQueryAsync() == 1, "Fixture cleanup");
    }

    private static async Task VerifyPreferencesAsync()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "appearance-check-" + Guid.NewGuid().ToString("N") + ".json");
        var model = new SupportAccess(preferences =>
        {
            AppearanceStore.Save(preferences, path);
            DesktopStyle.SetAppearance(AppearanceStore.Load(path));
        });
        try
        {
            using var view = await ModuleLoader.LoadSupport("account.settings").CreateViewAsync(
                new ModuleContext(new FixtureCatalog(), Support: model), CancellationToken.None);
            using var window = TestWindow(view);
            window.Show();
            var oldSize = window.Font.SizeInPoints;
            ((ComboBox)view.Controls.Find("ThemeChoice", true).Single()).SelectedIndex = 1;
            ((ComboBox)view.Controls.Find("LanguageChoice", true).Single()).SelectedIndex = 1;
            ((ComboBox)view.Controls.Find("SizeChoice", true).Single()).SelectedIndex = 2;
            Click(window, "ApplyAppearance");
            Assert(DesktopStyle.Appearance == new DesktopPreferences(DesktopTheme.Dark, DesktopLanguage.English, DesktopTextSize.Large)
                && AppearanceStore.Load(path) == DesktopStyle.Appearance, "Appearance preferences survive a reload");
            Assert(view.Controls.Find("ApplyAppearance", true).Single().Text == "Apply" &&
                view.BackColor != DesktopStyle.Canvas && window.Font.SizeInPoints > oldSize,
                "The theme, language and text size change in the open window");
            Click(window, "ResetAppearance");
            Assert(DesktopStyle.Appearance == new DesktopPreferences() &&
                view.Controls.Find("ApplyAppearance", true).Single().Text == "Применить", "The default appearance can be restored");
        }
        finally
        {
            DesktopStyle.SetAppearance(new DesktopPreferences());
            File.Delete(path);
        }
    }

    private static async Task VerifyAuditViewAsync()
    {
        var catalog = new AuditFixture();
        using var view = await ModuleLoader.LoadSupport("account.audit").CreateViewAsync(
            new(new FixtureCatalog(), Audit: catalog), CancellationToken.None);
        using var window = TestWindow(view);
        window.Show();
        var grid = (DataGridView)view.Controls.Find("AuditGrid", true).Single();
        Assert(grid.Rows.Count == 2 && grid.Columns.Count == 7, "The audit screen displays event metadata");
        Fill(window, "AuditSearch", "23505");
        Assert(grid.Rows.Count == 1 && Equals(grid.Rows[0].Cells[5].Value, "Отказ"),
            "The audit search includes the SQL error code");
    }

    private sealed class AuditFixture : IAuditCatalog
    {
        public Task<IReadOnlyList<AuditEvent>> ListAsync(DateOnly from, DateOnly to, CancellationToken token) =>
            Task.FromResult<IReadOnlyList<AuditEvent>>(
                [new(DateTime.UtcNow, "Пользователь", "insert", "Факультеты", "123", "success", null),
                 new(DateTime.UtcNow, "Пользователь", "operation", "Факультеты", null, "failure", "23505")]);
    }

    private static async Task VerifyGuideAsync(string? previewFile)
    {
        var layouts = new[]
        {
            (Appearance: new DesktopPreferences(), Size: new Size(1120, 620), SideBySide: true, Section: "Справочники и учебный план",
                Preview: "guide-preview"),
            (Appearance: new DesktopPreferences(DesktopTheme.Dark, DesktopLanguage.English, DesktopTextSize.Large),
                Size: new Size(800, 520), SideBySide: false, Section: "Analytics", Preview: "guide-large-dark")
        };
        try
        {
            foreach (var layout in layouts)
            {
                DesktopStyle.SetAppearance(layout.Appearance);
                using var guide = await ModuleLoader.LoadSupport("help.guide").CreateViewAsync(
                    new(new FixtureCatalog()), CancellationToken.None);
                using var window = TestWindow(guide);
                window.ClientSize = layout.Size;
                window.Show();

                var contents = (ListBox)guide.Controls.Find("GuideContents", true).Single();
                var article = (ScrollableControl)guide.Controls.Find("GuideArticle", true).Single();
                var heading = guide.Controls.Find("GuideHeading", true).Single();
                var picture = (PictureBox)guide.Controls.Find("GuidePicture", true).Single();
                var numbers = guide.Controls.Find("GuideStepNumber", true);
                var instructions = guide.Controls.Find("GuideStep", true);
                Assert(contents.Items.Count == 9 && contents.Items.Contains(layout.Section), "Localized guide topics cover the core workflows");
                for (var index = 0; index < contents.Items.Count; index++)
                {
                    contents.SelectedIndex = index;
                    var visibleSteps = instructions.Where(step => step.Visible).ToArray();
                    Assert(heading.Text == contents.GetItemText(contents.Items[index]) && visibleSteps.Length >= 3 &&
                        numbers.Where(number => number.Visible).Select(number => number.Text)
                            .SequenceEqual(Enumerable.Range(1, visibleSteps.Length).Select(number => number.ToString())),
                        "Selecting a topic displays its numbered steps");
                    Assert(visibleSteps.All(step => step.Text.Length > 0 && step.Text.IndexOfAny(['\u2013', '\u2014', '\u2192']) < 0),
                        "Guide instructions use words for menu navigation");
                    Assert(picture is { Visible: true, Image: { Width: > 200, Height: > 200 } image } &&
                        picture.Width <= 450 * picture.DeviceDpi / 96 && picture.Height <= 245 * picture.DeviceDpi / 96 &&
                        Math.Abs(picture.Width - (double)picture.Height * image.Width / image.Height) < 3 &&
                        !article.HorizontalScroll.Visible,
                        "Screenshots are scaled proportionally and fit the article");
                    var screenshot = picture.PointToScreen(Point.Empty);
                    var firstStep = visibleSteps[0].PointToScreen(Point.Empty);
                    var lastStep = visibleSteps[^1].PointToScreen(Point.Empty);
                    Assert(layout.SideBySide
                            ? screenshot.X > firstStep.X + visibleSteps[0].Width && !article.VerticalScroll.Visible
                            : screenshot.Y > lastStep.Y + visibleSteps[^1].Height,
                        "Screenshots appear beside the steps on wide screens and below them on narrow screens");
                }
                if (previewFile is not null)
                {
                    contents.SelectedItem = layout.Section;
                    await SaveScreenAsync(window, Path.GetDirectoryName(Path.GetFullPath(previewFile))!,
                        layout.Preview, CancellationToken.None);
                }
            }
        }
        finally { DesktopStyle.SetAppearance(new DesktopPreferences()); }
    }

    private static async Task VerifyWorkspaceEmblemAsync(string? previewFile)
    {
        await using var gateway = new PostgresApplicationGateway("");
        var session = new ApplicationSession("fixture", "fixture", "Алексей Новиков", "administrator", "Администратор", null, false);
        MenuItemAccess[] menu =
        [
            new(1, null, "schedule", "Расписание", 10, "group", null, null, true, false, false, false, false),
            new(2, null, "reference", "Справочники", 20, "group", null, null, true, false, false, false, false),
            new(3, null, "documents", "Документы", 30, "group", null, null, true, false, false, false, false),
            new(4, null, "analytics", "Аналитика", 40, "group", null, null, true, false, false, false, false),
            new(5, null, "account", "Разное", 50, "group", null, null, true, false, false, false, false),
            new(6, null, "help", "Справка", 60, "group", null, null, true, false, false, false, false),
            new(7, 1, "schedule.lessons", "Занятия", 10, "module", "ScheduleBureau.Schedule.dll", "LessonsPage", true, true, false, false, false),
            new(8, 2, "reference.faculties", "Факультеты", 10, "module", "ScheduleBureau.Reference.dll", "FacultiesPage", true, true, false, false, false),
            new(9, 3, "documents.group", "Расписание группы", 10, "module", "ScheduleBureau.Documents.dll", "GroupSchedulePage", true, true, false, false, false),
            new(10, 4, "analytics.dashboard", "Панель расписания", 10, "module", "ScheduleBureau.Analytics.dll", "DashboardPage", true, true, false, false, false),
            new(11, 5, "account.settings", "Настройка", 10, "module", "ScheduleBureau.Support.dll", "SettingsPage", true, true, false, false, false),
            new(12, 6, "help.about", "О программе", 10, "module", "ScheduleBureau.Support.dll", "AboutPage", true, true, false, false, false),
            new(13, 6, "help.guide", "Руководство пользователя", 20, "module", "ScheduleBureau.Support.dll", "UserGuidePage", true, true, false, false, false)
        ];
        using var model = new WorkspaceViewModel(gateway, session, menu, () => PasswordDialogResult.Cancelled);
        using var window = new WorkspaceWindow(model) { ClientSize = new(1120, 620), ShowInTaskbar = false, Opacity = 0 };
        DesktopStyle.Apply(window);
        window.Show();
        var emblem = (PictureBox)window.Controls.Find("WorkspaceEmblem", true).Single();
        var welcome = window.Controls.Find("WorkspaceWelcome", true).Single();
        var russianSize = emblem.Image?.Size;
        var initialWidth = emblem.Width;
        Assert(emblem.Visible && emblem.Image is not null && emblem.AccessibleName == "НЭТИ" && emblem.Parent == welcome &&
            Math.Abs(emblem.Left * 2 + emblem.Width - welcome.ClientSize.Width) <= 2 &&
            Math.Abs(emblem.Top * 2 + emblem.Height - welcome.ClientSize.Height) <= 2,
            "The Russian emblem is centered in the empty workspace");
        var folder = previewFile is null ? null : Path.GetDirectoryName(Path.GetFullPath(previewFile));
        if (folder is not null) { await SaveScreenAsync(window, folder, "workspace-start", CancellationToken.None); }

        var help = window.ApplicationMenu.Items.OfType<ToolStripMenuItem>().Single(item => item.Text == "Справка");
        var header = window.Controls.Find("WorkspaceHeader", true).Single();
        try
        {
            DesktopStyle.SetAppearance(new(DesktopTheme.Light, DesktopLanguage.English));
            var englishColor = emblem.Image;
            Assert(emblem.Visible && emblem.Parent == welcome && emblem.AccessibleName == "NETI" &&
                englishColor is not null && englishColor.Size != russianSize,
                "Changing the language swaps the centered emblem without reopening the workspace");
            if (folder is not null) { await SaveScreenAsync(window, folder, "workspace-start-english", CancellationToken.None); }

            help.DropDownItems[0].PerformClick();
            var about = window.Controls.Find("AboutCard", true).Single();
            Assert(emblem.Visible && emblem.Parent == header && emblem.Width < initialWidth && !welcome.Visible,
                "Opening a page moves the emblem to the header");
            Assert(about.Controls.OfType<Label>().All(label => !label.Text.Any(c => c is >= '\u0400' and <= '\u04ff')),
                "The entire About card uses English, including its description and author");

            DesktopStyle.SetAppearance(new(DesktopTheme.Dark, DesktopLanguage.English, DesktopTextSize.Large));
            window.Size = window.MinimumSize;
            help.DropDownItems[1].PerformClick();
            Assert(emblem.Visible && emblem.Parent == header && header.ClientRectangle.Contains(emblem.Bounds) &&
                emblem.Image is Bitmap englishWhite && !ReferenceEquals(englishWhite, englishColor) &&
                englishWhite.GetPixel(100, 100).ToArgb() == Color.White.ToArgb() &&
                window.Controls.Find("GuidePicture", true).Length == 1,
                "The compact emblem stays in the header when switching pages and uses the dark-theme version");
            if (folder is not null) { await SaveScreenAsync(window, folder, "workspace-open", CancellationToken.None); }

            DesktopStyle.SetAppearance(new(DesktopTheme.Dark, DesktopLanguage.Russian, DesktopTextSize.Large));
            Assert(emblem.Parent == header && emblem.AccessibleName == "НЭТИ" &&
                emblem.Image is Bitmap russianWhite && russianWhite.Size == russianSize &&
                russianWhite.GetPixel(100, 100).ToArgb() == Color.White.ToArgb(),
                "Changing the language also swaps the compact dark-theme emblem");
        }
        finally { DesktopStyle.SetAppearance(new DesktopPreferences()); }
    }

    private static async Task<int> VerifyExcelAutomationAsync()
    {
        using var page = await ModuleLoader.LoadDocuments("documents.group").CreateViewAsync(
            new(new FixtureCatalog(), Documents: new DocumentAccess(new DocumentFixture(), true)), CancellationToken.None);
        var automation = page.GetType().Assembly.GetType("ScheduleBureau.Documents.ExcelAutomation", throwOnError: true)!;
        if (automation.GetProperty("Available")!.GetValue(null) is not true)
        {
            Console.WriteLine("EXCEL_AUTOMATION_SERVER_UNAVAILABLE");
            return 0;
        }
        var path = Path.Combine(AppContext.BaseDirectory, "excel-verification-" + Guid.NewGuid().ToString("N") + ".xlsx");
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(25));
        try
        {
            var save = (Task)automation.GetMethod("SaveAsync", BindingFlags.Public | BindingFlags.Static)!
                .Invoke(null, [path, DocumentFixture.Preview, timeout.Token])!;
            await save.WaitAsync(timeout.Token);
            using var workbook = System.IO.Compression.ZipFile.OpenRead(path);
            Assert(workbook.GetEntry("xl/workbook.xml") is not null, "Excel returned a readable workbook");
            using var strings = new StreamReader(workbook.GetEntry("xl/sharedStrings.xml")!.Open());
            var values = await strings.ReadToEndAsync(timeout.Token);
            Assert(values.Contains("Дисциплина", StringComparison.Ordinal) && values.Contains("Алгоритмы", StringComparison.Ordinal),
                "Excel saved the report header and data");
            Console.WriteLine("EXCEL_AUTOMATION_VERIFICATION_PASSED");
            return 0;
        }
        catch (Exception problem)
        {
            Console.Error.WriteLine($"Excel verification failed: {problem.GetType().Name}: {problem.Message}");
            return 3;
        }
        finally { File.Delete(path); }
    }

    private static async Task<int> CaptureGuideAsync(string folder)
    {
        Directory.CreateDirectory(folder);
        DesktopStyle.SetAppearance(new DesktopPreferences());
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(25));
        var token = timeout.Token;
        try
        {
            await using var gateway = new PostgresApplicationGateway("");
            using (var login = new LoginWindow(new LoginViewModel(gateway, "")))
            {
                login.ShowInTaskbar = false;
                login.Opacity = 0;
                login.Show();
                await SaveScreenAsync(login, folder, "login", token);
            }
            var session = new ApplicationSession("fixture", "fixture", "Алексей Новиков", "administrator", "Администратор", null, false);
            using (var password = new PasswordWindow(new(gateway, session)))
            {
                password.ShowInTaskbar = false;
                password.Opacity = 0;
                password.Show();
                await SaveScreenAsync(password, folder, "password", token);
            }

            var groupRows = Enumerable.Range(1, 5).Select(id => new DirectoryRow(id,
                new Dictionary<string, string?>
                {
                    ["Шифр группы"] = $"АВТ-40{id}", ["Год набора"] = "2024", ["Количество студентов"] = (23 + id).ToString()
                }, new Dictionary<string, string?> { ["Факультет"] = "Автоматика и вычислительная техника" })).ToArray();
            await CapturePageAsync(await OpenDirectoryAsync("reference.groups", new DirectoryFixture(groupRows), true),
                folder, "reference", token);

            var schedule = new ScheduleAccess(new ScheduleFixture(), true, true, true, new(true, true, true), new(true, true), true);
            var context = new ModuleContext(new FixtureCatalog(), Schedule: schedule);
            using (var view = await ModuleLoader.LoadSchedule("schedule.lessons").CreateViewAsync(context, token))
            using (var shell = TestWindow(view))
            {
                shell.Show();
                var lesson = await OpenDialogAsync(shell, "LessonAdd", "LessonEditor", token);
                var kind = (ComboBox)lesson.Controls.Find("LessonKind", true).Single();
                kind.SelectedItem = kind.Items.OfType<LessonOption>().Single(option => option.Value == "лабораторная работа");
                ChooseLessonOption(lesson, "LessonDiscipline");
                ChooseLessonOption(lesson, "LessonRoom");
                ((CheckedListBox)lesson.Controls.Find("LessonGroups", true).Single()).SetItemChecked(1, true);
                ((CheckedListBox)lesson.Controls.Find("LessonTeachers", true).Single()).SetItemChecked(0, true);
                await SaveScreenAsync(lesson, folder, "lesson", token);
                lesson.Close();
            }
            await CapturePageAsync(await ModuleLoader.LoadSchedule("schedule.groups").CreateViewAsync(context, token),
                folder, "assignments", token);

            var reportContext = new ModuleContext(new FixtureCatalog(), Documents: new DocumentAccess(new GuideDocuments(), true));
            using (var report = await ModuleLoader.LoadDocuments("documents.group").CreateViewAsync(reportContext, token))
            using (var shell = TestWindow(report))
            {
                shell.Show();
                Click(shell, "DocumentRun");
                await SaveScreenAsync(shell, folder, "report", token);
            }
            using (var query = await ModuleLoader.LoadDocuments("documents.sql").CreateViewAsync(reportContext, token))
            using (var shell = TestWindow(query))
            {
                shell.ClientSize = new(800, 490);
                shell.Show();
                var actions = query.Controls[0].Controls.OfType<FlowLayoutPanel>().Single();
                actions.Controls.OfType<Button>().Single(button => button.Text == "По видам").PerformClick();
                await SaveScreenAsync(shell, folder, "sql", token);
            }
            await CapturePageAsync(await ModuleLoader.LoadAnalytics().CreateViewAsync(
                new(new FixtureCatalog(), new GuideAnalytics(), CanChooseFaculty: true), token), folder, "analytics", token);
            await CapturePageAsync(await ModuleLoader.LoadSupport("account.settings").CreateViewAsync(
                new(new FixtureCatalog(), Support: new SupportAccess(DesktopStyle.SetAppearance)), token), folder, "settings", token);
            Console.WriteLine("USER_GUIDE_SCREENS_CAPTURED");
            return 0;
        }
        catch (Exception problem)
        {
            Console.Error.WriteLine($"Guide capture failed: {problem.GetType().Name}: {problem.Message}");
            return 3;
        }
    }

    private static Form TestWindow(Control view)
    {
        var shell = new Form
        {
            Text = "Бюро расписаний ВУЗа", ClientSize = new(1120, 620), Padding = new(20),
            BackColor = DesktopStyle.Canvas, ShowInTaskbar = false, Opacity = 0
        };
        view.Dock = DockStyle.Fill;
        shell.Controls.Add(view);
        DesktopStyle.Apply(shell);
        return shell;
    }

    private static async Task CapturePageAsync(Control view, string folder, string name, CancellationToken token)
    {
        using (view)
        using (var shell = TestWindow(view))
        {
            shell.Show();
            await SaveScreenAsync(shell, folder, name, token);
        }
    }

    private static async Task SaveScreenAsync(Form form, string folder, string name, CancellationToken token)
    {
        await Task.Delay(150, token);
        using var bitmap = new Bitmap(form.Width, form.Height);
        form.DrawToBitmap(bitmap, new Rectangle(Point.Empty, form.Size));
        bitmap.Save(Path.Combine(folder, name + ".png"), ImageFormat.Png);
    }

    private sealed class GuideDocuments : IDocumentCatalog
    {
        public Task<IReadOnlyList<DocumentTarget>> TargetsAsync(CancellationToken token) =>
            Task.FromResult<IReadOnlyList<DocumentTarget>>([new(1, "АВТ-401")]);

        public Task<IReadOnlyList<DocumentPeriod>> PeriodsAsync(int id, CancellationToken token) =>
            Task.FromResult<IReadOnlyList<DocumentPeriod>>([]);

        public Task<DocumentResult> PreviewAsync(int targetId, DateOnly? from, DateOnly? to, CancellationToken token) =>
            Task.FromResult(new DocumentResult(["Дата", "Начало", "Конец", "Дисциплина", "Вид занятия", "Аудитория", "Группы", "Преподаватели"],
            [
                ["07.12.2026","08:30","10:05","Алгоритмы","лекция","1-201","АВТ-401","В. А. Примеров"],
                ["07.12.2026","10:15","11:50","Математика","семинар","1-304","АВТ-401","А. И. Примерова"],
                ["08.12.2026","08:30","11:40","Базы данных","лабораторная работа","2-210","АВТ-401 (1-я подгруппа)","И. А. Учебный"],
                ["08.12.2026","08:30","11:40","Базы данных","лабораторная работа","2-214","АВТ-401 (2-я подгруппа)","М. С. Примерова"]
            ]));

        public Task<DocumentResult> QueryAsync(string sql, CancellationToken token) =>
            Task.FromResult(new DocumentResult(["вид", "занятий"],
                [["лекция", "34"], ["лабораторная работа", "30"], ["семинар", "25"]]));
        public Task AuthorizeExportAsync(CancellationToken token) => Task.CompletedTask;
    }

    private sealed class GuideAnalytics : IAnalyticsCatalog
    {
        public Task<AnalyticsSnapshot> LoadAsync(DateOnly from, DateOnly to, int? facultyId, CancellationToken token) =>
            Task.FromResult(new AnalyticsSnapshot(
                [new("02.11.26", 13), new("09.11.26", 18), new("16.11.26", 16), new("23.11.26", 22), new("30.11.26", 20)],
                [new("лекция", 34), new("семинар", 25), new("лабораторная работа", 30)],
                [new("1-201", 23), new("2-210", 18), new("2-214", 16), new("1-304", 12)]));

        public Task<IReadOnlyList<AnalyticsLesson>> DetailsAsync(DateOnly from, DateOnly to, int? facultyId,
            AnalyticsSeries series, string key, CancellationToken token) => Task.FromResult<IReadOnlyList<AnalyticsLesson>>([]);
    }
}

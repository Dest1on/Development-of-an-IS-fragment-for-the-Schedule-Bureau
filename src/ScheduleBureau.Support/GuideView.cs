namespace ScheduleBureau.Support;

using ScheduleBureau.Contracts;

internal sealed class GuideView : UserControl
{
    private static readonly GuideTopic[] Topics =
    [
        new("login",
            new("Вход и роли", "Окно входа",
            [
                "Введите логин и пароль, затем нажмите «Войти». При ошибке проверьте раскладку и повторите ввод.",
                "Посмотрите свою роль в верхней строке. От неё зависят доступные пункты меню и кнопки.",
                "Если при первом входе приложение просит обновить пароль, откройте раздел этого руководства «Смена пароля».",
                "Чтобы завершить работу, выберите «Выход» в меню «Разное»."
            ]),
            new("Sign-in and roles", "Sign-in window",
            [
                "Enter your username and password, then choose Sign in. Check your keyboard layout if sign-in fails.",
                "Check your role in the header. It determines the menu entries and actions you can use.",
                "If the app asks you to update your password on first sign-in, follow the Changing your password section of this guide.",
                "Choose Sign out in the Account menu when finished."
            ])),
        new("password",
            new("Смена пароля", "Форма смены пароля",
            [
                "После входа откройте «Сменить пароль» в меню «Разное».",
                "Укажите текущий пароль и придумайте новый. Нужно не меньше 12 символов и не больше 72 байт в UTF-8. Повторите новый пароль в последнем поле.",
                "Нажмите «Сохранить». После успешной смены откроется окно входа. Войдите с новым паролем.",
                "Если текущий пароль не принят, проверьте раскладку и повторите ввод. При ошибке подтверждения введите новый пароль одинаково в оба поля."
            ]),
            new("Changing your password", "Change password form",
            [
                "After signing in, choose Change password from the Account menu.",
                "Enter your current password and choose a new one. Use at least 12 characters and no more than 72 bytes in UTF-8. Repeat the new password in the last field.",
                "Choose Save. After the change, the sign-in window opens. Sign in with your new password.",
                "Check your keyboard layout and try again if the current password is rejected. If confirmation fails, enter the same new password in both fields."
            ])),
        new("reference",
            new("Справочники и учебный план", "Справочник учебных групп",
            [
                "Откройте нужную таблицу в меню «Справочники». Поле «Поиск» проверяет все показанные колонки. Нажмите на заголовок колонки, чтобы изменить сортировку.",
                "Для добавления строки нажмите «Добавить». Чтобы исправить существующую, выделите её и нажмите «Изменить». Связанные записи выбирайте по названию.",
                "Чтобы назначить учебный план, добавьте его позицию в «Учебных планах». Затем в «Обучении групп» выберите группу и позицию с тем же годом набора.",
                "Для удаления выделите строку, нажмите «Удалить» и подтвердите действие. Запись, которая используется в расписании или справочниках, защищена от удаления."
            ]),
            new("Directories and curricula", "Student groups directory",
            [
                "Open a table in Directories. Search checks every displayed column. Select a column heading to change the sort order.",
                "Choose Add for a new row. To update an existing row, select it and choose Edit. Choose related records by name.",
                "To assign a curriculum, add an entry in Curricula. Then choose the group and entry with the same enrollment year in Group curricula.",
                "To remove an entry, select it, choose Delete and confirm. Records referenced by lessons or other directories are protected."
            ])),
        new("lesson",
            new("Календарь и занятия", "Форма добавления занятия",
            [
                "В меню «Расписание» откройте «Занятия». Администратор задаёт границы семестров в «Учебных периодах» и исключения в «Свободных днях».",
                "Найдите занятие по группе, дисциплине или датам. Для новой записи нажмите «Добавить» и выберите дату, время, аудиторию и дисциплину.",
                "Отметьте группы и преподавателей. Лабораторная занимает две пары. Выберите подгруппу с одним преподавателем или целую группу с двумя.",
                "Сохраните занятие. При конфликте форма сохранит введённые данные и покажет причину. Измените время, аудиторию или состав и повторите."
            ]),
            new("Calendar and lessons", "New lesson form",
            [
                "Open Lessons in the Schedule menu. An administrator enters the official term dates in Academic terms and calendar exceptions in Closed days.",
                "Find a lesson by group, subject or date. Choose Add for a new lesson and select the date, time, room and subject.",
                "Select groups and instructors. A lab takes two sessions. Choose one subgroup and one instructor, or one whole group and two instructors.",
                "Save the lesson. If there is a conflict, the form keeps your entries and explains the issue. Adjust the time, room or participants and retry."
            ])),
        new("assignments",
            new("Назначения", "Назначения групп на занятия",
            [
                "В меню «Расписание» откройте «Назначения групп» или «Назначения преподавателей». Каждая строка связывает занятие с одной группой или преподавателем.",
                "Выделите строку и нажмите «Изменить состав». Отметьте нужных участников и сохраните. На лабораторной доступны первая и вторая подгруппы.",
                "Чтобы изменить дату, время или аудиторию, откройте это занятие в «Занятиях». Удаление целого занятия доступно администратору после подтверждения."
            ]),
            new("Assignments", "Group assignments",
            [
                "Open Group assignments or Instructor assignments in the Schedule menu. Each row links a lesson to one group or instructor.",
                "Select a row and choose Edit participants. Check the required participants and save. Laboratory sessions offer the first and second subgroups.",
                "To edit the date, time or room, open the lesson in Lessons. Administrators can delete the whole lesson after confirmation."
            ])),
        new("report",
            new("Документы", "Сформированное расписание группы",
            [
                "В меню «Документы» откройте расписание группы, факультета или преподавателя. Выберите получателя и период, затем нажмите «Сформировать».",
                "Нажмите «Экспорт» и сохраните показанные строки. Вариант «Через Microsoft Excel» доступен при установленном Excel. Книгу XLSX и CSV можно создать средствами приложения.",
                "При пустом результате проверьте получателя и выбранный период. В предпросмотр помещается до 2000 строк."
            ]),
            new("Documents", "Generated group timetable",
            [
                "In Documents, open a group, faculty or instructor timetable. Select the recipient and period, then choose Generate.",
                "Choose Export to save the displayed rows. Via Microsoft Excel is available when Excel is installed. You can also save an XLSX workbook or CSV file directly.",
                "Check the recipient and selected period if there are no results. The preview displays up to 2,000 rows."
            ])),
        new("sql",
            new("SQL-запросы", "Выборка занятий по видам",
            [
                "Откройте «SQL-запрос» в меню «Документы». Нажмите «По видам», чтобы загрузить готовый запрос и увидеть результат.",
                "Чтобы составить свою выборку, измените запрос или введите SELECT к таблице «расписание». Названия столбцов приведены над полем. Нажмите «Выполнить».",
                "Если появилось сообщение об ошибке, сверьте названия столбцов с подсказкой и проверьте синтаксис. При пустом результате проверьте условия WHERE.",
                "Нажмите «Экспорт», когда в таблице появятся нужные строки."
            ]),
            new("SQL queries", "Lesson counts by type",
            [
                "Open SQL query from the Documents menu. Choose By type to load a preset and see its results.",
                "To write your own query, edit the preset or enter a SELECT query against «расписание». The column names appear above the editor. Choose Run.",
                "If you see an error, check the syntax and the column names listed above the editor. If the result is empty, check the WHERE conditions.",
                "Choose Export when the table displays the rows you need."
            ])),
        new("analytics",
            new("Аналитика", "Графики по расписанию",
            [
                "Выберите «Панель расписания» в меню «Аналитика». Укажите начало и конец периода. Администратор может выбрать факультет.",
                "Нажмите «Обновить», чтобы применить фильтры и загрузить три графика. При включённом автообновлении данные запрашиваются каждые 30 секунд. В узком окне прокрутите вниз, чтобы увидеть остальные графики.",
                "Нажмите «Детали» и выберите неделю, вид занятия или аудиторию, чтобы увидеть строки расписания. Колесо мыши меняет масштаб столбчатых графиков. В меню правой кнопки есть «Сбросить масштаб».",
                "Нажмите «Экспорт» у нужного графика и выберите формат и папку. Если графики пусты, проверьте период и права просмотра."
            ]),
            new("Analytics", "Schedule dashboard charts",
            [
                "Choose Schedule dashboard from the Analytics menu. Choose the start and end dates. Administrators can filter by faculty.",
                "Select Refresh to apply the filters and load all three charts. Turning on Auto-refresh reloads the data every 30 seconds. In a narrow window, scroll down to see the charts in order.",
                "Choose Details and select a week, lesson type or room to view the timetable entries. Use the mouse wheel to zoom bar charts. Right-click a chart and choose Reset zoom to restore the full range.",
                "Choose Export on a chart to select a format and folder. If the charts are empty, check the selected dates and your access."
            ])),
        new("settings",
            new("Настройки", "Параметры внешнего вида",
            [
                "Выберите «Настройка» в меню «Разное». Установите светлую или тёмную тему, русский или английский язык и размер текста.",
                "Нажмите «Применить». Настройки сохраняются на компьютере и используются при следующих запусках.",
                "Кнопка «По умолчанию» возвращает светлую тему, русский язык и обычный размер."
            ]),
            new("Settings", "Appearance preferences",
            [
                "Choose Settings from the Account menu. Choose a light or dark theme, Russian or English, and a text size.",
                "Select Apply. The preferences are stored on this computer and used the next time you start the app.",
                "Defaults restores the light theme, Russian language and standard text size."
            ]))
    ];

    private readonly Dictionary<string, Image> images = new(StringComparer.Ordinal);
    private readonly bool english = DesktopStyle.Appearance.Language == DesktopLanguage.English;
    private readonly ListBox contents = new()
    {
        Name = "GuideContents", Dock = DockStyle.Fill, IntegralHeight = false, Margin = Padding.Empty,
        BorderStyle = BorderStyle.None, DrawMode = DrawMode.OwnerDrawFixed,
        BackColor = DesktopStyle.Surface, ForeColor = DesktopStyle.Text, Font = DesktopStyle.BodyFont
    };
    private readonly FlowLayoutPanel article = new()
    {
        Name = "GuideArticle", Dock = DockStyle.Fill, AutoScroll = true, FlowDirection = FlowDirection.TopDown,
        WrapContents = false, Padding = new(24, 18, 24, 18), Margin = Padding.Empty, BackColor = DesktopStyle.Surface
    };
    private readonly Label heading = DesktopStyle.Heading("");
    private readonly FlowLayoutPanel body = GuideFlow();
    private readonly FlowLayoutPanel instructions = GuideFlow();
    private readonly List<(TableLayoutPanel Row, Label Text)> steps = [];
    private readonly FlowLayoutPanel figure = new()
    {
        AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, FlowDirection = FlowDirection.TopDown,
        WrapContents = false, BackColor = DesktopStyle.Canvas, Padding = new(10), Margin = new(0, 6, 0, 0)
    };
    private readonly Label caption = DesktopStyle.Caption("");
    private readonly PictureBox picture = new()
    {
        Name = "GuidePicture", SizeMode = PictureBoxSizeMode.Zoom, Margin = Padding.Empty
    };

    public GuideView()
    {
        Dock = DockStyle.Fill;
        AutoScaleMode = AutoScaleMode.Dpi;
        BackColor = DesktopStyle.Canvas;
        Font = DesktopStyle.BodyFont;

        var layout = new TableLayoutPanel { ColumnCount = 1, RowCount = 2, Dock = DockStyle.Fill };
        layout.ColumnStyles.Add(new(SizeType.Percent, 100));
        layout.RowStyles.Add(new(SizeType.AutoSize));
        layout.RowStyles.Add(new(SizeType.Percent, 100));
        var title = DesktopStyle.Heading("Руководство пользователя");
        title.Margin = new(0, 0, 0, 14);
        layout.Controls.Add(title, 0, 0);

        var columns = new TableLayoutPanel
        {
            ColumnCount = 2, RowCount = 1, Dock = DockStyle.Fill, Margin = Padding.Empty
        };
        columns.ColumnStyles.Add(new(SizeType.Absolute, 250));
        columns.ColumnStyles.Add(new(SizeType.Percent, 100));
        columns.RowStyles.Add(new(SizeType.Percent, 100));
        columns.Controls.Add(CreateNavigation(), 0, 0);
        columns.Controls.Add(article, 1, 0);
        layout.Controls.Add(columns, 0, 1);
        Controls.Add(layout);

        heading.Name = "GuideHeading";
        heading.UseMnemonic = false;
        heading.Margin = new(0, 0, 0, 16);
        article.Controls.AddRange([heading, body]);
        var stepCount = Topics.Max(topic => Math.Max(topic.Russian.Steps.Length, topic.English.Steps.Length));
        for (var index = 0; index < stepCount; index++) { AddStep(index + 1); }
        caption.Font = DesktopStyle.LabelFont;
        caption.UseMnemonic = false;
        figure.Controls.AddRange([caption, picture]);
        body.Controls.AddRange([instructions, figure]);

        contents.Items.AddRange(Topics.Select(topic => (english ? topic.English : topic.Russian).Title).ToArray());
        contents.DrawItem += DrawTopic;
        contents.FontChanged += (_, _) => ResizeNavigation();
        contents.SelectedIndexChanged += (_, _) => SelectTopic();
        article.SizeChanged += (_, _) => ResizeArticle();
        ResizeNavigation();
        contents.SelectedIndex = 0;
    }

    private TableLayoutPanel CreateNavigation()
    {
        var navigation = new TableLayoutPanel
        {
            ColumnCount = 1, RowCount = 2, Dock = DockStyle.Fill, BackColor = DesktopStyle.Surface,
            Padding = new(12, 14, 12, 10), Margin = new(0, 0, 12, 0)
        };
        navigation.ColumnStyles.Add(new(SizeType.Percent, 100));
        navigation.RowStyles.Add(new(SizeType.AutoSize));
        navigation.RowStyles.Add(new(SizeType.Percent, 100));
        var title = DesktopStyle.Caption(english ? "Topics" : "Разделы");
        title.Font = DesktopStyle.LabelFont;
        title.Margin = new(8, 0, 0, 10);
        contents.AccessibleName = title.Text;
        navigation.Controls.Add(title, 0, 0);
        navigation.Controls.Add(contents, 0, 1);
        return navigation;
    }

    private void ResizeNavigation()
    {
        contents.ItemHeight = Math.Max(LogicalToDeviceUnits(40), 2 * contents.Font.Height + LogicalToDeviceUnits(4));
        contents.Invalidate();
    }

    private void DrawTopic(object? sender, DrawItemEventArgs e)
    {
        if (e.Index < 0) { return; }
        var selected = (e.State & DrawItemState.Selected) != 0;
        using var background = new SolidBrush(DesktopStyle.Background(selected ? DesktopStyle.Selection : DesktopStyle.Surface));
        e.Graphics.FillRectangle(background, e.Bounds);
        if (selected)
        {
            using var accent = new SolidBrush(DesktopStyle.Background(DesktopStyle.Accent));
            e.Graphics.FillRectangle(accent, e.Bounds.X, e.Bounds.Y, LogicalToDeviceUnits(3), e.Bounds.Height);
        }
        var textBounds = Rectangle.Inflate(e.Bounds, -LogicalToDeviceUnits(10), 0);
        TextRenderer.DrawText(e.Graphics, contents.GetItemText(contents.Items[e.Index]), contents.Font, textBounds,
            contents.ForeColor, TextFormatFlags.WordBreak | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
        e.DrawFocusRectangle();
    }

    private void AddStep(int index)
    {
        var row = new TableLayoutPanel
        {
            ColumnCount = 2, RowCount = 1, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Margin = new(0, 0, 0, 10)
        };
        row.ColumnStyles.Add(new(SizeType.AutoSize));
        row.ColumnStyles.Add(new(SizeType.AutoSize));
        var number = new Label
        {
            Name = "GuideStepNumber", Text = index.ToString(), AutoSize = true, MinimumSize = new(28, 28),
            TextAlign = ContentAlignment.MiddleCenter, Font = DesktopStyle.LabelFont,
            BackColor = DesktopStyle.Selection, ForeColor = DesktopStyle.Text, Margin = Padding.Empty,
            Anchor = AnchorStyles.Top | AnchorStyles.Left
        };
        var text = DesktopStyle.Caption("");
        text.Name = "GuideStep";
        text.ForeColor = DesktopStyle.Text;
        text.UseMnemonic = false;
        text.Margin = new(10, 4, 0, 0);
        row.Controls.Add(number, 0, 0);
        row.Controls.Add(text, 1, 0);
        instructions.Controls.Add(row);
        steps.Add((row, text));
    }

    private void SelectTopic()
    {
        if (contents.SelectedIndex < 0) { return; }
        var topic = Topics[contents.SelectedIndex];
        var page = english ? topic.English : topic.Russian;
        article.SuspendLayout();
        try
        {
            heading.Text = page.Title;
            for (var index = 0; index < steps.Count; index++)
            {
                var (row, text) = steps[index];
                text.Text = index < page.Steps.Length ? page.Steps[index] : "";
                row.Visible = index < page.Steps.Length;
            }
            caption.Text = page.Caption;
            picture.AccessibleName = page.Caption;
            picture.Image = LoadImage(topic.Image);
            figure.Visible = picture.Image is not null;
            ResizeArticle();
        }
        finally { article.ResumeLayout(); }
        article.AutoScrollPosition = Point.Empty;
    }

    private Image? LoadImage(string name)
    {
        if (images.TryGetValue(name, out var image)) { return image; }
        using var stream = GetType().Assembly.GetManifestResourceStream($"ScheduleBureau.Support.GuideImages.{name}.png");
        if (stream is null) { return null; }
        using var captured = Image.FromStream(stream);
        images.Add(name, image = new Bitmap(captured));
        return image;
    }

    private void ResizeArticle()
    {
        var width = Math.Clamp(article.ClientSize.Width - article.Padding.Horizontal - SystemInformation.VerticalScrollBarWidth,
            1, LogicalToDeviceUnits(1000));
        var sideBySide = width >= LogicalToDeviceUnits(750);
        var gap = sideBySide ? LogicalToDeviceUnits(20) : 0;
        var figureWidth = Math.Min(sideBySide ? width * 45 / 100 : width, LogicalToDeviceUnits(450) + figure.Padding.Horizontal);
        var stepsWidth = sideBySide ? width - figureWidth - gap : Math.Min(width, LogicalToDeviceUnits(720));
        body.FlowDirection = sideBySide ? FlowDirection.LeftToRight : FlowDirection.TopDown;
        instructions.MinimumSize = new(stepsWidth, 0);
        figure.Margin = new(gap, sideBySide ? 0 : LogicalToDeviceUnits(6), 0, 0);
        heading.MaximumSize = new(width, 0);
        foreach (var (_, text) in steps)
        {
            text.MaximumSize = new(Math.Max(1, stepsWidth - LogicalToDeviceUnits(42)), 0);
        }
        var previewWidth = Math.Max(1, figureWidth - figure.Padding.Horizontal);
        caption.MaximumSize = new(previewWidth, 0);
        if (picture.Image is { } image)
        {
            var scale = Math.Min(1, Math.Min((double)previewWidth / image.Width,
                (double)LogicalToDeviceUnits(245) / image.Height));
            picture.Size = new(Math.Max(1, (int)Math.Round(image.Width * scale)), Math.Max(1, (int)Math.Round(image.Height * scale)));
        }
    }

    private static FlowLayoutPanel GuideFlow() => new()
    {
        AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, FlowDirection = FlowDirection.TopDown,
        WrapContents = false, Margin = Padding.Empty
    };

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            picture.Image = null;
            foreach (var image in images.Values) { image.Dispose(); }
        }
        base.Dispose(disposing);
    }

    private sealed record GuideTopic(string Image, GuideContent Russian, GuideContent English);
    private sealed record GuideContent(string Title, string Caption, string[] Steps);
}

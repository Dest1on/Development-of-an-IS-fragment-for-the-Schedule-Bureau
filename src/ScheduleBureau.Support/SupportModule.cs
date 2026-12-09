using ScheduleBureau.Contracts;

namespace ScheduleBureau.Support;

public sealed class SupportModule(string id) : IFunctionalModule
{
    public string Id => id;

    public Task<Control> CreateViewAsync(ModuleContext context, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (id == "account.audit")
        {
            return AuditView.OpenAsync(context.Audit ?? throw new InvalidOperationException("Audit catalog is missing."),
                cancellationToken);
        }
        return Task.FromResult<Control>(id switch
        {
            "account.settings" => new SettingsView(context.Support?.SaveAppearance),
            "help.about" => AboutPage(),
            "help.guide" => new GuideView(),
            _ => throw new ArgumentOutOfRangeException(nameof(id))
        });
    }

    private static Control AboutPage()
    {
        var view = new TableLayoutPanel
        {
            ColumnCount = 1, Dock = DockStyle.Fill, BackColor = DesktopStyle.Canvas, Padding = new(0, 0, 25, 0)
        };
        view.ColumnStyles.Add(new(SizeType.Percent, 100));
        view.Controls.Add(DesktopStyle.Heading("О программе"));
        var card = new TableLayoutPanel
        {
            Name = "AboutCard", ColumnCount = 1, AutoSize = true, Dock = DockStyle.Top,
            BackColor = DesktopStyle.Surface, Padding = new(25)
        };
        card.ColumnStyles.Add(new(SizeType.Percent, 100));
        card.Controls.Add(DesktopStyle.Heading("Бюро расписаний ВУЗа"));
        card.Controls.Add(DesktopStyle.Caption("НГТУ"));
        card.Controls.Add(DesktopStyle.Caption(
            "Система помогает вести учебные планы, составлять расписание и готовить отчёты по занятиям."));
        card.Controls.Add(DesktopStyle.Caption("Автор - Крыцкий Д. А."));
        var version = typeof(SupportModule).Assembly.GetName().Version;
        card.Controls.Add(DesktopStyle.Caption($"Версия {version?.ToString(2) ?? "1.0"}"));
        view.Controls.Add(card);
        return view;
    }
}

using System.ComponentModel;
using ScheduleBureau.Contracts;

namespace ScheduleBureau.App;

internal sealed class WorkspaceWindow : Form
{
    private readonly Panel content = new() { Dock = DockStyle.Fill, Padding = new(24, 20, 24, 8) };
    private readonly TableLayoutPanel welcome = new()
    {
        Name = "WorkspaceWelcome", ColumnCount = 1, RowCount = 1, Dock = DockStyle.Fill
    };
    private readonly TableLayoutPanel header = new()
    {
        Name = "WorkspaceHeader", ColumnCount = 3, Dock = DockStyle.Top, AutoSize = true, Margin = Padding.Empty,
        Padding = new(24, 14, 24, 12), BackColor = DesktopStyle.Surface
    };
    private readonly PictureBox emblem = new()
    {
        Name = "WorkspaceEmblem", Anchor = AnchorStyles.None,
        BackColor = Color.Transparent, SizeMode = PictureBoxSizeMode.Zoom
    };
    private readonly Label status = DesktopStyle.Caption("");
    private string? emblemFile;
    private Control? page;
    internal WorkspaceViewModel Model { get; }
    internal MenuStrip ApplicationMenu { get; } = new()
    {
        Name = "ApplicationMenu", Dock = DockStyle.Fill, BackColor = DesktopStyle.Surface,
        ForeColor = DesktopStyle.Text, Padding = new(16, 4, 16, 4)
    };

    public WorkspaceWindow(WorkspaceViewModel model)
    {
        Model = model;
        Text = "Бюро расписаний ВУЗа";
        Font = DesktopStyle.BodyFont;
        BackColor = DesktopStyle.Canvas;
        ForeColor = DesktopStyle.Text;
        AutoScaleMode = AutoScaleMode.Dpi;
        StartPosition = FormStartPosition.CenterScreen;
        ClientSize = new(1240, 780);
        MinimumSize = new(840, 620);
        var layout = new TableLayoutPanel { ColumnCount = 1, RowCount = 4, Dock = DockStyle.Fill };
        layout.ColumnStyles.Add(new(SizeType.Percent, 100));
        layout.RowStyles.Add(new(SizeType.AutoSize));
        layout.RowStyles.Add(new(SizeType.AutoSize));
        layout.RowStyles.Add(new(SizeType.Percent, 100));
        layout.RowStyles.Add(new(SizeType.AutoSize));

        header.ColumnStyles.Add(new(SizeType.Percent, 100));
        header.ColumnStyles.Add(new(SizeType.AutoSize));
        header.ColumnStyles.Add(new(SizeType.AutoSize));
        var title = DesktopStyle.Heading(Text);
        title.Margin = Padding.Empty;
        header.Controls.Add(title, 0, 0);
        var profile = DesktopStyle.Caption(model.UserDescription);
        profile.Anchor = AnchorStyles.Right;
        profile.Margin = new(16, 0, 0, 0);
        profile.MaximumSize = new(320, 0);
        header.Controls.Add(profile, 1, 0);
        layout.Controls.Add(header, 0, 0);

        foreach (var section in model.Menu)
        {
            var root = new ToolStripMenuItem(section.Caption) { Padding = new(6, 4, 6, 4) };
            foreach (var item in section.Children)
            {
                var leaf = new ToolStripMenuItem(item.Caption) { Enabled = item.Enabled };
                if (item.Command is { } command)
                {
                    leaf.Click += (_, _) => command.Execute(null);
                    EventHandler refresh = (_, _) => leaf.Enabled = command.CanExecute(null);
                    command.CanExecuteChanged += refresh;
                    leaf.Disposed += (_, _) => command.CanExecuteChanged -= refresh;
                }
                root.DropDownItems.Add(leaf);
            }
            ApplicationMenu.Items.Add(root);
        }
        MainMenuStrip = ApplicationMenu;
        layout.Controls.Add(ApplicationMenu, 0, 1);
        welcome.ColumnStyles.Add(new(SizeType.Percent, 100));
        welcome.RowStyles.Add(new(SizeType.Percent, 100));
        content.Controls.Add(welcome);
        layout.Controls.Add(content, 0, 2);
        status.Margin = new(24, 4, 24, 10);
        layout.Controls.Add(status, 0, 3);
        Controls.Add(layout);

        status.Text = model.Status;
        UpdateEmblemImage();
        ShowPage();
        model.PropertyChanged += ModelChanged;
        model.CloseRequested += Close;
        DesktopStyle.AppearanceChanged += UpdateEmblemImage;
    }

    private void ModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(WorkspaceViewModel.Status))
        {
            status.Text = Model.Status;
        }
        else if (e.PropertyName == nameof(WorkspaceViewModel.Content))
        {
            ShowPage();
        }
    }

    private void ShowPage()
    {
        page?.Dispose();
        page = Model.Content;
        var empty = page is null;
        var slot = empty ? welcome : header;
        if (emblem.Parent != slot)
        {
            emblem.Size = empty
                ? new Size(LogicalToDeviceUnits(410), LogicalToDeviceUnits(120))
                : new Size(LogicalToDeviceUnits(104), LogicalToDeviceUnits(30));
            emblem.Margin = empty ? Padding.Empty : new Padding(LogicalToDeviceUnits(8), 0, 0, 0);
            slot.Controls.Add(emblem, empty ? 0 : 2, 0);
        }
        welcome.Visible = empty;
        if (page is { } view)
        {
            view.Dock = DockStyle.Fill;
            DesktopStyle.Apply(view);
            content.Controls.Add(view);
        }
    }

    private void UpdateEmblemImage()
    {
        var appearance = DesktopStyle.Appearance;
        var english = appearance.Language == DesktopLanguage.English;
        var prefix = english ? "neti" : "neti-ru";
        var color = appearance.Theme == DesktopTheme.Dark ? "white" : "color";
        var file = $"{prefix}-{color}.png";
        emblem.AccessibleName = english ? "NETI" : "НЭТИ";
        if (emblemFile == file) { return; }

        var previous = emblem.Image;
        emblem.Image = LoadEmblem(file);
        emblemFile = file;
        previous?.Dispose();
    }

    private static Bitmap LoadEmblem(string name)
    {
        using var stream = typeof(WorkspaceWindow).Assembly.GetManifestResourceStream($"ScheduleBureau.App.Assets.{name}")!;
        using var image = Image.FromStream(stream);
        return new Bitmap(image);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            Model.PropertyChanged -= ModelChanged;
            Model.CloseRequested -= Close;
            DesktopStyle.AppearanceChanged -= UpdateEmblemImage;
            var image = emblem.Image;
            emblem.Image = null;
            image?.Dispose();
        }
        base.Dispose(disposing);
    }
}

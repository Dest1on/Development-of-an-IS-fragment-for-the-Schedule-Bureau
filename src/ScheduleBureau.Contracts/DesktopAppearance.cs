using System.Runtime.CompilerServices;

namespace ScheduleBureau.Contracts;

public static partial class DesktopStyle
{
    private static readonly ConditionalWeakTable<Control, Baseline> Baselines = new();
    private static readonly ConditionalWeakTable<DataGridViewColumn, Header> Headers = new();
    private static readonly ConditionalWeakTable<ToolStripItem, Header> MenuCaptions = new();
    private static readonly Dictionary<(string Family, float Size, FontStyle Style), Font> Fonts = new();
    public static DesktopPreferences Appearance { get; private set; } = new();
    public static event Action? AppearanceChanged;

    public static void SetAppearance(DesktopPreferences preferences)
    {
        Appearance = preferences;
        foreach (Form opened in Application.OpenForms.Cast<Form>().ToArray()) { Apply(opened); }
        AppearanceChanged?.Invoke();
    }

    public static DialogResult ShowDialog(Form dialog, IWin32Window? owner = null)
    {
        Apply(dialog);
        var screen = owner is null ? Screen.FromPoint(Cursor.Position) : Screen.FromHandle(owner.Handle);
        var available = screen.WorkingArea.Size - new Size(24, 24);
        dialog.MinimumSize = LimitSize(dialog.MinimumSize, available);
        if (dialog.AutoSize) { dialog.MaximumSize = available; }
        else { dialog.Size = LimitSize(dialog.Size, available); }
        return owner is null ? dialog.ShowDialog() : dialog.ShowDialog(owner);
    }

    public static void SizeDialogToContent(Form dialog)
    {
        dialog.MinimumSize = new Size(dialog.Width, 0);
        dialog.AutoScroll = true;
        dialog.AutoSizeMode = AutoSizeMode.GrowAndShrink;
        dialog.AutoSize = true;
    }

    private static Size LimitSize(Size size, Size limit) =>
        new(Math.Min(size.Width, limit.Width), Math.Min(size.Height, limit.Height));

    public static DialogResult Confirm(IWin32Window? owner, string message, string title,
        MessageBoxButtons buttons, MessageBoxIcon icon, MessageBoxDefaultButton defaultButton) =>
        MessageBox.Show(owner, DesktopText.Get(message), DesktopText.Get(title), buttons, icon, defaultButton);

    public static void Apply(Control container)
    {
        var controls = Descendants(container).ToArray();
        foreach (var control in controls) { Baselines.GetValue(control, Register); }
        container.SuspendLayout();
        try
        {
            foreach (var control in controls)
            {
                var original = Baselines.GetValue(control, Register);
                control.BackColor = Background(original.Background);
                control.ForeColor = Foreground(original.Foreground);
                control.Font = Scaled(original.Font);
                if (control is TextBox input) { input.PlaceholderText = DesktopText.Get(original.Placeholder); }
                if (control is DataGridView grid) { ApplyGrid(grid, original); }
                if (control is MenuStrip menu)
                {
                    menu.Renderer = new ToolStripProfessionalRenderer(new MenuColors());
                    foreach (ToolStripItem item in menu.Items) { ApplyMenu(item); }
                }
                control.AccessibleName = DesktopText.Get(original.AccessibleName);
                ApplyText(control, original);
            }
        }
        finally { container.ResumeLayout(performLayout: true); }
    }

    public static Color Background(Color color)
    {
        if (Appearance.Theme != DesktopTheme.Dark || color.A == 0) { return color; }
        if (color == Canvas) { return Color.FromArgb(25, 33, 46); }
        if (color == Surface || color.IsSystemColor) { return Color.FromArgb(36, 47, 64); }
        if (color == Accent) { return Color.FromArgb(44, 91, 201); }
        if (color == Selection) { return Color.FromArgb(54, 75, 110); }
        if (color == Border) { return Color.FromArgb(74, 91, 116); }
        return color;
    }

    public static Color Foreground(Color color)
    {
        if (Appearance.Theme != DesktopTheme.Dark) { return color; }
        if (color == Text || color.IsSystemColor) { return Color.FromArgb(236, 241, 252); }
        if (color == Muted) { return Color.FromArgb(190, 204, 226); }
        if (color == Error) { return Color.FromArgb(255, 164, 167); }
        return color;
    }

    private static Baseline Register(Control control)
    {
        var state = new Baseline(control);
        if (control is Label or ButtonBase or Form or GroupBox or TabPage)
        {
            control.TextChanged += (_, _) =>
            {
                if (state.Translating) { return; }
                state.Text = control.Text;
                ApplyText(control, state);
            };
        }
        if (control is DataGridView grid)
        {
            grid.ColumnAdded += (_, change) => ApplyHeader(change.Column);
        }
        return state;
    }

    private static void ApplyText(Control control, Baseline original)
    {
        if (control is not (Label or ButtonBase or Form or GroupBox or TabPage)) { return; }
        original.Translating = true;
        try { control.Text = DesktopText.Get(original.Text); }
        finally { original.Translating = false; }
    }

    private static void ApplyGrid(DataGridView grid, Baseline original)
    {
        grid.BackgroundColor = Background(Surface);
        grid.GridColor = Background(Border);
        grid.DefaultCellStyle.BackColor = Background(Surface);
        grid.DefaultCellStyle.ForeColor = Foreground(Text);
        grid.DefaultCellStyle.SelectionBackColor = Background(Selection);
        grid.DefaultCellStyle.SelectionForeColor = Foreground(Text);
        grid.ColumnHeadersDefaultCellStyle.BackColor = Background(Canvas);
        grid.ColumnHeadersDefaultCellStyle.ForeColor = Foreground(Text);
        grid.ColumnHeadersDefaultCellStyle.Font = Scaled(LabelFont);
        grid.ColumnHeadersHeight = (int)Math.Round(original.HeaderHeight * Appearance.TextScale);
        grid.RowTemplate.Height = (int)Math.Round(original.RowHeight * Appearance.TextScale);
        foreach (DataGridViewRow row in grid.Rows) { row.Height = grid.RowTemplate.Height; }
        foreach (DataGridViewColumn column in grid.Columns) { ApplyHeader(column); }
    }

    private static void ApplyHeader(DataGridViewColumn column) =>
        column.HeaderText = DesktopText.Get(Headers.GetValue(column, item => new Header(item.HeaderText)).Text);

    private static void ApplyMenu(ToolStripItem item)
    {
        item.Text = DesktopText.Get(MenuCaptions.GetValue(item, leaf => new Header(leaf.Text ?? "")).Text);
        item.ForeColor = Foreground(Text);
        if (item is ToolStripMenuItem menu)
        {
            foreach (ToolStripItem child in menu.DropDownItems) { ApplyMenu(child); }
        }
    }

    private static Font Scaled(Font design)
    {
        if (Appearance.TextSize == DesktopTextSize.Standard) { return design; }
        var key = (design.FontFamily.Name, design.SizeInPoints * Appearance.TextScale, design.Style);
        if (!Fonts.TryGetValue(key, out var font)) { Fonts.Add(key, font = new Font(key.Item1, key.Item2, key.Item3)); }
        return font;
    }

    private static IEnumerable<Control> Descendants(Control container)
    {
        yield return container;
        foreach (Control child in container.Controls)
        {
            foreach (var item in Descendants(child)) { yield return item; }
        }
    }

    private sealed class Baseline(Control control)
    {
        public Color Background { get; } = control.BackColor;
        public Color Foreground { get; } = control.ForeColor;
        public Font Font { get; } = control.Font;
        public string Text { get; set; } = control.Text;
        public string Placeholder { get; } = (control as TextBox)?.PlaceholderText ?? "";
        public string AccessibleName { get; } = control.AccessibleName ?? "";
        public int HeaderHeight { get; } = (control as DataGridView)?.ColumnHeadersHeight ?? 42;
        public int RowHeight { get; } = (control as DataGridView)?.RowTemplate.Height ?? 36;
        public bool Translating { get; set; }
    }

    private sealed record Header(string Text);

    private sealed class MenuColors : ProfessionalColorTable
    {
        public override Color MenuStripGradientBegin => Background(Surface);
        public override Color MenuStripGradientEnd => Background(Surface);
        public override Color ToolStripDropDownBackground => Background(Surface);
        public override Color ImageMarginGradientBegin => Background(Surface);
        public override Color ImageMarginGradientMiddle => Background(Surface);
        public override Color ImageMarginGradientEnd => Background(Surface);
        public override Color MenuItemSelected => Background(Selection);
        public override Color MenuItemSelectedGradientBegin => Background(Selection);
        public override Color MenuItemSelectedGradientEnd => Background(Selection);
        public override Color MenuItemPressedGradientBegin => Background(Selection);
        public override Color MenuItemPressedGradientMiddle => Background(Selection);
        public override Color MenuItemPressedGradientEnd => Background(Selection);
        public override Color MenuBorder => Background(Border);
        public override Color MenuItemBorder => Background(Border);
    }
}

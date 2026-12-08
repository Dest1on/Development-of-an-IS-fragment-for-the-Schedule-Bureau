namespace ScheduleBureau.Contracts;

public static partial class DesktopStyle
{
    public static readonly Color Canvas = Color.FromArgb(240, 244, 250);
    public static readonly Color Surface = Color.White;
    public static readonly Color Text = Color.FromArgb(24, 38, 58);
    public static readonly Color Muted = Color.FromArgb(78, 96, 123);
    public static readonly Color Accent = Color.FromArgb(29, 81, 194);
    public static readonly Color Border = Color.FromArgb(210, 221, 236);
    public static readonly Color Selection = Color.FromArgb(218, 233, 255);
    public static readonly Color Error = Color.FromArgb(160, 38, 38);
    public static readonly Font BodyFont = new("Segoe UI", 10);
    public static readonly Font HeadingFont = new("Segoe UI", 20, FontStyle.Bold);
    public static readonly Font LabelFont = new("Segoe UI", 10, FontStyle.Bold);

    public static Label Heading(string text) => new()
    {
        Text = text, AutoSize = true, Font = HeadingFont, ForeColor = Text, Margin = new(0, 0, 0, 8)
    };

    public static Label Caption(string text) => new()
    {
        Text = text, AutoSize = true, Font = BodyFont, ForeColor = Muted, Margin = new(0, 0, 0, 8)
    };

    public static Button Button(string text, bool primary = false)
    {
        var button = new Button
        {
            Text = text,
            AutoSize = true,
            MinimumSize = new(96, 38),
            Padding = new(10, 0, 10, 0),
            Margin = new(0, 0, 8, 0),
            UseVisualStyleBackColor = false,
            FlatStyle = FlatStyle.Flat,
            BackColor = primary ? Accent : Surface,
            ForeColor = primary ? Color.White : Text
        };
        button.FlatAppearance.BorderColor = primary ? Accent : Border;
        return button;
    }

    public static DataGridView Grid()
    {
        var grid = new DataGridView
        {
            Dock = DockStyle.Fill,
            ReadOnly = true,
            AutoGenerateColumns = false,
            AllowUserToAddRows = false,
            AllowUserToDeleteRows = false,
            AllowUserToResizeRows = false,
            RowHeadersVisible = false,
            MultiSelect = false,
            SelectionMode = DataGridViewSelectionMode.FullRowSelect,
            BackgroundColor = Surface,
            GridColor = Border,
            BorderStyle = BorderStyle.FixedSingle,
            CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal,
            EnableHeadersVisualStyles = false,
            ColumnHeadersBorderStyle = DataGridViewHeaderBorderStyle.None,
            ColumnHeadersHeight = 42
        };
        grid.RowTemplate.Height = 36;
        grid.ColumnHeadersDefaultCellStyle.BackColor = Canvas;
        grid.ColumnHeadersDefaultCellStyle.ForeColor = Text;
        grid.ColumnHeadersDefaultCellStyle.Font = LabelFont;
        grid.DefaultCellStyle.ForeColor = Text;
        grid.DefaultCellStyle.SelectionBackColor = Selection;
        grid.DefaultCellStyle.SelectionForeColor = Text;
        grid.DefaultCellStyle.Padding = new(6, 0, 6, 0);
        return grid;
    }
}

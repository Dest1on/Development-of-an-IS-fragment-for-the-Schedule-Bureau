using System.Text;
using ScheduleBureau.Contracts;

namespace ScheduleBureau.Reference;

internal sealed class FacultyNameDialog : Form
{
    private readonly TextBox nameInput = new()
    {
        Name = "FacultyNameInput", AccessibleName = "Название факультета", Dock = DockStyle.Top,
        MaxLength = 400, Margin = new(0, 0, 0, 10), PlaceholderText = "Например, Радиотехнический факультет"
    };
    private readonly Label error = DesktopStyle.Caption("");
    public string FacultyName { get; private set; } = "";

    public FacultyNameDialog(FacultyRow? existing)
    {
        Name = "FacultyNameDialog";
        Text = existing is null ? "Новый факультет" : "Изменить факультет";
        Font = DesktopStyle.BodyFont;
        ForeColor = DesktopStyle.Text;
        BackColor = DesktopStyle.Surface;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        StartPosition = FormStartPosition.CenterParent;
        MaximizeBox = false;
        MinimizeBox = false;
        ClientSize = new(520, 226);
        AutoScaleMode = AutoScaleMode.Dpi;
        var layout = new TableLayoutPanel
        {
            ColumnCount = 1, Dock = DockStyle.Top, AutoSize = true, Padding = new(24)
        };
        layout.ColumnStyles.Add(new(SizeType.Percent, 100));
        layout.Controls.Add(DesktopStyle.Heading(Text));
        layout.Controls.Add(DesktopStyle.Caption("Название факультета"));
        nameInput.Text = existing?.Name ?? "";
        layout.Controls.Add(nameInput);
        error.ForeColor = DesktopStyle.Error;
        error.MaximumSize = new(450, 0);
        layout.Controls.Add(error);
        var actions = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, Margin = Padding.Empty };
        var save = DesktopStyle.Button("Сохранить", primary: true);
        save.Name = "FacultySaveButton";
        var cancel = DesktopStyle.Button("Отмена");
        cancel.DialogResult = DialogResult.Cancel;
        actions.Controls.Add(save);
        actions.Controls.Add(cancel);
        layout.Controls.Add(actions);
        Controls.Add(layout);
        DesktopStyle.SizeDialogToContent(this);
        AcceptButton = save;
        CancelButton = cancel;
        save.Click += (_, _) => Save();
        ActiveControl = existing is null ? save : nameInput;
    }

    private void Save()
    {
        var name = nameInput.Text.Trim();
        if (name.EnumerateRunes().Count() is < 1 or > 200)
        {
            error.Text = "Введите название от 1 до 200 символов.";
            nameInput.Focus();
            return;
        }
        FacultyName = name;
        DialogResult = DialogResult.OK;
    }
}

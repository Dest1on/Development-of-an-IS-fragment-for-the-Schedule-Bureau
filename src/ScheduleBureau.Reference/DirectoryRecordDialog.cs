using System.Globalization;
using System.Text;
using ScheduleBureau.Contracts;

namespace ScheduleBureau.Reference;

internal sealed class DirectoryRecordDialog : Form
{
    private readonly Dictionary<DirectoryField, Control> inputs = [];
    private readonly Label error = DesktopStyle.Caption("");
    public IReadOnlyDictionary<string, string?>? Values { get; private set; }

    public DirectoryRecordDialog(DirectoryDefinition definition, DirectoryRow? existing, DirectoryRow? selected,
        IReadOnlyDictionary<string, List<DirectoryOption>> options)
    {
        Name = "DirectoryRecordDialog";
        Text = $"{definition.Title} · {(existing is null ? "Добавление" : "Редактирование")}";
        Font = DesktopStyle.BodyFont;
        ForeColor = DesktopStyle.Text;
        BackColor = DesktopStyle.Surface;
        var fields = definition.Fields.Where(field => field.Kind != DirectoryFieldKind.Display).ToArray();
        ClientSize = new(530, 360);
        StartPosition = FormStartPosition.CenterParent;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        AutoScaleMode = AutoScaleMode.Dpi;

        var layout = new TableLayoutPanel
        {
            ColumnCount = 1, Dock = DockStyle.Top, AutoSize = true, Padding = new(24)
        };
        layout.ColumnStyles.Add(new(SizeType.Percent, 100));
        layout.Controls.Add(DesktopStyle.Heading(existing is null ? "Новая запись" : "Изменение записи"));
        foreach (var field in fields)
        {
            var value = existing is not null
                ? existing.Values.GetValueOrDefault(field.Key)
                : (field.CopyFromSelected ? selected?.Values.GetValueOrDefault(field.Key) : null) ?? field.DefaultValue;
            var input = field.Kind == DirectoryFieldKind.Choice
                ? (Control)ChoiceInput(field, value, options.GetValueOrDefault(field.Key) ?? [])
                : TextInput(field, value ?? "");
            input.Name = field.Key;
            input.AccessibleName = field.Title;
            input.Dock = DockStyle.Top;
            input.Margin = new(0, 0, 0, 10);
            inputs.Add(field, input);
            layout.Controls.Add(DesktopStyle.Caption(field.Title));
            layout.Controls.Add(input);
        }
        error.ForeColor = DesktopStyle.Error;
        error.MaximumSize = new(460, 0);
        layout.Controls.Add(error);

        var actions = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, Margin = Padding.Empty };
        var save = DesktopStyle.Button("Сохранить", primary: true);
        save.Name = "DirectorySaveButton";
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
        var firstInput = inputs.Values.First();
        ActiveControl = existing is null && firstInput is TextBox { TextLength: 0 } ? save : firstInput;
    }

    private static ComboBox ChoiceInput(DirectoryField field, string? value, IReadOnlyList<DirectoryOption> options)
    {
        var input = new ComboBox
        {
            DropDownStyle = ComboBoxStyle.DropDownList, DisplayMember = nameof(DirectoryOption.Label), DropDownWidth = 680
        };
        if (!field.Required || options.Count != 1)
        {
            input.Items.Add(new DirectoryOption(null, DesktopText.Get(field.Required ? "Выберите из списка" : "Не указано")));
        }
        input.Items.AddRange(options.ToArray());
        var option = input.Items.OfType<DirectoryOption>().FirstOrDefault(item => item.Value == value);
        input.SelectedItem = option ?? input.Items[0];
        return input;
    }

    private static TextBox TextInput(DirectoryField field, string value) =>
        new()
        {
            Text = value, MaxLength = field.Kind == DirectoryFieldKind.Number ? 10 : field.Limit * 2,
            PlaceholderText = field.Placeholder ?? (field.Kind == DirectoryFieldKind.Number ? "Введите целое число" : "Введите название")
        };

    private void Save()
    {
        var values = new Dictionary<string, string?>();
        foreach (var (field, input) in inputs)
        {
            var value = input is ComboBox choice ? (choice.SelectedItem as DirectoryOption)?.Value : input.Text.Trim();
            if (string.IsNullOrEmpty(value))
            {
                if (field.Required)
                {
                    ShowError(input, $"Заполните поле «{field.Title}».");
                    return;
                }
                values.Add(field.Key, null);
                continue;
            }
            if (field.Kind == DirectoryFieldKind.Number)
            {
                if (!int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var number) ||
                    number < 1 || number > field.Limit)
                {
                    ShowError(input, $"В поле «{field.Title}» укажите целое число от 1 до {field.Limit}.");
                    return;
                }
                value = number.ToString(CultureInfo.InvariantCulture);
            }
            if (field.Kind == DirectoryFieldKind.Text && value.EnumerateRunes().Count() > field.Limit)
            {
                ShowError(input, $"В поле «{field.Title}» допустимо до {field.Limit} символов.");
                return;
            }
            values.Add(field.Key, value);
        }
        Values = values;
        DialogResult = DialogResult.OK;
    }

    private void ShowError(Control input, string message)
    {
        error.Text = message;
        input.Focus();
    }
}

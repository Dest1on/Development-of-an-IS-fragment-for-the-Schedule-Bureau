using ScheduleBureau.Contracts;

namespace ScheduleBureau.App;

internal abstract class CredentialForm : Form
{
    private readonly TableLayoutPanel fields = new()
    {
        ColumnCount = 1, Dock = DockStyle.Top, AutoSize = true, Padding = new(28, 22, 28, 16)
    };
    private readonly CancellationTokenSource lifetime = new();
    protected Label StatusLabel { get; } = DesktopStyle.Caption("");
    protected CancellationToken LifetimeToken { get; }
    protected bool WindowClosed { get; private set; }

    protected CredentialForm(string title, string description)
    {
        Text = title + " · Бюро расписаний ВУЗа";
        LifetimeToken = lifetime.Token;
        Font = DesktopStyle.BodyFont;
        ForeColor = DesktopStyle.Text;
        BackColor = DesktopStyle.Surface;
        ClientSize = new(500, 345);
        StartPosition = FormStartPosition.CenterParent;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        AutoScaleMode = AutoScaleMode.Dpi;
        fields.ColumnStyles.Add(new(SizeType.Percent, 100));
        fields.Controls.Add(DesktopStyle.Heading(title));
        var subtitle = DesktopStyle.Caption(description);
        subtitle.Margin = new(0, 0, 0, 18);
        fields.Controls.Add(subtitle);
        Controls.Add(fields);
    }

    protected TextBox AddField(string title, string name, bool secret = false)
    {
        var label = new Label
        {
            Text = title, AutoSize = true, Font = DesktopStyle.LabelFont, Margin = new(0, 0, 0, 4)
        };
        var input = new TextBox
        {
            Name = name, AccessibleName = title, UseSystemPasswordChar = secret,
            Dock = DockStyle.Top, Margin = new(0, 0, 0, 12)
        };
        fields.Controls.Add(label);
        fields.Controls.Add(input);
        return input;
    }

    protected Button AddAction(string title, string name)
    {
        StatusLabel.MaximumSize = new(420, 0);
        StatusLabel.ForeColor = DesktopStyle.Error;
        var button = DesktopStyle.Button(title, primary: true);
        button.Name = name;
        fields.Controls.Add(StatusLabel);
        fields.Controls.Add(button);
        AcceptButton = button;
        DesktopStyle.SizeDialogToContent(this);
        return button;
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        WindowClosed = true;
        lifetime.Cancel();
        base.OnFormClosed(e);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            if (!WindowClosed)
            {
                WindowClosed = true;
                lifetime.Cancel();
            }
            lifetime.Dispose();
        }
        base.Dispose(disposing);
    }
}

internal sealed class LoginWindow : CredentialForm
{
    private readonly TextBox login;
    private readonly TextBox password;
    private readonly Button signIn;
    internal LoginViewModel Model { get; }

    public LoginWindow(LoginViewModel model) : base("Вход в систему", "Бюро расписаний ВУЗа")
    {
        Model = model;
        login = AddField("Логин", "LoginInput");
        password = AddField("Пароль", "PasswordInput", secret: true);
        signIn = AddAction("Войти", "SignInButton");
        StatusLabel.Text = model.Status;
        signIn.Click += Submit;
        Shown += (_, _) => login.Focus();
        StartPosition = FormStartPosition.CenterScreen;
    }

    private async void Submit(object? sender, EventArgs e)
    {
        var secret = password.Text;
        password.Clear();
        Model.Login = login.Text;
        signIn.Enabled = false;
        StatusLabel.Text = "";
        var signedIn = await Model.SubmitAsync(secret, LifetimeToken);
        if (WindowClosed) { return; }
        if (signedIn)
        {
            DialogResult = DialogResult.OK;
            return;
        }
        StatusLabel.Text = Model.Status;
        signIn.Enabled = true;
        password.Focus();
    }
}

internal sealed class PasswordWindow : CredentialForm
{
    private readonly PasswordViewModel model;
    private readonly TextBox oldPassword;
    private readonly TextBox newPassword;
    private readonly TextBox confirmation;
    private readonly Button save;
    internal bool SessionEnded => model.SessionEnded;

    public PasswordWindow(PasswordViewModel model) : base("Смена пароля",
        "Введите текущий пароль и подтвердите новый.")
    {
        this.model = model;
        oldPassword = AddField("Текущий пароль", "OldPassword", secret: true);
        newPassword = AddField("Новый пароль", "NewPassword", secret: true);
        confirmation = AddField("Повтор нового пароля", "Confirmation", secret: true);
        save = AddAction("Сохранить", "SaveButton");
        save.Click += Submit;
        Shown += (_, _) => oldPassword.Focus();
    }

    private async void Submit(object? sender, EventArgs e)
    {
        var old = oldPassword.Text;
        var replacement = newPassword.Text;
        var repeated = confirmation.Text;
        oldPassword.Clear();
        newPassword.Clear();
        confirmation.Clear();
        save.Enabled = false;
        StatusLabel.Text = "";
        var changed = await model.SubmitAsync(old, replacement, repeated, LifetimeToken);
        if (WindowClosed) { return; }
        if (changed || model.SessionEnded)
        {
            DialogResult = changed ? DialogResult.OK : DialogResult.Cancel;
            return;
        }
        StatusLabel.Text = model.Status;
        save.Enabled = true;
        oldPassword.Focus();
    }
}

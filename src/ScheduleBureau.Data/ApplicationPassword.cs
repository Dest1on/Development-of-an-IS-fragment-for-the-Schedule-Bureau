using System.Text;

namespace ScheduleBureau.Data;

public static class ApplicationPassword
{
    public const string Requirements = "Введите пароль длиной не менее 12 символов и не более 72 байт в UTF-8.";

    public static bool IsValid(string password) =>
        !string.IsNullOrWhiteSpace(password)
        && password.EnumerateRunes().Count() >= 12
        && Encoding.UTF8.GetByteCount(password) <= 72;
}

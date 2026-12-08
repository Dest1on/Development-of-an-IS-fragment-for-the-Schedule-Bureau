using System.Globalization;
using ScheduleBureau.Contracts;

namespace ScheduleBureau.Reference;

public sealed class DirectoryModule(string id) : IFunctionalModule
{
    public string Id => id;

    public Task<Control> CreateViewAsync(ModuleContext context, CancellationToken cancellationToken) =>
        DirectoryView.OpenAsync(DirectoryDefinition.For(id), context.Directory
            ?? throw new InvalidOperationException("Directory access is missing."), cancellationToken);
}

internal enum DirectoryFieldKind { Text, Number, Choice, Display }

internal sealed record DirectoryField(string Key, DirectoryFieldKind Kind = DirectoryFieldKind.Text,
    string? Caption = null, int Limit = 200, bool Required = true, int Width = 0,
    string? DefaultValue = null, bool CopyFromSelected = false)
{
    public string Title => Caption ?? Key;
}

internal sealed record DirectoryDefinition(string Title, IReadOnlyList<DirectoryField> Fields)
{
    public static DirectoryDefinition For(string code) => code switch
    {
        "reference.departments" => new("Кафедры",
            [new("Название"), new("Код факультета", DirectoryFieldKind.Choice, "Факультет", CopyFromSelected: true)]),
        "reference.specialties" => new("Специальности",
            [new("Шифр", Limit: 30, Width: 130), new("Название"),
             new("Код факультета", DirectoryFieldKind.Choice, "Факультет", CopyFromSelected: true)]),
        "reference.groups" => new("Учебные группы",
            [new("Шифр группы", Limit: 30),
             new("Год набора", DirectoryFieldKind.Number, Limit: 9999, Width: 115, DefaultValue: CurrentYear()),
             new("Количество студентов", DirectoryFieldKind.Number, "Студентов", Limit: short.MaxValue, Width: 115),
             new("Факультет", DirectoryFieldKind.Display)]),
        "reference.teachers" => new("Преподаватели",
            [new("Фамилия", Limit: 100), new("Имя", Limit: 100), new("Отчество", Limit: 100, Required: false),
             new("Учёное звание", DirectoryFieldKind.Choice, Required: false),
             new("Код кафедры", DirectoryFieldKind.Choice, "Кафедра"),
             new("Код должности", DirectoryFieldKind.Choice, "Должность")]),
        "reference.disciplines" => Named("Дисциплины"),
        "reference.rooms" => new("Аудитории",
            [new("Шифр аудитории", Limit: 30, Width: 160),
             new("Количество посадочных мест", DirectoryFieldKind.Number, "Мест", Limit: short.MaxValue, Width: 105,
                 DefaultValue: "30"),
             new("Назначение", DefaultValue: "Учебная аудитория")]),
        "reference.positions" => Named("Должности"),
        "reference.degrees" => Named("Учёные степени"),
        "reference.control-forms" => Named("Формы контроля"),
        "reference.study-plans" => new("Учебные планы",
            [new("Код дисциплины", DirectoryFieldKind.Choice, "Дисциплина"),
             new("Код специальности", DirectoryFieldKind.Choice, "Специальность"),
             new("Вид занятия", DirectoryFieldKind.Choice, DefaultValue: "лекция", CopyFromSelected: true),
             new("Год набора", DirectoryFieldKind.Number, Limit: 9999, Width: 105,
                 DefaultValue: CurrentYear(), CopyFromSelected: true),
             new("Курс", DirectoryFieldKind.Number, Limit: 6, Width: 65, DefaultValue: "1", CopyFromSelected: true),
             new("Семестр", DirectoryFieldKind.Number, Limit: 12, Width: 90, DefaultValue: "1", CopyFromSelected: true),
             new("Количество часов", DirectoryFieldKind.Number, "Часы", Limit: int.MaxValue, Width: 65,
                 DefaultValue: "18", CopyFromSelected: true)]),
        "reference.group-plans" => new("Обучение групп",
            [new("Код группы", DirectoryFieldKind.Choice, "Учебная группа", Width: 160),
             new("Код плана", DirectoryFieldKind.Choice, "Позиция плана")]),
        "reference.discipline-controls" => new("Формы контроля дисциплин",
            [new("Код дисциплины", DirectoryFieldKind.Choice, "Дисциплина"),
             new("Код формы контроля", DirectoryFieldKind.Choice, "Форма контроля")]),
        "reference.room-departments" => new("Закрепление аудиторий",
            [new("Код аудитории", DirectoryFieldKind.Choice, "Аудитория"),
             new("Код кафедры", DirectoryFieldKind.Choice, "Кафедра")]),
        "reference.teacher-degrees" => new("Степени преподавателей",
            [new("Код преподавателя", DirectoryFieldKind.Choice, "Преподаватель"),
             new("Код степени", DirectoryFieldKind.Choice, "Учёная степень")]),
        _ => throw new ArgumentOutOfRangeException(nameof(code))
    };

    private static DirectoryDefinition Named(string title) => new(title, [new("Название")]);

    private static string CurrentYear() => DateTime.Today.Year.ToString(CultureInfo.InvariantCulture);
}

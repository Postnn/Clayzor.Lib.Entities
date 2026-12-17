namespace Clayzor.Lib.Entities.Persons;

internal static class PersonSearchRowColumns
{
    public const string КодЛица = "КодЛица";
    public const string Кличка = "Кличка";
    public const string ИНН = "ИНН";
}

internal static class PersonSaveIssueColumns
{
    public const string КодЛица = PersonSearchRowColumns.КодЛица;
    public const string Кличка = PersonSearchRowColumns.Кличка;
    public const string Поле = "Поле";
    public const string Значение = "Значение";
    public const string Доступ = "Доступ";
}

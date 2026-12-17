using System.Xml.Linq;
using Clayzor.Lib.DALC;
using Clayzor.Lib.Entities.Inventory;

namespace Clayzor.Lib.Entities.PersonTypes;

/// <summary>Подбор и проверка получателя на DS_user. Исторический просмотр не даёт разрешения на запись.</summary>
public static class ThemeEmployees
{
    /// <summary>Ищет по коду, внутреннему телефону и вариантам ФИО на двух языках.</summary>
    public static async Task<Employee[]> FindAsync(DbManager users, bool history, string text, ThemeRecipientKey? recipient,
        int take, CancellationToken token)
    {
        if (recipient is { Value: <= 0 } || take <= 0) return [];
        var words = PersonTypeLookup.Terms(text);
        if (words.Length > 3 || words.Any(w => w.Length > 50)) return [];
        var code = PersonTypeLookup.ShortCode(words);
        var ids = "";
        if (code > 0)
        {
            var phones = await users.QueryRequiredAsync<Employee>(SQLQueries.SELECT_ThemeSubscribers,
                new { Number = words[0] }, token);
            ids = string.Concat(phones.Select(e => e.Id).Where(id => id > 0).Distinct().Select(id => new XElement("id", id)));
        }
        var rows = await users.QueryRequiredAsync<Employee>(SQLQueries.SELECT_ThemeEmployees, new
        {
            History = history, Id = recipient?.Value, Code = code, Take = take, EmployeeIds = ids,
            Count = words.Length, Word1 = words.ElementAtOrDefault(0) ?? "", Word2 = words.ElementAtOrDefault(1) ?? "",
            Word3 = words.ElementAtOrDefault(2) ?? ""
        }, token);
        return rows.ToArray();
    }
}

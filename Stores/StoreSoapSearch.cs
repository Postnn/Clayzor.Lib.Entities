using System.Globalization;
using System.Data;
using Dapper;
using Clayzor.Lib.DALC;
using Clayzor.Lib.Entities.Inventory;

namespace Clayzor.Lib.Entities.Stores;

/// <summary>Отдельный поиск srv.asmx. Входной id передан по значению и не ограничивает множество.</summary>
public static class StoreSoapSearch
{
    private sealed class Match
    {
        public int Id {get;init;}
    }

    private static int Code(string value)
    {
        if(!int.TryParse(value,NumberStyles.None,CultureInfo.InvariantCulture,out var id) || id<=0)
            throw new FormatException("Ожидается положительный код.");
        return id;
    }

    private static DynamicParameters Parameters(string? text,string? parameters,TimeProvider clock,out bool? active)
    {
        if(text?.Length>4000 || parameters?.Length>4096) throw new FormatException("Слишком длинное условие.");
        var scalar=new Dictionary<string,int>(StringComparer.OrdinalIgnoreCase);
        HashSet<int>? types=null;
        var excluded=new HashSet<int>();
        DateOnly? today=null,day=null;
        active=null;
        if(!string.IsNullOrEmpty(parameters))
        foreach(var part in parameters.Split('&'))
        {
            var pair=part.Split('=');
            if(pair.Length!=2 || pair[1].Length==0) throw new FormatException("Неверное условие поиска.");
            var key=pair[0].ToLowerInvariant();
            switch(key)
            {
                case "storekeeper": case "storemanager": case "storeresource":
                    var code=Code(pair[1]);
                    if(!scalar.TryAdd(key,code) && scalar[key]!=code)
                        throw new FormatException("Противоречивые условия поиска.");
                    break;
                case "storetype":
                    var ids=pair[1].Split(',').Select(Code).ToHashSet();
                    if(types==null) types=ids;else types.IntersectWith(ids);
                    break;
                case "storeexcept":
                    excluded.Add(Code(pair[1]));
                    break;
                case "storeactual":
                    DateOnly date;
                    if(pair[1] is "1" or "0")
                    {
                        today??=DateOnly.FromDateTime(clock.GetLocalNow().Date);
                        date=today.Value;
                    }
                    else if(pair[1].Length!=8 || !DateOnly.TryParseExact(pair[1],"yyyyMMdd",CultureInfo.InvariantCulture,DateTimeStyles.None,out date))
                        throw new FormatException("Неверная дата storeactual.");
                    var required=pair[1]!="0";
                    if(day.HasValue && (day.Value!=date || active!=required))
                        throw new FormatException("Противоречивые условия storeactual.");
                    day=date;
                    active=required;
                    break;
                default: throw new FormatException("Неизвестный параметр поиска.");
            }
        }
        if(types?.Count>500 || excluded.Count>500) throw new FormatException("Слишком много кодов.");
        int? Get(string name)=>scalar.TryGetValue(name,out var id)?id:null;
        var args=new DynamicParameters(new{SearchText=text,Keeper=Get("storekeeper"),Manager=Get("storemanager"),Resource=Get("storeresource"),
            AllTypes=types==null,Types=types?.ToArray()??Array.Empty<int>(),Excluded=excluded.ToArray()});
        if(day is {} value) args.Add("D",value.ToDateTime(TimeOnly.MinValue),DbType.Date);
        return args;
    }

    /// <summary>Коды совпадений текущего сотрудника. Наружу передаётся только количество.</summary>
    public static Task<int[]> FindAsync(DbManager persons,Employee actor,string? searchText,string? searchParams,CancellationToken token)=>
        FindAsync(persons,actor,searchText,searchParams,TimeProvider.System,token);

    /// <summary>Определяет локальный день один раз на запрос с сокращениями 1 или 0.</summary>
    public static async Task<int[]> FindAsync(DbManager persons,Employee actor,string? searchText,string? searchParams,
        TimeProvider clock,CancellationToken token)
    {
        if(actor.Id<=0) throw new UnauthorizedAccessException();
        token.ThrowIfCancellationRequested();
        var args=Parameters(searchText,searchParams,clock,out var active);
        var rows=await persons.QueryRequiredAsync<Match>(SQLQueries.StoreSoapSearch(active),args,token);
        token.ThrowIfCancellationRequested();
        return rows.Select(x=>x.Id).ToArray();
    }
}

namespace Clayzor.Lib.Entities.Stores;

/// <summary>Стабильный код склада, исходная позиция и данные для показа.</summary>
public sealed record StorePosition(int Id,int Position,string Name)
{
    /// <summary>Материализация из представления отчётов.</summary>
    public StorePosition():this(0,0,""){}
    /// <summary>Код доступного распорядителя для перехода в досье.</summary>
    public int? ManagerId {get;init;}
    /// <summary>Код доступного хранителя для перехода в досье.</summary>
    public int? KeeperId {get;init;}
    /// <summary>Распорядитель.</summary>
    public string? Manager {get;init;}
    /// <summary>Хранитель.</summary>
    public string? Keeper {get;init;}
    /// <summary>Ресурс.</summary>
    public string? Resource {get;init;}
    /// <summary>Тип склада.</summary>
    public string? Kind {get;init;}
    /// <summary>Начало действия.</summary>
    public DateTime? Start {get;init;}
    /// <summary>Конец действия.</summary>
    public DateTime? End {get;init;}
}

/// <summary>Локальный редактор одного отчёта. Номера на экране не являются кодами складов.</summary>
public sealed class StorePlan
{
    /// <summary>Исходный отчёт.</summary>
    public int Report {get;}
    /// <summary>Порядок и позиции при чтении.</summary>
    public StorePosition[] Original {get;}
    /// <summary>Текущая перестановка.</summary>
    public List<StorePosition> Rows {get;}
    /// <summary>Явное выделение.</summary>
    public HashSet<int> Selected {get;}
    /// <summary>Подтверждённое исключение связей.</summary>
    public HashSet<int> Removed {get;}=[];
    /// <summary>Выделение само по себе состояние не меняет.</summary>
    public bool Dirty=>Removed.Count!=0 || !Original.SequenceEqual(Rows);

    /// <summary>Выделяем только доступные ID.</summary>
    public StorePlan(int report,IEnumerable<StorePosition> rows,IEnumerable<int> selected)
    {
        Report=report;
        Original=rows.ToArray();
        Rows=[..Original];
        Selected=selected.Intersect(Rows.Select(x=>x.Id)).ToHashSet();
    }

    /// <summary>Изменённые коды по индексу текущего массива.</summary>
    public static int[] Differences(int[] before,int[] after)=>after.Select((id,i)=>i<before.Length && before[i]==id?0:id).ToArray();

    /// <summary>Один шаг с сохранением взаимного порядка двух групп.</summary>
    public void Step(bool down)
    {
        for(var i=1;i<Rows.Count;i++)
        {
            var a=down?Rows.Count-1-i:i;
            var b=down?a+1:a-1;
            if(Selected.Contains(Rows[a].Id) && !Selected.Contains(Rows[b].Id)) (Rows[a],Rows[b])=(Rows[b],Rows[a]);
        }
    }

    /// <summary>Вставка по индексу остатка, в том числе у края видимой области.</summary>
    public void Insert(int index)
    {
        var group=Rows.Where(x=>Selected.Contains(x.Id)).ToArray();
        Rows.RemoveAll(x=>Selected.Contains(x.Id));
        Rows.InsertRange(Math.Clamp(index,0,Rows.Count),group);
    }

    /// <summary>Пакетные границы V4 без разбиения списка при отображении.</summary>
    public void InsertPage(int page,int size,bool bottom)=>Insert(checked((page-1)*size+(bottom?size-Selected.Count:0)));

    /// <summary>Отсутствующая, неоднозначная или собственная цель отклоняется.</summary>
    public bool After(string target)
    {
        if(target=="0"){Insert(0);return true;}
        if(int.TryParse(target,out int n)) return n>0 && n<=Original.Length && Drop(Original[n-1].Id);
        var name=target.Trim('"');
        var matches=Rows.Where(x=>x.Name==name).ToArray();
        return matches.Length==1 && Drop(matches[0].Id);
    }

    /// <summary>Мышь и клавиатура используют одну операцию.</summary>
    public bool Drop(int id)
    {
        if(Selected.Contains(id) || !Rows.Any(x=>x.Id==id)) return false;
        Insert(Rows.TakeWhile(x=>x.Id!=id).Count(x=>!Selected.Contains(x.Id))+1);
        return true;
    }

    /// <summary>Только локальная правка до сохранения.</summary>
    public void Exclude()
    {
        Removed.UnionWith(Rows.Where(x=>Selected.Contains(x.Id)).Select(x=>x.Id));
        Rows.RemoveAll(x=>Removed.Contains(x.Id));
        Selected.Clear();
    }
}

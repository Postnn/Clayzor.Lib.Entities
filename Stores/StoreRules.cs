namespace Clayzor.Lib.Entities.Stores;

/// <summary>Единая таблица правил для отображения и записи.</summary>
public static class StoreRules
{
    /// <summary>Признак неизвестного номера V4.</summary>
    public const string UnknownNumber="_____________________";
    /// <summary>Банковские типы.</summary>
    public static bool Bank(int? type)=>type is >=1 and <=8;
    /// <summary>Обязательное место хранения.</summary>
    public static bool Warehouse(int? type)=>type is 21 or 22 or 23;
    /// <summary>У 11/12 доступность не зависит от порядка ввода. Применяется правило небанковского типа.</summary>
    public static bool Contract(StoreCard row)=> (Warehouse(row.Type) || row.Type is 11 or 12) &&
        !(row.Manager is >0 && row.Manager==row.Keeper);

    /// <summary>Явная смена типа очищает только неприменимые реквизиты.</summary>
    public static StoreCard Transition(StoreCard row,int? type,int? root)
    {
        var bank=Bank(type);
        var storage=Warehouse(type);
        var value=row with{Type=type,Branch=bank?row.Branch:null,Iban=type==2?row.Iban:null,
            Unknown=bank && row.Unknown,Storage=storage?row.Storage:null,Department=storage?row.Department:null,
            Keeper=bank==Bank(row.Type)?row.Keeper:null,Resource=type is 1 or 8?root:type==row.Type?row.Resource:null};
        return Contract(value)?value:value with{Agreement=null};
    }

    /// <summary>Повторная проверка перед вызовом процедуры. Спорные типы и пустая пара запрещены.</summary>
    public static StoreCard Prepare(StoreCard row,int? root)
    {
        if(!Bank(row.Type) && !Warehouse(row.Type) && row.Type is not (11 or 12))
            throw new FormatException("Не подтверждён тип склада.");
        if(row.Start?.Date>row.End?.Date || row.Start?.Year<1753 || row.End?.Year<1753)
            throw new FormatException("Неверный период действия.");
        if(row.Manager is not >0 || row.Keeper is not >0 || row.Resource is not >0)
            throw new FormatException("Укажите распорядителя, хранителя и ресурс.");
        if(row.Type is 1 or 8 && row.Resource!=root) throw new FormatException("Недопустимая валюта счёта.");
        if(Warehouse(row.Type) && row.Storage is not >0) throw new FormatException("Укажите место хранения.");
        if(!Contract(row) && row.Agreement is >0) throw new FormatException("Договор несовместим со сторонами.");
        var unknown=Bank(row.Type) && row.Unknown;
        var name=row.Name==UnknownNumber?"":row.Name??"";
        var iban=row.Type==2 && row.Iban!=UnknownNumber?row.Iban??"":"";
        if(!unknown && string.IsNullOrWhiteSpace(name) && string.IsNullOrWhiteSpace(iban))
            throw new FormatException("Укажите название, номер или допустимый IBAN.");
        return row with{Name=unknown?UnknownNumber:name,Iban=unknown?UnknownNumber:iban,
            Branch=Bank(row.Type)?row.Branch:null,Storage=Warehouse(row.Type)?row.Storage:null,
            Department=Warehouse(row.Type)?row.Department:null,Start=row.Start?.Date,End=row.End?.Date};
    }
}

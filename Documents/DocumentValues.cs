using System.Collections.Frozen;
using System.Collections.Immutable;
using System.Data;
using System.Text;
using Dapper;

namespace Clayzor.Lib.Entities.Documents;

/// <summary>Отказ по проверяемому условию документа до исполнения либо после доказанного отката.</summary>
public sealed class DocumentRuleException(string message,bool accessRevoked=false,int? deniedId=null) : InvalidOperationException(message)
{
    /// <summary>Проверенная потеря доступа к текущей цели, отличная от временной ошибки и отказа записи.</summary>
    public bool AccessRevoked { get; }=accessRevoked;

    /// <summary>Отказ в просмотре другой карточки, например похожей, не лишает доступа к текущей.</summary>
    public bool Revokes(int documentId) => AccessRevoked && (deniedId==null || deniedId==documentId);
}

/// <summary>Полный неизменяемый набор физических значений. Тип документа работает только через свои привязки.</summary>
public sealed class DocumentValues
{
    internal sealed record Slot(string Name, DbType Type, int Size = 0, byte Scale = 0)
    {
        internal object? Validate(object? value,bool reading=false)
        {
            if (value is null or DBNull)
            {
                if (Size > 0) throw new DocumentRuleException($"В колонке {Name} нельзя сохранить NULL.");
                return null;
            }

            var valid = (Type, value) switch
            {
                (DbType.Int32, int) or (DbType.Byte, byte) => true,
                (DbType.DateTime, DateTime date) => date.Year >= 1900 &&
                    date < new DateTime(2079,6,7) && date.Ticks % TimeSpan.TicksPerMinute == 0,
                (DbType.Double, double number) => double.IsFinite(number),
                (DbType.Currency, decimal amount) => amount is >= -922337203685477.5808m and <= 922337203685477.5807m
                    && amount == decimal.Round(amount, Scale),
                (DbType.Decimal, decimal amount) => amount is > -10000000000m and < 10000000000m
                    && amount == decimal.Round(amount, Scale),
                (DbType.AnsiString, string text) => (Size < 0 || text.Length <= Size) && (reading || Representable(text)),
                _ => false
            };
            return valid ? value : throw new DocumentRuleException($"Значение {Name} нельзя передать без потерь.");
        }

        internal bool CanMap(Type type)
        {
            var clr = Nullable.GetUnderlyingType(type) ?? type;
            return Type switch
            {
                DbType.Int32 => clr == typeof(int),
                DbType.Byte => clr == typeof(byte) || clr == typeof(bool),
                DbType.DateTime => clr == typeof(DateOnly) || clr == typeof(DateTime),
                DbType.Currency or DbType.Decimal => clr == typeof(decimal),
                DbType.Double => clr == typeof(double),
                DbType.AnsiString => clr == typeof(string),
                _ => false
            };
        }

        internal object? ToField(object? raw, Type type)
        {
            if (raw is byte b && Nullable.GetUnderlyingType(type) == typeof(bool))
                return b switch { 0 => false, 1 => true, _ => throw new DocumentRuleException($"Некорректный флаг {Name}.") };
            if (raw is DateTime instant && Nullable.GetUnderlyingType(type) == typeof(DateOnly))
                return instant.TimeOfDay == TimeSpan.Zero ? DateOnly.FromDateTime(instant)
                    : throw new DocumentRuleException($"В поле даты {Name} есть время.");
            return raw;
        }

        internal object? FromField(object? value) => Validate(value switch
        {
            DateOnly day => day.ToDateTime(TimeOnly.MinValue),
            bool flag => (byte)(flag ? 1 : 0),
            null when Size > 0 => "",
            _ => value
        });
    }

    private static readonly Encoding Ansi = CodePagesEncodingProvider.Instance.GetEncoding(1251,
        EncoderFallback.ExceptionFallback, DecoderFallback.ExceptionFallback)!;

    internal static bool Representable(string text)
    {
        try { return Ansi.GetString(Ansi.GetBytes(text)) == text; }
        catch (EncoderFallbackException) { return false; }
    }

    // Вне 82 привязок V4 в схеме обнаружена также nullable-колонка КодЗаявки.
    private static IEnumerable<Slot> Slots()
    {
        foreach (var (prefix,count) in new[] { ("КодЛица",6),("КодСклада",4),("КодРесурса",2),
                     ("КодСотрудника",3),("КодРасположения",2),("КодТУзла",2),("Int",7) })
            for (var i=1;i<=count;i++) yield return new(prefix+i,DbType.Int32);
        foreach (var key in new[] { "КодБазисаПоставки","КодВидаТранспорта","КодМестаХранения",
                     "КодЕдиницыИзмерения","КодСтавкиНДС","КодТерритории","КодСтатьиБюджета","КодЗаявки" })
            yield return new(key,DbType.Int32);
        for (var i=2;i<=5;i++) yield return new("Дата"+i,DbType.DateTime);
        for (var i=1;i<=2;i++) yield return new("Flag"+i,DbType.Byte);
        foreach (var (size,n) in new[]{(50,13),(100,6),(300,9),(1000,2)})
            for (var i=1;i<=n;i++) yield return new($"Text{size}_{i}",DbType.AnsiString,size);
        for (var i=1;i<=9;i++) yield return new("Money"+i,DbType.Currency,Scale:4);
        for (var i=1;i<=2;i++) yield return new("Decimal"+i,DbType.Decimal,Scale:8);
        yield return new("Float1",DbType.Double);
        yield return new("ТекстДокумента",DbType.AnsiString,-1);
    }

    internal static readonly FrozenDictionary<string,Slot> Layout = Slots().ToFrozenDictionary(x=>x.Name,StringComparer.Ordinal);
    internal static IEnumerable<string> Names => Layout.Keys;
    private readonly ImmutableDictionary<string,object?> _values;
    private DocumentValues(ImmutableDictionary<string,object?> values) => _values=values;
    internal object? this[string key] => _values[key];

    /// <summary>Состояние без ЭФ. Нет значений ранее загруженной карточки.</summary>
    public static DocumentValues Empty { get; } = new(Layout.Values.ToImmutableDictionary(
        slot => slot.Name, slot => slot.Size > 0 ? (object?)string.Empty : null));

    internal static DocumentValues Read(IEnumerable<KeyValuePair<string,object?>> values)
    {
        var result=ImmutableDictionary.CreateBuilder<string,object?>();
        foreach(var (key,value) in values)
        {
            if (!Layout.TryGetValue(key,out var slot) || !result.TryAdd(key,slot.Validate(value,reading:true)))
                throw new DocumentRuleException("Неизвестная или повторная колонка данных.");
        }
        if (result.Count!=Layout.Count) throw new DocumentRuleException("Данные электронной формы прочитаны не полностью.");
        return new(result.ToImmutable());
    }

    internal DocumentValues With(string key,object? raw) => Layout.TryGetValue(key,out var slot)
        ? new(_values.SetItem(key,slot.Validate(raw))) : throw new DocumentRuleException("Неизвестная колонка данных.");

    /// <summary>Сверяет также скрытые и непривязанные значения.</summary>
    public bool Same(DocumentValues other) => this == other || Names.All(name=>Equals(this[name],other[name]));

    internal int[] PersonIds() => Enumerable.Range(1,6).Select(n=>this["КодЛица"+n]).OfType<int>().Where(x=>x>0).ToArray();

    internal void Bind(DynamicParameters parameters)
    {
        foreach (var slot in Layout.Values)
        {
            var value=slot.Validate(_values[slot.Name]);
            parameters.Add(slot.Name,value,slot.Type, size:slot.Size==0 ? null : slot.Size,
                precision:slot.Type==DbType.Decimal ? (byte)18 : null, scale:slot.Scale==0 ? null : slot.Scale);
        }
    }
}

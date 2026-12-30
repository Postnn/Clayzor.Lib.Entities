using System.Globalization;

namespace Clayzor.Lib.Entities.Documents.Payments;

/// <summary>Вычисление коэффициента договора по допустимым операциям V3, без динамического исполнения кода.</summary>
public static class PaymentFormula
{
    /// <summary>Даты относятся только к собственным основаниям платежа. Курс задаёт источник в текущей транзакции.</summary>
    public static async Task<decimal> Calculate(string text,DateOnly paid,DateOnly? trade,DateOnly? invoice,
        Func<string,DateOnly,Task<decimal?>> rate)
    {
        if(string.IsNullOrWhiteSpace(text) || text.Length>100)throw Error();
        var formula=string.Concat(text.Where(c=>!char.IsWhiteSpace(c)));
        try
        {
            var parser=new Parser(formula,paid,trade,invoice,rate);
            var result=decimal.Round(await parser.Read(),8,MidpointRounding.AwayFromZero);
            return result is >0 and <10000000000m?result:throw Error();
        }
        catch(Exception ex) when(ex is ArithmeticException or ArgumentOutOfRangeException or FormatException)
        { throw Error(); }
    }

    private static DocumentRuleException Error()=>new("Не подтверждён коэффициент у. е. Проверьте формулу, даты оснований и курсы.");

    private sealed class Parser(string text,DateOnly paid,DateOnly? trade,DateOnly? invoice,Func<string,DateOnly,Task<decimal?>> rate)
    {
        private int index;
        private char Peek=>index<text.Length?text[index]:'\0';
        private bool Consume(char ch)
        {
            if(Peek!=ch)return false;
            index++;
            return true;
        }
        private void Need(char ch){if(!Consume(ch))throw Error();}
        private string Word()
        {
            var start=index;
            while(char.IsLetter(Peek))index++;
            return start==index?throw Error():text[start..index];
        }
        private decimal Number()
        {
            var start=index;
            while(char.IsAsciiDigit(Peek) || Peek=='.')index++;
            return decimal.Parse(text[start..index],NumberStyles.AllowDecimalPoint,CultureInfo.InvariantCulture);
        }

        internal async Task<decimal> Read()
        {
            var result=await Expression();
            return index==text.Length?result:throw Error();
        }

        private async Task<decimal> Expression()
        {
            var result=await Product();
            while(Peek is '+' or '-')
            {
                var sign=text[index++]=='+'?1:-1;
                var value=await Product();
                result+=sign*(Consume('%')?result*value/100:value);
            }
            return result;
        }

        private async Task<decimal> Product()
        {
            var result=await Factor();
            while(Peek is '*' or '/')
            {
                var op=text[index++];
                var next=await Factor();
                result=op=='*'?result*next:result/next;
            }
            return result;
        }

        private async Task<decimal> Factor()
        {
            if(char.IsAsciiDigit(Peek) || Peek=='.')return Number();
            if(Consume('('))
            {
                var result=await Expression();
                Need(')');
                return result;
            }
            var name=Word();
            Need('(');
            if(name=="КурсЦБРФ")
            {
                var code=Word().ToUpperInvariant();
                Need(',');
                var day=Date();
                Need(')');
                var value=await rate(code,day);
                return value is >0?value.Value:throw Error();
            }
            if(name is not ("MIN" or "MAX" or "AVG"))throw Error();
            List<decimal> args=[];
            do {args.Add(await Expression());}while(Consume(','));
            Need(')');
            return name=="MIN"?args.Min():name=="MAX"?args.Max():args.Average();
        }

        private DateOnly Date()
        {
            var name=Word();
            DateOnly value;
            if(name=="НачалоКвартала")
            {
                Need('(');
                var day=Date();
                Need(')');
                value=new(day.Year,(day.Month-1)/3*3+1,1);
            }
            else if(name is "MIN" or "MAX")
            {
                Need('(');
                List<DateOnly> dates=[];
                do {dates.Add(Date());}while(Consume(','));
                Need(')');
                value=name=="MIN"?dates.Min():dates.Max();
            }
            else
            {
                value=name switch
                {
                    "ДатаОплаты"=>paid,"ДатаРеализации"=>trade??throw Error(),
                    "ДатаСчета"=>invoice??throw Error(),_=>throw Error()
                };
                if(Consume('('))Need(')');
            }
            if(Peek is '+' or '-')
            {
                var sign=text[index++]=='+'?1:-1;
                var days=Number();
                if(decimal.Truncate(days)!=days)throw Error();
                value=value.AddDays(sign*checked((int)days));
            }
            return value;
        }
    }
}

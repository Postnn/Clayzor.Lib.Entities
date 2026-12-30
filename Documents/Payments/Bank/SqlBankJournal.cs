using System.Collections.Immutable;
using System.Data;
using System.Data.Common;
using Clayzor.Lib.DALC;
using Clayzor.Lib.Entities.Documents.SZ;
using Dapper;

namespace Clayzor.Lib.Entities.Documents.Payments.Bank;

/// <summary>Операции журнала. Архив перепроверяет назначение, сотрудника и текущие строки под той же транзакцией.</summary>
public sealed class SqlBankJournal(DocumentSources sources,Func<string?> remoteAddress):IBankJournal
{
    private const string View="dbo.vwБанкКлиентДокументы";
    private static DocumentRuleException Denied()=>new("Не подтверждены полномочия, БК или организация.",accessRevoked:true);

    /// <inheritdoc/>
    public async Task<BankClient[]> Clients(CancellationToken ct)
    {
        await sources.Actor.VerifyAsync(ct);
        return [..await sources.Persons.QueryRequiredAsync<BankClient>(SQLQueries.PaymentClients,
            new {Client=(int?)null,Org=(int?)null},ct)];
    }

    private async Task<bool> Network(CancellationToken ct,bool marking=false)
    {
        var ip=remoteAddress();
        if(string.IsNullOrWhiteSpace(ip))return false;
        try
        {
            return (await sources.Users.QueryRequiredAsync<int>(SQLQueries.BankNetwork,new {ip},ct)).Single()==1;
        }
        catch(Exception e) when(!ct.IsCancellationRequested)
        {
            // Сбой проверки до транзакции не отзывает доступ к уже выданному пакету.
            if(marking)throw new DocumentWriteException("Проверка рабочей сети недоступна. Отметки не менялись.",false,e);
            return false;
        }
    }

    private async Task<T> Run<T>(int? expected,Func<Access,Task<T>> action,CancellationToken ct)
    {
        var actor=await sources.Actor.VerifyAsync(ct);
        if(actor.Id<=0 || expected!=null && actor.Id!=expected)throw Denied();
        return await DocumentDb.TransactionAsync(sources.Archive,SQLQueries.BankRows,new {Actor=actor.Id},
            async (db,tx)=>
            {
                var grants=await DocumentDb.Permissions(db,tx,View,ct);
                if(!grants.CanBrowse)throw Denied();
                return await action(new(db,tx,ct,actor.Id,grants.CanUpdate));
            },ct);
    }

    /// <inheritdoc/>
    public async Task<Journal> Load(BankPeriod filter,CancellationToken ct)
    {
        filter.Validate();
        var network=filter.Client!=null && await Network(ct);
        return await Run(null,async access=>await access.Journal(filter,network),ct);
    }

    /// <inheritdoc/>
    public Task<ExchangeRow[]> Details(int? record,int? document,int? client,CancellationToken ct)
    {
        if(record==null && document==null || record<=0 || document<=0 || client<=0)throw Denied();
        return Run(null,async a=>
        {
            var rows=await a.Rows(client,record,document);
            var active=(await a.Clients(null,client)).Select(x=>x.Id).ToHashSet();
            return rows.Where(x=>active.Contains(x.Client)).ToArray();
        },ct);
    }

    /// <inheritdoc/>
    public Task<int?> Currency(ExchangeRow row,CancellationToken ct)=>Run<int?>(null,async a=>
    {
        if((await a.Rows(row.Client,row.Id)).SingleOrDefault()!=row || row.CurrencyCode=="")return null;
        var client=(await a.Clients(null,row.Client)).SingleOrDefault()??throw Denied();
        var accounts=await a.Read<Choice>(SQLQueries.BankAccount,new {Org=client.Organization,client.Bank,number=row.Account});
        if(accounts.Length!=1)return null;
        var currency=await a.Read<int>(SQLQueries.BankCurrency,new {code=row.CurrencyCode=="810"?"643":row.CurrencyCode});
        return currency.Length==1 && currency[0]==accounts[0].Currency?currency[0]:null;
    },ct);

    /// <inheritdoc/>
    public Task<BankPreview> Preview(int client,int organization,byte[] bytes,CancellationToken ct)=>
        Run(null,async a=>
        {
            var selected=(await a.Clients(organization,client)).SingleOrDefault()??throw Denied();
            var data=BankCodec.Parse(bytes,selected.Inn,client);
            await a.CheckAccount(selected,data.Account);
            return new BankPreview(a.Actor,selected,data,[..bytes]);
        },ct);

    /// <inheritdoc/>
    public Task<DateOnly[]> Import(BankPreview preview,CancellationToken ct)=>Run(preview.Actor,async a=>
    {
        var client=preview.Client;
        if((await a.Clients(client.Organization,client.Id)).SingleOrDefault()!=client)throw Denied();
        var statement=BankCodec.Parse(preview.Bytes.AsSpan(),client.Inn,client.Id);
        if(statement.Rows.Count==0)throw new DocumentRuleException("Нет подходящих документов.");
        await a.CheckAccount(client,statement.Account);
        HashSet<DateOnly> dates=[];
        foreach(var x in statement.Rows)
        {
            async Task<ExchangeRow?> Find()
            {
                var rows=await a.Rows(client.Id,day:x.Date);
                var matches=rows.Where(r=>r.SameEntry(x)).ToArray();
                if(matches.Length>1)throw new DocumentConflictException();
                return matches.SingleOrDefault();
            }
            var prior=await Find();
            if(prior?.Imported!=null)
            {
                if(prior.Payload!=x.Xml || prior.Incoming!=x.Incoming)
                    throw new DocumentRuleException($"Строка {x.Line}. Расхождение с ранее загруженной выпиской.");
                dates.Add(x.Date);
                continue;
            }
            await a.Save(new {Выгрузка=0,КодБанкКлиента=client.Id,НомерДокумента=x.Number,
                ДатаДокумента=x.Date.ToDateTime(default),ИННПлательщика=x.Payer.Inn,ИННПолучателя=x.Recipient.Inn,
                СчетПлательщика=x.Payer.Account,СчетПолучателя=x.Recipient.Account,
                НазваниеПлательщика=x.Payer.Name,НазваниеПолучателя=x.Recipient.Name,
                Входящий=x.Incoming?1:0,Сумма=x.Amount,ИсходныеДанные=x.Xml});
            var saved=await Find();
            if(saved?.Imported==null || saved.ImportedBy!=a.Actor || saved.Payload!=x.Xml || saved.Incoming!=x.Incoming ||
                prior!=null && (saved.Id!=prior.Id || saved.DocumentId!=prior.DocumentId))
                throw new DocumentConflictException();
            dates.Add(x.Date);
        }
        return dates.Order().ToArray();
    },ct);

    /// <inheritdoc/>
    public async Task<BankPackage> Prepare(Journal source,int[] ids,CancellationToken ct)
    {
        var selection=ids.ToImmutableArray();
        if(!await Network(ct))throw Denied();
        return await Run(source.Actor,a=>a.Build(source,selection,remoteAddress()),ct);
    }

    /// <inheritdoc/>
    public async Task Mark(BankPackage package,CancellationToken ct)
    {
        if(!await Network(ct,marking:true))throw Denied();
        await Run(package.Source.Actor,async a=>
        {
            var fresh=await a.Build(package.Source,package.Ids,remoteAddress());
            if(!fresh.Bytes.SequenceEqual(package.Bytes))throw new DocumentConflictException();
            var client=package.Source.Client!.Id;
            foreach(var id in package.Ids)
            {
                await a.Save(new {Выгрузка=1,КодБанкКлиента=client,КодДокумента=id});
                if((await a.Rows(client,document:id)).SingleOrDefault() is not {Exported:not null,Imported:null} mark || mark.ExportedBy!=a.Actor)
                    throw new DocumentConflictException();
            }
            return true;
        },ct);
    }

    /// <inheritdoc/>
    public Task Pair(Journal source,int record,int document,bool remove,CancellationToken ct)=>
        ChangePairs(source,[(record,document)],remove,ct);

    /// <inheritdoc/>
    public Task MatchAll(Journal source,IReadOnlyList<(int Record,int Document)> pairs,CancellationToken ct)=>
        ChangePairs(source,[..pairs],false,ct);

    private Task ChangePairs(Journal source,(int Record,int Document)[] pairs,bool remove,CancellationToken ct)=>Run(source.Actor,async a=>
    {
        if(!source.CanMatch || source.Client==null || pairs.Length is 0 or >1000 ||
           pairs.Any(x=>x.Record<=0 || x.Document<=0) || pairs.DistinctBy(x=>x.Document).Count()!=pairs.Length ||
           pairs.DistinctBy(x=>x.Record).Count()!=pairs.Length)throw Denied();
        var fresh=await a.Journal(source.Filter,false);
        if(!fresh.CanMatch || fresh.Client!=source.Client)throw Denied();
        foreach(var (record,document) in pairs.OrderBy(x=>x.Record))
        {
        var entry=fresh.Lines.SingleOrDefault(x=>x.Exchange?.Id==record);
        var target=fresh.Lines.SingleOrDefault(x=>x.Archive?.DocumentId==document);
        if(entry?.Exchange is not {Imported:not null} row || target?.Archive is not {} archive ||
            !source.Lines.Contains(entry) || !source.Lines.Contains(target) ||
            (remove?row.DocumentId!=document || row.Exported!=null:
                target.Exchange!=null || archive.Loaded || !BankLine.Match(source.Filter.Organization,archive,row)))
            throw new DocumentConflictException();
        await a.Connect(row,remove?null:document);
        }
        return true;
    },ct);

    internal sealed class Access(DbConnection db,DbTransaction tx,CancellationToken ct,int actor,bool update)
    {
        internal int Actor=>actor;
        internal async Task<T[]> Read<T>(string sql,object args)=>
            [..await db.QueryWithSqlContextAsync<T>(new(sql,args,tx,cancellationToken:ct))];

        internal Task<BankClient[]> Clients(int? org,int? client)=>Read<BankClient>(SQLQueries.BankClientsInArchive,new {org,client});

        internal Task<ExchangeRow[]> Rows(int? client,int? record=null,int? document=null,DateOnly? day=null,BankPeriod? period=null)=>
            Read<ExchangeRow>(SQLQueries.BankRows,new {client,record,document,Start=(day??period?.Start)?.ToDateTime(default),
                Until=(day??period?.End)?.AddDays(1).ToDateTime(default)});

        internal async Task CheckAccount(BankClient client,string number)
        {
            if((await Read<Choice>(SQLQueries.BankAccount,new {Org=client.Organization,client.Bank,number})).Length!=1)
                throw new DocumentRuleException("Не найден однозначный действующий счёт организации в этом банке.");
        }

        internal async Task Save(object data)
        {
            var args=new DynamicParameters(data);
            args.Add("Result",dbType:DbType.Int32,direction:ParameterDirection.ReturnValue);
            await db.ExecuteWithSqlContextAsync(new(SQLQueries.BankSave,args,tx,commandType:CommandType.StoredProcedure,cancellationToken:ct));
            if(args.Get<int?>("Result")!=0)throw new DocumentRuleException("Процедура не подтвердила запись БК.");
        }

        internal async Task Connect(ExchangeRow row,int? next)
        {
            if(!update || (await DocumentDb.Permissions(db,tx,View,ct)).CanUpdate!=true)throw Denied();
            var count=await db.ExecuteScalarWithSqlContextAsync<int>(new(SQLQueries.BankSetPair,
                new {row.Id,row.Client,expected=row.DocumentId,next},tx,cancellationToken:ct));
            var changed=(await Rows(row.Client,row.Id)).SingleOrDefault();
            if(count!=1 || changed==null || changed.DocumentId!=next || changed.Imported!=row.Imported ||
                changed.Exported!=row.Exported || (next==null?changed.Linked!=null:changed.LinkedBy!=actor))throw new DocumentConflictException();
        }

        internal async Task<Journal> Journal(BankPeriod period,bool network)
        {
            period.Validate();
            var clients=await Clients(period.Organization,period.Client);
            if(clients.Length==0 || period.Client!=null && clients.Length!=1)throw Denied();
            var selected=period.Client==null?null:clients.Single();
            List<ArchiveRow> archive=[];
            foreach(var bank in clients.Select(x=>x.Bank).Distinct())
                archive.AddRange(await Read<ArchiveRow>(SQLQueries.BankArchive,period.Parameters(bank)));
            var rows=selected==null?[]:await Rows(selected.Id,period:period);
            var lines=BankLine.Compose(period.Organization,archive.DistinctBy(x=>x.DocumentId),rows);
            return new(period,selected,actor,[..lines],network && period.Start<=DateOnly.FromDateTime(DateTime.Today),update && selected!=null);
        }

        internal async Task<BankPackage> Build(Journal source,ImmutableArray<int> ids,string? ip)
        {
            if(string.IsNullOrWhiteSpace(ip) || !source.Network || source.Client is not {} client ||
                ids.Length is <1 or >1000 || ids.Distinct().Count()!=ids.Length)throw Denied();
            var fresh=await Journal(source.Filter,true);
            if(fresh.Client!=client || !fresh.Network)throw Denied();
            List<BankOrder> orders=[];
            foreach(var id in ids)
            {
                var line=fresh.Lines.SingleOrDefault(x=>x.Archive?.DocumentId==id);
                if(line is not {CanExport:true,Archive:{} x} || !source.Lines.Contains(line))
                    throw new DocumentConflictException();
                if(fresh.Lines.Any(other=>other.Group==2 && BankLine.Match(client.Organization,x,other.Exchange!)))
                    throw new DocumentRuleException("Найдена соответствующая строка выписки. Сначала сопоставьте документы.");
                var known=await Rows(client.Id,document:id);
                if(known.Length>1 || known.SingleOrDefault()!=line.Exchange)throw new DocumentConflictException();
                async Task<BankParty> Party(int person,int? account,int? bank)
                {
                    var value=(await Read<PartyData>(SQLQueries.BankParty,new {person,account,bank,x.Date})).SingleOrDefault();
                    if(value==null)throw new DocumentRuleException("Не найдена действующая карточка стороны или банка.");
                    return new(value.Name,value.Inn,value.Account,value.Bic,value.Bank,value.Clearing,value.Kpp);
                }
                var tax=await Read<Choice>(SQLQueries.BankTax,new {id});
                var basis=tax is [{Kind:2328 or 2329} one]?one:null;
                orders.Add(new(id,x.Number,DateOnly.FromDateTime(x.Date),x.Amount,await Party(x.Payer,x.DebitAccount,client.Bank),
                    await Party(x.Recipient,x.CreditAccount,null),x.Purpose,x.Kbk,basis?.Title??"",basis?.Manager));
            }
            return new(source,ids,[..BankCodec.Export(source.Filter.Start,source.Filter.End,orders)]);
        }

        private sealed record PartyData(string Inn,string Account,string Bic,string Clearing,string Bank,string Name,string Kpp);
    }
}

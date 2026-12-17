using Microsoft.EntityFrameworkCore;

record Allocation(int Id,int RequestId,string Expert,string Section,string Basis,string Deadline);
record Finding(int Id,int AllocationId,int DocumentId,string Actor,int State,string Body,DateTime At,int? Parent);
record ProjectInfo(int Id,int RequestId,string Location,string Designer);
record Seen(int Id,string Actor,string Room,int Last);
record Category(int Id,int TicketId,string Label);

// Будущий адаптер Портала принимает только подписанный пакет после утверждения спецификации.
interface IPortalAdapter {
    Task QueueAsync(int signedDocumentId,Guid correlationId,CancellationToken cancellation);
}

static class Review {
    public const string Report="Экспертное заключение";
    public static readonly string[] States=["Подготовлено","Направлено","Ответ получен","Принято","Не принято","Закрыто"];
    public static void Upgrade(Registry db){
        db.Database.ExecuteSqlRaw("""
        CREATE TABLE IF NOT EXISTS Allocations(Id INTEGER PRIMARY KEY,RequestId INTEGER NOT NULL REFERENCES Requests(Id),Expert TEXT NOT NULL, Section TEXT NOT NULL,Basis TEXT NOT NULL, Deadline TEXT NOT NULL);
        CREATE UNIQUE INDEX IF NOT EXISTS ux_section ON Allocations(RequestId,Section);
        CREATE TABLE IF NOT EXISTS Findings(Id INTEGER PRIMARY KEY, AllocationId INTEGER NOT NULL REFERENCES Allocations(Id),DocumentId INTEGER NOT NULL REFERENCES Documents(Id), Actor TEXT NOT NULL,State INTEGER NOT NULL CHECK(State BETWEEN 0 AND 5), Body TEXT NOT NULL, At TEXT NOT NULL, Parent INTEGER REFERENCES Findings(Id));
        CREATE INDEX IF NOT EXISTS ix_review ON Findings(AllocationId,Parent);
        CREATE TABLE IF NOT EXISTS Projects(Id INTEGER PRIMARY KEY, RequestId INTEGER UNIQUE NOT NULL REFERENCES Requests(Id), Location TEXT NOT NULL,Designer TEXT NOT NULL);
        CREATE TABLE IF NOT EXISTS Categories(Id INTEGER PRIMARY KEY, TicketId INTEGER UNIQUE NOT NULL REFERENCES Tickets(Id), Label TEXT NOT NULL);
        CREATE TABLE IF NOT EXISTS Receipts(Id INTEGER PRIMARY KEY,Actor TEXT NOT NULL,Room TEXT NOT NULL,Last INTEGER NOT NULL, UNIQUE(Actor,Room));
        CREATE INDEX IF NOT EXISTS ix_room ON Messages(Room,Id);
        CREATE INDEX IF NOT EXISTS ix_customer ON Requests(Customer);
        CREATE INDEX IF NOT EXISTS ix_executor ON Requests(Executor);
        CREATE INDEX IF NOT EXISTS ix_expert ON Allocations(Expert);
        CREATE INDEX IF NOT EXISTS ix_owner ON Tickets(Owner);
        CREATE TRIGGER IF NOT EXISTS preserve_review BEFORE UPDATE ON Findings BEGIN SELECT RAISE(ABORT,'Immutable'); END;
        CREATE TRIGGER IF NOT EXISTS retain_review BEFORE DELETE ON Findings BEGIN SELECT RAISE(ABORT,'Immutable'); END;
        """);
    }
    public static bool IsMaterial(Document d)=>d.Kind is not ("Договор" or "АВР" or Report);
    public static Document? Latest(List<Document> docs,int id){
        var doc=docs.Find(d=>d.Id==id);
        return doc!=null && IsMaterial(doc)&&!docs.Any(d=>d.Kind==doc.Kind&&d.Version>doc.Version)?doc:null;
    }
    public static string? Respond(Registry db,Request r,string actor,List<Document> docs,Func<string,string> get,Func<Document,bool> valid){
        int.TryParse(get("allocation"),out var aid);
        int.TryParse(get("parent"),out var parent);
        int.TryParse(get("doc"),out var did);
        var a=db.Allocations.SingleOrDefault(x=>x.RequestId==r.Id&&x.Id==aid);
        if(a==null||!int.TryParse(get("state"),out var state)||state<0||state>5)return "Выберите раздел и действие";
        if((state==2?r.Customer:a.Expert)!=actor)return "Действие доступно только ответственному участнику";
        var doc=Latest(docs,did);
        if(doc==null||!valid(doc))return "Нужна актуальная версия документа с корректной контрольной суммой";
        if(parent==0){
            if(state!=0)return "Сначала подготовьте замечание";
        }else{
            var thread=db.Findings.Where(f=>f.AllocationId==aid&&(f.Parent==parent||f.Id==parent)).OrderBy(f=>f.Id).ToList();
            if(thread.Count==0||thread[0].Parent!=null)return "Замечание не найдено";
            var last=thread[^1];
            if(!((last.State,state) is (0,1) or (1 or 4,2) or (2,3 or 4) or (3,5)))return "Состояние изменилось. Обновите карточку";
            if(docs.Find(d=>d.Id==last.DocumentId)?.Kind!=doc.Kind)return "Выберите версию того же документа";
            if(last.DocumentId!=did && state is 3 or 5)return "Версия изменилась. Верните замечание заказчику для нового ответа";
        }
        var body=get("body");
        if(body.Length is 0 or >4000)return "Введите текст до 4000 знаков";
        db.Findings.Add(new(0,aid,did,actor,state,body,DateTime.UtcNow,parent==0?null:parent));
        db.Record(actor,"Замечание · "+States[state],r.Number!);
        return null;
    }
}
static class InputRules {
    public static bool Identifier(string tax,bool company){
        if(tax.Length!=12||tax.Any(c=>!char.IsAsciiDigit(c)))return false;
        if(company)return int.Parse(tax[2..4]) is >=1 and <=12 && tax[4] is '4' or '5' or '6';
        var century=tax[6]-'0';
        if(century is <1 or >6)return false;
        var year=1800+100*((century-1)/2)+int.Parse(tax[..2]);
        return DateTime.TryParseExact(year+tax[2..6],"yyyyMMdd",null,System.Globalization.DateTimeStyles.None,out var date)&&date<=DateTime.Today;
    }
    public static bool Allowed(string name,IFormFile file){
        if(name.Length>180||name.Any(char.IsControl)||name.IndexOfAny(Path.GetInvalidFileNameChars())>=0)return false;
        Span<byte> b=stackalloc byte[16];
        using var stream=file.OpenReadStream();
        b=b[..stream.ReadAtLeast(b,16,false)];
        if(b.StartsWith("MZ"u8))return false;
        return Path.GetExtension(name).ToLowerInvariant() switch {
            ".jpg" or ".jpeg"=>b.StartsWith((ReadOnlySpan<byte>)[255,216,255]),
            ".gif"=>b.StartsWith("GIF87a"u8)||b.StartsWith("GIF89a"u8),
            ".png"=>b.StartsWith((ReadOnlySpan<byte>)[137,80,78,71,13,10,26,10]),
            ".webp"=>b.StartsWith("RIFF"u8)&&b[4..].EndsWith("WEBP"u8)||b.Length>=12&&b.StartsWith("RIFF"u8)&&b[8..].StartsWith("WEBP"u8),
            ".webm"=>b.StartsWith((ReadOnlySpan<byte>)[26,69,223,163]),
            ".mp4"=>b.Length>=8&&b[4..].StartsWith("ftyp"u8),
            ".pdf"=>b.StartsWith("%PDF-"u8),
            ".zip" or ".docx" or ".xlsx" or ".pptx" or ".odt"=>b.StartsWith("PK"u8),
            ".txt" or ".csv" or ".json" or ".xml" or ".dwg" or ".ifc" or ".dxf" or ".doc" or ".xls" or ".rar" or ".7z"=>true,
            _=>false
        };
    }
}

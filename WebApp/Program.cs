using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.Identity;
using System.Text;
using System.Text.RegularExpressions;

var builder=WebApplication.CreateBuilder(args);
Directory.SetCurrentDirectory(builder.Environment.ContentRootPath);
Directory.CreateDirectory("data");
Directory.CreateDirectory("uploads");
if(!File.Exists("types.json")){
    using var defaults=typeof(Registry).Assembly.GetManifestResourceStream("DefaultTypes");
    if(defaults!=null){
        using var output=File.Create("types.json");
        defaults.CopyTo(output);
    }else File.WriteAllText("types.json","""{"DocumentTypes":["Прочее"]}""");
}
builder.Configuration.AddJsonFile("types.json");
var types=builder.Configuration.GetSection("DocumentTypes").Get<string[]>()?
    .Select(t=>t?.Trim()??"").Except(["","Договор","АВР",Review.Report],StringComparer.OrdinalIgnoreCase)
    .DefaultIfEmpty("Прочее").ToArray()??["Прочее"];
builder.Services.AddDistributedMemoryCache();
builder.Services.AddSession(o=>o.Cookie.SameSite=SameSiteMode.Strict);
builder.Services.AddDbContext<Registry>();
builder.Services.AddSingleton<ISigningProvider,DemoProvider>();
var app=builder.Build();
var cards=new System.Collections.Concurrent.ConcurrentDictionary<string,Card>();
void Seed(DirectoryDb db,params Card[] entries)
{
    using(db){
        db.Database.EnsureCreated();
        foreach(var entry in entries){
            var existing=db.Profiles.Find(entry.Id);
            if(existing==null){
                if(!db.Profiles.Any(p=>p.Tax==entry.Tax))db.Profiles.Add(entry);
                continue;
            }
            // Обновляем только исходные демо-карточки, сохраняя их идентификаторы.
            var original=entry.Id switch {
                "c1"=>entry with {Name="Алия Садыкова"},
                "c2"=>entry with {Representative="Директор Д. Ким"},
                "e1"=>entry with {Representative="Представитель А. Омаров"},
                "e2"=>entry with {Name="Илья Волков"},
                "e3"=>entry with {Representative="М. Ермек"},
                _=>null
            };
            if(existing==original)db.Entry(existing).CurrentValues.SetValues(entry);
        }
        db.SaveChanges();
        db.Database.ExecuteSqlRaw("CREATE UNIQUE INDEX IF NOT EXISTS IX_Profiles_Tax ON Profiles(Tax)");
        foreach(var c in db.Profiles) cards[c.Id]=c;
    }
}
Seed(new Customers(),
    new("c1","Заказчик","Дэйв Мастейн","900101400001","","Алматы · KZ-DEMO-01"),
    new("c2","Заказчик","ТОО Орбита","230100000002","Ингви Мальмстин","Астана · KZ-DEMO-02"));
Seed(new Executors(),
    new("e1","Исполнитель","ТОО Эксперт","220100000003","Роб Хэлфорд","Алматы · KZ-DEMO-03"),
    new Card("e3","Исполнитель","ТОО Контур Проект","240240000012","Тони Макалпин","Караганда · DEMO"),
    new("e2","Исполнитель","Джеймс Хэтфилд","890202300004","","Астана · KZ-DEMO-04"));
void Staff(Card org){
    foreach(var (code,person) in new[]{("ar","Джейсон Беккер"),("kr","Марти Фридман")}){
        var uid=org.Id+"/"+code;
        cards[uid]=new(uid,"Эксперт",person+" · "+org.Name,org.Tax,"",org.Name);
    }
}
foreach(var org in cards.Values.Where(c=>c.Role=="Исполнитель"))Staff(org);
var passwords=new PasswordHasher<string>();
using(var db=new Registry()){
    db.Database.EnsureCreated();
    Review.Upgrade(db);
    if(!db.Operators.Any(o=>o.Id=="support")){
        db.Operators.Add(new Operator("support",passwords.HashPassword("support","support-demo")));
        db.SaveChanges();
    }
    db.Database.ExecuteSqlRaw("""
        CREATE TABLE IF NOT EXISTS Audit (
            Id INTEGER PRIMARY KEY AUTOINCREMENT, At TEXT NOT NULL, Actor TEXT NOT NULL,
            Action TEXT NOT NULL, Target TEXT NOT NULL);
        CREATE TRIGGER IF NOT EXISTS protect_audit_update BEFORE UPDATE ON Audit BEGIN SELECT RAISE(ABORT,'Immutable'); END;
        CREATE TRIGGER IF NOT EXISTS protect_audit_delete BEFORE DELETE ON Audit BEGIN SELECT RAISE(ABORT,'Immutable'); END;
        CREATE TABLE IF NOT EXISTS DocumentMetadata (
            DocumentId INTEGER PRIMARY KEY REFERENCES Documents(Id),
            Author TEXT NOT NULL, UploadedAt TEXT NOT NULL, Size INTEGER NOT NULL, Format TEXT NOT NULL);
        CREATE TRIGGER IF NOT EXISTS protect_metadata_update BEFORE UPDATE ON DocumentMetadata BEGIN SELECT RAISE(ABORT,'Immutable'); END;
        CREATE TRIGGER IF NOT EXISTS protect_metadata_delete BEFORE DELETE ON DocumentMetadata BEGIN SELECT RAISE(ABORT,'Immutable'); END;
        CREATE TRIGGER IF NOT EXISTS protect_DocumentsUPDATE BEFORE UPDATE ON Documents BEGIN SELECT RAISE(ABORT,'Immutable'); END;
        CREATE TRIGGER IF NOT EXISTS protect_DocumentsDELETE BEFORE DELETE ON Documents BEGIN SELECT RAISE(ABORT,'Immutable'); END;
        CREATE TRIGGER IF NOT EXISTS protect_SignaturesUPDATE BEFORE UPDATE ON Signatures BEGIN SELECT RAISE(ABORT,'Immutable'); END;
        CREATE TRIGGER IF NOT EXISTS protect_SignaturesDELETE BEFORE DELETE ON Signatures BEGIN SELECT RAISE(ABORT,'Immutable'); END;
        """);
}
app.Use(async(ctx,next)=>{
    ctx.Response.Headers["X-Content-Type-Options"]="nosniff";
    ctx.Response.Headers["Content-Security-Policy"]="default-src 'self'; img-src 'self' blob: data:; style-src 'self' 'unsafe-inline'; script-src 'self' 'unsafe-inline'; object-src 'none'; base-uri 'none'; frame-ancestors 'none'";
    await next();
});
app.UseDefaultFiles();
app.UseStaticFiles();
app.UseSession();
app.Use(async (ctx,next)=>{
    ctx.Response.Headers.CacheControl="private, no-store";
    try { await next(); }
    catch(Exception ex) when (!ctx.Response.HasStarted && !ctx.RequestAborted.IsCancellationRequested){
        app.Logger.LogError(ex,"Ошибка обработки запроса {Path}",ctx.Request.Path);
        ctx.Response.Clear();
        ctx.Response.StatusCode=500;
        await ctx.Response.WriteAsJsonAsync("Не удалось выполнить операцию. Повторите попытку или обратитесь в техподдержку.");
    }
});
var gate=new object();
string FilePath(string key)=>Guid.TryParseExact(key,"N",out _)?Path.Combine("uploads",key):"";
app.MapGet("/api/updates",async (HttpContext ctx,Registry db,int after)=>{
    var actor=ctx.Session.GetString("id");
    if(actor==null)return Results.Unauthorized();
    var items=await db.Messages.AsNoTracking().Where(m=>m.Id>after&&
        (db.Requests.Any(r=>(r.Customer==actor||r.Executor==actor)&&m.Room=="r"+r.Id)
         ||db.Tickets.Any(t=>(t.Owner==actor||actor=="support")&&m.Room=="t"+t.Id)))
        .OrderBy(m=>m.Id).Take(100).ToArrayAsync();
    return Results.Ok(new{actor,items=items.Select(m=>new{m.Id,m.Room,m.Actor,m.Body,m.Name,m.At,available=File.Exists(FilePath(m.PathKey))})});
});
bool Valid(Document d){
    try{
        using var stream=File.OpenRead(FilePath(d.PathKey));
        return Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(stream))==d.Hash;
    }catch(IOException){return false;}
    catch(UnauthorizedAccessException){return false;}
}
app.MapGet("/api",(HttpContext ctx,Registry db)=>{
    var id=ctx.Session.GetString("id");
    var support=id=="support";
    var profiles=cards.Values.OrderBy(c=>c.Role).ThenBy(c=>c.Name)
        .Select(c=>new{c.Id,c.Role,c.Name,c.Certificate,c.Tax,c.Representative});
    if(id==null)return Results.Ok(new{profiles});
    lock(gate){
        var requests=db.Requests.Where(r=>r.Customer==id||r.Executor==id||db.Allocations.Any(a=>a.Expert==id&&a.RequestId==r.Id)).OrderByDescending(r=>r.Id).ToList();
        var tickets=db.Tickets.Where(t=>support||t.Owner==id).OrderByDescending(t=>t.Id).ToList();
        var ids=requests.Select(r=>r.Id).ToArray();
        var rooms=requests.Where(r=>r.Customer==id||r.Executor==id).Select(r=>"r"+r.Id).Concat(tickets.Select(t=>"t"+t.Id)).ToArray();
        var docs=db.Documents.Where(d=>ids.Contains(d.RequestId)).ToList();
        var expert=cards.GetValueOrDefault(id)?.Role=="Эксперт";
        if(expert)docs.RemoveAll(d=>!Review.IsMaterial(d));
        var allocations=db.Allocations.Where(a=>ids.Contains(a.RequestId)&&(!expert||a.Expert==id)).ToArray();
        var aids=allocations.Select(a=>a.Id).ToArray();
        var reviews=db.Findings.Where(f=>aids.Contains(f.AllocationId)).OrderBy(f=>f.Id).ToList();
        var drafts=reviews.Where(f=>f.Parent==null&&f.Actor!=id&&!reviews.Any(x=>x.Parent==f.Id)).Select(f=>f.Id).ToHashSet();
        var ticketIds=tickets.Select(t=>t.Id).ToArray();
        var docIds=docs.Select(d=>d.Id).ToArray();
        var metadata=db.DocumentMetadata.Where(m=>docIds.Contains(m.DocumentId)).ToDictionary(m=>m.DocumentId);
        var audit=support?db.Audit.OrderByDescending(a=>a.Id).Take(100).ToArray():Array.Empty<AuditEvent>();
        return Results.Ok(new{id,profiles,types,requests,tickets,audit,
            allocations,reviews=reviews.Where(f=>!drafts.Contains(f.Id)),
            projects=db.Projects.Where(p=>ids.Contains(p.RequestId)).ToArray(),
            categories=db.Categories.Where(c=>ticketIds.Contains(c.TicketId)).ToArray(),
            receipts=db.Receipts.Where(x=>x.Actor==id).ToArray(),
            cards=cards.Values.Where(c=>c.Id==id||(!expert&&requests.Any(r=>r.Customer==c.Id||r.Executor==c.Id))),
            history=db.History.Where(h=>ids.Contains(h.RequestId)).OrderBy(h=>h.Id).ToList(),
            documents=docs.Select(d=>new{d.Id,d.RequestId,d.Kind,d.Version,d.Name,d.Hash,valid=Valid(d),
                info=metadata.GetValueOrDefault(d.Id),
                size=File.Exists(FilePath(d.PathKey))?new FileInfo(FilePath(d.PathKey)).Length:(long?)null,
                format=Path.GetExtension(d.Name)}).ToArray(),
            signatures=db.Signatures.Where(s=>docIds.Contains(s.DocumentId)).ToList(),
            messages=db.Messages.Where(m=>rooms.Contains(m.Room)).OrderBy(m=>m.Id).AsEnumerable()
                .Select(m=>new{m.Id,m.Room,m.Actor,m.Body,m.Name,m.At,available=m.PathKey!=""&&File.Exists(FilePath(m.PathKey))}).ToList()});
    }
});
app.MapPost("/api/{op}",async Task<IResult>(string op,HttpContext ctx,Registry db,ISigningProvider provider)=>{
    IResult Error(string msg="Действие недоступно")=>Results.BadRequest(msg);
    if(ctx.Request.Headers["X-KVE"]!="1")return Error();
    if(!ctx.Request.HasFormContentType)return Error("Отправьте данные через форму приложения");
    IFormCollection f;
    try { f=await ctx.Request.ReadFormAsync(); }
    catch(BadHttpRequestException){return Error("Проверьте данные формы и размер файла. Максимум 25 МБ");}
    catch(InvalidDataException){return Error("Не удалось прочитать форму. Проверьте файл и повторите попытку");}
    string Get(string k)=>f[k].ToString().Trim();
    var id=ctx.Session.GetString("id");
    if(op=="logout"){ctx.Session.Clear();return Results.Ok();}
    if(op=="register" && id==null){
        var role=Get("role");
        var entity=Get("entity");
        var tax=Get("tax");
        var representative=entity=="company"?Get("representative"):"";
        if(role is not ("Заказчик" or "Исполнитель") || entity is not ("person" or "company"))
            return Error("Выберите роль и тип лица");
        if(!InputRules.Identifier(tax,entity=="company"))return Error("Проверьте 12 цифр, дату и код типа лица в ИИН или БИН");
        if(Get("name").Length is 0 or >200 || Get("details").Length is 0 or >500 ||
           representative.Length>200 || entity=="company" && representative=="")
            return Error("Заполните имя, реквизиты и представителя организации");
        var card=new Card(Guid.NewGuid().ToString("N"),role,Get("name"),tax,representative,Get("details"));
        lock(gate){
            using DirectoryDb directory=role=="Заказчик"?new Customers():new Executors();
            if(directory.Profiles.Any(c=>c.Tax==tax))return Error("В этой роли уже есть профиль с таким ИИН или БИН");
            directory.Add(card);
            directory.SaveChanges();
            cards[card.Id]=card;
            if(role=="Исполнитель")Staff(card);
            db.Record(card.Id,"Регистрация",role);
            db.SaveChanges();
        }
        return Results.Ok(new{user=card.Id});
    }
    if(op=="login"){
        var user=Get("user");
        if(user=="support"){
            if(passwords.VerifyHashedPassword(user,db.Operators.Single(o=>o.Id=="support").PasswordHash,Get("password"))==PasswordVerificationResult.Failed)return Error("Неверный пароль");
        }else if(!cards.ContainsKey(user))return Error("Выберите действующий демо-сертификат");
        db.Record(user,"Вход",user=="support"?"Техподдержка":cards[user].Role);
        db.SaveChanges();
        ctx.Session.SetString("id",user);
        return Results.Ok();
    }
    if(id==null)return Error("Войдите заново");
    if(op=="ticket"&&Get("subject")=="")return Error("Опишите проблему в теме обращения");
    if(op=="upload"&&!types.Contains(Get("kind")))return Error("Выберите тип документа из списка");
    var file=f.Files.GetFile("file");
    if(op=="upload"&&file==null)return Error("Выберите файл документа");
    if(f.Files.Count>1)return Error("Прикрепите один файл за отправку");
    var name=Path.GetFileName(file?.FileName)??"";
    if(file!=null && (file.Length is 0 or > 25000000 || name==""))return Error("Нужен непустой файл до 25 МБ");
    if(file!=null&&(!InputRules.Allowed(name,file)||op is not ("upload" or "send")))return Error("Формат не поддерживается или содержимое не соответствует расширению");
    if(f.Any(pair=>pair.Value.ToString().Length>5000))return Error("Максимум 5000 знаков в поле");
    byte[] Read(){using var ms=new MemoryStream();file!.CopyTo(ms);return ms.ToArray();}
    string Store(byte[] data){
        var key=Guid.NewGuid().ToString("N");
        File.WriteAllBytes(FilePath(key),data);
        return key;
    }
    int.TryParse(Get("key"),out var key);
    lock(gate){
        using var tx=db.Database.BeginTransaction();
        var r=db.Requests.Find(key);
        var t=db.Tickets.Find(key);
        bool party=r!=null&&(r.Customer==id||r.Executor==id);
        bool member=t!=null&&(t.Owner==id||id=="support");
        if(op=="seen"){
            var room=Get("room");
            if(!(room=="r"&&party||room=="t"&&member)||!int.TryParse(Get("last"),out var last))return Error();
            var code=room+key;
            if(!db.Messages.Any(m=>m.Room==code&&m.Id==last))return Error();
            var receipt=db.Receipts.SingleOrDefault(x=>x.Actor==id&&x.Room==code);
            if(receipt==null)db.Add(new Seen(0,id,code,last));
            else if(receipt.Last<last)db.Entry(receipt).CurrentValues.SetValues(receipt with {Last=last});
        }else if(op=="create" && cards.GetValueOrDefault(id)?.Role=="Заказчик"){
            if(cards.GetValueOrDefault(Get("executor"))?.Role!="Исполнитель" || new[]{"title","stage","expertise"}.Any(k=>Get(k)==""))return Error("Заполните все поля");
            var executor=Get("executor");var title=Get("title");var stage=Get("stage");var expertise=Get("expertise");
            if(db.Requests.Any(x=>x.Customer==id&&x.Executor==executor&&x.Title==title&&x.Stage==stage&&x.Expertise==expertise&&x.Status<3))return Error("Такая заявка уже есть в работе");
            r=new Request{Customer=id,Executor=Get("executor"),Title=Get("title"),Stage=Get("stage"),Expertise=Get("expertise")};
            db.Add(r);db.SaveChanges();
            r.Number=$"KVE-{r.Created.Year}-{r.Id:D5}";
            key=r.Id;
            db.Add(new ProjectInfo(0,key,Get("location"),Get("designer")));
            db.Add(new Transition(0,key,0,id,r.Created));
            db.Record(id,"Подача заявки",r.Number);
        }else if(op=="ticket"&&id!="support"&&Get("subject")!=""){
            t=new Ticket{Owner=id,Subject=Get("subject")};
            db.Add(t);db.SaveChanges();key=t.Id;
            db.Add(new Category(0,key,Get("category")==""?"Общее":Get("category")));
            db.Record(id,"Новое обращение",$"№ {key}");
        }else if(op=="resolve"&&id=="support"&&t!=null&&t.Status<2){
            t.Status++;
            db.Record(id,t.Status==1?"Обращение в работе":"Обращение закрыто",$"№ {key}");
        }else if(op=="send"){
            var room=Get("room");
            if(!(room=="r"&&party||room=="t"&&member&&t!.Status<2))return Error("Переписка недоступна или обращение закрыто");
            if(file==null&&Get("body")=="")return Error("Введите сообщение или выберите файл");
            db.Add(new Message(0,room+key,id,Get("body"),name,file==null?"":Store(Read()),DateTime.UtcNow));
        }else if(r!=null&&(party||db.Allocations.Any(a=>a.RequestId==key&&a.Expert==id))){
            var docs=db.Documents.Where(d=>d.RequestId==key).ToList();
            void Add(string kind,string filename,byte[] bytes){
                var version=docs.Where(d=>d.Kind==kind).Select(d=>d.Version).DefaultIfEmpty().Max()+1;
                var document=new Document(0,key,kind,version,filename,Store(bytes),DemoProvider.Hash(bytes));
                db.Add(document);
                db.SaveChanges();
                db.Add(new DocumentInfo(document.Id,id,DateTime.UtcNow,bytes.LongLength,Path.GetExtension(filename).ToLowerInvariant()));
                db.Record(id,file==null?"Формирование документа":"Загрузка документа",$"{r.Number} · {kind} · v{version}");
            }
            bool lead=r.Executor==id;
            bool issued=docs.Any(d=>d.Kind==Review.Report);
            if(op is "assign" or "review" or "report"){
                if(issued||r.Status!=2)return Error("Рассмотрение доступно до выпуска заключения на этапе «В работе»");
                if(op=="review"){
                    var error=Review.Respond(db,r,id,docs,Get,Valid);
                    if(error!=null)return Error(error);
                }else if(!lead)return Error("Требуются полномочия руководителя");
                else if(op=="assign"){
                    var expert=Get("expert");
                    if(!expert.StartsWith(id+"/",StringComparison.Ordinal)||!cards.ContainsKey(expert)||Get("clear")!="yes")
                        return Error("Выберите эксперта своей организации и подтвердите отсутствие конфликта интересов");
                    if(Get("section")==""||Get("basis")==""||!DateOnly.TryParseExact(Get("deadline"),"yyyy-MM-dd",out var deadline)||deadline<DateOnly.FromDateTime(DateTime.Today))
                        return Error("Укажите раздел, основание и срок не ранее сегодняшнего дня");
                    var section=Get("section");
                    if(db.Allocations.Any(a=>a.RequestId==key&&a.Section==section))return Error("Раздел уже назначен");
                    db.Add(new Allocation(0,key,expert,Get("section"),Get("basis"),Get("deadline")));
                    db.Record(id,"Назначение эксперта",r.Number!);
                }else{
                    var team=db.Allocations.Where(a=>a.RequestId==key).ToList();
                    var aids=team.Select(a=>a.Id).ToArray();
                    var findings=db.Findings.Where(x=>aids.Contains(x.AllocationId)).ToList().GroupBy(x=>x.Parent??x.Id).Select(g=>g.MaxBy(f=>f.Id)!).ToList();
                    if(team.Count==0||findings.Any(f=>f.State!=5))return Error("Назначьте разделы и закройте замечания");
                    var materials=docs.Where(Review.IsMaterial).GroupBy(d=>d.Kind).Select(g=>g.MaxBy(d=>d.Version)!).ToList();
                    if(materials.Count==0||!materials.All(Valid)||Get("decision")==""||Get("checked")!="yes")
                        return Error("Проверьте актуальные материалы и подтвердите результаты всех разделов");
                    var summary=team.Select(a=>$"{a.Section} — {cards[a.Expert].Name}, срок {a.Deadline}");
                    var results=findings.Select(f=>$"Замечание № {f.Parent}, документ № {f.DocumentId} — {f.Body}");
                    var package=materials.Select(d=>$"№ {d.Id} {d.Kind} v{d.Version} SHA-256 {d.Hash}");
                    var text=new[]{Review.Report+" № "+r.Number,DateTime.UtcNow.ToString("dd.MM.yyyy"),r.Title,r.Stage,r.Expertise,
                        cards[r.Customer].Certificate+" "+cards[r.Customer].Details,cards[id].Certificate+" "+cards[id].Details}
                        .Concat(summary).Concat(results).Concat(package).Append("Решение руководителя — "+Get("decision")).Append("Учебный документ");
                    Add(Review.Report,"Заключение-"+r.Number+".txt",Encoding.UTF8.GetBytes(string.Join("\n",text)));
                }
            }else if(!party)return Error();
            else if(op=="upload"&&file!=null&&types.Contains(Get("kind"))){
                if(issued||r.Status==3)return Error("Пакет уже закрыт");
                var previous=docs.Where(d=>d.Kind==Get("kind")).MaxBy(d=>d.Version);
                if(previous!=null&&db.Findings.Any(f=>f.DocumentId==previous.Id&&f.State==3&&!db.Findings.Any(x=>x.Parent==f.Parent&&x.State==5)))return Error("Сначала закройте принятые замечания");
                Add(Get("kind"),name,Read());
            }else if(op=="sign"&&int.TryParse(Get("doc"),out var did)){
                var d=docs.Find(d=>d.Id==did);
                if(d==null||d.Kind==Review.Report&&!lead||!Valid(d)||Get("hash")!=d.Hash||Get("cert")!=id||db.Signatures.Any(s=>s.DocumentId==did&&s.Actor==id))return Error("Проверьте сертификат, подпись и целостность файла");
                db.Add(provider.Sign(d,cards[id]));
                db.Record(id,"Подпись ЭЦП",$"{r.Number} · {d.Kind} · v{d.Version}");
            }else if(op=="next"){
                if(!lead&&r.Status!=0)return Error("Следующий этап открывает руководитель исполнителя");
                if(r.Status==2){
                    var report=docs.FirstOrDefault(d=>d.Kind==Review.Report);
                    if(report==null||!Valid(report)||!db.Signatures.Any(s=>s.DocumentId==report.Id&&s.Actor==id&&s.FileHash==report.Hash))return Error("Выпустите и подпишите экспертное заключение");
                }
                if(r.Status>=3)return Error("Заявка уже на заключительном этапе АВР");
                if(Get("status")!=r.Status.ToString())return Error("Статус заявки изменился. Обновите карточку");
                if(r.Status==1){
                    var contract=docs.Where(d=>d.Kind=="Договор").MaxBy(d=>d.Version);
                    if(contract==null)return Error("Договор отсутствует. Обратитесь в техподдержку");
                    if(!Valid(contract)||db.Signatures.Count(s=>s.DocumentId==contract.Id&&s.FileHash==contract.Hash)!=2)return Error("Нужны две подписи под неизменённым договором");
                }
                r.Status++;
                db.Record(id,"Смена статуса",r.Number+" · "+(r.Status switch {1=>"Подписание договора",2=>"В работе",_=>"АВР"}));
                db.Add(new Transition(0,key,r.Status,id,DateTime.UtcNow));
                if(r.Status!=2){
                    var kind=r.Status==1?"Договор":"АВР";
                    string Profile(string who)=>cards[who].Certificate+" · "+cards[who].Details;
                    var fields=new Dictionary<string,string>{{"number",r.Number!},{"customer",Profile(r.Customer)},{"executor",Profile(r.Executor)},{"title",r.Title},{"stage",r.Stage},{"expertise",r.Expertise},{"date",DateTime.UtcNow.ToString("dd.MM.yyyy")},{"created",r.Created.ToString("dd.MM.yyyy")}};
                    var body=Regex.Replace(File.ReadAllText(kind+".txt"),@"\{(\w+)\}",m=>fields[m.Groups[1].Value]);
                    Add(kind,kind+"-"+r.Number+".txt",Encoding.UTF8.GetBytes(body));
                }
            }else return Error();
        }else return Error();
        db.SaveChanges();tx.Commit();
        return Results.Ok(new{key});
    }
});
app.MapGet("/file/{type}/{key:int}",IResult(string type,int key,bool? download,HttpContext ctx,Registry db)=>{
    var id=ctx.Session.GetString("id");
    if(id==null)return Results.Unauthorized();
    if(type is not ("d" or "m"))return Results.NotFound();
    string name,path;
    if(type=="d"){
        var d=db.Documents.Find(key);
        if(d==null||!(db.Requests.Any(r=>r.Id==d.RequestId&&(r.Customer==id||r.Executor==id))||Review.IsMaterial(d)&&db.Allocations.Any(a=>a.RequestId==d.RequestId&&a.Expert==id)))return Results.NotFound();
        if(!Valid(d))return Results.Conflict("Контрольная сумма не совпадает");
        name=d.Name;path=d.PathKey;
        if(!ctx.Request.Headers.ContainsKey("Range")){
            db.Record(id,download==true?"Скачивание":"Просмотр","Документ № "+d.Id);
            db.SaveChanges();
        }
    }else{
        var m=db.Messages.Find(key);
        if(m==null||m.PathKey=="")return Results.NotFound();
        var n=int.Parse(m.Room[1..]);
        if(!(m.Room.StartsWith('r')?db.Requests.Any(r=>r.Id==n&&(r.Customer==id||r.Executor==id)):db.Tickets.Any(t=>t.Id==n&&(t.Owner==id||id=="support"))))return Results.NotFound();
        name=m.Name;path=m.PathKey;
    }
    if(!File.Exists(FilePath(path)))return Results.NotFound("Файл недоступен. Обратитесь в техподдержку.");
    var mime=Path.GetExtension(name).ToLowerInvariant() switch{
        ".jpg" or ".jpeg"=>"image/jpeg",".png"=>"image/png",".gif"=>"image/gif",".webp"=>"image/webp",".mp4"=>"video/mp4",".webm"=>"video/webm",".txt"=>"text/plain; charset=utf-8",".pdf"=>"application/pdf",_=>"application/octet-stream"};
    ctx.Response.Headers["X-Content-Type-Options"]="nosniff";
    ctx.Response.Headers.CacheControl="private, no-store";
    return Results.File(Path.GetFullPath(FilePath(path)),mime,download==true||mime=="application/octet-stream"?name:null,enableRangeProcessing:true);
});
app.Run();

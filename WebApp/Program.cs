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
    .Select(t=>t?.Trim()??"").Except(["","Договор","АВР"],StringComparer.OrdinalIgnoreCase)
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
        foreach(var entry in entries)
            if(!db.Profiles.Any(p=>p.Id==entry.Id||p.Tax==entry.Tax))db.Profiles.Add(entry);
        db.SaveChanges();
        db.Database.ExecuteSqlRaw("CREATE UNIQUE INDEX IF NOT EXISTS IX_Profiles_Tax ON Profiles(Tax)");
        foreach(var c in db.Profiles) cards[c.Id]=c;
    }
}
Seed(new Customers(),
    new("c1","Заказчик","Алия Садыкова","900101400001","","Алматы · KZ-DEMO-01"),
    new("c2","Заказчик","ТОО Орбита","230100000002","Директор Д. Ким","Астана · KZ-DEMO-02"));
Seed(new Executors(),
    new("e1","Исполнитель","ТОО Эксперт","220100000003","Представитель А. Омаров","Алматы · KZ-DEMO-03"),
    new("e2","Исполнитель","Илья Волков","890202300004","","Астана · KZ-DEMO-04"));
var passwords=new PasswordHasher<string>();
using(var db=new Registry()){
    db.Database.EnsureCreated();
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
string FilePath(string key)=>Path.Combine("uploads",key);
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
        var requests=db.Requests.Where(r=>r.Customer==id||r.Executor==id).OrderByDescending(r=>r.Id).ToList();
        var tickets=db.Tickets.Where(t=>support||t.Owner==id).OrderByDescending(t=>t.Id).ToList();
        var ids=requests.Select(r=>r.Id).ToArray();
        var rooms=ids.Select(i=>"r"+i).Concat(tickets.Select(t=>"t"+t.Id)).ToArray();
        var docs=db.Documents.Where(d=>ids.Contains(d.RequestId)).ToList();
        var docIds=docs.Select(d=>d.Id).ToArray();
        var metadata=db.DocumentMetadata.Where(m=>docIds.Contains(m.DocumentId)).ToDictionary(m=>m.DocumentId);
        var audit=support?db.Audit.OrderByDescending(a=>a.Id).Take(100).ToArray():Array.Empty<AuditEvent>();
        return Results.Ok(new{id,profiles,types,requests,tickets,audit,
            cards=cards.Values.Where(c=>c.Id==id||requests.Any(r=>r.Customer==c.Id||r.Executor==c.Id)||tickets.Any(t=>t.Owner==c.Id)),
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
        if(!Regex.IsMatch(tax,@"\A[0-9]{12}\z"))return Error("ИИН или БИН должен содержать 12 цифр");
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
        if(op=="create" && cards.GetValueOrDefault(id)?.Role=="Заказчик"){
            if(cards.GetValueOrDefault(Get("executor"))?.Role!="Исполнитель" || new[]{"title","stage","expertise"}.Any(k=>Get(k)==""))return Error("Заполните все поля");
            r=new Request{Customer=id,Executor=Get("executor"),Title=Get("title"),Stage=Get("stage"),Expertise=Get("expertise")};
            db.Add(r);db.SaveChanges();
            r.Number=$"KVE-{r.Created.Year}-{r.Id:D5}";
            key=r.Id;
            db.Add(new Transition(0,key,0,id,r.Created));
            db.Record(id,"Подача заявки",r.Number);
        }else if(op=="ticket"&&id!="support"&&Get("subject")!=""){
            t=new Ticket{Owner=id,Subject=Get("subject")};
            db.Add(t);db.SaveChanges();key=t.Id;
            db.Record(id,"Новое обращение",$"№ {key}");
        }else if(op=="resolve"&&id=="support"&&t!=null&&t.Status<2){
            t.Status++;
            db.Record(id,t.Status==1?"Обращение в работе":"Обращение закрыто",$"№ {key}");
        }else if(op=="send"){
            var room=Get("room");
            if(!(room=="r"&&party||room=="t"&&member&&t!.Status<2))return Error("Переписка недоступна или обращение закрыто");
            if(file==null&&Get("body")=="")return Error("Введите сообщение или выберите файл");
            db.Add(new Message(0,room+key,id,Get("body"),name,file==null?"":Store(Read()),DateTime.UtcNow));
        }else if(party&&r!=null){
            var docs=db.Documents.Where(d=>d.RequestId==key).ToList();
            void Add(string kind,string filename,byte[] bytes){
                var version=docs.Where(d=>d.Kind==kind).Select(d=>d.Version).DefaultIfEmpty().Max()+1;
                var document=new Document(0,key,kind,version,filename,Store(bytes),DemoProvider.Hash(bytes));
                db.Add(document);
                db.SaveChanges();
                db.Add(new DocumentInfo(document.Id,id,DateTime.UtcNow,bytes.LongLength,Path.GetExtension(filename).ToLowerInvariant()));
                db.Record(id,file==null?"Формирование документа":"Загрузка документа",$"{r.Number} · {kind} · v{version}");
            }
            if(op=="upload"&&file!=null&&types.Contains(Get("kind"))){
                Add(Get("kind"),name,Read());
            }else if(op=="sign"&&int.TryParse(Get("doc"),out var did)){
                var d=docs.Find(d=>d.Id==did);
                if(d==null||!Valid(d)||Get("hash")!=d.Hash||Get("cert")!=id||db.Signatures.Any(s=>s.DocumentId==did&&s.Actor==id))return Error("Проверьте сертификат, подпись и целостность файла");
                db.Add(provider.Sign(d,cards[id]));
                db.Record(id,"Подпись ЭЦП",$"{r.Number} · {d.Kind} · v{d.Version}");
            }else if(op=="next"){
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
        if(d==null||!db.Requests.Any(r=>r.Id==d.RequestId&&(r.Customer==id||r.Executor==id)))return Results.NotFound();
        if(!Valid(d))return Results.Conflict("Контрольная сумма не совпадает");
        name=d.Name;path=d.PathKey;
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

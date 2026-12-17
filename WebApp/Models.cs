using Microsoft.EntityFrameworkCore;
using System.Security.Cryptography;
using System.Text;

record Card(string Id,string Role,string Name,string Tax,string Representative,string Details)
{
    public string Certificate => Role=="Эксперт" ? Name : $"{(Representative==""?"ИИН":"БИН")} {Tax} · {Name} {Representative}";
}
abstract class DirectoryDb : DbContext
{
    public DbSet<Card> Profiles => Set<Card>();
    protected override void OnConfiguring(DbContextOptionsBuilder b) =>
        b.UseSqlite($"Data Source=data/{GetType().Name}.db");
}
class Customers : DirectoryDb {}
class Executors : DirectoryDb {}
record AuditEvent(int Id,DateTime At,string Actor,string Action,string Target);
class Registry : DbContext
{
    public DbSet<Allocation> Allocations=>Set<Allocation>();
    public DbSet<Finding> Findings=>Set<Finding>();
    public DbSet<ProjectInfo> Projects=>Set<ProjectInfo>();
    public DbSet<Category> Categories=>Set<Category>();
    public DbSet<Seen> Receipts=>Set<Seen>();
    public DbSet<AuditEvent> Audit => Set<AuditEvent>();
    public void Record(string actor,string action,string target) =>
        Audit.Add(new AuditEvent(0,DateTime.UtcNow,actor,action,target));
    protected override void OnConfiguring(DbContextOptionsBuilder b) => b.UseSqlite("Data Source=data/registry.db");
    public DbSet<Operator> Operators => Set<Operator>();
    public DbSet<Request> Requests => Set<Request>();
    public DbSet<Transition> History => Set<Transition>();
    public DbSet<Document> Documents => Set<Document>();
    public DbSet<DocumentInfo> DocumentMetadata => Set<DocumentInfo>();
    public DbSet<Signature> Signatures => Set<Signature>();
    public DbSet<Ticket> Tickets => Set<Ticket>();
    public DbSet<Message> Messages => Set<Message>();
    protected override void OnModelCreating(ModelBuilder b)
    {
        b.Entity<Allocation>().HasOne<Request>().WithMany().HasForeignKey(x=>x.RequestId);
        b.Entity<Finding>().HasOne<Allocation>().WithMany().HasForeignKey(x=>x.AllocationId);
        b.Entity<Finding>().HasOne<Document>().WithMany().HasForeignKey(x=>x.DocumentId);
        b.Entity<Finding>().HasOne<Finding>().WithMany().HasForeignKey(x=>x.Parent);
        b.Entity<ProjectInfo>().HasOne<Request>().WithMany().HasForeignKey(x=>x.RequestId);
        b.Entity<Category>().HasOne<Ticket>().WithMany().HasForeignKey(x=>x.TicketId);
        b.Entity<Seen>().HasIndex(x=>new{x.Actor,x.Room}).IsUnique();
        b.Entity<Document>().HasOne<Request>().WithMany().HasForeignKey(x=>x.RequestId);
        b.Entity<Signature>().HasOne<Document>().WithMany().HasForeignKey(x=>x.DocumentId);
        b.Entity<DocumentInfo>().HasOne<Document>().WithMany().HasForeignKey(x=>x.DocumentId);
        b.Entity<Transition>().HasOne<Request>().WithMany().HasForeignKey(x=>x.RequestId);
        b.Entity<Request>().HasIndex(x=>x.Number).IsUnique();
        b.Entity<Document>().HasIndex(x=>new{x.RequestId,x.Kind,x.Version}).IsUnique();
        b.Entity<Signature>().HasIndex(x=>new{x.DocumentId,x.Actor}).IsUnique();
    }
}
record Operator(string Id,string PasswordHash);
class Request
{
    public int Id {get;set;}
    public string? Number {get;set;}
    public required string Customer {get;set;}
    public required string Executor {get;set;}
    public required string Title {get;set;}
    public required string Stage {get;set;}
    public required string Expertise {get;set;}
    public DateTime Created {get;set;}=DateTime.UtcNow;
    public int Status {get;set;}
}
record Transition(int Id,int RequestId,int Status,string Actor,DateTime At);
record Document(int Id,int RequestId,string Kind,int Version,string Name,string PathKey,string Hash);
record DocumentInfo([property:System.ComponentModel.DataAnnotations.Key] int DocumentId,
    string Author,DateTime UploadedAt,long Size,string Format);
record Signature(int Id,int DocumentId,string Actor,string Certificate,DateTime At,string FileHash,string Digest,string Provider);
class Ticket
{
    public int Id {get;set;}
    public required string Owner {get;set;}
    public required string Subject {get;set;}
    public int Status {get;set;}
}
record Message(int Id,string Room,string Actor,string Body,string Name,string PathKey,DateTime At);

interface ISigningProvider
{
    Signature Sign(Document document,Card card);
}
// Для NCALayer заменить выбор демо-карточки проверкой подписанного challenge,
// а здесь проверять CMS, цепочку НУЦ и полномочия подписанта на сервере.
class DemoProvider : ISigningProvider
{
    public static string Hash(byte[] bytes)=>Convert.ToHexString(SHA256.HashData(bytes));
    public Signature Sign(Document d,Card c)
    {
        var at=DateTime.UtcNow;
        var digest=Hash(Encoding.UTF8.GetBytes($"{d.Id}|{d.Hash}|{c.Id}|{c.Certificate}|{at:O}"));
        return new(0,d.Id,c.Id,c.Certificate,at,d.Hash,digest,"DEMO SHA-256");
    }
}

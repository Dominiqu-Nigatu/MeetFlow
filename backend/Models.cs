using Microsoft.EntityFrameworkCore;

namespace MeetFlow.Api;
//3 main entitites, user meeting and actionitem
public class User
{
    public int Id { get; set; }
    public string Email { get; set; } = "";
    public string Name { get; set; } = "";
    public string PasswordHash { get; set; } = "";
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? DeletedAt { get; set; }
}

public class Meeting
{
    public int Id { get; set; }
    public int UserId { get; set; }
    public string Title { get; set; } = "";
    public DateOnly MeetingDate { get; set; }
    public string Transcript { get; set; } = "";
    public string Summary { get; set; } = "";
    public string DecisionsJson { get; set; } = "[]";
    public string AnalysisStatus { get; set; } = "pending";
    public string? AnalysisError { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public List<ActionItem> Actions { get; set; } = new();
}

public class ActionItem
{
    public int Id { get; set; }
    public int MeetingId { get; set; }
    public int UserId { get; set; }
    public string Description { get; set; } = "";
    public string? Owner { get; set; }
    public DateOnly? DueDate { get; set; }
    public string Status { get; set; } = "todo"; 
    public string? SourceQuote { get; set; }
}

//connects the app to the db tables
//also deletes all user data when a user is deleted, including meetings and action items
public class AppDb(DbContextOptions<AppDb> o) : DbContext(o)
{
    public DbSet<User> Users => Set<User>();
    public DbSet<Meeting> Meetings => Set<Meeting>();
    public DbSet<ActionItem> ActionItems => Set<ActionItem>();

    protected override void OnModelCreating(ModelBuilder b)
    {
        b.Entity<User>().HasIndex(u => u.Email).IsUnique();
        b.Entity<Meeting>().HasMany(m => m.Actions).WithOne().HasForeignKey(a => a.MeetingId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}

public record RegisterReq(string? Email, string? Name, string? Password);
public record LoginReq(string? Email, string? Password);
public record DeleteAccountReq(string? Password);
public record MeetingReq(string? Title, string? Date, string? Transcript);
public record MeetingUpdateReq(string? Title, string? Date, string? Summary, List<string>? Decisions);
public record ActionReq(string? Description, string? Owner, string? DueDate, string? Status);

public static class Mapper
{
    public static object ToDto(this ActionItem a, string? meetingTitle = null) => new
    {
        a.Id, a.MeetingId, meetingTitle, a.Description, a.Owner, a.DueDate, a.Status,
        completed = a.Status == "done", a.SourceQuote
    };

    public static object ToListDto(this Meeting m) => new
    {
        m.Id, m.Title, m.MeetingDate, m.AnalysisStatus, m.CreatedAt,
        actionCount = m.Actions.Count, openActionCount = m.Actions.Count(a => a.Status != "done")
    };

    public static object ToDetailDto(this Meeting m) => new
    {
        m.Id, m.Title, m.MeetingDate, m.Transcript, m.Summary,
        decisions = System.Text.Json.JsonSerializer.Deserialize<List<string>>(m.DecisionsJson),
        m.AnalysisStatus, m.AnalysisError, m.CreatedAt,
        actions = m.Actions.OrderBy(a => a.Id).Select(a => a.ToDto(m.Title))
    };
}

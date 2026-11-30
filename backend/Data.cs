using Microsoft.EntityFrameworkCore;

namespace FixItNow;

public sealed class User
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public string Email { get; set; } = "";
    public string Hash { get; set; } = "";
    public string Role { get; set; } = "User";
    public int TokenVersion { get; set; }
    public bool Disabled { get; set; }
}
public sealed class DeviceCategory { public int Id { get; set; } public string Name { get; set; } = ""; }
public sealed class FaultCategory { public int Id { get; set; } public string Name { get; set; } = ""; }
public sealed class Device
{
    public int Id { get; set; }
    public int UserId { get; set; }
    public int DeviceCategoryId { get; set; }
    public string Name { get; set; } = "";
    public string Brand { get; set; } = "";
    public string Model { get; set; } = "";
    public DateOnly? Purchased { get; set; }
    public DateOnly? Warranty { get; set; }
}
public sealed class FaultScenario
{
    public int Id { get; set; }
    public int DeviceCategoryId { get; set; }
    public int FaultCategoryId { get; set; }
    public string Title { get; set; } = "";
    public string Explanation { get; set; } = "";
    public string Risk { get; set; } = "low";
    public List<FaultSymptom> Symptoms { get; set; } = [];
    public List<DecisionTreeNode> Questions { get; set; } = [];
    public RepairGuide? Guide { get; set; }
}
public sealed class FaultSymptom
{
    public int Id { get; set; }
    public int FaultScenarioId { get; set; }
    public string Text { get; set; } = "";
}
public sealed class DecisionTreeNode
{
    public int Id { get; set; }
    public int FaultScenarioId { get; set; }
    public string Question { get; set; } = "";
    public int? ParentId { get; set; }
    public bool? WhenYes { get; set; }
    public bool SupportsOnYes { get; set; }
}
public sealed class DiagnosisSession
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public int? UserId { get; set; }
    public string GuestHash { get; set; } = "";
    public int? DeviceId { get; set; }
    public int? DeviceCategoryId { get; set; }
    public string Brand { get; set; } = "";
    public string Model { get; set; } = "";
    public string Text { get; set; } = "";
    public DateTime Created { get; set; } = DateTime.UtcNow;
    public int Stage { get; set; }
    public int Revision { get; set; }
    public string State { get; set; } = "queued";
    public string Outcome { get; set; } = "active";
    public string Mode { get; set; } = "rules";
    public string Summary { get; set; } = "";
    public int? SuggestedQuestionId { get; set; }
    public List<DiagnosisAnswer> Answers { get; set; } = [];
    public List<DiagnosisResult> Results { get; set; } = [];
    public List<UploadedImage> Images { get; set; } = [];
}
public sealed class DiagnosisAnswer
{
    public int Id { get; set; }
    public Guid DiagnosisSessionId { get; set; }
    public int DecisionTreeNodeId { get; set; }
    public DecisionTreeNode Node { get; set; } = null!;
    public bool Yes { get; set; }
}
public sealed class DiagnosisResult
{
    public int Id { get; set; }
    public Guid DiagnosisSessionId { get; set; }
    public int FaultScenarioId { get; set; }
    public FaultScenario Scenario { get; set; } = null!;
    public int Fit { get; set; }
}
public sealed class RepairGuide
{
    public int Id { get; set; }
    public int FaultScenarioId { get; set; }
    public FaultScenario Scenario { get; set; } = null!;
    public string Title { get; set; } = "";
    public string Tools { get; set; } = "";
    public int Minutes { get; set; }
    public List<RepairStep> Steps { get; set; } = [];
}
public sealed class RepairStep { public int Id { get; set; } public int RepairGuideId { get; set; } public int Order { get; set; } public string Text { get; set; } = ""; }
public sealed class GuideReview { public int Id { get; set; } public int UserId { get; set; } public int RepairGuideId { get; set; } public int Stars { get; set; } public bool Saved { get; set; } }
public sealed class UploadedImage
{
    public int Id { get; set; }
    public Guid DiagnosisSessionId { get; set; }
    public string FileName { get; set; } = "";
    public string Hash { get; set; } = "";
    public long Bytes { get; set; }
    public string Annotation { get; set; } = "";
}
public sealed class MaintenanceRecord
{
    public int Id { get; set; }
    public int DeviceId { get; set; }
    public Device Device { get; set; } = null!;
    public string Name { get; set; } = "";
    public DateOnly Due { get; set; }
    public int IntervalDays { get; set; }
    public bool Notified { get; set; }
    public DateOnly? Completed { get; set; }
}
public sealed class CommunityPost
{
    public int Id { get; set; }
    public int UserId { get; set; }
    public User User { get; set; } = null!;
    public string Title { get; set; } = "";
    public string Text { get; set; } = "";
    public bool Solved { get; set; }
    public string State { get; set; } = "pending";
    public DateTime Created { get; set; } = DateTime.UtcNow;
}
public sealed class Comment
{
    public int Id { get; set; }
    public int CommunityPostId { get; set; }
    public CommunityPost Post { get; set; } = null!;
    public int UserId { get; set; }
    public User User { get; set; } = null!;
    public string Text { get; set; } = "";
    public string State { get; set; } = "pending";
}
public sealed class CommentLike { public int UserId { get; set; } public int CommentId { get; set; } }
public sealed class CommunityReport
{
    public int Id { get; set; }
    public int UserId { get; set; }
    public int? CommunityPostId { get; set; }
    public int? CommentId { get; set; }
    public string Reason { get; set; } = "";
    public bool Reviewed { get; set; }
}
public sealed class Notification
{
    public int Id { get; set; }
    public int UserId { get; set; }
    public string Text { get; set; } = "";
    public string Link { get; set; } = "";
    public bool Seen { get; set; }
    public DateTime Created { get; set; } = DateTime.UtcNow;
}
public sealed class BackgroundJob
{
    public int Id { get; set; }
    public Guid DiagnosisSessionId { get; set; }
    public int Revision { get; set; }
    public string State { get; set; } = "queued";
    public long DurationMs { get; set; }
    public long ModelMs { get; set; }
}
public sealed class AuditLog
{
    public int Id { get; set; }
    public int UserId { get; set; }
    public string Action { get; set; } = "";
    public DateTime Created { get; set; } = DateTime.UtcNow;
}
public sealed class FixDb(DbContextOptions<FixDb> options) : DbContext(options)
{
    public DbSet<User> Users => Set<User>();
    public DbSet<Device> Devices => Set<Device>();
    public DbSet<DeviceCategory> DeviceCategories => Set<DeviceCategory>();
    public DbSet<FaultCategory> FaultCategories => Set<FaultCategory>();
    public DbSet<FaultScenario> FaultScenarios => Set<FaultScenario>();
    public DbSet<FaultSymptom> FaultSymptoms => Set<FaultSymptom>();
    public DbSet<DecisionTreeNode> DecisionTreeNodes => Set<DecisionTreeNode>();
    public DbSet<DiagnosisSession> DiagnosisSessions => Set<DiagnosisSession>();
    public DbSet<DiagnosisAnswer> DiagnosisAnswers => Set<DiagnosisAnswer>();
    public DbSet<DiagnosisResult> DiagnosisResults => Set<DiagnosisResult>();
    public DbSet<RepairGuide> RepairGuides => Set<RepairGuide>();
    public DbSet<RepairStep> RepairSteps => Set<RepairStep>();
    public DbSet<GuideReview> GuideReviews => Set<GuideReview>();
    public DbSet<UploadedImage> UploadedImages => Set<UploadedImage>();
    public DbSet<MaintenanceRecord> MaintenanceRecords => Set<MaintenanceRecord>();
    public DbSet<CommunityPost> CommunityPosts => Set<CommunityPost>();
    public DbSet<Comment> Comments => Set<Comment>();
    public DbSet<CommentLike> CommentLikes => Set<CommentLike>();
    public DbSet<CommunityReport> CommunityReports => Set<CommunityReport>();
    public DbSet<Notification> Notifications => Set<Notification>();
    public DbSet<BackgroundJob> BackgroundJobs => Set<BackgroundJob>();
    public DbSet<AuditLog> AuditLogs => Set<AuditLog>();

    protected override void OnModelCreating(ModelBuilder m)
    {
        m.Entity<User>().HasIndex(x => x.Email).IsUnique();
        m.Entity<DeviceCategory>().HasIndex(x => x.Name).IsUnique();
        m.Entity<FaultCategory>().HasIndex(x => x.Name).IsUnique();
        m.Entity<Device>().HasOne<User>().WithMany().HasForeignKey(x => x.UserId);
        m.Entity<Device>().HasOne<DeviceCategory>().WithMany().HasForeignKey(x => x.DeviceCategoryId);
        m.Entity<FaultScenario>().HasOne<DeviceCategory>().WithMany().HasForeignKey(x => x.DeviceCategoryId);
        m.Entity<FaultScenario>().HasOne<FaultCategory>().WithMany().HasForeignKey(x => x.FaultCategoryId);
        m.Entity<DecisionTreeNode>().HasOne<DecisionTreeNode>().WithMany().HasForeignKey(x => x.ParentId).OnDelete(DeleteBehavior.Restrict);
        m.Entity<DiagnosisSession>().HasOne<Device>().WithMany().HasForeignKey(x => x.DeviceId).OnDelete(DeleteBehavior.SetNull);
        m.Entity<DiagnosisSession>().HasOne<User>().WithMany().HasForeignKey(x => x.UserId);
        m.Entity<DiagnosisSession>().HasOne<DeviceCategory>().WithMany().HasForeignKey(x => x.DeviceCategoryId);
        m.Entity<DiagnosisSession>().HasIndex(x => new { x.UserId, x.Created });
        m.Entity<DiagnosisAnswer>().HasIndex(x => new { x.DiagnosisSessionId, x.DecisionTreeNodeId }).IsUnique();
        m.Entity<BackgroundJob>().HasOne<DiagnosisSession>().WithMany().HasForeignKey(x => x.DiagnosisSessionId);
        m.Entity<BackgroundJob>().HasIndex(x => new { x.DiagnosisSessionId, x.Revision }).IsUnique();
        m.Entity<BackgroundJob>().HasIndex(x => x.State);
        m.Entity<GuideReview>().HasOne<User>().WithMany().HasForeignKey(x => x.UserId);
        m.Entity<GuideReview>().HasOne<RepairGuide>().WithMany().HasForeignKey(x => x.RepairGuideId);
        m.Entity<GuideReview>().HasIndex(x => new { x.UserId, x.RepairGuideId }).IsUnique();
        m.Entity<CommentLike>().HasKey(x => new { x.UserId, x.CommentId });
        m.Entity<CommentLike>().HasOne<User>().WithMany().HasForeignKey(x => x.UserId);
        m.Entity<CommentLike>().HasOne<Comment>().WithMany().HasForeignKey(x => x.CommentId);
        m.Entity<CommunityReport>().HasOne<User>().WithMany().HasForeignKey(x => x.UserId);
        m.Entity<CommunityReport>().HasOne<Comment>().WithMany().HasForeignKey(x => x.CommentId);
        m.Entity<CommunityReport>().HasOne<CommunityPost>().WithMany().HasForeignKey(x => x.CommunityPostId);
        m.Entity<Notification>().HasOne<User>().WithMany().HasForeignKey(x => x.UserId);
        m.Entity<Notification>().HasIndex(x => new { x.UserId, x.Seen });
        m.Entity<AuditLog>().HasOne<User>().WithMany().HasForeignKey(x => x.UserId);
        m.Entity<MaintenanceRecord>().HasIndex(x => new { x.Notified, x.Due });
    }
}
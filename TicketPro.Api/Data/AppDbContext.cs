using System.Text.Json;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore;
using TicketPro.Api.Models;

namespace TicketPro.Api.Data;

public class AppDbContext : DbContext
{
    public AppDbContext(DbContextOptions<AppDbContext> options)
        : base(options)
    {
    }

    public DbSet<Ticket> Tickets => Set<Ticket>();
    public DbSet<PlatformStateRecord> PlatformStates => Set<PlatformStateRecord>();
    public DbSet<CityEvent> Events => Set<CityEvent>();
    public DbSet<ParticipantRegistration> Registrations => Set<ParticipantRegistration>();
    public DbSet<UserAccount> Users => Set<UserAccount>();
    public DbSet<UserNotification> Notifications => Set<UserNotification>();
    public DbSet<Venue> Venues => Set<Venue>();
    public DbSet<VenueProposal> VenueProposals => Set<VenueProposal>();
    public DbSet<EventComment> Comments => Set<EventComment>();
    public DbSet<EventReview> Reviews => Set<EventReview>();
    public DbSet<ContentReport> Reports => Set<ContentReport>();
    public DbSet<AuditLogEntry> AuditLogEntries => Set<AuditLogEntry>();
    public DbSet<UserNotificationSettingsRecord> NotificationSettings => Set<UserNotificationSettingsRecord>();
    public DbSet<UserFavoriteEvent> FavoriteEvents => Set<UserFavoriteEvent>();
    public DbSet<UserCategorySubscription> CategorySubscriptions => Set<UserCategorySubscription>();
    public DbSet<DirectoryEntry> DirectoryEntries => Set<DirectoryEntry>();
    public DbSet<SystemSettingsRecord> SystemSettings => Set<SystemSettingsRecord>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        var stringListConverter = CreateJsonConverter<List<string>>();
        var stringListComparer = CreateJsonComparer<List<string>>();
        var sessionListConverter = CreateJsonConverter<List<EventSession>>();
        var sessionListComparer = CreateJsonComparer<List<EventSession>>();
        var assetListConverter = CreateJsonConverter<List<EventAsset>>();
        var assetListComparer = CreateJsonComparer<List<EventAsset>>();
        var answerListConverter = CreateJsonConverter<List<RegistrationAnswer>>();
        var answerListComparer = CreateJsonComparer<List<RegistrationAnswer>>();

        modelBuilder.Entity<PlatformStateRecord>(entity =>
        {
            entity.ToTable("PlatformStates");
            entity.Property(x => x.PayloadJson).HasColumnType("text");
        });

        modelBuilder.Entity<CityEvent>(entity =>
        {
            entity.ToTable("Events");
            entity.Property(x => x.Tags).HasConversion(stringListConverter).Metadata.SetValueComparer(stringListComparer);
            entity.Property(x => x.GalleryImageUrls).HasConversion(stringListConverter).Metadata.SetValueComparer(stringListComparer);
            entity.Property(x => x.Sessions).HasConversion(sessionListConverter).Metadata.SetValueComparer(sessionListComparer);
            entity.Property(x => x.Assets).HasConversion(assetListConverter).Metadata.SetValueComparer(assetListComparer);
            entity.Property(x => x.Format).HasConversion<string>();
            entity.Property(x => x.Status).HasConversion<string>();
        });

        modelBuilder.Entity<ParticipantRegistration>(entity =>
        {
            entity.ToTable("Registrations");
            entity.Property(x => x.Answers).HasConversion(answerListConverter).Metadata.SetValueComparer(answerListComparer);
            entity.Property(x => x.Status).HasConversion<string>();
        });

        modelBuilder.Entity<UserAccount>(entity =>
        {
            entity.ToTable("Users");
            entity.HasIndex(x => x.Email).IsUnique();
            entity.Property(x => x.Role).HasConversion<string>();
        });

        modelBuilder.Entity<UserNotification>(entity =>
        {
            entity.ToTable("Notifications");
            entity.Property(x => x.Channel).HasConversion<string>();
        });

        modelBuilder.Entity<Venue>(entity => entity.ToTable("Venues"));
        modelBuilder.Entity<VenueProposal>(entity =>
        {
            entity.ToTable("VenueProposals");
            entity.Property(x => x.Status).HasConversion<string>();
        });
        modelBuilder.Entity<EventComment>(entity => entity.ToTable("Comments"));
        modelBuilder.Entity<EventReview>(entity => entity.ToTable("Reviews"));
        modelBuilder.Entity<ContentReport>(entity =>
        {
            entity.ToTable("Reports");
            entity.Property(x => x.Status).HasConversion<string>();
        });
        modelBuilder.Entity<AuditLogEntry>(entity =>
        {
            entity.ToTable("AuditLogEntries");
            entity.Property(x => x.ActorRole).HasConversion<string>();
        });
        modelBuilder.Entity<UserNotificationSettingsRecord>(entity =>
        {
            entity.ToTable("NotificationSettings");
            entity.HasKey(x => x.Email);
        });
        modelBuilder.Entity<UserFavoriteEvent>(entity =>
        {
            entity.ToTable("FavoriteEvents");
            entity.HasKey(x => new { x.UserEmail, x.EventId });
        });
        modelBuilder.Entity<UserCategorySubscription>(entity =>
        {
            entity.ToTable("CategorySubscriptions");
            entity.HasKey(x => new { x.UserEmail, x.Category });
        });
        modelBuilder.Entity<DirectoryEntry>(entity =>
        {
            entity.ToTable("DirectoryEntries");
            entity.HasKey(x => new { x.Type, x.Value });
        });
        modelBuilder.Entity<SystemSettingsRecord>(entity =>
        {
            entity.ToTable("SystemSettings");
            entity.HasKey(x => x.Id);
        });
    }

    private static Microsoft.EntityFrameworkCore.Storage.ValueConversion.ValueConverter<TValue, string> CreateJsonConverter<TValue>()
        where TValue : class, new()
    {
        return new(
            value => JsonSerializer.Serialize(value ?? new TValue(), (JsonSerializerOptions?)null),
            value => string.IsNullOrWhiteSpace(value)
                ? new TValue()
                : JsonSerializer.Deserialize<TValue>(value, (JsonSerializerOptions?)null) ?? new TValue());
    }

    private static ValueComparer<TValue> CreateJsonComparer<TValue>()
        where TValue : class, new()
    {
        return new(
            (left, right) => JsonSerializer.Serialize(left ?? new TValue(), (JsonSerializerOptions?)null) == JsonSerializer.Serialize(right ?? new TValue(), (JsonSerializerOptions?)null),
            value => JsonSerializer.Serialize(value ?? new TValue(), (JsonSerializerOptions?)null).GetHashCode(),
            value => JsonSerializer.Deserialize<TValue>(
                         JsonSerializer.Serialize(value ?? new TValue(), (JsonSerializerOptions?)null),
                         (JsonSerializerOptions?)null)
                     ?? new TValue());
    }
}

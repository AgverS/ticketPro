using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using TicketPro.Api.Authorization;
using TicketPro.Api.Data;
using TicketPro.Api.Models;

namespace TicketPro.Api.Services;

public sealed class CityEventsService
{
    private const int PlatformStateId = 1;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = false,
        Converters = { new JsonStringEnumConverter() }
    };

    private readonly object _lock = new();
    private readonly IDbContextFactory<AppDbContext> _dbContextFactory;
    private readonly LocalFileStorageService _fileStorageService;
    private readonly ILogger<CityEventsService> _logger;

    private readonly List<CityEvent> _events = [];
    private readonly List<ParticipantRegistration> _registrations = [];
    private readonly List<UserAccount> _users = [];
    private readonly Dictionary<string, UserNotificationSettings> _notificationSettingsByEmail = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<UserNotification> _notifications = [];
    private readonly Dictionary<string, HashSet<int>> _favoritesByUser = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, HashSet<string>> _subscriptionsByUser = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<Venue> _venues = [];
    private readonly List<VenueProposal> _venueProposals = [];
    private readonly List<EventComment> _comments = [];
    private readonly List<EventReview> _reviews = [];
    private readonly List<ContentReport> _reports = [];
    private readonly List<AuditLogEntry> _auditLog = [];

    private readonly HashSet<string> _categories = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _districts = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _tags = new(StringComparer.OrdinalIgnoreCase);

    private SystemSettingsModel _systemSettings = new();

    private int _nextEventId;
    private int _nextRegistrationId = 1;
    private int _nextVenueId;
    private int _nextVenueProposalId = 1;
    private int _nextCommentId = 1;
    private int _nextReviewId = 1;
    private int _nextReportId = 1;
    private int _nextNotificationId = 1;
    private int _nextAuditId = 1;
    private int _nextUserId;
    private bool _suspendPersistence;
    private bool _databaseAvailable = true;

    public CityEventsService(
        IDbContextFactory<AppDbContext> dbContextFactory,
        LocalFileStorageService fileStorageService,
        ILogger<CityEventsService> logger)
    {
        _dbContextFactory = dbContextFactory;
        _fileStorageService = fileStorageService;
        _logger = logger;
        LoadState();
    }

    private void LoadState()
    {
        lock (_lock)
        {
            try
            {
                using var dbContext = _dbContextFactory.CreateDbContext();
                _suspendPersistence = true;
                var seededFromScratch = false;

                try
                {
                    if (TryRestoreNormalizedStateUnsafe(dbContext))
                    {
                        return;
                    }

                    var record = dbContext.PlatformStates
                        .AsNoTracking()
                        .SingleOrDefault(x => x.Id == PlatformStateId);

                    if (record is not null && !string.IsNullOrWhiteSpace(record.PayloadJson))
                    {
                        var snapshot = JsonSerializer.Deserialize<PlatformStateSnapshot>(record.PayloadJson, JsonOptions);
                        if (snapshot is not null)
                        {
                            RestoreStateUnsafe(snapshot);
                            PersistNormalizedStateUnsafe(dbContext);
                            dbContext.SaveChanges();
                            return;
                        }
                    }

                    SeedStateUnsafe();
                    PersistNormalizedStateUnsafe(dbContext);
                    dbContext.SaveChanges();
                    seededFromScratch = true;
                }
                finally
                {
                    _suspendPersistence = false;
                }

                if (seededFromScratch)
                {
                    AddAudit("system@citypulse.local", AppRole.Admin, "SeedData", "System", 0, "Инициализированы демо-данные платформы.");
                }
            }
            catch (Exception exception)
            {
                _databaseAvailable = false;
                _suspendPersistence = true;
                SeedStateUnsafe();
                _suspendPersistence = false;
                _logger.LogWarning(exception, "Platform state storage is unavailable. Falling back to in-memory state.");
            }
        }
    }

    private bool TryRestoreNormalizedStateUnsafe(AppDbContext dbContext)
    {
        var hasNormalizedData =
            dbContext.Users.AsNoTracking().Any() ||
            dbContext.Events.AsNoTracking().Any() ||
            dbContext.Venues.AsNoTracking().Any();

        if (!hasNormalizedData)
        {
            return false;
        }

        _events.Clear();
        _events.AddRange(dbContext.Events.AsNoTracking().OrderBy(x => x.Id).ToList());

        _registrations.Clear();
        _registrations.AddRange(dbContext.Registrations.AsNoTracking().OrderBy(x => x.Id).ToList());

        _users.Clear();
        _users.AddRange(dbContext.Users.AsNoTracking().OrderBy(x => x.Id).ToList());

        _notificationSettingsByEmail.Clear();
        foreach (var item in dbContext.NotificationSettings.AsNoTracking())
        {
            _notificationSettingsByEmail[NormalizeEmail(item.Email)] = new UserNotificationSettings
            {
                EmailEnabled = item.EmailEnabled,
                PushEnabled = item.PushEnabled,
                TelegramEnabled = item.TelegramEnabled,
                InAppEnabled = item.InAppEnabled,
                ReminderHoursBefore = item.ReminderHoursBefore,
                TelegramHandle = item.TelegramHandle
            };
        }

        _notifications.Clear();
        _notifications.AddRange(dbContext.Notifications.AsNoTracking().OrderBy(x => x.Id).ToList());

        _favoritesByUser.Clear();
        foreach (var group in dbContext.FavoriteEvents.AsNoTracking().ToList().GroupBy(x => NormalizeEmail(x.UserEmail)))
        {
            _favoritesByUser[group.Key] = group.Select(x => x.EventId).ToHashSet();
        }

        _subscriptionsByUser.Clear();
        foreach (var group in dbContext.CategorySubscriptions.AsNoTracking().ToList().GroupBy(x => NormalizeEmail(x.UserEmail)))
        {
            _subscriptionsByUser[group.Key] = group.Select(x => x.Category).ToHashSet(StringComparer.OrdinalIgnoreCase);
        }

        _venues.Clear();
        _venues.AddRange(dbContext.Venues.AsNoTracking().OrderBy(x => x.Id).ToList());

        _venueProposals.Clear();
        _venueProposals.AddRange(dbContext.VenueProposals.AsNoTracking().OrderBy(x => x.Id).ToList());

        _comments.Clear();
        _comments.AddRange(dbContext.Comments.AsNoTracking().OrderBy(x => x.Id).ToList());

        _reviews.Clear();
        _reviews.AddRange(dbContext.Reviews.AsNoTracking().OrderBy(x => x.Id).ToList());

        _reports.Clear();
        _reports.AddRange(dbContext.Reports.AsNoTracking().OrderBy(x => x.Id).ToList());

        _auditLog.Clear();
        _auditLog.AddRange(dbContext.AuditLogEntries.AsNoTracking().OrderBy(x => x.Id).ToList());

        _categories.Clear();
        _districts.Clear();
        _tags.Clear();
        foreach (var entry in dbContext.DirectoryEntries.AsNoTracking())
        {
            switch (entry.Type)
            {
                case "category":
                    _categories.Add(entry.Value);
                    break;
                case "district":
                    _districts.Add(entry.Value);
                    break;
                case "tag":
                    _tags.Add(entry.Value);
                    break;
            }
        }

        var settingsRecord = dbContext.SystemSettings.AsNoTracking().SingleOrDefault(x => x.Id == PlatformStateId);
        _systemSettings = settingsRecord is null
            ? new SystemSettingsModel()
            : new SystemSettingsModel
            {
                MaxFileUploadMb = settingsRecord.MaxFileUploadMb,
                AntiSpamMaxCommentsPerHour = settingsRecord.AntiSpamMaxCommentsPerHour,
                AllowScheduledPublishing = settingsRecord.AllowScheduledPublishing,
                EventApprovedTemplate = settingsRecord.EventApprovedTemplate,
                EventRejectedTemplate = settingsRecord.EventRejectedTemplate,
                EventRescheduledTemplate = settingsRecord.EventRescheduledTemplate,
                EventCancelledTemplate = settingsRecord.EventCancelledTemplate
            };

        IndexDirectories();
        EnsureNotificationSettingsUnsafe();
        EnsureEventAssetsUnsafe();

        _nextEventId = NextId(_events.Select(x => x.Id));
        _nextRegistrationId = NextId(_registrations.Select(x => x.Id));
        _nextVenueId = NextId(_venues.Select(x => x.Id));
        _nextVenueProposalId = NextId(_venueProposals.Select(x => x.Id));
        _nextCommentId = NextId(_comments.Select(x => x.Id));
        _nextReviewId = NextId(_reviews.Select(x => x.Id));
        _nextReportId = NextId(_reports.Select(x => x.Id));
        _nextNotificationId = NextId(_notifications.Select(x => x.Id));
        _nextAuditId = NextId(_auditLog.Select(x => x.Id));
        _nextUserId = NextId(_users.Select(x => x.Id));
        return true;
    }

    private void RestoreStateUnsafe(PlatformStateSnapshot snapshot)
    {
        _events.Clear();
        _events.AddRange(snapshot.Events);

        _registrations.Clear();
        _registrations.AddRange(snapshot.Registrations);

        _users.Clear();
        _users.AddRange(snapshot.Users);

        _notificationSettingsByEmail.Clear();
        foreach (var pair in snapshot.NotificationSettingsByEmail)
        {
            _notificationSettingsByEmail[NormalizeEmail(pair.Key)] = pair.Value;
        }

        _notifications.Clear();
        _notifications.AddRange(snapshot.Notifications);

        _favoritesByUser.Clear();
        foreach (var pair in snapshot.FavoriteEventIdsByUser)
        {
            _favoritesByUser[NormalizeEmail(pair.Key)] = [.. pair.Value];
        }

        _subscriptionsByUser.Clear();
        foreach (var pair in snapshot.CategorySubscriptionsByUser)
        {
            _subscriptionsByUser[NormalizeEmail(pair.Key)] = new HashSet<string>(pair.Value, StringComparer.OrdinalIgnoreCase);
        }

        _venues.Clear();
        _venues.AddRange(snapshot.Venues);

        _venueProposals.Clear();
        _venueProposals.AddRange(snapshot.VenueProposals);

        _comments.Clear();
        _comments.AddRange(snapshot.Comments);

        _reviews.Clear();
        _reviews.AddRange(snapshot.Reviews);

        _reports.Clear();
        _reports.AddRange(snapshot.Reports);

        _auditLog.Clear();
        _auditLog.AddRange(snapshot.AuditLog);

        _categories.Clear();
        _categories.UnionWith(snapshot.Categories);

        _districts.Clear();
        _districts.UnionWith(snapshot.Districts);

        _tags.Clear();
        _tags.UnionWith(snapshot.Tags);

        _systemSettings = snapshot.SystemSettings ?? new SystemSettingsModel();

        IndexDirectories();
        EnsureNotificationSettingsUnsafe();
        EnsureEventAssetsUnsafe();

        _nextEventId = Math.Max(snapshot.NextEventId, NextId(_events.Select(x => x.Id)));
        _nextRegistrationId = Math.Max(snapshot.NextRegistrationId, NextId(_registrations.Select(x => x.Id)));
        _nextVenueId = Math.Max(snapshot.NextVenueId, NextId(_venues.Select(x => x.Id)));
        _nextVenueProposalId = Math.Max(snapshot.NextVenueProposalId, NextId(_venueProposals.Select(x => x.Id)));
        _nextCommentId = Math.Max(snapshot.NextCommentId, NextId(_comments.Select(x => x.Id)));
        _nextReviewId = Math.Max(snapshot.NextReviewId, NextId(_reviews.Select(x => x.Id)));
        _nextReportId = Math.Max(snapshot.NextReportId, NextId(_reports.Select(x => x.Id)));
        _nextNotificationId = Math.Max(snapshot.NextNotificationId, NextId(_notifications.Select(x => x.Id)));
        _nextAuditId = Math.Max(snapshot.NextAuditId, NextId(_auditLog.Select(x => x.Id)));
        _nextUserId = Math.Max(snapshot.NextUserId, NextId(_users.Select(x => x.Id)));
    }

    private void SeedStateUnsafe()
    {
        _events.Clear();
        _events.AddRange(SeedEvents());

        _registrations.Clear();
        _registrations.AddRange(SeedRegistrations());

        _users.Clear();
        _users.AddRange(SeedUsers());

        _notificationSettingsByEmail.Clear();
        foreach (var pair in SeedNotificationSettings())
        {
            _notificationSettingsByEmail[pair.Key] = pair.Value;
        }

        _notifications.Clear();
        _notifications.AddRange(SeedNotifications());

        _favoritesByUser.Clear();
        foreach (var pair in SeedFavorites())
        {
            _favoritesByUser[pair.Key] = pair.Value;
        }

        _subscriptionsByUser.Clear();
        foreach (var pair in SeedSubscriptions())
        {
            _subscriptionsByUser[pair.Key] = pair.Value;
        }

        _venues.Clear();
        _venues.AddRange(SeedVenues());

        _venueProposals.Clear();
        _comments.Clear();
        _comments.AddRange(SeedComments());

        _reviews.Clear();
        _reviews.AddRange(SeedReviews());

        _reports.Clear();
        SeedReports();

        _auditLog.Clear();
        _categories.Clear();
        _districts.Clear();
        _tags.Clear();
        _systemSettings = new SystemSettingsModel();

        IndexDirectories();
        EnsureNotificationSettingsUnsafe();
        EnsureEventAssetsUnsafe();

        _nextEventId = NextId(_events.Select(x => x.Id));
        _nextRegistrationId = NextId(_registrations.Select(x => x.Id));
        _nextVenueId = NextId(_venues.Select(x => x.Id));
        _nextVenueProposalId = NextId(_venueProposals.Select(x => x.Id));
        _nextCommentId = NextId(_comments.Select(x => x.Id));
        _nextReviewId = NextId(_reviews.Select(x => x.Id));
        _nextReportId = NextId(_reports.Select(x => x.Id));
        _nextNotificationId = NextId(_notifications.Select(x => x.Id));
        _nextAuditId = NextId(_auditLog.Select(x => x.Id));
        _nextUserId = NextId(_users.Select(x => x.Id));
    }

    private void PersistStateUnsafe()
    {
        if (_suspendPersistence || !_databaseAvailable)
        {
            return;
        }

        try
        {
            using var dbContext = _dbContextFactory.CreateDbContext();
            PersistNormalizedStateUnsafe(dbContext);
            dbContext.SaveChanges();
        }
        catch (Exception exception)
        {
            _databaseAvailable = false;
            _logger.LogWarning(exception, "Platform state persistence is unavailable. Changes will remain only in memory.");
        }
    }

    private void PersistNormalizedStateUnsafe(AppDbContext dbContext)
    {
        dbContext.FavoriteEvents.RemoveRange(dbContext.FavoriteEvents);
        dbContext.CategorySubscriptions.RemoveRange(dbContext.CategorySubscriptions);
        dbContext.NotificationSettings.RemoveRange(dbContext.NotificationSettings);
        dbContext.SystemSettings.RemoveRange(dbContext.SystemSettings);
        dbContext.DirectoryEntries.RemoveRange(dbContext.DirectoryEntries);
        dbContext.AuditLogEntries.RemoveRange(dbContext.AuditLogEntries);
        dbContext.Reports.RemoveRange(dbContext.Reports);
        dbContext.Reviews.RemoveRange(dbContext.Reviews);
        dbContext.Comments.RemoveRange(dbContext.Comments);
        dbContext.VenueProposals.RemoveRange(dbContext.VenueProposals);
        dbContext.Notifications.RemoveRange(dbContext.Notifications);
        dbContext.Registrations.RemoveRange(dbContext.Registrations);
        dbContext.Events.RemoveRange(dbContext.Events);
        dbContext.Venues.RemoveRange(dbContext.Venues);
        dbContext.Users.RemoveRange(dbContext.Users);

        dbContext.Users.AddRange(_users.Select(CloneUser));
        dbContext.Events.AddRange(_events.Select(CloneEvent));
        dbContext.Registrations.AddRange(_registrations.Select(CloneRegistration));
        dbContext.Notifications.AddRange(_notifications.Select(CloneNotification));
        dbContext.Venues.AddRange(_venues.Select(CloneVenue));
        dbContext.VenueProposals.AddRange(_venueProposals.Select(CloneVenueProposal));
        dbContext.Comments.AddRange(_comments.Select(CloneComment));
        dbContext.Reviews.AddRange(_reviews.Select(CloneReview));
        dbContext.Reports.AddRange(_reports.Select(CloneReport));
        dbContext.AuditLogEntries.AddRange(_auditLog.Select(CloneAuditLog));
        dbContext.NotificationSettings.AddRange(_notificationSettingsByEmail.Select(x => new UserNotificationSettingsRecord
        {
            Email = x.Key,
            EmailEnabled = x.Value.EmailEnabled,
            PushEnabled = x.Value.PushEnabled,
            TelegramEnabled = x.Value.TelegramEnabled,
            InAppEnabled = x.Value.InAppEnabled,
            ReminderHoursBefore = x.Value.ReminderHoursBefore,
            TelegramHandle = x.Value.TelegramHandle
        }));
        dbContext.FavoriteEvents.AddRange(_favoritesByUser.SelectMany(x => x.Value.Select(eventId => new UserFavoriteEvent
        {
            UserEmail = x.Key,
            EventId = eventId
        })));
        dbContext.CategorySubscriptions.AddRange(_subscriptionsByUser.SelectMany(x => x.Value.Select(category => new UserCategorySubscription
        {
            UserEmail = x.Key,
            Category = category
        })));
        dbContext.DirectoryEntries.AddRange(_categories.Select(x => new DirectoryEntry { Type = "category", Value = x }));
        dbContext.DirectoryEntries.AddRange(_districts.Select(x => new DirectoryEntry { Type = "district", Value = x }));
        dbContext.DirectoryEntries.AddRange(_tags.Select(x => new DirectoryEntry { Type = "tag", Value = x }));
        dbContext.SystemSettings.Add(new SystemSettingsRecord
        {
            Id = PlatformStateId,
            MaxFileUploadMb = _systemSettings.MaxFileUploadMb,
            AntiSpamMaxCommentsPerHour = _systemSettings.AntiSpamMaxCommentsPerHour,
            AllowScheduledPublishing = _systemSettings.AllowScheduledPublishing,
            EventApprovedTemplate = _systemSettings.EventApprovedTemplate,
            EventRejectedTemplate = _systemSettings.EventRejectedTemplate,
            EventRescheduledTemplate = _systemSettings.EventRescheduledTemplate,
            EventCancelledTemplate = _systemSettings.EventCancelledTemplate
        });

        var record = dbContext.PlatformStates.SingleOrDefault(x => x.Id == PlatformStateId);
        var payloadJson = JsonSerializer.Serialize(BuildSnapshotUnsafe(), JsonOptions);
        if (record is null)
        {
            dbContext.PlatformStates.Add(new PlatformStateRecord
            {
                Id = PlatformStateId,
                PayloadJson = payloadJson,
                UpdatedAtUtc = DateTime.UtcNow
            });
        }
        else
        {
            record.PayloadJson = payloadJson;
            record.UpdatedAtUtc = DateTime.UtcNow;
        }
    }

    private PlatformStateSnapshot BuildSnapshotUnsafe()
    {
        return new PlatformStateSnapshot
        {
            Events = [.. _events],
            Registrations = [.. _registrations],
            Users = [.. _users],
            NotificationSettingsByEmail = _notificationSettingsByEmail.ToDictionary(x => x.Key, x => x.Value, StringComparer.OrdinalIgnoreCase),
            Notifications = [.. _notifications],
            FavoriteEventIdsByUser = _favoritesByUser.ToDictionary(x => x.Key, x => x.Value.OrderBy(id => id).ToList(), StringComparer.OrdinalIgnoreCase),
            CategorySubscriptionsByUser = _subscriptionsByUser.ToDictionary(x => x.Key, x => x.Value.OrderBy(value => value).ToList(), StringComparer.OrdinalIgnoreCase),
            Venues = [.. _venues],
            VenueProposals = [.. _venueProposals],
            Comments = [.. _comments],
            Reviews = [.. _reviews],
            Reports = [.. _reports],
            AuditLog = [.. _auditLog],
            Categories = _categories.OrderBy(x => x).ToList(),
            Districts = _districts.OrderBy(x => x).ToList(),
            Tags = _tags.OrderBy(x => x).ToList(),
            SystemSettings = _systemSettings,
            NextEventId = _nextEventId,
            NextRegistrationId = _nextRegistrationId,
            NextVenueId = _nextVenueId,
            NextVenueProposalId = _nextVenueProposalId,
            NextCommentId = _nextCommentId,
            NextReviewId = _nextReviewId,
            NextReportId = _nextReportId,
            NextNotificationId = _nextNotificationId,
            NextAuditId = _nextAuditId,
            NextUserId = _nextUserId
        };
    }

    private static CityEvent CloneEvent(CityEvent source)
    {
        return new CityEvent
        {
            Id = source.Id,
            Title = source.Title,
            ShortDescription = source.ShortDescription,
            FullDescription = source.FullDescription,
            Category = source.Category,
            Tags = [.. source.Tags],
            District = source.District,
            Format = source.Format,
            AgeRestriction = source.AgeRestriction,
            AccessibilityLabel = source.AccessibilityLabel,
            Date = source.Date,
            Time = source.Time,
            Place = source.Place,
            VenueId = source.VenueId,
            Latitude = source.Latitude,
            Longitude = source.Longitude,
            Capacity = source.Capacity,
            PlannedAttendance = source.PlannedAttendance,
            RegistrationLimitPerUser = source.RegistrationLimitPerUser,
            RegistrationDeadline = source.RegistrationDeadline,
            Price = source.Price,
            OrganizerEmail = source.OrganizerEmail,
            OrganizerName = source.OrganizerName,
            Status = source.Status,
            ModerationNote = source.ModerationNote,
            IsRecurring = source.IsRecurring,
            RecurrenceRule = source.RecurrenceRule,
            Sessions = source.Sessions.Select(CloneSession).ToList(),
            ContactInfo = source.ContactInfo,
            ExternalLink = source.ExternalLink,
            CoverImageUrl = source.CoverImageUrl,
            GalleryImageUrls = [.. source.GalleryImageUrls],
            Assets = source.Assets.Select(CloneAsset).ToList(),
            AllowComments = source.AllowComments,
            AllowReviews = source.AllowReviews,
            AllowGroupRegistration = source.AllowGroupRegistration,
            RequiresApproval = source.RequiresApproval,
            WaitlistEnabled = source.WaitlistEnabled,
            ParticipationRules = source.ParticipationRules,
            CancellationPolicy = source.CancellationPolicy,
            DataPolicy = source.DataPolicy,
            CreatedAtUtc = source.CreatedAtUtc,
            UpdatedAtUtc = source.UpdatedAtUtc
        };
    }

    private static EventSession CloneSession(EventSession source) => new()
    {
        Id = source.Id,
        Date = source.Date,
        StartTime = source.StartTime,
        EndTime = source.EndTime
    };

    private static EventAsset CloneAsset(EventAsset source) => new()
    {
        Name = source.Name,
        Url = source.Url,
        Kind = source.Kind,
        Description = source.Description
    };

    private static ParticipantRegistration CloneRegistration(ParticipantRegistration source) => new()
    {
        Id = source.Id,
        EventId = source.EventId,
        EventTitle = source.EventTitle,
        Name = source.Name,
        Email = source.Email,
        GroupSize = source.GroupSize,
        Status = source.Status,
        IsCheckedIn = source.IsCheckedIn,
        QrToken = source.QrToken,
        Answers = source.Answers.Select(x => new RegistrationAnswer { Question = x.Question, Answer = x.Answer }).ToList(),
        CreatedAtUtc = source.CreatedAtUtc,
        UpdatedAtUtc = source.UpdatedAtUtc
    };

    private static UserAccount CloneUser(UserAccount source) => new()
    {
        Id = source.Id,
        Name = source.Name,
        Email = source.Email,
        Password = source.Password,
        Role = source.Role,
        IsBlocked = source.IsBlocked,
        BlockedUntilUtc = source.BlockedUntilUtc,
        BlockReason = source.BlockReason,
        CreatedAtUtc = source.CreatedAtUtc
    };

    private static UserNotification CloneNotification(UserNotification source) => new()
    {
        Id = source.Id,
        RecipientEmail = source.RecipientEmail,
        Channel = source.Channel,
        Title = source.Title,
        Message = source.Message,
        IsRead = source.IsRead,
        CreatedAtUtc = source.CreatedAtUtc
    };

    private static Venue CloneVenue(Venue source) => new()
    {
        Id = source.Id,
        Name = source.Name,
        Address = source.Address,
        District = source.District,
        Description = source.Description,
        Capacity = source.Capacity,
        IsAccessible = source.IsAccessible,
        IsPublic = source.IsPublic,
        Latitude = source.Latitude,
        Longitude = source.Longitude
    };

    private static VenueProposal CloneVenueProposal(VenueProposal source) => new()
    {
        Id = source.Id,
        Name = source.Name,
        Address = source.Address,
        District = source.District,
        Capacity = source.Capacity,
        IsAccessible = source.IsAccessible,
        Latitude = source.Latitude,
        Longitude = source.Longitude,
        ProposedByEmail = source.ProposedByEmail,
        CreatedAtUtc = source.CreatedAtUtc,
        Status = source.Status,
        ModerationNote = source.ModerationNote
    };

    private static EventComment CloneComment(EventComment source) => new()
    {
        Id = source.Id,
        EventId = source.EventId,
        AuthorEmail = source.AuthorEmail,
        AuthorName = source.AuthorName,
        Text = source.Text,
        IsHidden = source.IsHidden,
        CreatedAtUtc = source.CreatedAtUtc
    };

    private static EventReview CloneReview(EventReview source) => new()
    {
        Id = source.Id,
        EventId = source.EventId,
        AuthorEmail = source.AuthorEmail,
        AuthorName = source.AuthorName,
        Rating = source.Rating,
        Text = source.Text,
        IsHidden = source.IsHidden,
        CreatedAtUtc = source.CreatedAtUtc
    };

    private static ContentReport CloneReport(ContentReport source) => new()
    {
        Id = source.Id,
        ReporterEmail = source.ReporterEmail,
        TargetType = source.TargetType,
        TargetId = source.TargetId,
        Reason = source.Reason,
        Status = source.Status,
        ResolutionNote = source.ResolutionNote,
        CreatedAtUtc = source.CreatedAtUtc
    };

    private static AuditLogEntry CloneAuditLog(AuditLogEntry source) => new()
    {
        Id = source.Id,
        ActorEmail = source.ActorEmail,
        ActorRole = source.ActorRole,
        Action = source.Action,
        EntityType = source.EntityType,
        EntityId = source.EntityId,
        Details = source.Details,
        CreatedAtUtc = source.CreatedAtUtc
    };

    private void EnsureNotificationSettingsUnsafe()
    {
        foreach (var user in _users)
        {
            if (!_notificationSettingsByEmail.ContainsKey(user.Email))
            {
                _notificationSettingsByEmail[user.Email] = new UserNotificationSettings();
            }
        }
    }

    private void EnsureEventAssetsUnsafe()
    {
        foreach (var cityEvent in _events)
        {
            cityEvent.Assets ??= [];
            cityEvent.GalleryImageUrls ??= [];
            cityEvent.Tags ??= [];
            cityEvent.Sessions ??= [];
        }
    }

    private static int NextId(IEnumerable<int> values)
    {
        var max = values.DefaultIfEmpty(0).Max();
        return max + 1;
    }

    public AuthResult RegisterAccount(RegisterUserFormModel form)
    {
        lock (_lock)
        {
            var email = NormalizeEmail(form.Email);
            if (string.IsNullOrWhiteSpace(email))
            {
                return new AuthResult(false, "Укажите корректный email.", null);
            }

            if (_users.Any(x => x.Email.Equals(email, StringComparison.OrdinalIgnoreCase)))
            {
                return new AuthResult(false, "Пользователь с таким email уже существует.", null);
            }

            var role = form.RequestedRole switch
            {
                AppRole.Organizer => AppRole.Organizer,
                _ => AppRole.User
            };

            var account = new UserAccount
            {
                Id = _nextUserId++,
                Name = form.Name.Trim(),
                Email = email,
                Password = form.Password,
                Role = role,
                CreatedAtUtc = DateTime.UtcNow
            };

            _users.Add(account);
            _notificationSettingsByEmail[email] = new UserNotificationSettings();

            AddAudit(account.Email, account.Role, "Register", "UserAccount", account.Id, "Регистрация нового пользователя.");
            return new AuthResult(true, "Регистрация выполнена.", account);
        }
    }

    public AuthResult Login(LoginFormModel form)
    {
        lock (_lock)
        {
            var email = NormalizeEmail(form.Email);
            var user = _users.FirstOrDefault(x => x.Email.Equals(email, StringComparison.OrdinalIgnoreCase));
            if (user is null || user.Password != form.Password)
            {
                return new AuthResult(false, "Неверный email или пароль.", null);
            }

            if (user.IsBlocked)
            {
                if (user.BlockedUntilUtc is not null && user.BlockedUntilUtc <= DateTime.UtcNow)
                {
                    user.IsBlocked = false;
                    user.BlockedUntilUtc = null;
                    user.BlockReason = string.Empty;
                }
                else
                {
                    var until = user.BlockedUntilUtc?.ToString("yyyy-MM-dd HH:mm") ?? "бессрочно";
                    return new AuthResult(false, $"Аккаунт заблокирован до {until}. Причина: {user.BlockReason}", null);
                }
            }

            AddAudit(user.Email, user.Role, "Login", "UserAccount", user.Id, "Вход в систему.");
            return new AuthResult(true, "Вход выполнен.", user);
        }
    }

    public UserAccount? GetUserByEmail(string? email)
    {
        lock (_lock)
        {
            var normalized = NormalizeEmail(email);
            return _users.FirstOrDefault(x => x.Email.Equals(normalized, StringComparison.OrdinalIgnoreCase));
        }
    }

    public IReadOnlyList<UserAccount> GetUsers()
    {
        lock (_lock)
        {
            return _users
                .OrderByDescending(x => x.CreatedAtUtc)
                .ToList();
        }
    }

    public OperationResult AssignRole(string adminEmail, string targetEmail, AppRole role)
    {
        lock (_lock)
        {
            if (!IsAdmin(adminEmail))
            {
                return OperationResult.Fail("Недостаточно прав для назначения ролей.");
            }

            var target = _users.FirstOrDefault(x => x.Email.Equals(NormalizeEmail(targetEmail), StringComparison.OrdinalIgnoreCase));
            if (target is null)
            {
                return OperationResult.Fail("Пользователь не найден.");
            }

            target.Role = role;
            AddAudit(adminEmail, AppRole.Admin, "AssignRole", "UserAccount", target.Id, $"Назначена роль: {role}");
            return OperationResult.Ok("Роль пользователя обновлена.");
        }
    }

    public OperationResult BlockUser(string adminEmail, string targetEmail, int blockDays, string reason)
    {
        lock (_lock)
        {
            if (!IsAdmin(adminEmail))
            {
                return OperationResult.Fail("Недостаточно прав для блокировки.");
            }

            var target = _users.FirstOrDefault(x => x.Email.Equals(NormalizeEmail(targetEmail), StringComparison.OrdinalIgnoreCase));
            if (target is null)
            {
                return OperationResult.Fail("Пользователь не найден.");
            }

            target.IsBlocked = true;
            target.BlockReason = string.IsNullOrWhiteSpace(reason) ? "Нарушение правил платформы" : reason.Trim();
            target.BlockedUntilUtc = blockDays <= 0 ? null : DateTime.UtcNow.AddDays(blockDays);

            AddAudit(adminEmail, AppRole.Admin, "BlockUser", "UserAccount", target.Id, target.BlockReason);
            return OperationResult.Ok("Пользователь заблокирован.");
        }
    }

    public OperationResult UnblockUser(string adminEmail, string targetEmail)
    {
        lock (_lock)
        {
            if (!IsAdmin(adminEmail))
            {
                return OperationResult.Fail("Недостаточно прав для разблокировки.");
            }

            var target = _users.FirstOrDefault(x => x.Email.Equals(NormalizeEmail(targetEmail), StringComparison.OrdinalIgnoreCase));
            if (target is null)
            {
                return OperationResult.Fail("Пользователь не найден.");
            }

            target.IsBlocked = false;
            target.BlockedUntilUtc = null;
            target.BlockReason = string.Empty;

            AddAudit(adminEmail, AppRole.Admin, "UnblockUser", "UserAccount", target.Id, "Разблокировка пользователя.");
            return OperationResult.Ok("Пользователь разблокирован.");
        }
    }

    public OperationResult DeleteUser(string adminEmail, string targetEmail)
    {
        lock (_lock)
        {
            if (!IsAdmin(adminEmail))
            {
                return OperationResult.Fail("Недостаточно прав для удаления пользователя.");
            }

            var normalized = NormalizeEmail(targetEmail);
            var target = _users.FirstOrDefault(x => x.Email.Equals(normalized, StringComparison.OrdinalIgnoreCase));
            if (target is null)
            {
                return OperationResult.Fail("Пользователь не найден.");
            }

            if (_events.Any(x => x.OrganizerEmail.Equals(normalized, StringComparison.OrdinalIgnoreCase)))
            {
                return OperationResult.Fail("Нельзя удалить пользователя, за которым закреплены события.");
            }

            _users.Remove(target);
            _notificationSettingsByEmail.Remove(normalized);
            _favoritesByUser.Remove(normalized);
            _subscriptionsByUser.Remove(normalized);
            _notifications.RemoveAll(x => x.RecipientEmail.Equals(normalized, StringComparison.OrdinalIgnoreCase));
            _registrations.RemoveAll(x => x.Email.Equals(normalized, StringComparison.OrdinalIgnoreCase));
            _comments.RemoveAll(x => x.AuthorEmail.Equals(normalized, StringComparison.OrdinalIgnoreCase));
            _reviews.RemoveAll(x => x.AuthorEmail.Equals(normalized, StringComparison.OrdinalIgnoreCase));
            _reports.RemoveAll(x => x.ReporterEmail.Equals(normalized, StringComparison.OrdinalIgnoreCase));

            AddAudit(adminEmail, AppRole.Admin, "DeleteUser", "UserAccount", target.Id, normalized);
            return OperationResult.Ok("Пользователь удален.");
        }
    }

    public IReadOnlyList<string> GetAllCategories()
    {
        lock (_lock)
        {
            return _categories.OrderBy(x => x).ToList();
        }
    }

    public IReadOnlyList<string> GetAllTags()
    {
        lock (_lock)
        {
            return _tags.OrderBy(x => x).ToList();
        }
    }

    public IReadOnlyList<string> GetAllDistricts()
    {
        lock (_lock)
        {
            return _districts.OrderBy(x => x).ToList();
        }
    }

    public IReadOnlyList<Venue> GetVenues(bool includeHidden, AppRole role)
    {
        lock (_lock)
        {
            var query = _venues.AsEnumerable();
            if (!includeHidden || role != AppRole.Admin)
            {
                query = query.Where(x => x.IsPublic);
            }

            return query
                .OrderBy(x => x.District)
                .ThenBy(x => x.Name)
                .ToList();
        }
    }

    public IReadOnlyList<VenueProposal> GetVenueProposals(VenueProposalStatus? status = null)
    {
        lock (_lock)
        {
            var query = _venueProposals.AsEnumerable();
            if (status.HasValue)
            {
                query = query.Where(x => x.Status == status.Value);
            }

            return query
                .OrderByDescending(x => x.CreatedAtUtc)
                .ToList();
        }
    }

    public OperationResult AddVenue(string adminEmail, Venue venue)
    {
        lock (_lock)
        {
            if (!IsAdmin(adminEmail))
            {
                return OperationResult.Fail("Только администратор может добавлять площадки.");
            }

            venue.Id = _nextVenueId++;
            _venues.Add(venue);
            _districts.Add(venue.District);

            AddAudit(adminEmail, AppRole.Admin, "AddVenue", "Venue", venue.Id, venue.Name);
            return OperationResult.Ok("Площадка добавлена.");
        }
    }

    public OperationResult UpdateVenue(string adminEmail, Venue venue)
    {
        lock (_lock)
        {
            if (!IsAdmin(adminEmail))
            {
                return OperationResult.Fail("Недостаточно прав для редактирования площадки.");
            }

            var current = _venues.FirstOrDefault(x => x.Id == venue.Id);
            if (current is null)
            {
                return OperationResult.Fail("Площадка не найдена.");
            }

            current.Name = venue.Name.Trim();
            current.Address = venue.Address.Trim();
            current.District = venue.District.Trim();
            current.Description = venue.Description.Trim();
            current.Capacity = venue.Capacity;
            current.IsAccessible = venue.IsAccessible;
            current.IsPublic = venue.IsPublic;
            current.Latitude = venue.Latitude;
            current.Longitude = venue.Longitude;

            foreach (var cityEvent in _events.Where(x => x.VenueId == current.Id))
            {
                cityEvent.Place = current.Name;
                cityEvent.District = current.District;
                cityEvent.Latitude = current.Latitude;
                cityEvent.Longitude = current.Longitude;
                cityEvent.UpdatedAtUtc = DateTime.UtcNow;
            }

            IndexDirectories();
            AddAudit(adminEmail, AppRole.Admin, "UpdateVenue", "Venue", current.Id, current.Name);
            return OperationResult.Ok("Площадка обновлена.");
        }
    }

    public OperationResult DeleteVenue(string adminEmail, int venueId)
    {
        lock (_lock)
        {
            if (!IsAdmin(adminEmail))
            {
                return OperationResult.Fail("Недостаточно прав для удаления площадки.");
            }

            var venue = _venues.FirstOrDefault(x => x.Id == venueId);
            if (venue is null)
            {
                return OperationResult.Fail("Площадка не найдена.");
            }

            if (_events.Any(x => x.VenueId == venueId && x.Status is not EventStatus.Cancelled and not EventStatus.Archived))
            {
                return OperationResult.Fail("Нельзя удалить площадку, к которой привязаны актуальные события.");
            }

            _venues.Remove(venue);
            IndexDirectories();
            AddAudit(adminEmail, AppRole.Admin, "DeleteVenue", "Venue", venue.Id, venue.Name);
            return OperationResult.Ok("Площадка удалена.");
        }
    }

    public OperationResult ToggleVenueVisibility(string adminEmail, int venueId)
    {
        lock (_lock)
        {
            if (!IsAdmin(adminEmail))
            {
                return OperationResult.Fail("Недостаточно прав для управления площадками.");
            }

            var venue = _venues.FirstOrDefault(x => x.Id == venueId);
            if (venue is null)
            {
                return OperationResult.Fail("Площадка не найдена.");
            }

            venue.IsPublic = !venue.IsPublic;
            AddAudit(adminEmail, AppRole.Admin, "ToggleVenueVisibility", "Venue", venue.Id, $"Public={venue.IsPublic}");
            return OperationResult.Ok(venue.IsPublic ? "Площадка опубликована." : "Площадка скрыта.");
        }
    }

    public OperationResult ProposeVenue(VenueProposal proposal, string proposerEmail)
    {
        lock (_lock)
        {
            var email = NormalizeEmail(proposerEmail);
            if (string.IsNullOrWhiteSpace(email))
            {
                return OperationResult.Fail("Требуется авторизация.");
            }

            proposal.Id = _nextVenueProposalId++;
            proposal.ProposedByEmail = email;
            proposal.Status = VenueProposalStatus.Pending;
            proposal.CreatedAtUtc = DateTime.UtcNow;
            _venueProposals.Add(proposal);

            AddAudit(email, GetRoleByEmail(email), "ProposeVenue", "VenueProposal", proposal.Id, proposal.Name);
            return OperationResult.Ok("Предложение площадки отправлено на модерацию.");
        }
    }

    public OperationResult ApproveVenueProposal(string adminEmail, int proposalId, string note)
    {
        lock (_lock)
        {
            if (!IsAdmin(adminEmail))
            {
                return OperationResult.Fail("Недостаточно прав.");
            }

            var proposal = _venueProposals.FirstOrDefault(x => x.Id == proposalId);
            if (proposal is null)
            {
                return OperationResult.Fail("Предложение не найдено.");
            }

            if (proposal.Status != VenueProposalStatus.Pending)
            {
                return OperationResult.Fail("Это предложение уже обработано.");
            }

            proposal.Status = VenueProposalStatus.Approved;
            proposal.ModerationNote = note.Trim();

            var venue = new Venue
            {
                Id = _nextVenueId++,
                Name = proposal.Name,
                Address = proposal.Address,
                District = proposal.District,
                Description = "Площадка предложена организатором",
                Capacity = proposal.Capacity,
                IsAccessible = proposal.IsAccessible,
                IsPublic = true,
                Latitude = proposal.Latitude,
                Longitude = proposal.Longitude
            };

            _venues.Add(venue);
            _districts.Add(venue.District);

            AddAudit(adminEmail, AppRole.Admin, "ApproveVenueProposal", "VenueProposal", proposal.Id, proposal.Name);
            return OperationResult.Ok("Предложение одобрено, площадка добавлена в справочник.");
        }
    }

    public OperationResult RejectVenueProposal(string adminEmail, int proposalId, string note)
    {
        lock (_lock)
        {
            if (!IsAdmin(adminEmail))
            {
                return OperationResult.Fail("Недостаточно прав.");
            }

            var proposal = _venueProposals.FirstOrDefault(x => x.Id == proposalId);
            if (proposal is null)
            {
                return OperationResult.Fail("Предложение не найдено.");
            }

            if (proposal.Status != VenueProposalStatus.Pending)
            {
                return OperationResult.Fail("Это предложение уже обработано.");
            }

            proposal.Status = VenueProposalStatus.Rejected;
            proposal.ModerationNote = note.Trim();

            AddAudit(adminEmail, AppRole.Admin, "RejectVenueProposal", "VenueProposal", proposal.Id, proposal.Name);
            return OperationResult.Ok("Предложение отклонено.");
        }
    }

    public OperationResult DeleteVenueProposal(string adminEmail, int proposalId)
    {
        lock (_lock)
        {
            if (!IsAdmin(adminEmail))
            {
                return OperationResult.Fail("Недостаточно прав.");
            }

            var proposal = _venueProposals.FirstOrDefault(x => x.Id == proposalId);
            if (proposal is null)
            {
                return OperationResult.Fail("Предложение не найдено.");
            }

            _venueProposals.Remove(proposal);
            AddAudit(adminEmail, AppRole.Admin, "DeleteVenueProposal", "VenueProposal", proposal.Id, proposal.Name);
            return OperationResult.Ok("Предложение площадки удалено.");
        }
    }

    public OperationResult AddCategory(string adminEmail, string category)
    {
        lock (_lock)
        {
            if (!IsAdmin(adminEmail))
            {
                return OperationResult.Fail("Недостаточно прав.");
            }

            var value = category.Trim();
            if (string.IsNullOrWhiteSpace(value))
            {
                return OperationResult.Fail("Категория не может быть пустой.");
            }

            _categories.Add(value);
            AddAudit(adminEmail, AppRole.Admin, "AddCategory", "Directory", 0, value);
            return OperationResult.Ok("Категория добавлена.");
        }
    }

    public OperationResult RenameCategory(string adminEmail, string currentCategory, string newCategory)
    {
        lock (_lock)
        {
            if (!IsAdmin(adminEmail))
            {
                return OperationResult.Fail("Недостаточно прав.");
            }

            var source = currentCategory.Trim();
            var target = newCategory.Trim();
            if (string.IsNullOrWhiteSpace(source) || string.IsNullOrWhiteSpace(target))
            {
                return OperationResult.Fail("Укажите исходное и новое название категории.");
            }

            foreach (var cityEvent in _events.Where(x => x.Category.Equals(source, StringComparison.OrdinalIgnoreCase)))
            {
                cityEvent.Category = target;
                cityEvent.UpdatedAtUtc = DateTime.UtcNow;
            }

            foreach (var pair in _subscriptionsByUser.Values)
            {
                if (pair.Remove(source))
                {
                    pair.Add(target);
                }
            }

            _categories.RemoveWhere(x => x.Equals(source, StringComparison.OrdinalIgnoreCase));
            _categories.Add(target);
            AddAudit(adminEmail, AppRole.Admin, "RenameCategory", "Directory", 0, $"{source}->{target}");
            return OperationResult.Ok("Категория обновлена.");
        }
    }

    public OperationResult DeleteCategory(string adminEmail, string category)
    {
        lock (_lock)
        {
            if (!IsAdmin(adminEmail))
            {
                return OperationResult.Fail("Недостаточно прав.");
            }

            var value = category.Trim();
            if (string.IsNullOrWhiteSpace(value))
            {
                return OperationResult.Fail("Укажите категорию.");
            }

            if (_events.Any(x => x.Category.Equals(value, StringComparison.OrdinalIgnoreCase)))
            {
                return OperationResult.Fail("Категория используется в событиях и пока не может быть удалена.");
            }

            foreach (var pair in _subscriptionsByUser.Values)
            {
                pair.RemoveWhere(x => x.Equals(value, StringComparison.OrdinalIgnoreCase));
            }

            _categories.RemoveWhere(x => x.Equals(value, StringComparison.OrdinalIgnoreCase));
            AddAudit(adminEmail, AppRole.Admin, "DeleteCategory", "Directory", 0, value);
            return OperationResult.Ok("Категория удалена.");
        }
    }

    public OperationResult AddTag(string adminEmail, string tag)
    {
        lock (_lock)
        {
            if (!IsAdmin(adminEmail))
            {
                return OperationResult.Fail("Недостаточно прав.");
            }

            var value = tag.Trim();
            if (string.IsNullOrWhiteSpace(value))
            {
                return OperationResult.Fail("Тег не может быть пустым.");
            }

            _tags.Add(value);
            AddAudit(adminEmail, AppRole.Admin, "AddTag", "Directory", 0, value);
            return OperationResult.Ok("Тег добавлен.");
        }
    }

    public OperationResult RenameTag(string adminEmail, string currentTag, string newTag)
    {
        lock (_lock)
        {
            if (!IsAdmin(adminEmail))
            {
                return OperationResult.Fail("Недостаточно прав.");
            }

            var source = currentTag.Trim();
            var target = newTag.Trim();
            if (string.IsNullOrWhiteSpace(source) || string.IsNullOrWhiteSpace(target))
            {
                return OperationResult.Fail("Укажите исходный и новый тег.");
            }

            foreach (var cityEvent in _events)
            {
                for (var i = 0; i < cityEvent.Tags.Count; i++)
                {
                    if (cityEvent.Tags[i].Equals(source, StringComparison.OrdinalIgnoreCase))
                    {
                        cityEvent.Tags[i] = target;
                        cityEvent.UpdatedAtUtc = DateTime.UtcNow;
                    }
                }
            }

            _tags.RemoveWhere(x => x.Equals(source, StringComparison.OrdinalIgnoreCase));
            _tags.Add(target);
            AddAudit(adminEmail, AppRole.Admin, "RenameTag", "Directory", 0, $"{source}->{target}");
            return OperationResult.Ok("Тег обновлен.");
        }
    }

    public OperationResult DeleteTag(string adminEmail, string tag)
    {
        lock (_lock)
        {
            if (!IsAdmin(adminEmail))
            {
                return OperationResult.Fail("Недостаточно прав.");
            }

            var value = tag.Trim();
            if (string.IsNullOrWhiteSpace(value))
            {
                return OperationResult.Fail("Укажите тег.");
            }

            foreach (var cityEvent in _events)
            {
                cityEvent.Tags.RemoveAll(x => x.Equals(value, StringComparison.OrdinalIgnoreCase));
            }

            _tags.RemoveWhere(x => x.Equals(value, StringComparison.OrdinalIgnoreCase));
            AddAudit(adminEmail, AppRole.Admin, "DeleteTag", "Directory", 0, value);
            return OperationResult.Ok("Тег удален.");
        }
    }

    public OperationResult AddDistrict(string adminEmail, string district)
    {
        lock (_lock)
        {
            if (!IsAdmin(adminEmail))
            {
                return OperationResult.Fail("Недостаточно прав.");
            }

            var value = district.Trim();
            if (string.IsNullOrWhiteSpace(value))
            {
                return OperationResult.Fail("Район не может быть пустым.");
            }

            _districts.Add(value);
            AddAudit(adminEmail, AppRole.Admin, "AddDistrict", "Directory", 0, value);
            return OperationResult.Ok("Район добавлен.");
        }
    }

    public OperationResult RenameDistrict(string adminEmail, string currentDistrict, string newDistrict)
    {
        lock (_lock)
        {
            if (!IsAdmin(adminEmail))
            {
                return OperationResult.Fail("Недостаточно прав.");
            }

            var source = currentDistrict.Trim();
            var target = newDistrict.Trim();
            if (string.IsNullOrWhiteSpace(source) || string.IsNullOrWhiteSpace(target))
            {
                return OperationResult.Fail("Укажите исходный и новый район.");
            }

            foreach (var venue in _venues.Where(x => x.District.Equals(source, StringComparison.OrdinalIgnoreCase)))
            {
                venue.District = target;
            }

            foreach (var cityEvent in _events.Where(x => x.District.Equals(source, StringComparison.OrdinalIgnoreCase)))
            {
                cityEvent.District = target;
                cityEvent.UpdatedAtUtc = DateTime.UtcNow;
            }

            foreach (var proposal in _venueProposals.Where(x => x.District.Equals(source, StringComparison.OrdinalIgnoreCase)))
            {
                proposal.District = target;
            }

            _districts.RemoveWhere(x => x.Equals(source, StringComparison.OrdinalIgnoreCase));
            _districts.Add(target);
            AddAudit(adminEmail, AppRole.Admin, "RenameDistrict", "Directory", 0, $"{source}->{target}");
            return OperationResult.Ok("Район обновлен.");
        }
    }

    public OperationResult DeleteDistrict(string adminEmail, string district)
    {
        lock (_lock)
        {
            if (!IsAdmin(adminEmail))
            {
                return OperationResult.Fail("Недостаточно прав.");
            }

            var value = district.Trim();
            if (string.IsNullOrWhiteSpace(value))
            {
                return OperationResult.Fail("Укажите район.");
            }

            if (_events.Any(x => x.District.Equals(value, StringComparison.OrdinalIgnoreCase)) ||
                _venues.Any(x => x.District.Equals(value, StringComparison.OrdinalIgnoreCase)))
            {
                return OperationResult.Fail("Район используется в событиях или площадках и пока не может быть удален.");
            }

            _districts.RemoveWhere(x => x.Equals(value, StringComparison.OrdinalIgnoreCase));
            AddAudit(adminEmail, AppRole.Admin, "DeleteDistrict", "Directory", 0, value);
            return OperationResult.Ok("Район удален.");
        }
    }

    public IReadOnlyList<CityEvent> GetCatalogEvents(CatalogFilterModel filter, AppRole role, string? actorEmail)
    {
        lock (_lock)
        {
            var normalizedEmail = NormalizeEmail(actorEmail);
            IEnumerable<CityEvent> query = _events;

            query = role switch
            {
                AppRole.Admin => query,
                AppRole.Organizer => query.Where(x =>
                    x.Status is EventStatus.Published or EventStatus.Rescheduled or EventStatus.InProgress ||
                    x.OrganizerEmail.Equals(normalizedEmail, StringComparison.OrdinalIgnoreCase)),
                _ => query.Where(x => x.Status is EventStatus.Published or EventStatus.Rescheduled or EventStatus.InProgress)
            };

            if (!string.IsNullOrWhiteSpace(filter.Search))
            {
                var search = filter.Search.Trim();
                query = query.Where(x =>
                    x.Title.Contains(search, StringComparison.OrdinalIgnoreCase) ||
                    x.ShortDescription.Contains(search, StringComparison.OrdinalIgnoreCase) ||
                    x.FullDescription.Contains(search, StringComparison.OrdinalIgnoreCase) ||
                    x.Place.Contains(search, StringComparison.OrdinalIgnoreCase) ||
                    x.OrganizerName.Contains(search, StringComparison.OrdinalIgnoreCase) ||
                    x.Tags.Any(tag => tag.Contains(search, StringComparison.OrdinalIgnoreCase)));
            }

            if (filter.DateFrom.HasValue)
            {
                var from = DateOnly.FromDateTime(filter.DateFrom.Value);
                query = query.Where(x => x.Date >= from);
            }

            if (filter.DateTo.HasValue)
            {
                var to = DateOnly.FromDateTime(filter.DateTo.Value);
                query = query.Where(x => x.Date <= to);
            }

            if (!string.Equals(filter.Category, "Все", StringComparison.OrdinalIgnoreCase))
            {
                query = query.Where(x => x.Category.Equals(filter.Category, StringComparison.OrdinalIgnoreCase));
            }

            if (!string.Equals(filter.Tag, "Все", StringComparison.OrdinalIgnoreCase))
            {
                query = query.Where(x => x.Tags.Any(tag => tag.Equals(filter.Tag, StringComparison.OrdinalIgnoreCase)));
            }

            if (!string.Equals(filter.District, "Все", StringComparison.OrdinalIgnoreCase))
            {
                query = query.Where(x => x.District.Equals(filter.District, StringComparison.OrdinalIgnoreCase));
            }

            if (!string.Equals(filter.Format, "Все", StringComparison.OrdinalIgnoreCase) &&
                Enum.TryParse<EventFormat>(filter.Format, true, out var parsedFormat))
            {
                query = query.Where(x => x.Format == parsedFormat);
            }

            query = filter.PriceFilter switch
            {
                PriceFilterMode.Free => query.Where(x => x.Price <= 0),
                PriceFilterMode.Paid => query.Where(x => x.Price > 0),
                _ => query
            };

            if (!string.Equals(filter.AgeRestriction, "Все", StringComparison.OrdinalIgnoreCase))
            {
                query = query.Where(x => x.AgeRestriction.Equals(filter.AgeRestriction, StringComparison.OrdinalIgnoreCase));
            }

            if (filter.OnlyWithSeats)
            {
                query = query.Where(x => GetAvailableSeatsUnsafe(x.Id) > 0);
            }

            if (filter.OnlyAccessible)
            {
                query = query.Where(x =>
                    !x.AccessibilityLabel.Contains("нет", StringComparison.OrdinalIgnoreCase) &&
                    !x.AccessibilityLabel.Contains("огранич", StringComparison.OrdinalIgnoreCase));
            }

            query = filter.SortMode switch
            {
                CatalogSortMode.DateDesc => query.OrderByDescending(x => x.Date).ThenByDescending(x => x.Time),
                CatalogSortMode.TitleAsc => query.OrderBy(x => x.Title).ThenBy(x => x.Date),
                CatalogSortMode.PriceAsc => query.OrderBy(x => x.Price).ThenBy(x => x.Date),
                CatalogSortMode.PriceDesc => query.OrderByDescending(x => x.Price).ThenBy(x => x.Date),
                CatalogSortMode.AvailableSeatsDesc => query.OrderByDescending(x => GetAvailableSeatsUnsafe(x.Id)).ThenBy(x => x.Date),
                _ => query.OrderBy(x => x.Date).ThenBy(x => x.Time)
            };

            return query.ToList();
        }
    }

    public IReadOnlyList<MapClusterInfo> GetMapClusters(CatalogFilterModel filter, AppRole role, string? actorEmail)
    {
        lock (_lock)
        {
            return GetCatalogEvents(filter, role, actorEmail)
                .GroupBy(x => x.District)
                .Select(g => new MapClusterInfo
                {
                    District = g.Key,
                    EventCount = g.Count()
                })
                .OrderByDescending(x => x.EventCount)
                .ToList();
        }
    }

    public IReadOnlyList<CityEvent> GetNearbyEvents(double latitude, double longitude, double radiusKm, CatalogFilterModel filter, AppRole role, string? actorEmail)
    {
        lock (_lock)
        {
            var all = GetCatalogEvents(filter, role, actorEmail);
            return all
                .Where(x => DistanceKm(latitude, longitude, x.Latitude, x.Longitude) <= radiusKm)
                .OrderBy(x => DistanceKm(latitude, longitude, x.Latitude, x.Longitude))
                .ToList();
        }
    }

    public CityEvent? GetEventById(int eventId, AppRole role, string? actorEmail)
    {
        lock (_lock)
        {
            return GetCatalogEvents(new CatalogFilterModel(), role, actorEmail)
                .FirstOrDefault(x => x.Id == eventId);
        }
    }

    public IReadOnlyList<CityEvent> GetEventsForOrganizer(string? organizerEmail)
    {
        lock (_lock)
        {
            var email = NormalizeEmail(organizerEmail);
            return _events
                .Where(x => x.OrganizerEmail.Equals(email, StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(x => x.Date)
                .ThenBy(x => x.Title)
                .ToList();
        }
    }

    public IReadOnlyList<CityEvent> GetModerationQueue()
    {
        lock (_lock)
        {
            return _events
                .Where(x => x.Status == EventStatus.SubmittedForReview)
                .OrderBy(x => x.Date)
                .ToList();
        }
    }

    public int GetAvailableSeats(int eventId)
    {
        lock (_lock)
        {
            return GetAvailableSeatsUnsafe(eventId);
        }
    }

    public OperationResult CreateEventDraft(OrganizerEventDraftFormModel form, string? organizerEmail, string organizerName)
    {
        lock (_lock)
        {
            var email = NormalizeEmail(organizerEmail);
            if (string.IsNullOrWhiteSpace(email))
            {
                return OperationResult.Fail("Только авторизованный организатор может создавать событие.");
            }

            if (!TimeOnly.TryParse(form.Time, out var parsedTime))
            {
                return OperationResult.Fail("Неверный формат времени. Используйте HH:mm.");
            }

            if (form.RegistrationDeadline > form.Date)
            {
                return OperationResult.Fail("Дедлайн регистрации не может быть позже даты события.");
            }

            if (!form.IsFree && form.Price <= 0)
            {
                return OperationResult.Fail("Для платного события цена должна быть больше 0.");
            }

            if (IsVenueBusy(form.Place, form.Date, parsedTime.ToString("HH:mm")))
            {
                return OperationResult.Fail("Внимание: площадка занята в выбранный слот. Измените дату/время или площадку.");
            }

            var cityEvent = new CityEvent
            {
                Id = _nextEventId++,
                Title = form.Title.Trim(),
                ShortDescription = form.ShortDescription.Trim(),
                FullDescription = form.FullDescription.Trim(),
                Category = form.Category.Trim(),
                Tags = ParseTags(form.TagsCsv),
                District = form.District.Trim(),
                Format = form.Format,
                AgeRestriction = form.AgeRestriction.Trim(),
                AccessibilityLabel = form.AccessibilityLabel.Trim(),
                Date = form.Date,
                Time = parsedTime.ToString("HH:mm"),
                Place = form.Place.Trim(),
                VenueId = form.VenueId,
                Latitude = form.Latitude,
                Longitude = form.Longitude,
                Capacity = form.Capacity,
                PlannedAttendance = Math.Min(form.PlannedAttendance, form.Capacity),
                RegistrationLimitPerUser = form.RegistrationLimitPerUser,
                RegistrationDeadline = form.RegistrationDeadline,
                Price = form.IsFree ? 0 : form.Price,
                OrganizerEmail = email,
                OrganizerName = organizerName,
                Status = EventStatus.Draft,
                IsRecurring = form.IsRecurring,
                RecurrenceRule = form.RecurrenceRule.Trim(),
                ContactInfo = form.ContactInfo.Trim(),
                ExternalLink = form.ExternalLink.Trim(),
                CoverImageUrl = form.CoverImageUrl.Trim(),
                GalleryImageUrls = ParseUrls(form.GalleryUrlsCsv),
                Assets = BuildEventAssets(form),
                AllowComments = form.AllowComments,
                AllowReviews = form.AllowReviews,
                AllowGroupRegistration = form.AllowGroupRegistration,
                RequiresApproval = form.RequiresApproval,
                WaitlistEnabled = form.WaitlistEnabled,
                ParticipationRules = form.ParticipationRules.Trim(),
                CancellationPolicy = form.CancellationPolicy.Trim(),
                DataPolicy = form.DataPolicy.Trim(),
                CreatedAtUtc = DateTime.UtcNow,
                UpdatedAtUtc = DateTime.UtcNow,
                Sessions =
                [
                    new EventSession
                    {
                        Id = 1,
                        Date = form.Date,
                        StartTime = parsedTime.ToString("HH:mm"),
                        EndTime = parsedTime.AddHours(2).ToString("HH:mm")
                    }
                ]
            };

            _events.Add(cityEvent);
            IndexDirectoriesForEvent(cityEvent);

            AddAudit(email, GetRoleByEmail(email), "CreateEventDraft", "CityEvent", cityEvent.Id, cityEvent.Title);
            return OperationResult.Ok("Черновик события создан.");
        }
    }

    public OperationResult UpdateEventDraft(int eventId, OrganizerEventDraftFormModel form, string? actorEmail, string actorName)
    {
        lock (_lock)
        {
            var email = NormalizeEmail(actorEmail);
            var cityEvent = _events.FirstOrDefault(x => x.Id == eventId);
            if (cityEvent is null)
            {
                return OperationResult.Fail("Событие не найдено.");
            }

            if (!CanManageEvent(email, cityEvent))
            {
                return OperationResult.Fail("Недостаточно прав для редактирования события.");
            }

            if (cityEvent.Status is EventStatus.Completed or EventStatus.Archived)
            {
                return OperationResult.Fail("Завершенное или архивное событие редактировать нельзя.");
            }

            if (!TimeOnly.TryParse(form.Time, out var parsedTime))
            {
                return OperationResult.Fail("Неверный формат времени. Используйте HH:mm.");
            }

            if (form.RegistrationDeadline > form.Date)
            {
                return OperationResult.Fail("Дедлайн регистрации не может быть позже даты события.");
            }

            var oldAssetUrls = CollectAssetUrls(cityEvent);

            cityEvent.Title = form.Title.Trim();
            cityEvent.ShortDescription = form.ShortDescription.Trim();
            cityEvent.FullDescription = form.FullDescription.Trim();
            cityEvent.Category = form.Category.Trim();
            cityEvent.Tags = ParseTags(form.TagsCsv);
            cityEvent.District = form.District.Trim();
            cityEvent.Format = form.Format;
            cityEvent.AgeRestriction = form.AgeRestriction.Trim();
            cityEvent.AccessibilityLabel = form.AccessibilityLabel.Trim();
            cityEvent.Date = form.Date;
            cityEvent.Time = parsedTime.ToString("HH:mm");
            cityEvent.Place = form.Place.Trim();
            cityEvent.VenueId = form.VenueId;
            cityEvent.Latitude = form.Latitude;
            cityEvent.Longitude = form.Longitude;
            cityEvent.Capacity = form.Capacity;
            cityEvent.PlannedAttendance = Math.Min(form.PlannedAttendance, form.Capacity);
            cityEvent.RegistrationLimitPerUser = form.RegistrationLimitPerUser;
            cityEvent.RegistrationDeadline = form.RegistrationDeadline;
            cityEvent.Price = form.IsFree ? 0 : form.Price;
            cityEvent.OrganizerEmail = email;
            cityEvent.OrganizerName = actorName;
            cityEvent.IsRecurring = form.IsRecurring;
            cityEvent.RecurrenceRule = form.RecurrenceRule.Trim();
            cityEvent.ContactInfo = form.ContactInfo.Trim();
            cityEvent.ExternalLink = form.ExternalLink.Trim();
            cityEvent.CoverImageUrl = form.CoverImageUrl.Trim();
            cityEvent.GalleryImageUrls = ParseUrls(form.GalleryUrlsCsv);
            cityEvent.Assets = BuildEventAssets(form);
            cityEvent.AllowComments = form.AllowComments;
            cityEvent.AllowReviews = form.AllowReviews;
            cityEvent.AllowGroupRegistration = form.AllowGroupRegistration;
            cityEvent.RequiresApproval = form.RequiresApproval;
            cityEvent.WaitlistEnabled = form.WaitlistEnabled;
            cityEvent.ParticipationRules = form.ParticipationRules.Trim();
            cityEvent.CancellationPolicy = form.CancellationPolicy.Trim();
            cityEvent.DataPolicy = form.DataPolicy.Trim();
            cityEvent.UpdatedAtUtc = DateTime.UtcNow;
            cityEvent.Sessions =
            [
                new EventSession
                {
                    Id = 1,
                    Date = form.Date,
                    StartTime = parsedTime.ToString("HH:mm"),
                    EndTime = parsedTime.AddHours(2).ToString("HH:mm")
                }
            ];

            if (cityEvent.Status is EventStatus.Published or EventStatus.Rescheduled or EventStatus.InProgress)
            {
                cityEvent.Status = EventStatus.SubmittedForReview;
                cityEvent.ModerationNote = "Карточка изменена организатором и отправлена на повторную модерацию.";
            }

            CleanupRemovedAssetUrls(oldAssetUrls, CollectAssetUrls(cityEvent));

            IndexDirectories();
            AddAudit(email, GetRoleByEmail(email), "UpdateEventDraft", "CityEvent", cityEvent.Id, cityEvent.Title);
            return OperationResult.Ok("Карточка события обновлена.");
        }
    }

    public OperationResult CloneEvent(int eventId, string? organizerEmail)
    {
        lock (_lock)
        {
            var email = NormalizeEmail(organizerEmail);
            var source = _events.FirstOrDefault(x => x.Id == eventId);
            if (source is null)
            {
                return OperationResult.Fail("Событие не найдено.");
            }

            if (!CanManageEvent(email, source))
            {
                return OperationResult.Fail("Можно клонировать только свои события (или вы должны быть админом).");
            }

            var clone = new CityEvent
            {
                Id = _nextEventId++,
                Title = $"{source.Title} (копия)",
                ShortDescription = source.ShortDescription,
                FullDescription = source.FullDescription,
                Category = source.Category,
                Tags = [.. source.Tags],
                District = source.District,
                Format = source.Format,
                AgeRestriction = source.AgeRestriction,
                AccessibilityLabel = source.AccessibilityLabel,
                Date = source.Date.AddDays(7),
                Time = source.Time,
                Place = source.Place,
                VenueId = source.VenueId,
                Latitude = source.Latitude,
                Longitude = source.Longitude,
                Capacity = source.Capacity,
                PlannedAttendance = source.PlannedAttendance,
                RegistrationLimitPerUser = source.RegistrationLimitPerUser,
                RegistrationDeadline = source.RegistrationDeadline.AddDays(7),
                Price = source.Price,
                OrganizerEmail = source.OrganizerEmail,
                OrganizerName = source.OrganizerName,
                Status = EventStatus.Draft,
                IsRecurring = source.IsRecurring,
                RecurrenceRule = source.RecurrenceRule,
                ContactInfo = source.ContactInfo,
                ExternalLink = source.ExternalLink,
                CoverImageUrl = source.CoverImageUrl,
                GalleryImageUrls = [.. source.GalleryImageUrls],
                Assets = source.Assets.Select(x => new EventAsset
                {
                    Name = x.Name,
                    Url = x.Url,
                    Kind = x.Kind,
                    Description = x.Description
                }).ToList(),
                AllowComments = source.AllowComments,
                AllowReviews = source.AllowReviews,
                AllowGroupRegistration = source.AllowGroupRegistration,
                RequiresApproval = source.RequiresApproval,
                WaitlistEnabled = source.WaitlistEnabled,
                ParticipationRules = source.ParticipationRules,
                CancellationPolicy = source.CancellationPolicy,
                DataPolicy = source.DataPolicy,
                CreatedAtUtc = DateTime.UtcNow,
                UpdatedAtUtc = DateTime.UtcNow,
                Sessions = source.Sessions
                    .Select((session, idx) => new EventSession
                    {
                        Id = idx + 1,
                        Date = session.Date.AddDays(7),
                        StartTime = session.StartTime,
                        EndTime = session.EndTime
                    })
                    .ToList()
            };

            _events.Add(clone);
            AddAudit(email, GetRoleByEmail(email), "CloneEvent", "CityEvent", clone.Id, clone.Title);
            return OperationResult.Ok("Копия события создана как черновик.");
        }
    }

    public OperationResult DeleteEvent(int eventId, string? actorEmail)
    {
        lock (_lock)
        {
            var email = NormalizeEmail(actorEmail);
            var cityEvent = _events.FirstOrDefault(x => x.Id == eventId);
            if (cityEvent is null)
            {
                return OperationResult.Fail("Событие не найдено.");
            }

            if (!CanManageEvent(email, cityEvent))
            {
                return OperationResult.Fail("Недостаточно прав для удаления события.");
            }

            DeleteEventAssetsUnsafe(cityEvent);
            _events.Remove(cityEvent);
            _registrations.RemoveAll(x => x.EventId == eventId);
            _comments.RemoveAll(x => x.EventId == eventId);
            _reviews.RemoveAll(x => x.EventId == eventId);

            foreach (var favorites in _favoritesByUser.Values)
            {
                favorites.Remove(eventId);
            }

            IndexDirectories();
            AddAudit(email, GetRoleByEmail(email), "DeleteEvent", "CityEvent", cityEvent.Id, cityEvent.Title);
            return OperationResult.Ok("Событие удалено.");
        }
    }

    public OperationResult SubmitEventForModeration(int eventId, string? organizerEmail)
    {
        lock (_lock)
        {
            var email = NormalizeEmail(organizerEmail);
            var cityEvent = _events.FirstOrDefault(x => x.Id == eventId);
            if (cityEvent is null)
            {
                return OperationResult.Fail("Событие не найдено.");
            }

            if (!CanManageEvent(email, cityEvent))
            {
                return OperationResult.Fail("Недостаточно прав.");
            }

            if (cityEvent.Status is not EventStatus.Draft and not EventStatus.Rejected)
            {
                return OperationResult.Fail("На модерацию можно отправить только черновик или отклоненное событие.");
            }

            cityEvent.Status = EventStatus.SubmittedForReview;
            cityEvent.ModerationNote = string.Empty;
            cityEvent.UpdatedAtUtc = DateTime.UtcNow;

            AddAudit(email, GetRoleByEmail(email), "SubmitEventForModeration", "CityEvent", cityEvent.Id, cityEvent.Title);
            return OperationResult.Ok("Событие отправлено на модерацию.");
        }
    }

    public OperationResult CancelEventByOrganizer(int eventId, string? organizerEmail)
    {
        lock (_lock)
        {
            var email = NormalizeEmail(organizerEmail);
            var cityEvent = _events.FirstOrDefault(x => x.Id == eventId);
            if (cityEvent is null)
            {
                return OperationResult.Fail("Событие не найдено.");
            }

            if (!CanManageEvent(email, cityEvent))
            {
                return OperationResult.Fail("Недостаточно прав.");
            }

            if (cityEvent.Status is EventStatus.Completed or EventStatus.Archived)
            {
                return OperationResult.Fail("Завершенное или архивное событие отменить нельзя.");
            }

            cityEvent.Status = EventStatus.Cancelled;
            cityEvent.ModerationNote = "Отменено организатором.";
            cityEvent.UpdatedAtUtc = DateTime.UtcNow;

            NotifyParticipantsForEvent(cityEvent.Id, NotificationChannel.InApp, "Событие отменено", _systemSettings.EventCancelledTemplate);
            AddAudit(email, GetRoleByEmail(email), "CancelEvent", "CityEvent", cityEvent.Id, cityEvent.Title);
            return OperationResult.Ok("Событие отменено.");
        }
    }

    public OperationResult StartEvent(int eventId, string actorEmail)
    {
        lock (_lock)
        {
            var cityEvent = _events.FirstOrDefault(x => x.Id == eventId);
            if (cityEvent is null)
            {
                return OperationResult.Fail("Событие не найдено.");
            }

            if (!CanManageEvent(actorEmail, cityEvent))
            {
                return OperationResult.Fail("Недостаточно прав.");
            }

            if (cityEvent.Status is EventStatus.Cancelled or EventStatus.Completed or EventStatus.Archived)
            {
                return OperationResult.Fail("Событие в текущем статусе нельзя перевести в активное проведение.");
            }

            cityEvent.Status = EventStatus.InProgress;
            cityEvent.UpdatedAtUtc = DateTime.UtcNow;
            AddAudit(actorEmail, GetRoleByEmail(actorEmail), "StartEvent", "CityEvent", cityEvent.Id, cityEvent.Title);
            return OperationResult.Ok("Событие переведено в статус \"Идет\".");
        }
    }

    public OperationResult RescheduleEvent(int eventId, string actorEmail, DateOnly newDate, string newTime, string reason)
    {
        lock (_lock)
        {
            if (!TimeOnly.TryParse(newTime, out _))
            {
                return OperationResult.Fail("Неверный формат времени. Используйте HH:mm.");
            }

            var cityEvent = _events.FirstOrDefault(x => x.Id == eventId);
            if (cityEvent is null)
            {
                return OperationResult.Fail("Событие не найдено.");
            }

            if (!CanManageEvent(actorEmail, cityEvent))
            {
                return OperationResult.Fail("Недостаточно прав.");
            }

            cityEvent.Date = newDate;
            cityEvent.Time = newTime;
            cityEvent.Status = EventStatus.Rescheduled;
            cityEvent.ModerationNote = reason.Trim();
            cityEvent.UpdatedAtUtc = DateTime.UtcNow;

            NotifyParticipantsForEvent(cityEvent.Id, NotificationChannel.InApp, "Событие перенесено", _systemSettings.EventRescheduledTemplate);
            AddAudit(actorEmail, GetRoleByEmail(actorEmail), "RescheduleEvent", "CityEvent", cityEvent.Id, reason);
            return OperationResult.Ok("Событие перенесено.");
        }
    }

    public OperationResult CompleteEvent(int eventId, string actorEmail)
    {
        lock (_lock)
        {
            var cityEvent = _events.FirstOrDefault(x => x.Id == eventId);
            if (cityEvent is null)
            {
                return OperationResult.Fail("Событие не найдено.");
            }

            if (!CanManageEvent(actorEmail, cityEvent))
            {
                return OperationResult.Fail("Недостаточно прав.");
            }

            cityEvent.Status = EventStatus.Completed;
            cityEvent.UpdatedAtUtc = DateTime.UtcNow;

            foreach (var reg in _registrations.Where(x => x.EventId == eventId && x.Status == RegistrationStatus.Confirmed))
            {
                reg.Status = RegistrationStatus.Attended;
                reg.IsCheckedIn = true;
                reg.UpdatedAtUtc = DateTime.UtcNow;
            }

            AddAudit(actorEmail, GetRoleByEmail(actorEmail), "CompleteEvent", "CityEvent", cityEvent.Id, cityEvent.Title);
            return OperationResult.Ok("Событие переведено в завершенные.");
        }
    }

    public OperationResult ArchiveEvent(int eventId, string actorEmail)
    {
        lock (_lock)
        {
            var cityEvent = _events.FirstOrDefault(x => x.Id == eventId);
            if (cityEvent is null)
            {
                return OperationResult.Fail("Событие не найдено.");
            }

            if (!CanManageEvent(actorEmail, cityEvent))
            {
                return OperationResult.Fail("Недостаточно прав.");
            }

            cityEvent.Status = EventStatus.Archived;
            cityEvent.UpdatedAtUtc = DateTime.UtcNow;

            AddAudit(actorEmail, GetRoleByEmail(actorEmail), "ArchiveEvent", "CityEvent", cityEvent.Id, cityEvent.Title);
            return OperationResult.Ok("Событие архивировано.");
        }
    }

    public OperationResult ApproveEvent(int eventId, string adminNote, string adminEmail)
    {
        lock (_lock)
        {
            if (!IsAdmin(adminEmail))
            {
                return OperationResult.Fail("Недостаточно прав.");
            }

            var cityEvent = _events.FirstOrDefault(x => x.Id == eventId);
            if (cityEvent is null)
            {
                return OperationResult.Fail("Событие не найдено.");
            }

            if (cityEvent.Status != EventStatus.SubmittedForReview)
            {
                return OperationResult.Fail("Это событие не находится в очереди модерации.");
            }

            cityEvent.Status = EventStatus.Published;
            cityEvent.ModerationNote = string.IsNullOrWhiteSpace(adminNote)
                ? "Одобрено администратором."
                : adminNote.Trim();
            cityEvent.UpdatedAtUtc = DateTime.UtcNow;

            PushNotification(cityEvent.OrganizerEmail, NotificationChannel.InApp, "Событие одобрено", _systemSettings.EventApprovedTemplate);
            NotifyCategorySubscribersForEvent(cityEvent, "Новое событие по интересам", $"Появилось новое мероприятие в категории \"{cityEvent.Category}\": {cityEvent.Title}");
            AddAudit(adminEmail, AppRole.Admin, "ApproveEvent", "CityEvent", cityEvent.Id, cityEvent.Title);
            return OperationResult.Ok("Событие опубликовано.");
        }
    }

    public OperationResult RejectEvent(int eventId, string adminNote, string adminEmail)
    {
        lock (_lock)
        {
            if (!IsAdmin(adminEmail))
            {
                return OperationResult.Fail("Недостаточно прав.");
            }

            var cityEvent = _events.FirstOrDefault(x => x.Id == eventId);
            if (cityEvent is null)
            {
                return OperationResult.Fail("Событие не найдено.");
            }

            if (cityEvent.Status != EventStatus.SubmittedForReview)
            {
                return OperationResult.Fail("Это событие не находится в очереди модерации.");
            }

            cityEvent.Status = EventStatus.Rejected;
            cityEvent.ModerationNote = string.IsNullOrWhiteSpace(adminNote)
                ? "Отклонено администратором без комментария."
                : adminNote.Trim();
            cityEvent.UpdatedAtUtc = DateTime.UtcNow;

            PushNotification(cityEvent.OrganizerEmail, NotificationChannel.InApp, "Событие отклонено", _systemSettings.EventRejectedTemplate);
            AddAudit(adminEmail, AppRole.Admin, "RejectEvent", "CityEvent", cityEvent.Id, cityEvent.Title);
            return OperationResult.Ok("Событие отклонено.");
        }
    }

    public OperationResult RegisterForEvent(RegistrationFormModel form)
    {
        lock (_lock)
        {
            if (form.EventId is null)
            {
                return OperationResult.Fail("Выберите событие.");
            }

            if (!form.ConsentAccepted)
            {
                return OperationResult.Fail("Необходимо согласие на обработку данных.");
            }

            var email = NormalizeEmail(form.Email);
            var user = _users.FirstOrDefault(x => x.Email.Equals(email, StringComparison.OrdinalIgnoreCase));
            if (user is null)
            {
                return OperationResult.Fail("Для регистрации на событие требуется аккаунт.");
            }

            if (user.IsBlocked)
            {
                return OperationResult.Fail("Аккаунт заблокирован, регистрация недоступна.");
            }

            var cityEvent = _events.FirstOrDefault(x => x.Id == form.EventId.Value);
            if (cityEvent is null || cityEvent.Status is not (EventStatus.Published or EventStatus.Rescheduled))
            {
                return OperationResult.Fail("Регистрация доступна только на опубликованные события.");
            }

            if (DateOnly.FromDateTime(DateTime.UtcNow) > cityEvent.RegistrationDeadline)
            {
                return OperationResult.Fail("Срок регистрации на это событие истек.");
            }

            if (form.GroupSize > 1 && !cityEvent.AllowGroupRegistration)
            {
                return OperationResult.Fail("Групповая регистрация на это событие отключена.");
            }

            var alreadyBooked = _registrations
                .Where(x => x.EventId == cityEvent.Id && x.Email.Equals(email, StringComparison.OrdinalIgnoreCase))
                .Where(x => x.Status is not RegistrationStatus.Cancelled and not RegistrationStatus.Rejected)
                .Sum(x => x.GroupSize);

            if (cityEvent.RegistrationLimitPerUser > 0 && alreadyBooked + form.GroupSize > cityEvent.RegistrationLimitPerUser)
            {
                return OperationResult.Fail($"Лимит на пользователя: {cityEvent.RegistrationLimitPerUser}.");
            }

            var availableSeats = GetAvailableSeatsUnsafe(cityEvent.Id);
            RegistrationStatus status;

            if (cityEvent.RequiresApproval)
            {
                status = RegistrationStatus.Created;
            }
            else if (availableSeats >= form.GroupSize)
            {
                status = RegistrationStatus.Confirmed;
            }
            else if (cityEvent.WaitlistEnabled)
            {
                status = RegistrationStatus.WaitingList;
            }
            else
            {
                return OperationResult.Fail("Свободных мест нет.");
            }

            var registration = new ParticipantRegistration
            {
                Id = _nextRegistrationId++,
                EventId = cityEvent.Id,
                EventTitle = cityEvent.Title,
                Name = form.Name.Trim(),
                Email = email,
                GroupSize = form.GroupSize,
                Status = status,
                IsCheckedIn = false,
                QrToken = Guid.NewGuid().ToString("N"),
                Answers =
                [
                    new RegistrationAnswer
                    {
                        Question = "Комментарий/пожелания участника",
                        Answer = form.CustomAnswer.Trim()
                    }
                ],
                CreatedAtUtc = DateTime.UtcNow,
                UpdatedAtUtc = DateTime.UtcNow
            };

            _registrations.Add(registration);

            var message = status switch
            {
                RegistrationStatus.WaitingList => "Мест нет: вы добавлены в лист ожидания.",
                RegistrationStatus.Created => "Заявка создана и ожидает подтверждения организатором.",
                _ => "Регистрация подтверждена. QR-билет сформирован."
            };

            PushNotification(email, NotificationChannel.InApp, "Статус регистрации", message);
            AddAudit(email, user.Role, "RegisterForEvent", "ParticipantRegistration", registration.Id, cityEvent.Title);

            return OperationResult.Ok(message);
        }
    }

    public IReadOnlyList<ParticipantRegistration> GetRegistrationsForUser(string? email)
    {
        lock (_lock)
        {
            var normalized = NormalizeEmail(email);
            return _registrations
                .Where(x => x.Email.Equals(normalized, StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(x => x.CreatedAtUtc)
                .ToList();
        }
    }

    public IReadOnlyList<CityEvent> GetVisitedEvents(string? email)
    {
        lock (_lock)
        {
            var normalized = NormalizeEmail(email);
            var visitedEventIds = _registrations
                .Where(x => x.Email.Equals(normalized, StringComparison.OrdinalIgnoreCase))
                .Where(x => x.Status == RegistrationStatus.Attended)
                .Select(x => x.EventId)
                .Distinct()
                .ToHashSet();

            return _events
                .Where(x => visitedEventIds.Contains(x.Id))
                .OrderByDescending(x => x.Date)
                .ThenBy(x => x.Title)
                .ToList();
        }
    }

    public IReadOnlyList<ParticipantRegistration> GetRegistrationsForEvent(int eventId)
    {
        lock (_lock)
        {
            return _registrations
                .Where(x => x.EventId == eventId)
                .OrderByDescending(x => x.CreatedAtUtc)
                .ToList();
        }
    }

    public OperationResult CancelMyRegistration(int registrationId, string? email)
    {
        lock (_lock)
        {
            var normalized = NormalizeEmail(email);
            var registration = _registrations.FirstOrDefault(x => x.Id == registrationId);
            if (registration is null)
            {
                return OperationResult.Fail("Регистрация не найдена.");
            }

            if (!registration.Email.Equals(normalized, StringComparison.OrdinalIgnoreCase))
            {
                return OperationResult.Fail("Можно отменить только собственную регистрацию.");
            }

            if (registration.Status is RegistrationStatus.Cancelled or RegistrationStatus.Attended)
            {
                return OperationResult.Fail("Эту регистрацию уже нельзя отменить.");
            }

            registration.Status = RegistrationStatus.Cancelled;
            registration.UpdatedAtUtc = DateTime.UtcNow;

            PromoteFromWaitlistUnsafe(registration.EventId);

            PushNotification(registration.Email, NotificationChannel.InApp, "Регистрация отменена", "Вы отменили участие в событии.");
            AddAudit(registration.Email, GetRoleByEmail(registration.Email), "CancelMyRegistration", "ParticipantRegistration", registration.Id, registration.EventTitle);
            return OperationResult.Ok("Регистрация отменена.");
        }
    }

    public OperationResult UpdateRegistrationStatusByOrganizer(int registrationId, string? actorEmail, RegistrationStatus status)
    {
        lock (_lock)
        {
            var email = NormalizeEmail(actorEmail);
            var registration = _registrations.FirstOrDefault(x => x.Id == registrationId);
            if (registration is null)
            {
                return OperationResult.Fail("Регистрация не найдена.");
            }

            var cityEvent = _events.FirstOrDefault(x => x.Id == registration.EventId);
            if (cityEvent is null)
            {
                return OperationResult.Fail("Событие регистрации не найдено.");
            }

            if (!CanManageEvent(email, cityEvent))
            {
                return OperationResult.Fail("Недостаточно прав для изменения статуса регистрации.");
            }

            if (status == RegistrationStatus.Confirmed)
            {
                var available = GetAvailableSeatsUnsafe(cityEvent.Id);
                if (available < registration.GroupSize)
                {
                    return OperationResult.Fail("Недостаточно мест для подтверждения.");
                }
            }

            registration.Status = status;
            registration.UpdatedAtUtc = DateTime.UtcNow;

            if (status == RegistrationStatus.Attended)
            {
                registration.IsCheckedIn = true;
            }

            if (status is RegistrationStatus.Cancelled or RegistrationStatus.Rejected)
            {
                PromoteFromWaitlistUnsafe(cityEvent.Id);
            }

            PushNotification(registration.Email, NotificationChannel.InApp, "Изменен статус регистрации", $"Новый статус: {status}");
            AddAudit(email, GetRoleByEmail(email), "UpdateRegistrationStatus", "ParticipantRegistration", registration.Id, status.ToString());

            return OperationResult.Ok("Статус регистрации обновлен.");
        }
    }

    public OperationResult CheckInParticipantByQr(string qrToken, string actorEmail)
    {
        lock (_lock)
        {
            var registration = _registrations.FirstOrDefault(x => x.QrToken.Equals(qrToken, StringComparison.OrdinalIgnoreCase));
            if (registration is null)
            {
                return OperationResult.Fail("QR-код не найден.");
            }

            return UpdateRegistrationStatusByOrganizer(registration.Id, actorEmail, RegistrationStatus.Attended);
        }
    }

    public OperationResult SendAnnouncementToParticipants(EventAnnouncementFormModel form, string organizerEmail)
    {
        lock (_lock)
        {
            if (form.EventId is null)
            {
                return OperationResult.Fail("Выберите событие.");
            }

            var cityEvent = _events.FirstOrDefault(x => x.Id == form.EventId.Value);
            if (cityEvent is null)
            {
                return OperationResult.Fail("Событие не найдено.");
            }

            if (!CanManageEvent(organizerEmail, cityEvent))
            {
                return OperationResult.Fail("Недостаточно прав для рассылки.");
            }

            var recipients = _registrations
                .Where(x => x.EventId == cityEvent.Id)
                .Where(x => x.Status is RegistrationStatus.Confirmed or RegistrationStatus.Created or RegistrationStatus.WaitingList)
                .Select(x => x.Email)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            foreach (var recipient in recipients)
            {
                PushNotification(recipient, NotificationChannel.InApp, form.Subject.Trim(), form.Message.Trim());
            }

            AddAudit(organizerEmail, GetRoleByEmail(organizerEmail), "SendAnnouncement", "CityEvent", cityEvent.Id, $"Recipients={recipients.Count}");
            return OperationResult.Ok($"Рассылка отправлена: {recipients.Count} участникам.");
        }
    }

    public IReadOnlyCollection<int> GetFavoriteEventIds(string? email)
    {
        lock (_lock)
        {
            var key = NormalizeEmail(email);
            if (!_favoritesByUser.TryGetValue(key, out var set))
            {
                return [];
            }

            return set.ToArray();
        }
    }

    public IReadOnlyList<CityEvent> GetFavoriteEvents(string? email)
    {
        lock (_lock)
        {
            var key = NormalizeEmail(email);
            if (!_favoritesByUser.TryGetValue(key, out var set))
            {
                return [];
            }

            return _events
                .Where(x => set.Contains(x.Id))
                .OrderBy(x => x.Date)
                .ToList();
        }
    }

    public void ToggleFavorite(string? email, int eventId)
    {
        lock (_lock)
        {
            var key = NormalizeEmail(email);
            if (string.IsNullOrWhiteSpace(key) || !_events.Any(x => x.Id == eventId))
            {
                return;
            }

            if (!_favoritesByUser.TryGetValue(key, out var set))
            {
                set = [];
                _favoritesByUser[key] = set;
            }

            if (!set.Add(eventId))
            {
                set.Remove(eventId);
            }

            AddAudit(key, GetRoleByEmail(key), "ToggleFavorite", "CityEvent", eventId, set.Contains(eventId) ? "Added" : "Removed");
        }
    }

    public IReadOnlyCollection<string> GetCategorySubscriptions(string? email)
    {
        lock (_lock)
        {
            var key = NormalizeEmail(email);
            if (!_subscriptionsByUser.TryGetValue(key, out var set))
            {
                return [];
            }

            return set.OrderBy(x => x).ToArray();
        }
    }

    public void ToggleCategorySubscription(string? email, string category)
    {
        lock (_lock)
        {
            var key = NormalizeEmail(email);
            if (string.IsNullOrWhiteSpace(key) || string.IsNullOrWhiteSpace(category))
            {
                return;
            }

            if (!_subscriptionsByUser.TryGetValue(key, out var set))
            {
                set = [];
                _subscriptionsByUser[key] = set;
            }

            if (!set.Add(category))
            {
                set.Remove(category);
            }

            AddAudit(key, GetRoleByEmail(key), "ToggleCategorySubscription", "Category", 0, category);
        }
    }

    public UserNotificationSettings GetNotificationSettings(string? email)
    {
        lock (_lock)
        {
            var key = NormalizeEmail(email);
            if (string.IsNullOrWhiteSpace(key))
            {
                return new UserNotificationSettings();
            }

            if (!_notificationSettingsByEmail.TryGetValue(key, out var settings))
            {
                settings = new UserNotificationSettings();
                _notificationSettingsByEmail[key] = settings;
            }

            return new UserNotificationSettings
            {
                EmailEnabled = settings.EmailEnabled,
                PushEnabled = settings.PushEnabled,
                TelegramEnabled = settings.TelegramEnabled,
                InAppEnabled = settings.InAppEnabled,
                ReminderHoursBefore = settings.ReminderHoursBefore,
                TelegramHandle = settings.TelegramHandle
            };
        }
    }

    public OperationResult SaveNotificationSettings(string? email, UserNotificationSettings settings)
    {
        lock (_lock)
        {
            var key = NormalizeEmail(email);
            if (string.IsNullOrWhiteSpace(key))
            {
                return OperationResult.Fail("Требуется авторизация.");
            }

            _notificationSettingsByEmail[key] = settings;
            AddAudit(key, GetRoleByEmail(key), "SaveNotificationSettings", "UserSettings", 0, "Обновлены каналы уведомлений.");
            return OperationResult.Ok("Настройки уведомлений сохранены.");
        }
    }

    public IReadOnlyList<UserNotification> GetNotificationsForUser(string? email)
    {
        lock (_lock)
        {
            var key = NormalizeEmail(email);
            return _notifications
                .Where(x => x.RecipientEmail.Equals(key, StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(x => x.CreatedAtUtc)
                .ToList();
        }
    }

    public void MarkNotificationRead(int notificationId, string? email)
    {
        lock (_lock)
        {
            var key = NormalizeEmail(email);
            var notification = _notifications
                .FirstOrDefault(x => x.Id == notificationId && x.RecipientEmail.Equals(key, StringComparison.OrdinalIgnoreCase));

            if (notification is null)
            {
                return;
            }

            notification.IsRead = true;
            AddAudit(key, GetRoleByEmail(key), "ReadNotification", "UserNotification", notification.Id, notification.Title);
        }
    }

    public OperationResult DeleteNotification(int notificationId, string? email)
    {
        lock (_lock)
        {
            var key = NormalizeEmail(email);
            var notification = _notifications
                .FirstOrDefault(x => x.Id == notificationId && x.RecipientEmail.Equals(key, StringComparison.OrdinalIgnoreCase));

            if (notification is null)
            {
                return OperationResult.Fail("Уведомление не найдено.");
            }

            _notifications.Remove(notification);
            AddAudit(key, GetRoleByEmail(key), "DeleteNotification", "UserNotification", notification.Id, notification.Title);
            return OperationResult.Ok("Уведомление удалено.");
        }
    }

    public IReadOnlyList<EventComment> GetCommentsForEvent(int eventId, bool includeHidden)
    {
        lock (_lock)
        {
            var query = _comments.Where(x => x.EventId == eventId);
            if (!includeHidden)
            {
                query = query.Where(x => !x.IsHidden);
            }

            return query
                .OrderByDescending(x => x.CreatedAtUtc)
                .ToList();
        }
    }

    public OperationResult AddComment(int eventId, string authorEmail, string authorName, string text)
    {
        lock (_lock)
        {
            var email = NormalizeEmail(authorEmail);
            var cityEvent = _events.FirstOrDefault(x => x.Id == eventId);
            if (cityEvent is null)
            {
                return OperationResult.Fail("Событие не найдено.");
            }

            if (!cityEvent.AllowComments)
            {
                return OperationResult.Fail("Комментарии для этого события отключены.");
            }

            if (string.IsNullOrWhiteSpace(email))
            {
                return OperationResult.Fail("Требуется авторизация.");
            }

            var today = DateTime.UtcNow;
            var commentsForLastHour = _comments
                .Count(x => x.AuthorEmail.Equals(email, StringComparison.OrdinalIgnoreCase) && x.CreatedAtUtc > today.AddHours(-1));

            if (commentsForLastHour >= _systemSettings.AntiSpamMaxCommentsPerHour)
            {
                return OperationResult.Fail("Превышен лимит комментариев за час.");
            }

            var comment = new EventComment
            {
                Id = _nextCommentId++,
                EventId = eventId,
                AuthorEmail = email,
                AuthorName = authorName,
                Text = text.Trim(),
                CreatedAtUtc = DateTime.UtcNow,
                IsHidden = false
            };

            _comments.Add(comment);
            AddAudit(email, GetRoleByEmail(email), "AddComment", "EventComment", comment.Id, cityEvent.Title);
            return OperationResult.Ok("Комментарий добавлен.");
        }
    }

    public IReadOnlyList<EventReview> GetReviewsForEvent(int eventId, bool includeHidden)
    {
        lock (_lock)
        {
            var query = _reviews.Where(x => x.EventId == eventId);
            if (!includeHidden)
            {
                query = query.Where(x => !x.IsHidden);
            }

            return query
                .OrderByDescending(x => x.CreatedAtUtc)
                .ToList();
        }
    }

    public OperationResult AddReview(int eventId, string authorEmail, string authorName, int rating, string text)
    {
        lock (_lock)
        {
            if (rating is < 1 or > 5)
            {
                return OperationResult.Fail("Оценка должна быть от 1 до 5.");
            }

            var email = NormalizeEmail(authorEmail);
            if (string.IsNullOrWhiteSpace(email))
            {
                return OperationResult.Fail("Требуется авторизация.");
            }

            var cityEvent = _events.FirstOrDefault(x => x.Id == eventId);
            if (cityEvent is null)
            {
                return OperationResult.Fail("Событие не найдено.");
            }

            if (!cityEvent.AllowReviews)
            {
                return OperationResult.Fail("Отзывы для этого события отключены.");
            }

            var canReview = _registrations.Any(x =>
                x.EventId == eventId &&
                x.Email.Equals(email, StringComparison.OrdinalIgnoreCase) &&
                x.Status is RegistrationStatus.Attended or RegistrationStatus.Confirmed) ||
                cityEvent.Status is EventStatus.Completed or EventStatus.Archived;

            if (!canReview)
            {
                return OperationResult.Fail("Оставить отзыв можно после участия в событии.");
            }

            var review = new EventReview
            {
                Id = _nextReviewId++,
                EventId = eventId,
                AuthorEmail = email,
                AuthorName = authorName,
                Rating = rating,
                Text = text.Trim(),
                IsHidden = false,
                CreatedAtUtc = DateTime.UtcNow
            };

            _reviews.Add(review);
            AddAudit(email, GetRoleByEmail(email), "AddReview", "EventReview", review.Id, cityEvent.Title);
            return OperationResult.Ok("Отзыв добавлен.");
        }
    }

    public OperationResult ModerateComment(int commentId, bool hide, string adminEmail)
    {
        lock (_lock)
        {
            if (!IsAdmin(adminEmail))
            {
                return OperationResult.Fail("Недостаточно прав.");
            }

            var comment = _comments.FirstOrDefault(x => x.Id == commentId);
            if (comment is null)
            {
                return OperationResult.Fail("Комментарий не найден.");
            }

            comment.IsHidden = hide;
            AddAudit(adminEmail, AppRole.Admin, "ModerateComment", "EventComment", comment.Id, hide ? "Hidden" : "Shown");
            return OperationResult.Ok(hide ? "Комментарий скрыт." : "Комментарий опубликован.");
        }
    }

    public OperationResult DeleteComment(int commentId, string adminEmail)
    {
        lock (_lock)
        {
            if (!IsAdmin(adminEmail))
            {
                return OperationResult.Fail("Недостаточно прав.");
            }

            var comment = _comments.FirstOrDefault(x => x.Id == commentId);
            if (comment is null)
            {
                return OperationResult.Fail("Комментарий не найден.");
            }

            _comments.Remove(comment);
            AddAudit(adminEmail, AppRole.Admin, "DeleteComment", "EventComment", comment.Id, comment.Text);
            return OperationResult.Ok("Комментарий удален.");
        }
    }

    public OperationResult ModerateReview(int reviewId, bool hide, string adminEmail)
    {
        lock (_lock)
        {
            if (!IsAdmin(adminEmail))
            {
                return OperationResult.Fail("Недостаточно прав.");
            }

            var review = _reviews.FirstOrDefault(x => x.Id == reviewId);
            if (review is null)
            {
                return OperationResult.Fail("Отзыв не найден.");
            }

            review.IsHidden = hide;
            AddAudit(adminEmail, AppRole.Admin, "ModerateReview", "EventReview", review.Id, hide ? "Hidden" : "Shown");
            return OperationResult.Ok(hide ? "Отзыв скрыт." : "Отзыв опубликован.");
        }
    }

    public OperationResult DeleteReview(int reviewId, string adminEmail)
    {
        lock (_lock)
        {
            if (!IsAdmin(adminEmail))
            {
                return OperationResult.Fail("Недостаточно прав.");
            }

            var review = _reviews.FirstOrDefault(x => x.Id == reviewId);
            if (review is null)
            {
                return OperationResult.Fail("Отзыв не найден.");
            }

            _reviews.Remove(review);
            AddAudit(adminEmail, AppRole.Admin, "DeleteReview", "EventReview", review.Id, review.Text);
            return OperationResult.Ok("Отзыв удален.");
        }
    }

    public IReadOnlyList<ContentReport> GetReports(ReportStatus? status = null)
    {
        lock (_lock)
        {
            var query = _reports.AsEnumerable();
            if (status.HasValue)
            {
                query = query.Where(x => x.Status == status.Value);
            }

            return query
                .OrderByDescending(x => x.CreatedAtUtc)
                .ToList();
        }
    }

    public OperationResult CreateReport(string reporterEmail, string targetType, int targetId, string reason)
    {
        lock (_lock)
        {
            var email = NormalizeEmail(reporterEmail);
            if (string.IsNullOrWhiteSpace(email))
            {
                return OperationResult.Fail("Требуется авторизация.");
            }

            if (string.IsNullOrWhiteSpace(reason))
            {
                return OperationResult.Fail("Укажите причину жалобы.");
            }

            var report = new ContentReport
            {
                Id = _nextReportId++,
                ReporterEmail = email,
                TargetType = targetType.Trim(),
                TargetId = targetId,
                Reason = reason.Trim(),
                Status = ReportStatus.Open,
                CreatedAtUtc = DateTime.UtcNow
            };

            _reports.Add(report);
            AddAudit(email, GetRoleByEmail(email), "CreateReport", "ContentReport", report.Id, report.TargetType);
            return OperationResult.Ok("Жалоба отправлена администратору.");
        }
    }

    public OperationResult SetReportStatus(int reportId, ReportStatus status, string adminEmail, string note)
    {
        lock (_lock)
        {
            if (!IsAdmin(adminEmail))
            {
                return OperationResult.Fail("Недостаточно прав.");
            }

            var report = _reports.FirstOrDefault(x => x.Id == reportId);
            if (report is null)
            {
                return OperationResult.Fail("Жалоба не найдена.");
            }

            report.Status = status;
            report.ResolutionNote = note.Trim();

            AddAudit(adminEmail, AppRole.Admin, "SetReportStatus", "ContentReport", report.Id, status.ToString());
            return OperationResult.Ok("Статус жалобы обновлен.");
        }
    }

    public OperationResult DeleteReport(int reportId, string adminEmail)
    {
        lock (_lock)
        {
            if (!IsAdmin(adminEmail))
            {
                return OperationResult.Fail("Недостаточно прав.");
            }

            var report = _reports.FirstOrDefault(x => x.Id == reportId);
            if (report is null)
            {
                return OperationResult.Fail("Жалоба не найдена.");
            }

            _reports.Remove(report);
            AddAudit(adminEmail, AppRole.Admin, "DeleteReport", "ContentReport", report.Id, report.TargetType);
            return OperationResult.Ok("Жалоба удалена.");
        }
    }

    public DashboardMetrics GetDashboardMetrics()
    {
        lock (_lock)
        {
            return new DashboardMetrics
            {
                TotalEvents = _events.Count,
                PublishedEvents = _events.Count(x => x.Status is EventStatus.Published or EventStatus.Rescheduled or EventStatus.InProgress),
                DraftEvents = _events.Count(x => x.Status == EventStatus.Draft),
                PendingModerationEvents = _events.Count(x => x.Status == EventStatus.SubmittedForReview),
                TotalRegistrations = _registrations.Count,
                WaitingListRegistrations = _registrations.Count(x => x.Status == RegistrationStatus.WaitingList),
                TotalUsers = _users.Count,
                BlockedUsers = _users.Count(x => x.IsBlocked),
                OpenReports = _reports.Count(x => x.Status == ReportStatus.Open || x.Status == ReportStatus.InProgress),
                TotalVenues = _venues.Count
            };
        }
    }

    public AnalyticsReportBundle GetAnalyticsReports(DateOnly periodFrom, DateOnly periodTo, int horizonMonths)
    {
        lock (_lock)
        {
            var periodEvents = _events
                .Where(x => x.Date >= periodFrom && x.Date <= periodTo)
                .ToList();

            var activeStatuses = new[]
            {
                RegistrationStatus.Created,
                RegistrationStatus.Confirmed,
                RegistrationStatus.Attended
            };

            var participantsByCategory = periodEvents
                .GroupJoin(
                    _registrations.Where(x => activeStatuses.Contains(x.Status)),
                    cityEvent => cityEvent.Id,
                    registration => registration.EventId,
                    (cityEvent, registrations) => new
                    {
                        cityEvent.Category,
                        Participants = registrations.Sum(x => x.GroupSize)
                    })
                .GroupBy(x => x.Category)
                .Select(group => new ParticipantsByCategoryReportItem
                {
                    Category = group.Key,
                    EventCount = group.Count(),
                    ParticipantCount = group.Sum(x => x.Participants)
                })
                .OrderByDescending(x => x.ParticipantCount)
                .ThenBy(x => x.Category)
                .ToList();

            var venueLoad = periodEvents
                .Where(x => x.Status is EventStatus.Published or EventStatus.Rescheduled or EventStatus.InProgress or EventStatus.Completed or EventStatus.Archived)
                .GroupBy(x => new { x.Place, x.District })
                .Select(group =>
                {
                    var registered = group.Sum(x => GetRegisteredParticipantsCount(x.Id));
                    var actual = group.Sum(x => GetActualAttendanceCount(x.Id));
                    var capacity = group.Sum(x => x.Capacity);

                    return new VenueLoadReportItem
                    {
                        Venue = group.Key.Place,
                        District = group.Key.District,
                        EventCount = group.Count(),
                        RegisteredParticipants = registered,
                        ActualAttendance = actual,
                        Capacity = capacity,
                        RegistrationLoadPercent = capacity <= 0 ? 0 : decimal.Round(registered * 100m / capacity, 1)
                    };
                })
                .OrderByDescending(x => x.RegisteredParticipants)
                .ThenByDescending(x => x.EventCount)
                .ThenBy(x => x.Venue)
                .ToList();

            var organizerPerformance = _events
                .GroupBy(x => new { x.OrganizerName, x.OrganizerEmail })
                .Select(group => new OrganizerPerformanceReportItem
                {
                    OrganizerName = group.Key.OrganizerName,
                    OrganizerEmail = group.Key.OrganizerEmail,
                    CreatedEvents = group.Count(x => DateOnly.FromDateTime(x.CreatedAtUtc) >= periodFrom && DateOnly.FromDateTime(x.CreatedAtUtc) <= periodTo),
                    ApprovedEvents = group.Count(x => x.Date >= periodFrom && x.Date <= periodTo && (x.Status is EventStatus.Published or EventStatus.Rescheduled or EventStatus.InProgress or EventStatus.Completed or EventStatus.Archived)),
                    SuccessfulEvents = group.Count(x => x.Date >= periodFrom && x.Date <= periodTo && (x.Status is EventStatus.Completed or EventStatus.Archived))
                })
                .OrderByDescending(x => x.SuccessfulEvents)
                .ThenByDescending(x => x.CreatedEvents)
                .ThenBy(x => x.OrganizerName)
                .ToList();

            var attendanceVariance = periodEvents
                .Where(x => x.Status is EventStatus.Completed or EventStatus.Archived)
                .Select(cityEvent =>
                {
                    var registered = GetRegisteredParticipantsCount(cityEvent.Id);
                    var actual = GetActualAttendanceCount(cityEvent.Id);
                    var planned = cityEvent.PlannedAttendance > 0 ? cityEvent.PlannedAttendance : cityEvent.Capacity;

                    return new AttendanceVarianceReportItem
                    {
                        EventTitle = cityEvent.Title,
                        OrganizerName = cityEvent.OrganizerName,
                        Date = cityEvent.Date,
                        PlannedParticipants = planned,
                        RegisteredParticipants = registered,
                        ActualAttendance = actual,
                        AttendanceVsPlanPercent = planned <= 0 ? 0 : decimal.Round(actual * 100m / planned, 1)
                    };
                })
                .OrderByDescending(x => x.Date)
                .ThenBy(x => x.EventTitle)
                .ToList();

            var rangeEnd = DateOnly.FromDateTime(DateTime.Today).AddMonths(Math.Max(1, horizonMonths));
            var approvedEventsPlan = _events
                .Where(x => x.Date >= DateOnly.FromDateTime(DateTime.Today) && x.Date <= rangeEnd)
                .Where(x => x.Status is EventStatus.Published or EventStatus.Rescheduled or EventStatus.InProgress)
                .OrderBy(x => x.Date)
                .ThenBy(x => x.Time)
                .Select(x => new ApprovedEventsPlanReportItem
                {
                    Title = x.Title,
                    Category = x.Category,
                    OrganizerName = x.OrganizerName,
                    Venue = x.Place,
                    Date = x.Date,
                    Time = x.Time
                })
                .ToList();

            return new AnalyticsReportBundle
            {
                ParticipantsByCategory = participantsByCategory,
                VenueLoad = venueLoad,
                OrganizerPerformance = organizerPerformance,
                AttendanceVariance = attendanceVariance,
                ApprovedEventsPlan = approvedEventsPlan
            };
        }
    }

    public SystemSettingsModel GetSystemSettings()
    {
        lock (_lock)
        {
            return new SystemSettingsModel
            {
                MaxFileUploadMb = _systemSettings.MaxFileUploadMb,
                AntiSpamMaxCommentsPerHour = _systemSettings.AntiSpamMaxCommentsPerHour,
                AllowScheduledPublishing = _systemSettings.AllowScheduledPublishing,
                EventApprovedTemplate = _systemSettings.EventApprovedTemplate,
                EventRejectedTemplate = _systemSettings.EventRejectedTemplate,
                EventRescheduledTemplate = _systemSettings.EventRescheduledTemplate,
                EventCancelledTemplate = _systemSettings.EventCancelledTemplate
            };
        }
    }

    public OperationResult UpdateSystemSettings(string adminEmail, SystemSettingsModel settings)
    {
        lock (_lock)
        {
            if (!IsAdmin(adminEmail))
            {
                return OperationResult.Fail("Недостаточно прав.");
            }

            _systemSettings = settings;
            AddAudit(adminEmail, AppRole.Admin, "UpdateSystemSettings", "SystemSettings", 0, "Системные настройки обновлены.");
            return OperationResult.Ok("Системные настройки сохранены.");
        }
    }

    public IReadOnlyList<AuditLogEntry> GetAuditLog(int limit = 200)
    {
        lock (_lock)
        {
            return _auditLog
                .OrderByDescending(x => x.CreatedAtUtc)
                .Take(limit)
                .ToList();
        }
    }

    public string BuildAnalyticsCsv(AnalyticsReportKind reportKind, DateOnly periodFrom, DateOnly periodTo, int horizonMonths, string actorEmail)
    {
        lock (_lock)
        {
            if (!IsAdmin(actorEmail))
            {
                return "report,access_denied";
            }

            var reports = GetAnalyticsReports(periodFrom, periodTo, horizonMonths);
            var sb = new StringBuilder();

            switch (reportKind)
            {
                case AnalyticsReportKind.ParticipantsByCategory:
                    sb.AppendLine("category,event_count,participant_count");
                    foreach (var item in reports.ParticipantsByCategory)
                    {
                        sb.AppendLine($"{CsvSafe(item.Category)},{item.EventCount},{item.ParticipantCount}");
                    }
                    break;

                case AnalyticsReportKind.VenueLoad:
                    sb.AppendLine("venue,district,event_count,registered_participants,actual_attendance,capacity,registration_load_percent");
                    foreach (var item in reports.VenueLoad)
                    {
                        sb.AppendLine($"{CsvSafe(item.Venue)},{CsvSafe(item.District)},{item.EventCount},{item.RegisteredParticipants},{item.ActualAttendance},{item.Capacity},{item.RegistrationLoadPercent}");
                    }
                    break;

                case AnalyticsReportKind.OrganizerPerformance:
                    sb.AppendLine("organizer_name,organizer_email,created_events,approved_events,successful_events");
                    foreach (var item in reports.OrganizerPerformance)
                    {
                        sb.AppendLine($"{CsvSafe(item.OrganizerName)},{CsvSafe(item.OrganizerEmail)},{item.CreatedEvents},{item.ApprovedEvents},{item.SuccessfulEvents}");
                    }
                    break;

                case AnalyticsReportKind.AttendanceVariance:
                    sb.AppendLine("event_title,organizer_name,date,planned_participants,registered_participants,actual_attendance,attendance_vs_plan_percent");
                    foreach (var item in reports.AttendanceVariance)
                    {
                        sb.AppendLine($"{CsvSafe(item.EventTitle)},{CsvSafe(item.OrganizerName)},{item.Date:yyyy-MM-dd},{item.PlannedParticipants},{item.RegisteredParticipants},{item.ActualAttendance},{item.AttendanceVsPlanPercent}");
                    }
                    break;

                case AnalyticsReportKind.ApprovedEventsPlan:
                    sb.AppendLine("title,category,organizer_name,venue,date,time");
                    foreach (var item in reports.ApprovedEventsPlan)
                    {
                        sb.AppendLine($"{CsvSafe(item.Title)},{CsvSafe(item.Category)},{CsvSafe(item.OrganizerName)},{CsvSafe(item.Venue)},{item.Date:yyyy-MM-dd},{item.Time}");
                    }
                    break;
            }

            AddAudit(actorEmail, AppRole.Admin, "ExportAnalyticsCsv", "Analytics", 0, reportKind.ToString());
            return sb.ToString();
        }
    }

    public string BuildAnalyticsSpreadsheetText(AnalyticsReportKind reportKind, DateOnly periodFrom, DateOnly periodTo, int horizonMonths, string actorEmail)
    {
        lock (_lock)
        {
            if (!IsAdmin(actorEmail))
            {
                return BuildExcelXmlWorkbook(
                    "analytics",
                    ["report", "status"],
                    [["access_denied", "forbidden"]]);
            }

            var reports = GetAnalyticsReports(periodFrom, periodTo, horizonMonths);
            List<string> headers;
            List<IReadOnlyList<string>> rows;

            switch (reportKind)
            {
                case AnalyticsReportKind.ParticipantsByCategory:
                    headers = ["category", "event_count", "participant_count"];
                    rows = reports.ParticipantsByCategory
                        .Select(item => (IReadOnlyList<string>)[item.Category, item.EventCount.ToString(), item.ParticipantCount.ToString()])
                        .ToList();
                    break;

                case AnalyticsReportKind.VenueLoad:
                    headers = ["venue", "district", "event_count", "registered_participants", "actual_attendance", "capacity", "registration_load_percent"];
                    rows = reports.VenueLoad
                        .Select(item => (IReadOnlyList<string>)[
                            item.Venue,
                            item.District,
                            item.EventCount.ToString(),
                            item.RegisteredParticipants.ToString(),
                            item.ActualAttendance.ToString(),
                            item.Capacity.ToString(),
                            item.RegistrationLoadPercent.ToString("0.##")])
                        .ToList();
                    break;

                case AnalyticsReportKind.OrganizerPerformance:
                    headers = ["organizer_name", "organizer_email", "created_events", "approved_events", "successful_events"];
                    rows = reports.OrganizerPerformance
                        .Select(item => (IReadOnlyList<string>)[
                            item.OrganizerName,
                            item.OrganizerEmail,
                            item.CreatedEvents.ToString(),
                            item.ApprovedEvents.ToString(),
                            item.SuccessfulEvents.ToString()])
                        .ToList();
                    break;

                case AnalyticsReportKind.AttendanceVariance:
                    headers = ["event_title", "organizer_name", "date", "planned_participants", "registered_participants", "actual_attendance", "attendance_vs_plan_percent"];
                    rows = reports.AttendanceVariance
                        .Select(item => (IReadOnlyList<string>)[
                            item.EventTitle,
                            item.OrganizerName,
                            item.Date.ToString("yyyy-MM-dd"),
                            item.PlannedParticipants.ToString(),
                            item.RegisteredParticipants.ToString(),
                            item.ActualAttendance.ToString(),
                            item.AttendanceVsPlanPercent.ToString("0.##")])
                        .ToList();
                    break;

                case AnalyticsReportKind.ApprovedEventsPlan:
                    headers = ["title", "category", "organizer_name", "venue", "date", "time"];
                    rows = reports.ApprovedEventsPlan
                        .Select(item => (IReadOnlyList<string>)[
                            item.Title,
                            item.Category,
                            item.OrganizerName,
                            item.Venue,
                            item.Date.ToString("yyyy-MM-dd"),
                            item.Time])
                        .ToList();
                    break;

                default:
                    headers = ["status"];
                    rows = [["unsupported_report_kind"]];
                    break;
            }

            AddAudit(actorEmail, AppRole.Admin, "ExportAnalyticsSpreadsheet", "Analytics", 0, reportKind.ToString());
            return BuildExcelXmlWorkbook(reportKind.ToString(), headers, rows);
        }
    }

    public string BuildParticipantsCsv(int eventId, string actorEmail)
    {
        lock (_lock)
        {
            var cityEvent = _events.FirstOrDefault(x => x.Id == eventId);
            if (cityEvent is null || !CanManageEvent(actorEmail, cityEvent))
            {
                return "id,name,email,status,group_size,created_at_utc";
            }

            var sb = new StringBuilder();
            sb.AppendLine("id,name,email,status,group_size,checked_in,qr_token,created_at_utc");

            foreach (var reg in _registrations.Where(x => x.EventId == eventId).OrderBy(x => x.Id))
            {
                sb.AppendLine(string.Join(',',
                    reg.Id,
                    CsvSafe(reg.Name),
                    CsvSafe(reg.Email),
                    reg.Status,
                    reg.GroupSize,
                    reg.IsCheckedIn,
                    CsvSafe(reg.QrToken),
                    reg.CreatedAtUtc.ToString("yyyy-MM-dd HH:mm")));
            }

            AddAudit(actorEmail, GetRoleByEmail(actorEmail), "ExportParticipantsCsv", "CityEvent", eventId, cityEvent.Title);
            return sb.ToString();
        }
    }

    public string BuildParticipantsSpreadsheetText(int eventId, string actorEmail)
    {
        lock (_lock)
        {
            var cityEvent = _events.FirstOrDefault(x => x.Id == eventId);
            if (cityEvent is null || !CanManageEvent(actorEmail, cityEvent))
            {
                return BuildExcelXmlWorkbook(
                    "participants",
                    ["status"],
                    [["access_denied"]]);
            }

            var rows = _registrations
                .Where(x => x.EventId == eventId)
                .OrderBy(x => x.Id)
                .Select(reg => (IReadOnlyList<string>)[
                    reg.Id.ToString(),
                    reg.Name,
                    reg.Email,
                    reg.Status.ToString(),
                    reg.GroupSize.ToString(),
                    reg.IsCheckedIn ? "true" : "false",
                    reg.QrToken,
                    reg.CreatedAtUtc.ToString("yyyy-MM-dd HH:mm")])
                .ToList();

            AddAudit(actorEmail, GetRoleByEmail(actorEmail), "ExportParticipantsXlsx", "CityEvent", eventId, cityEvent.Title);
            return BuildExcelXmlWorkbook(
                cityEvent.Title,
                ["id", "name", "email", "status", "group_size", "checked_in", "qr_token", "created_at_utc"],
                rows);
        }
    }

    public string BuildCalendarIcs(CatalogFilterModel filter, AppRole role, string actorEmail)
    {
        lock (_lock)
        {
            var events = GetCatalogEvents(filter, role, actorEmail);
            var sb = new StringBuilder();

            sb.AppendLine("BEGIN:VCALENDAR");
            sb.AppendLine("VERSION:2.0");
            sb.AppendLine("PRODID:-//CityPulse//Events Calendar//RU");
            sb.AppendLine("CALSCALE:GREGORIAN");
            sb.AppendLine("METHOD:PUBLISH");

            foreach (var ev in events)
            {
                var start = DateTime.Parse($"{ev.Date:yyyy-MM-dd} {ev.Time}:00");
                var end = start.AddHours(2);

                sb.AppendLine("BEGIN:VEVENT");
                sb.AppendLine($"UID:citypulse-event-{ev.Id}@local");
                sb.AppendLine($"DTSTAMP:{DateTime.UtcNow:yyyyMMddTHHmmssZ}");
                sb.AppendLine($"DTSTART:{start:yyyyMMddTHHmmss}");
                sb.AppendLine($"DTEND:{end:yyyyMMddTHHmmss}");
                sb.AppendLine($"SUMMARY:{EscapeIcs(ev.Title)}");
                sb.AppendLine($"DESCRIPTION:{EscapeIcs(ev.FullDescription)}");
                sb.AppendLine($"LOCATION:{EscapeIcs(ev.Place)}");
                sb.AppendLine("END:VEVENT");
            }

            sb.AppendLine("END:VCALENDAR");

            AddAudit(actorEmail, GetRoleByEmail(actorEmail), "ExportCalendarIcs", "Calendar", 0, $"Events={events.Count}");
            return sb.ToString();
        }
    }

    private int GetAvailableSeatsUnsafe(int eventId)
    {
        var cityEvent = _events.FirstOrDefault(x => x.Id == eventId);
        if (cityEvent is null)
        {
            return 0;
        }

        if (cityEvent.Capacity <= 0)
        {
            return int.MaxValue;
        }

        var occupied = _registrations
            .Where(x => x.EventId == eventId)
            .Where(x => x.Status is RegistrationStatus.Confirmed or RegistrationStatus.Attended or RegistrationStatus.Created)
            .Sum(x => x.GroupSize);

        return Math.Max(0, cityEvent.Capacity - occupied);
    }

    private void PromoteFromWaitlistUnsafe(int eventId)
    {
        var available = GetAvailableSeatsUnsafe(eventId);
        if (available <= 0)
        {
            return;
        }

        var waitingList = _registrations
            .Where(x => x.EventId == eventId && x.Status == RegistrationStatus.WaitingList)
            .OrderBy(x => x.CreatedAtUtc)
            .ToList();

        foreach (var candidate in waitingList)
        {
            if (candidate.GroupSize > available)
            {
                continue;
            }

            candidate.Status = RegistrationStatus.Confirmed;
            candidate.UpdatedAtUtc = DateTime.UtcNow;
            available -= candidate.GroupSize;

            PushNotification(candidate.Email, NotificationChannel.InApp, "Место освободилось", "Ваша заявка из листа ожидания подтверждена.");

            if (available == 0)
            {
                break;
            }
        }
    }

    private static string NormalizeEmail(string? email) =>
        string.IsNullOrWhiteSpace(email)
            ? string.Empty
            : email.Trim().ToLowerInvariant();

    private static List<string> ParseTags(string csv)
    {
        return csv
            .Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static List<string> ParseUrls(string csv)
    {
        if (string.IsNullOrWhiteSpace(csv))
        {
            return [];
        }

        var lines = csv
            .Replace("\r", string.Empty, StringComparison.Ordinal)
            .Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .Where(x => !string.IsNullOrWhiteSpace(x))
            .ToList();

        if (lines.Count > 1)
        {
            return lines
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        var single = lines.FirstOrDefault() ?? csv.Trim();
        if (single.Contains("data:", StringComparison.OrdinalIgnoreCase))
        {
            return [single];
        }

        return single
            .Split([',', ';'], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static List<EventAsset> BuildEventAssets(OrganizerEventDraftFormModel form)
    {
        var assets = new List<EventAsset>();

        AddAsset(assets, "Афиша", form.PosterUrl, EventAssetKind.Poster, "Визуальная афиша события.");
        AddAsset(assets, "Программа", form.ProgramPdfUrl, EventAssetKind.ProgramPdf, "PDF-программа мероприятия.");
        AddAsset(assets, "Схема проезда", form.DirectionsSchemeUrl, EventAssetKind.DirectionsScheme, "Схема прохода или проезда.");
        AddAsset(assets, "Инструкция для волонтеров", form.VolunteerInstructionsUrl, EventAssetKind.VolunteerInstruction, "Материалы для волонтерской команды.");

        foreach (var galleryUrl in ParseUrls(form.GalleryUrlsCsv))
        {
            AddAsset(assets, "Галерея", galleryUrl, EventAssetKind.GalleryImage, "Дополнительный медиаматериал.");
        }

        return assets;
    }

    private static void AddAsset(List<EventAsset> assets, string name, string? url, EventAssetKind kind, string description)
    {
        if (string.IsNullOrWhiteSpace(url))
        {
            return;
        }

        assets.Add(new EventAsset
        {
            Name = name,
            Url = url.Trim(),
            Kind = kind,
            Description = description
        });
    }

    private static string CsvSafe(string value)
    {
        var clean = value.Replace('"', '\'');
        return $"\"{clean}\"";
    }

    private static string XmlSafe(string? value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return string.Empty;
        }

        return value
            .Replace("&", "&amp;", StringComparison.Ordinal)
            .Replace("<", "&lt;", StringComparison.Ordinal)
            .Replace(">", "&gt;", StringComparison.Ordinal)
            .Replace("\"", "&quot;", StringComparison.Ordinal)
            .Replace("'", "&apos;", StringComparison.Ordinal);
    }

    private static string BuildExcelXmlWorkbook(string worksheetName, IReadOnlyList<string> headers, IReadOnlyList<IReadOnlyList<string>> rows)
    {
        var sb = new StringBuilder();
        sb.AppendLine("<?xml version=\"1.0\"?>");
        sb.AppendLine("<?mso-application progid=\"Excel.Sheet\"?>");
        sb.AppendLine("<Workbook xmlns=\"urn:schemas-microsoft-com:office:spreadsheet\"");
        sb.AppendLine(" xmlns:o=\"urn:schemas-microsoft-com:office:office\"");
        sb.AppendLine(" xmlns:x=\"urn:schemas-microsoft-com:office:excel\"");
        sb.AppendLine(" xmlns:ss=\"urn:schemas-microsoft-com:office:spreadsheet\">");
        sb.AppendLine("  <Styles>");
        sb.AppendLine("    <Style ss:ID=\"Header\">");
        sb.AppendLine("      <Font ss:Bold=\"1\"/>");
        sb.AppendLine("      <Interior ss:Color=\"#F3D7DE\" ss:Pattern=\"Solid\"/>");
        sb.AppendLine("    </Style>");
        sb.AppendLine("  </Styles>");
        sb.AppendLine($"  <Worksheet ss:Name=\"{XmlSafe(worksheetName)}\">");
        sb.AppendLine("    <Table>");
        sb.AppendLine("      <Row>");

        foreach (var header in headers)
        {
            sb.AppendLine($"        <Cell ss:StyleID=\"Header\"><Data ss:Type=\"String\">{XmlSafe(header)}</Data></Cell>");
        }

        sb.AppendLine("      </Row>");

        foreach (var row in rows)
        {
            sb.AppendLine("      <Row>");
            foreach (var cell in row)
            {
                sb.AppendLine($"        <Cell><Data ss:Type=\"String\">{XmlSafe(cell)}</Data></Cell>");
            }

            sb.AppendLine("      </Row>");
        }

        sb.AppendLine("    </Table>");
        sb.AppendLine("  </Worksheet>");
        sb.AppendLine("</Workbook>");
        return sb.ToString();
    }

    private static string EscapeIcs(string value)
    {
        return value
            .Replace("\\", "\\\\", StringComparison.Ordinal)
            .Replace(";", "\\;", StringComparison.Ordinal)
            .Replace(",", "\\,", StringComparison.Ordinal)
            .Replace("\n", "\\n", StringComparison.Ordinal)
            .Replace("\r", string.Empty, StringComparison.Ordinal);
    }

    private int GetRegisteredParticipantsCount(int eventId)
    {
        return _registrations
            .Where(x => x.EventId == eventId)
            .Where(x => x.Status is RegistrationStatus.Created or RegistrationStatus.Confirmed or RegistrationStatus.Attended)
            .Sum(x => x.GroupSize);
    }

    private int GetActualAttendanceCount(int eventId)
    {
        return _registrations
            .Where(x => x.EventId == eventId)
            .Where(x => x.Status == RegistrationStatus.Attended)
            .Sum(x => x.GroupSize);
    }

    private IReadOnlyCollection<string> CollectAssetUrls(CityEvent cityEvent)
    {
        return cityEvent.Assets.Select(x => x.Url)
            .Concat(cityEvent.GalleryImageUrls)
            .Append(cityEvent.CoverImageUrl)
            .Where(x => !string.IsNullOrWhiteSpace(x))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    private void CleanupRemovedAssetUrls(IReadOnlyCollection<string> oldUrls, IReadOnlyCollection<string> newUrls)
    {
        foreach (var url in oldUrls.Except(newUrls, StringComparer.OrdinalIgnoreCase))
        {
            _fileStorageService.DeleteIfLocal(url);
        }
    }

    private void DeleteEventAssetsUnsafe(CityEvent cityEvent)
    {
        foreach (var url in CollectAssetUrls(cityEvent))
        {
            _fileStorageService.DeleteIfLocal(url);
        }
    }

    private bool IsAdmin(string? email)
    {
        var normalized = NormalizeEmail(email);
        return _users.Any(x => x.Email.Equals(normalized, StringComparison.OrdinalIgnoreCase) && x.Role == AppRole.Admin);
    }

    private AppRole GetRoleByEmail(string? email)
    {
        var normalized = NormalizeEmail(email);
        var user = _users.FirstOrDefault(x => x.Email.Equals(normalized, StringComparison.OrdinalIgnoreCase));
        return user?.Role ?? AppRole.Guest;
    }

    private bool CanManageEvent(string? actorEmail, CityEvent cityEvent)
    {
        var normalized = NormalizeEmail(actorEmail);
        var actorRole = GetRoleByEmail(normalized);
        if (actorRole == AppRole.Admin)
        {
            return true;
        }

        return cityEvent.OrganizerEmail.Equals(normalized, StringComparison.OrdinalIgnoreCase);
    }

    private bool IsVenueBusy(string place, DateOnly date, string time)
    {
        return _events.Any(x =>
            x.Status != EventStatus.Cancelled &&
            x.Status != EventStatus.Archived &&
            x.Place.Equals(place, StringComparison.OrdinalIgnoreCase) &&
            x.Date == date &&
            x.Time == time);
    }

    private void PushNotification(string recipientEmail, NotificationChannel channel, string title, string message)
    {
        var email = NormalizeEmail(recipientEmail);
        if (string.IsNullOrWhiteSpace(email))
        {
            return;
        }

        var settings = GetNotificationSettings(email);
        var allowed = channel switch
        {
            NotificationChannel.Email => settings.EmailEnabled,
            NotificationChannel.Push => settings.PushEnabled,
            NotificationChannel.Telegram => settings.TelegramEnabled,
            NotificationChannel.InApp => settings.InAppEnabled,
            _ => true
        };

        if (!allowed)
        {
            return;
        }

        _notifications.Add(new UserNotification
        {
            Id = _nextNotificationId++,
            RecipientEmail = email,
            Channel = channel,
            Title = title,
            Message = message,
            IsRead = false,
            CreatedAtUtc = DateTime.UtcNow
        });
    }

    private void NotifyParticipantsForEvent(int eventId, NotificationChannel channel, string title, string message)
    {
        var recipients = _registrations
            .Where(x => x.EventId == eventId)
            .Where(x => x.Status is RegistrationStatus.Created or RegistrationStatus.Confirmed or RegistrationStatus.WaitingList)
            .Select(x => x.Email)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        foreach (var recipient in recipients)
        {
            PushNotification(recipient, channel, title, message);
        }
    }

    private void NotifyCategorySubscribersForEvent(CityEvent cityEvent, string title, string message)
    {
        var recipients = _subscriptionsByUser
            .Where(x => x.Value.Contains(cityEvent.Category))
            .Select(x => x.Key)
            .Where(x => !x.Equals(cityEvent.OrganizerEmail, StringComparison.OrdinalIgnoreCase))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        foreach (var recipient in recipients)
        {
            PushNotification(recipient, NotificationChannel.InApp, title, message);
        }
    }

    private void AddAudit(string actorEmail, AppRole actorRole, string action, string entityType, int entityId, string details)
    {
        _auditLog.Add(new AuditLogEntry
        {
            Id = _nextAuditId++,
            ActorEmail = NormalizeEmail(actorEmail),
            ActorRole = actorRole,
            Action = action,
            EntityType = entityType,
            EntityId = entityId,
            Details = details,
            CreatedAtUtc = DateTime.UtcNow
        });

        PersistStateUnsafe();
    }

    private void IndexDirectories()
    {
        var knownCategories = _categories.ToArray();
        var knownDistricts = _districts.ToArray();
        var knownTags = _tags.ToArray();

        _categories.Clear();
        _districts.Clear();
        _tags.Clear();

        _categories.UnionWith(knownCategories);
        _districts.UnionWith(knownDistricts);
        _tags.UnionWith(knownTags);

        foreach (var cityEvent in _events)
        {
            IndexDirectoriesForEvent(cityEvent);
        }

        foreach (var venue in _venues)
        {
            _districts.Add(venue.District);
        }
    }

    private void IndexDirectoriesForEvent(CityEvent cityEvent)
    {
        _categories.Add(cityEvent.Category);
        _districts.Add(cityEvent.District);
        foreach (var tag in cityEvent.Tags)
        {
            _tags.Add(tag);
        }
    }

    private static double DistanceKm(double lat1, double lon1, double lat2, double lon2)
    {
        const double radius = 6371;
        double dLat = ToRadians(lat2 - lat1);
        double dLon = ToRadians(lon2 - lon1);

        var a = Math.Sin(dLat / 2) * Math.Sin(dLat / 2) +
                Math.Cos(ToRadians(lat1)) * Math.Cos(ToRadians(lat2)) *
                Math.Sin(dLon / 2) * Math.Sin(dLon / 2);
        var c = 2 * Math.Atan2(Math.Sqrt(a), Math.Sqrt(1 - a));
        return radius * c;
    }

    private static double ToRadians(double angle) => Math.PI * angle / 180.0;

    private List<UserAccount> SeedUsers() =>
    [
        new()
        {
            Id = 1,
            Name = "Анна Участник",
            Email = "user@citypulse.local",
            Password = "user123",
            Role = AppRole.User,
            CreatedAtUtc = DateTime.UtcNow.AddDays(-30)
        },
        new()
        {
            Id = 2,
            Name = "Ольга Организатор",
            Email = "organizer@citypulse.local",
            Password = "organizer123",
            Role = AppRole.Organizer,
            CreatedAtUtc = DateTime.UtcNow.AddDays(-60)
        },
        new()
        {
            Id = 3,
            Name = "Ирина Админ",
            Email = "admin@citypulse.local",
            Password = "admin123",
            Role = AppRole.Admin,
            CreatedAtUtc = DateTime.UtcNow.AddDays(-90)
        },
        new()
        {
            Id = 4,
            Name = "Мария Культура",
            Email = "culture@citypulse.local",
            Password = "culture123",
            Role = AppRole.Organizer,
            CreatedAtUtc = DateTime.UtcNow.AddDays(-50)
        },
        new()
        {
            Id = 5,
            Name = "Сергей Спорт",
            Email = "sport@citypulse.local",
            Password = "sport123",
            Role = AppRole.Organizer,
            CreatedAtUtc = DateTime.UtcNow.AddDays(-40)
        },
        new()
        {
            Id = 6,
            Name = "Павел Образование",
            Email = "edu@citypulse.local",
            Password = "edu123",
            Role = AppRole.Organizer,
            CreatedAtUtc = DateTime.UtcNow.AddDays(-35)
        }
    ];

    private Dictionary<string, UserNotificationSettings> SeedNotificationSettings() =>
        new(StringComparer.OrdinalIgnoreCase)
        {
            ["user@citypulse.local"] = new UserNotificationSettings
            {
                EmailEnabled = true,
                InAppEnabled = true,
                ReminderHoursBefore = 12
            },
            ["organizer@citypulse.local"] = new UserNotificationSettings
            {
                EmailEnabled = true,
                InAppEnabled = true,
                PushEnabled = true,
                ReminderHoursBefore = 24
            }
        };

    private Dictionary<string, HashSet<int>> SeedFavorites() =>
        new(StringComparer.OrdinalIgnoreCase)
        {
            ["user@citypulse.local"] = [2, 3]
        };

    private Dictionary<string, HashSet<string>> SeedSubscriptions() =>
        new(StringComparer.OrdinalIgnoreCase)
        {
            ["user@citypulse.local"] = new HashSet<string>(["Культура", "Образование"], StringComparer.OrdinalIgnoreCase)
        };

    private List<Venue> SeedVenues() =>
    [
        new()
        {
            Id = 1,
            Name = "Площадь Свободы",
            Address = "ул. Центральная, 1",
            District = "Центральный",
            Description = "Главная городская площадь для массовых мероприятий.",
            Capacity = 500,
            IsAccessible = true,
            IsPublic = true,
            Latitude = 55.7558,
            Longitude = 37.6173
        },
        new()
        {
            Id = 2,
            Name = "Парк Горького",
            Address = "Крымский Вал, 9",
            District = "Южный",
            Description = "Большая парковая территория для спорта и отдыха.",
            Capacity = 400,
            IsAccessible = true,
            IsPublic = true,
            Latitude = 55.7298,
            Longitude = 37.6037
        },
        new()
        {
            Id = 3,
            Name = "Библиотека им. Некрасова",
            Address = "Бауманская ул., 58",
            District = "Восточный",
            Description = "Образовательная площадка с лекционными залами.",
            Capacity = 120,
            IsAccessible = true,
            IsPublic = true,
            Latitude = 55.7683,
            Longitude = 37.6451
        },
        new()
        {
            Id = 4,
            Name = "Креативное пространство Хлебозавод",
            Address = "Новодмитровская ул., 1",
            District = "Северный",
            Description = "Многофункциональная площадка для сообществ и выставок.",
            Capacity = 250,
            IsAccessible = true,
            IsPublic = true,
            Latitude = 55.8041,
            Longitude = 37.5831
        }
    ];

    private List<ParticipantRegistration> SeedRegistrations() =>
    [
        new()
        {
            Id = 1,
            EventId = 1,
            EventTitle = "Фестиваль уличной музыки",
            Name = "Анна Участник",
            Email = "user@citypulse.local",
            GroupSize = 1,
            Status = RegistrationStatus.Attended,
            IsCheckedIn = true,
            QrToken = "musicfest-user-001",
            Answers =
            [
                new RegistrationAnswer
                {
                    Question = "Комментарий/пожелания участника",
                    Answer = "Интересует доступная зона ближе к сцене."
                }
            ],
            CreatedAtUtc = DateTime.UtcNow.AddDays(-6),
            UpdatedAtUtc = DateTime.UtcNow.AddDays(-2)
        },
        new()
        {
            Id = 2,
            EventId = 2,
            EventTitle = "Утренняя пробежка в парке",
            Name = "Анна Участник",
            Email = "user@citypulse.local",
            GroupSize = 1,
            Status = RegistrationStatus.Confirmed,
            IsCheckedIn = false,
            QrToken = "runpark-user-002",
            Answers =
            [
                new RegistrationAnswer
                {
                    Question = "Комментарий/пожелания участника",
                    Answer = "Нужна информация о точке сбора."
                }
            ],
            CreatedAtUtc = DateTime.UtcNow.AddDays(-1),
            UpdatedAtUtc = DateTime.UtcNow.AddDays(-1)
        },
        new()
        {
            Id = 3,
            EventId = 3,
            EventTitle = "Лекция по цифровой грамотности",
            Name = "Анна Участник",
            Email = "user@citypulse.local",
            GroupSize = 1,
            Status = RegistrationStatus.Created,
            IsCheckedIn = false,
            QrToken = "digital-user-003",
            Answers =
            [
                new RegistrationAnswer
                {
                    Question = "Комментарий/пожелания участника",
                    Answer = "Нужна ссылка на запись и материалы."
                }
            ],
            CreatedAtUtc = DateTime.UtcNow.AddHours(-20),
            UpdatedAtUtc = DateTime.UtcNow.AddHours(-20)
        }
    ];

    private List<UserNotification> SeedNotifications() =>
    [
        new()
        {
            Id = 1,
            RecipientEmail = "user@citypulse.local",
            Channel = NotificationChannel.InApp,
            Title = "История посещений обновлена",
            Message = "Событие \"Фестиваль уличной музыки\" отмечено как посещенное.",
            IsRead = false,
            CreatedAtUtc = DateTime.UtcNow.AddDays(-2)
        },
        new()
        {
            Id = 2,
            RecipientEmail = "user@citypulse.local",
            Channel = NotificationChannel.InApp,
            Title = "Подтверждение регистрации",
            Message = "Заявка на пробежку в парке подтверждена.",
            IsRead = false,
            CreatedAtUtc = DateTime.UtcNow.AddHours(-12)
        }
    ];

    private List<EventComment> SeedComments() =>
    [
        new()
        {
            Id = 1,
            EventId = 2,
            AuthorEmail = "user@citypulse.local",
            AuthorName = "Анна Участник",
            Text = "Подскажите, где точка сбора на старте маршрута?",
            IsHidden = false,
            CreatedAtUtc = DateTime.UtcNow.AddHours(-10)
        }
    ];

    private List<EventReview> SeedReviews() =>
    [
        new()
        {
            Id = 1,
            EventId = 1,
            AuthorEmail = "user@citypulse.local",
            AuthorName = "Анна Участник",
            Rating = 5,
            Text = "Хорошая организация, понятная навигация и отличная программа.",
            IsHidden = false,
            CreatedAtUtc = DateTime.UtcNow.AddDays(-1)
        }
    ];

    private List<CityEvent> SeedEvents() =>
    [
        new()
        {
            Id = 1,
            Title = "Фестиваль уличной музыки",
            ShortDescription = "Главная музыкальная сцена на центральной площади.",
            FullDescription = "Открытые выступления городских музыкантов, вечерний джем и зоны семейного отдыха.",
            Category = "Культура",
            Tags = ["музыка", "фестиваль", "город"],
            District = "Центральный",
            Format = EventFormat.Offline,
            AgeRestriction = "12+",
            AccessibilityLabel = "Пандусы, доступная среда",
            Date = new DateOnly(2026, 3, 8),
            Time = "17:00",
            Place = "Площадь Свободы",
            VenueId = 1,
            Latitude = 55.7558,
            Longitude = 37.6173,
            Capacity = 350,
            PlannedAttendance = 280,
            RegistrationLimitPerUser = 4,
            RegistrationDeadline = new DateOnly(2026, 3, 7),
            Price = 0,
            OrganizerEmail = "culture@citypulse.local",
            OrganizerName = "Департамент культуры",
            Status = EventStatus.Completed,
            ContactInfo = "culture@citypulse.local",
            ExternalLink = "https://citypulse.local/events/1",
            CoverImageUrl = "https://images.unsplash.com/photo-1459749411175-04bf5292ceea",
            GalleryImageUrls =
            [
                "https://images.unsplash.com/photo-1511671782779-c97d3d27a1d4",
                "https://images.unsplash.com/photo-1501386761578-eac5c94b800a"
            ],
            Assets =
            [
                new()
                {
                    Name = "Программа фестиваля",
                    Url = "https://example.com/docs/music-festival-program.pdf",
                    Kind = EventAssetKind.ProgramPdf,
                    Description = "Основная программа в PDF."
                },
                new()
                {
                    Name = "Схема входов",
                    Url = "https://example.com/docs/music-festival-route.pdf",
                    Kind = EventAssetKind.DirectionsScheme,
                    Description = "Схема входов и точек сервисов."
                },
                new()
                {
                    Name = "Афиша фестиваля",
                    Url = "https://example.com/media/music-festival-poster.jpg",
                    Kind = EventAssetKind.Poster,
                    Description = "Основная афиша события."
                }
            ],
            ParticipationRules = "Соблюдайте общественный порядок.",
            CancellationPolicy = "Отмена регистрации до 24 часов.",
            DataPolicy = "Данные используются только для регистрации.",
            CreatedAtUtc = DateTime.UtcNow.AddDays(-20),
            UpdatedAtUtc = DateTime.UtcNow.AddDays(-2),
            Sessions =
            [
                new() { Id = 1, Date = new DateOnly(2026, 3, 8), StartTime = "17:00", EndTime = "21:00" }
            ]
        },
        new()
        {
            Id = 2,
            Title = "Утренняя пробежка в парке",
            ShortDescription = "Открытая спортивная тренировка в городском парке.",
            FullDescription = "Совместная тренировка с инструктором для любого уровня подготовки, вода и медпункт на месте.",
            Category = "Спорт",
            Tags = ["здоровье", "спорт", "парк"],
            District = "Южный",
            Format = EventFormat.Offline,
            AgeRestriction = "6+",
            AccessibilityLabel = "Ровные покрытия, доступные входы",
            Date = new DateOnly(2026, 3, 12),
            Time = "08:30",
            Place = "Парк Горького",
            VenueId = 2,
            Latitude = 55.7298,
            Longitude = 37.6037,
            Capacity = 120,
            PlannedAttendance = 95,
            RegistrationLimitPerUser = 2,
            RegistrationDeadline = new DateOnly(2026, 3, 11),
            Price = 0,
            OrganizerEmail = "sport@citypulse.local",
            OrganizerName = "Городской спортцентр",
            Status = EventStatus.Published,
            ContactInfo = "sport@citypulse.local",
            ExternalLink = "https://citypulse.local/events/2",
            Assets =
            [
                new()
                {
                    Name = "Схема маршрута",
                    Url = "https://example.com/docs/run-route.pdf",
                    Kind = EventAssetKind.DirectionsScheme,
                    Description = "Маршрут пробежки и место сбора."
                }
            ],
            ParticipationRules = "Удобная обувь и спортивная одежда обязательны.",
            CancellationPolicy = "Свободная отмена.",
            DataPolicy = "Данные используются для учета посещаемости.",
            CreatedAtUtc = DateTime.UtcNow.AddDays(-19),
            UpdatedAtUtc = DateTime.UtcNow.AddDays(-1),
            Sessions =
            [
                new() { Id = 1, Date = new DateOnly(2026, 3, 12), StartTime = "08:30", EndTime = "10:00" },
                new() { Id = 2, Date = new DateOnly(2026, 3, 19), StartTime = "08:30", EndTime = "10:00" }
            ],
            IsRecurring = true,
            RecurrenceRule = "FREQ=WEEKLY;COUNT=2"
        },
        new()
        {
            Id = 3,
            Title = "Лекция по цифровой грамотности",
            ShortDescription = "Вечерняя лекция и практикум по кибербезопасности.",
            FullDescription = "Практикум по кибербезопасности и современным онлайн-сервисам для горожан с разбором кейсов.",
            Category = "Образование",
            Tags = ["лекция", "цифровая грамотность", "безопасность"],
            District = "Восточный",
            Format = EventFormat.Hybrid,
            AgeRestriction = "16+",
            AccessibilityLabel = "Лифт, субтитры для онлайн-трансляции",
            Date = new DateOnly(2026, 3, 12),
            Time = "19:00",
            Place = "Библиотека им. Некрасова",
            VenueId = 3,
            Latitude = 55.7683,
            Longitude = 37.6451,
            Capacity = 80,
            PlannedAttendance = 60,
            RegistrationLimitPerUser = 1,
            RegistrationDeadline = new DateOnly(2026, 3, 11),
            Price = 490,
            OrganizerEmail = "edu@citypulse.local",
            OrganizerName = "Городской ИТ-центр",
            Status = EventStatus.Published,
            ContactInfo = "edu@citypulse.local",
            ExternalLink = "https://citypulse.local/events/3",
            RequiresApproval = true,
            Assets =
            [
                new()
                {
                    Name = "Программа лекции",
                    Url = "https://example.com/docs/digital-literacy-program.pdf",
                    Kind = EventAssetKind.ProgramPdf,
                    Description = "Темы лекции и блок практикума."
                },
                new()
                {
                    Name = "Афиша",
                    Url = "https://example.com/media/digital-literacy-poster.jpg",
                    Kind = EventAssetKind.Poster,
                    Description = "Афиша лекции."
                }
            ],
            CreatedAtUtc = DateTime.UtcNow.AddDays(-18),
            UpdatedAtUtc = DateTime.UtcNow.AddDays(-1),
            Sessions =
            [
                new() { Id = 1, Date = new DateOnly(2026, 3, 12), StartTime = "19:00", EndTime = "21:00" }
            ]
        },
        new()
        {
            Id = 4,
            Title = "Ярмарка локальных проектов",
            ShortDescription = "Презентации общественных инициатив и волонтерских команд.",
            FullDescription = "Открытые стенды локальных инициатив, встречи с волонтерами и сбор обратной связи от горожан.",
            Category = "Сообщество",
            Tags = ["волонтерство", "сообщество", "инициативы"],
            District = "Северный",
            Format = EventFormat.Offline,
            AgeRestriction = "0+",
            AccessibilityLabel = "Базовая доступность",
            Date = new DateOnly(2026, 3, 22),
            Time = "13:00",
            Place = "Креативное пространство Хлебозавод",
            VenueId = 4,
            Latitude = 55.8041,
            Longitude = 37.5831,
            Capacity = 200,
            PlannedAttendance = 150,
            RegistrationLimitPerUser = 3,
            RegistrationDeadline = new DateOnly(2026, 3, 20),
            Price = 0,
            OrganizerEmail = "organizer@citypulse.local",
            OrganizerName = "Команда Город Вместе",
            Status = EventStatus.SubmittedForReview,
            CreatedAtUtc = DateTime.UtcNow.AddDays(-12),
            UpdatedAtUtc = DateTime.UtcNow.AddDays(-3)
        },
        new()
        {
            Id = 5,
            Title = "Кино под открытым небом",
            ShortDescription = "Вечерний показ короткометражных фильмов.",
            FullDescription = "Просмотр короткометражных фильмов и обсуждение с режиссерами, зона пледов и теплых напитков.",
            Category = "Культура",
            Tags = ["кино", "вечер", "обсуждение"],
            District = "Центральный",
            Format = EventFormat.Offline,
            AgeRestriction = "12+",
            AccessibilityLabel = "Базовая доступность",
            Date = new DateOnly(2026, 3, 28),
            Time = "20:30",
            Place = "Сад Эрмитаж",
            Latitude = 55.7703,
            Longitude = 37.6112,
            Capacity = 90,
            PlannedAttendance = 70,
            RegistrationLimitPerUser = 2,
            RegistrationDeadline = new DateOnly(2026, 3, 27),
            Price = 300,
            OrganizerEmail = "organizer@citypulse.local",
            OrganizerName = "Команда Город Вместе",
            Status = EventStatus.Draft,
            Assets =
            [
                new()
                {
                    Name = "Афиша кинопоказа",
                    Url = "https://example.com/media/open-air-cinema-poster.jpg",
                    Kind = EventAssetKind.Poster,
                    Description = "Промо-афиша события."
                }
            ],
            CreatedAtUtc = DateTime.UtcNow.AddDays(-8),
            UpdatedAtUtc = DateTime.UtcNow.AddDays(-1)
        },
        new()
        {
            Id = 6,
            Title = "Мастер-класс по урбанистике",
            ShortDescription = "Практическая сессия по развитию общественных пространств.",
            FullDescription = "Командная работа над сценариями благоустройства района с финальной презентацией решений.",
            Category = "Образование",
            Tags = ["урбанистика", "мастер-класс", "район"],
            District = "Западный",
            Format = EventFormat.Online,
            AgeRestriction = "18+",
            AccessibilityLabel = "Субтитры, запись эфира",
            Date = new DateOnly(2026, 4, 3),
            Time = "18:30",
            Place = "Онлайн-платформа CityPulse",
            Latitude = 55.7512,
            Longitude = 37.6184,
            Capacity = 150,
            PlannedAttendance = 110,
            RegistrationLimitPerUser = 1,
            RegistrationDeadline = new DateOnly(2026, 4, 2),
            Price = 0,
            OrganizerEmail = "organizer@citypulse.local",
            OrganizerName = "Команда Город Вместе",
            Status = EventStatus.Rejected,
            ModerationNote = "Нужно уточнить программу и спикеров.",
            CreatedAtUtc = DateTime.UtcNow.AddDays(-7),
            UpdatedAtUtc = DateTime.UtcNow.AddDays(-1)
        }
    ];

    private void SeedReports()
    {
        _reports.AddRange(
        [
            new ContentReport
            {
                Id = _nextReportId++,
                ReporterEmail = "user@citypulse.local",
                TargetType = "Комментарий",
                TargetId = 1,
                Reason = "Спам-сообщение в комментариях",
                Status = ReportStatus.Open,
                CreatedAtUtc = DateTime.UtcNow.AddDays(-1)
            },
            new ContentReport
            {
                Id = _nextReportId++,
                ReporterEmail = "user@citypulse.local",
                TargetType = "Событие",
                TargetId = 6,
                Reason = "Недостаточно информации о программе",
                Status = ReportStatus.InProgress,
                CreatedAtUtc = DateTime.UtcNow.AddHours(-6)
            }
        ]);
    }
}

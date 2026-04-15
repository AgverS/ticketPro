namespace TicketPro.Api.Models;

public sealed class PlatformStateSnapshot
{
    public List<CityEvent> Events { get; set; } = [];
    public List<ParticipantRegistration> Registrations { get; set; } = [];
    public List<UserAccount> Users { get; set; } = [];
    public Dictionary<string, UserNotificationSettings> NotificationSettingsByEmail { get; set; } = new();
    public List<UserNotification> Notifications { get; set; } = [];
    public Dictionary<string, List<int>> FavoriteEventIdsByUser { get; set; } = new();
    public Dictionary<string, List<string>> CategorySubscriptionsByUser { get; set; } = new();
    public List<Venue> Venues { get; set; } = [];
    public List<VenueProposal> VenueProposals { get; set; } = [];
    public List<EventComment> Comments { get; set; } = [];
    public List<EventReview> Reviews { get; set; } = [];
    public List<ContentReport> Reports { get; set; } = [];
    public List<AuditLogEntry> AuditLog { get; set; } = [];
    public List<string> Categories { get; set; } = [];
    public List<string> Districts { get; set; } = [];
    public List<string> Tags { get; set; } = [];
    public SystemSettingsModel SystemSettings { get; set; } = new();
    public int NextEventId { get; set; } = 1;
    public int NextRegistrationId { get; set; } = 1;
    public int NextVenueId { get; set; } = 1;
    public int NextVenueProposalId { get; set; } = 1;
    public int NextCommentId { get; set; } = 1;
    public int NextReviewId { get; set; } = 1;
    public int NextReportId { get; set; } = 1;
    public int NextNotificationId { get; set; } = 1;
    public int NextAuditId { get; set; } = 1;
    public int NextUserId { get; set; } = 1;
}

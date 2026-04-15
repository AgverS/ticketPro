namespace TicketPro.Api.Models;

public sealed class CityEvent
{
    public int Id { get; init; }
    public string Title { get; set; } = string.Empty;
    public string ShortDescription { get; set; } = string.Empty;
    public string FullDescription { get; set; } = string.Empty;
    public string Category { get; set; } = string.Empty;
    public List<string> Tags { get; set; } = [];
    public string District { get; set; } = string.Empty;
    public EventFormat Format { get; set; } = EventFormat.Offline;
    public string AgeRestriction { get; set; } = "0+";
    public string AccessibilityLabel { get; set; } = "Базовая доступность";
    public DateOnly Date { get; set; }
    public string Time { get; set; } = "18:00";
    public string Place { get; set; } = string.Empty;
    public int? VenueId { get; set; }
    public double Latitude { get; set; }
    public double Longitude { get; set; }
    public int Capacity { get; set; } = 100;
    public int PlannedAttendance { get; set; } = 80;
    public int RegistrationLimitPerUser { get; set; } = 1;
    public DateOnly RegistrationDeadline { get; set; }
    public decimal Price { get; set; }
    public string OrganizerEmail { get; set; } = string.Empty;
    public string OrganizerName { get; set; } = string.Empty;
    public EventStatus Status { get; set; } = EventStatus.Draft;
    public string ModerationNote { get; set; } = string.Empty;

    public bool IsRecurring { get; set; }
    public string RecurrenceRule { get; set; } = string.Empty;
    public List<EventSession> Sessions { get; set; } = [];

    public string ContactInfo { get; set; } = string.Empty;
    public string ExternalLink { get; set; } = string.Empty;
    public string CoverImageUrl { get; set; } = string.Empty;
    public List<string> GalleryImageUrls { get; set; } = [];
    public List<EventAsset> Assets { get; set; } = [];

    public bool AllowComments { get; set; } = true;
    public bool AllowReviews { get; set; } = true;
    public bool AllowGroupRegistration { get; set; } = true;
    public bool RequiresApproval { get; set; }
    public bool WaitlistEnabled { get; set; } = true;

    public string ParticipationRules { get; set; } = string.Empty;
    public string CancellationPolicy { get; set; } = string.Empty;
    public string DataPolicy { get; set; } = string.Empty;

    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;
}

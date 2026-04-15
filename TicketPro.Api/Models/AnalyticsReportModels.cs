namespace TicketPro.Api.Models;

public enum AnalyticsReportKind
{
    ParticipantsByCategory,
    VenueLoad,
    OrganizerPerformance,
    AttendanceVariance,
    ApprovedEventsPlan
}

public sealed class ParticipantsByCategoryReportItem
{
    public string Category { get; set; } = string.Empty;
    public int EventCount { get; set; }
    public int ParticipantCount { get; set; }
}

public sealed class VenueLoadReportItem
{
    public string Venue { get; set; } = string.Empty;
    public string District { get; set; } = string.Empty;
    public int EventCount { get; set; }
    public int RegisteredParticipants { get; set; }
    public int ActualAttendance { get; set; }
    public int Capacity { get; set; }
    public decimal RegistrationLoadPercent { get; set; }
}

public sealed class OrganizerPerformanceReportItem
{
    public string OrganizerName { get; set; } = string.Empty;
    public string OrganizerEmail { get; set; } = string.Empty;
    public int CreatedEvents { get; set; }
    public int ApprovedEvents { get; set; }
    public int SuccessfulEvents { get; set; }
}

public sealed class AttendanceVarianceReportItem
{
    public string EventTitle { get; set; } = string.Empty;
    public string OrganizerName { get; set; } = string.Empty;
    public DateOnly Date { get; set; }
    public int PlannedParticipants { get; set; }
    public int RegisteredParticipants { get; set; }
    public int ActualAttendance { get; set; }
    public decimal AttendanceVsPlanPercent { get; set; }
}

public sealed class ApprovedEventsPlanReportItem
{
    public string Title { get; set; } = string.Empty;
    public string Category { get; set; } = string.Empty;
    public string OrganizerName { get; set; } = string.Empty;
    public string Venue { get; set; } = string.Empty;
    public DateOnly Date { get; set; }
    public string Time { get; set; } = string.Empty;
}

public sealed class AnalyticsReportBundle
{
    public IReadOnlyList<ParticipantsByCategoryReportItem> ParticipantsByCategory { get; set; } = [];
    public IReadOnlyList<VenueLoadReportItem> VenueLoad { get; set; } = [];
    public IReadOnlyList<OrganizerPerformanceReportItem> OrganizerPerformance { get; set; } = [];
    public IReadOnlyList<AttendanceVarianceReportItem> AttendanceVariance { get; set; } = [];
    public IReadOnlyList<ApprovedEventsPlanReportItem> ApprovedEventsPlan { get; set; } = [];
}

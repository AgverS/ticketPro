namespace TicketPro.Api.Models;

public sealed class DashboardMetrics
{
    public int TotalEvents { get; set; }
    public int PublishedEvents { get; set; }
    public int DraftEvents { get; set; }
    public int PendingModerationEvents { get; set; }
    public int TotalRegistrations { get; set; }
    public int WaitingListRegistrations { get; set; }
    public int TotalUsers { get; set; }
    public int BlockedUsers { get; set; }
    public int OpenReports { get; set; }
    public int TotalVenues { get; set; }
}

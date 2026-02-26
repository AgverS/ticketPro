namespace TicketPro.Api.Models;

public sealed class EventSession
{
    public int Id { get; set; }
    public DateOnly Date { get; set; }
    public string StartTime { get; set; } = "10:00";
    public string EndTime { get; set; } = "12:00";
}

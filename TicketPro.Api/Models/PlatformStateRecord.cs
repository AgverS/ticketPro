namespace TicketPro.Api.Models;

public sealed class PlatformStateRecord
{
    public int Id { get; set; }
    public string PayloadJson { get; set; } = string.Empty;
    public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;
}

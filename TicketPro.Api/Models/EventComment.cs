namespace TicketPro.Api.Models;

public sealed class EventComment
{
    public int Id { get; set; }
    public int EventId { get; set; }
    public string AuthorEmail { get; set; } = string.Empty;
    public string AuthorName { get; set; } = string.Empty;
    public string Text { get; set; } = string.Empty;
    public bool IsHidden { get; set; }
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
}

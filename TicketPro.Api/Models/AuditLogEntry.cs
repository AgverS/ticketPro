using TicketPro.Api.Authorization;

namespace TicketPro.Api.Models;

public sealed class AuditLogEntry
{
    public int Id { get; set; }
    public string ActorEmail { get; set; } = string.Empty;
    public AppRole ActorRole { get; set; }
    public string Action { get; set; } = string.Empty;
    public string EntityType { get; set; } = string.Empty;
    public int EntityId { get; set; }
    public string Details { get; set; } = string.Empty;
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
}

using TicketPro.Api.Authorization;

namespace TicketPro.Api.Models;

public sealed class UserAccount
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Email { get; set; } = string.Empty;
    public string Password { get; set; } = string.Empty;
    public AppRole Role { get; set; } = AppRole.User;
    public bool IsBlocked { get; set; }
    public DateTime? BlockedUntilUtc { get; set; }
    public string BlockReason { get; set; } = string.Empty;
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
}

namespace TicketPro.Api.Models;

public sealed class ParticipantRegistration
{
    public int Id { get; set; }
    public int EventId { get; set; }
    public string EventTitle { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string Email { get; set; } = string.Empty;
    public int GroupSize { get; set; } = 1;
    public RegistrationStatus Status { get; set; } = RegistrationStatus.Created;
    public bool IsCheckedIn { get; set; }
    public string QrToken { get; set; } = string.Empty;
    public List<RegistrationAnswer> Answers { get; set; } = [];
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;
}

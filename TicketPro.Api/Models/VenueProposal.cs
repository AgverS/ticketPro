namespace TicketPro.Api.Models;

public sealed class VenueProposal
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Address { get; set; } = string.Empty;
    public string District { get; set; } = string.Empty;
    public int Capacity { get; set; }
    public bool IsAccessible { get; set; }
    public double Latitude { get; set; }
    public double Longitude { get; set; }
    public string ProposedByEmail { get; set; } = string.Empty;
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    public VenueProposalStatus Status { get; set; } = VenueProposalStatus.Pending;
    public string ModerationNote { get; set; } = string.Empty;
}

namespace TicketPro.Api.Models;

public sealed class Venue
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Address { get; set; } = string.Empty;
    public string District { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public int Capacity { get; set; }
    public bool IsAccessible { get; set; }
    public bool IsPublic { get; set; } = true;
    public double Latitude { get; set; }
    public double Longitude { get; set; }
}

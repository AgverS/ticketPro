namespace TicketPro.Api.Models;

public sealed class CatalogFilterModel
{
    public string Search { get; set; } = string.Empty;
    public DateTime? DateFrom { get; set; }
    public DateTime? DateTo { get; set; }
    public string Category { get; set; } = "Все";
    public string Tag { get; set; } = "Все";
    public string District { get; set; } = "Все";
    public string Format { get; set; } = "Все";
    public PriceFilterMode PriceFilter { get; set; } = PriceFilterMode.All;
    public string AgeRestriction { get; set; } = "Все";
    public bool OnlyWithSeats { get; set; }
    public bool OnlyAccessible { get; set; }
}

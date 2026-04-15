namespace TicketPro.Api.Models;

public sealed class EventAsset
{
    public string Name { get; set; } = string.Empty;
    public string Url { get; set; } = string.Empty;
    public EventAssetKind Kind { get; set; } = EventAssetKind.GenericDocument;
    public string Description { get; set; } = string.Empty;
}

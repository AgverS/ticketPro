using Microsoft.AspNetCore.Components.Forms;

namespace TicketPro.Api.Services;

public sealed class EmbeddedFileService
{
    public async Task<string> ToDataUrlAsync(IBrowserFile file, long maxBytes, CancellationToken cancellationToken = default)
    {
        await using var stream = file.OpenReadStream(maxAllowedSize: maxBytes, cancellationToken);
        using var buffer = new MemoryStream();
        await stream.CopyToAsync(buffer, cancellationToken);
        var contentType = string.IsNullOrWhiteSpace(file.ContentType) ? "application/octet-stream" : file.ContentType;
        var base64 = Convert.ToBase64String(buffer.ToArray());
        return $"data:{contentType};base64,{base64}";
    }
}

using Microsoft.AspNetCore.Components.Forms;

namespace TicketPro.Api.Services;

public sealed class LocalFileStorageService
{
    private readonly IWebHostEnvironment _environment;

    public LocalFileStorageService(IWebHostEnvironment environment)
    {
        _environment = environment;
    }

    public async Task<string> SaveBrowserFileAsync(IBrowserFile file, string folder, long maxBytes, CancellationToken cancellationToken = default)
    {
        var safeFolder = SanitizePathSegment(folder);
        var safeFileName = SanitizeFileName(file.Name);
        var relativeFolder = Path.Combine("uploads", safeFolder);
        var absoluteFolder = Path.Combine(GetWebRootPath(), relativeFolder);
        Directory.CreateDirectory(absoluteFolder);

        var fileName = $"{Guid.NewGuid():N}_{safeFileName}";
        var absolutePath = Path.Combine(absoluteFolder, fileName);

        await using var source = file.OpenReadStream(maxAllowedSize: maxBytes, cancellationToken);
        await using var target = File.Create(absolutePath);
        await source.CopyToAsync(target, cancellationToken);

        return $"/{relativeFolder.Replace('\\', '/')}/{fileName}";
    }

    public void DeleteIfLocal(string? url)
    {
        if (string.IsNullOrWhiteSpace(url) || !url.StartsWith("/uploads/", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        var relativePath = url.TrimStart('/').Replace('/', Path.DirectorySeparatorChar);
        var absolutePath = Path.Combine(GetWebRootPath(), relativePath);
        if (File.Exists(absolutePath))
        {
            File.Delete(absolutePath);
        }
    }

    private string GetWebRootPath()
    {
        if (!string.IsNullOrWhiteSpace(_environment.WebRootPath))
        {
            return _environment.WebRootPath;
        }

        var fallback = Path.Combine(_environment.ContentRootPath, "wwwroot");
        Directory.CreateDirectory(fallback);
        return fallback;
    }

    private static string SanitizeFileName(string fileName)
    {
        foreach (var ch in Path.GetInvalidFileNameChars())
        {
            fileName = fileName.Replace(ch, '_');
        }

        return fileName.Replace(' ', '_');
    }

    private static string SanitizePathSegment(string segment)
    {
        foreach (var ch in Path.GetInvalidPathChars())
        {
            segment = segment.Replace(ch, '_');
        }

        return string.IsNullOrWhiteSpace(segment) ? "common" : segment.Replace(' ', '-').ToLowerInvariant();
    }
}

using OnCue.Core.Abstractions;

namespace OnCue.Services;

/// <summary>Writes the file to the app cache and opens the system share sheet (Files, Calendar, Mail…).</summary>
public sealed class MauiFileExport : IFileExport
{
    public async Task<bool> ExportAsync(string fileName, string contentType, string content, string? title = null)
    {
        try
        {
            var folder = Path.Combine(FileSystem.CacheDirectory, "export");
            Directory.CreateDirectory(folder);
            var path = Path.Combine(folder, Path.GetFileName(fileName));
            await File.WriteAllTextAsync(path, content);
            await MainThread.InvokeOnMainThreadAsync(() => Share.Default.RequestAsync(new ShareFileRequest
            {
                Title = title ?? fileName,
                File = new ShareFile(path, contentType),
            }));
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or FeatureNotSupportedException)
        {
            return false;
        }
    }
}

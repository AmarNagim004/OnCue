namespace OnCue.Core.Abstractions;

/// <summary>
/// Hands a generated file to the user: a download in the browser, the system share sheet on mobile
/// (save to Files, send to a calendar app, mail it…).
/// </summary>
public interface IFileExport
{
    /// <returns>False when the platform couldn't offer the file (the UI then shows an error).</returns>
    Task<bool> ExportAsync(string fileName, string contentType, string content, string? title = null);
}

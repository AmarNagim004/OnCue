using OnCue.Core.Abstractions;

namespace OnCue.UI.Services;

/// <summary>Default export for the web: a Blob download via oncue.js. Native heads register their own share-based export.</summary>
public sealed class BrowserFileExport(UiInterop ui) : IFileExport
{
    public async Task<bool> ExportAsync(string fileName, string contentType, string content, string? title = null)
    {
        try
        {
            await ui.InvokeVoidAsync("downloadFile", fileName, contentType, content);
            return true;
        }
        catch (Microsoft.JSInterop.JSException)
        {
            return false;
        }
    }
}

namespace OnCue.Core.Abstractions;

/// <summary>
/// Where the app language choice is kept. It is read at start-up, before the UI exists, so it lives in
/// platform preferences (MAUI) or localStorage (web), not in the document store.
/// </summary>
public interface ILanguageStore
{
    /// <summary>"en", "nl", or null for the device language.</summary>
    string? Saved { get; }

    void Save(string? code);

    /// <summary>Re-applies texts the OS keeps on its side (Android notification channel names).</summary>
    void RefreshNativeTexts();
}

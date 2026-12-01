namespace OnCue.Core.Storage;

/// <summary>Small app-wide preferences (persisted as one document).</summary>
public sealed record AppSettings
{
    public const string DocumentId = "app";

    public bool OnboardingCompleted { get; init; }

    public Reminders.ReminderPreferences Reminders { get; init; } = new();

    public DateTimeOffset UpdatedAt { get; init; }
}

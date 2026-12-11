namespace OnCue.UI.Components.Alarms;

/// <summary>
/// Vibration on or off and its pattern as stored on an alarm or rule (<see cref="OnCue.Core.Alarms.VibrationPatterns.Stored"/>:
/// null = Basic). Off keeps the pattern, so turning vibration back on brings it back.
/// </summary>
public readonly record struct VibrationChoice(bool Vibrate, string? Pattern);

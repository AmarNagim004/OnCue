namespace OnCue.UI.Components;

public enum ButtonVariant { Primary, Tonal, Secondary, Ghost, Danger }

public enum ButtonSize { Sm, Md, Lg }

public enum IconButtonVariant { Plain, Tonal, Filled }

/// <summary>Colour role for chips, badges and list-row icons.</summary>
public enum Tone { Neutral, Primary, Accent, Success, Warning, Danger }

public enum SkeletonShape { Text, Block, Circle }

/// <summary>An option for <see cref="OcSegmented{TValue}"/>.</summary>
public sealed record SegmentOption<TValue>(TValue Value, string Label, string? Icon = null);

using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Rendering;

namespace OnCue.UI.Components;

/// <summary>
/// An SVG <c>&lt;text&gt;</c> element. Razor reads <c>&lt;text&gt;</c> in markup as its own text tag, so it can't be
/// written inline; inside an <c>&lt;svg&gt;</c> Blazor creates this one in the SVG namespace.
/// </summary>
public sealed class OcSvgText : ComponentBase
{
    [Parameter] public string? Class { get; set; }

    [Parameter] public double X { get; set; }

    [Parameter] public double Y { get; set; }

    [Parameter] public string? Text { get; set; }

    protected override void BuildRenderTree(RenderTreeBuilder builder)
    {
        builder.OpenElement(0, "text");
        builder.AddAttribute(1, "class", Class);
        builder.AddAttribute(2, "x", X.ToString(System.Globalization.CultureInfo.InvariantCulture));
        builder.AddAttribute(3, "y", Y.ToString(System.Globalization.CultureInfo.InvariantCulture));
        builder.AddContent(4, Text);
        builder.CloseElement();
    }
}

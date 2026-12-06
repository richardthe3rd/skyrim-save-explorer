using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;

namespace EssExplorer.App.Views;

/// <summary>
/// The one mark for a value or section that is inferred or heuristic rather than documented: a muted "≈" after its
/// label, in place of "(inferred)" written out. Its tooltip, and the name screen readers hear, say "Inferred"; the
/// section's (i) help says how. The status bar explains the mark once.
/// </summary>
public sealed class InferredMark : TextBlock
{
    public const string Explanation = "≈ inferred: worked out by comparing saves, not documented";

    public InferredMark()
    {
        Text = "≈";
        Classes.Add("muted");
        Classes.Add("inferred");
        VerticalAlignment = VerticalAlignment.Center;
        Focusable = true;
        ToolTip.SetTip(this, "Inferred: worked out by comparing saves or from a heuristic reading, not documented.");
        AutomationProperties.SetName(this, "Inferred");
    }

    protected override Type StyleKeyOverride => typeof(TextBlock);
}

using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.VisualTree;

namespace FamilyFinance.Ui.Tests;

/// <summary>What makes a screen hard to use, found by measuring it: text cut off and things outside the screen.</summary>
public static class Layout
{
    /// <summary>
    /// Text that does not fit and is cut without "…" (a deliberate "…" is fine), and controls that go past the right
    /// edge where nothing scrolls sideways.
    /// </summary>
    public static IReadOnlyList<string> Problems(Window window)
    {
        ArgumentNullException.ThrowIfNull(window);
        var problems = new List<string>();
        foreach (var text in window.GetVisualDescendants().OfType<TextBlock>().Where(Shown))
        {
            if (text.TextWrapping == TextWrapping.NoWrap && text.TextTrimming == TextTrimming.None
                && text.TextLayout.WidthIncludingTrailingWhitespace > text.Bounds.Width + 1.5)
            {
                problems.Add($"отрязан текст: „{text.Text}“ ({text.TextLayout.WidthIncludingTrailingWhitespace:0} > {text.Bounds.Width:0})");
            }
        }

        foreach (var control in window.GetVisualDescendants().OfType<Control>().Where(c => Shown(c) && c is TextBlock or Button or TextBox or ComboBox or CheckBox))
        {
            if (control.TranslatePoint(new Point(control.Bounds.Width, 0), window) is { } right
                && right.X > window.Bounds.Width + 1
                && !InsideSidewaysScroll(control))
            {
                problems.Add($"извън екрана вдясно: {Describe(control)} (до {right.X:0} при ширина {window.Bounds.Width:0})");
            }
        }

        return problems.Distinct().ToList();
    }

    private static bool Shown(Control control) =>
        control.IsEffectivelyVisible && control.Bounds.Width > 0 && control.Bounds.Height > 0 && !InsideClosedOrHidden(control);

    /// <summary>Content inside an Expander that is closed, or scrolled away vertically, is not what is being checked.</summary>
    private static bool InsideClosedOrHidden(Control control) =>
        control.GetVisualAncestors().OfType<Expander>().Any(e => !e.IsExpanded);

    private static bool InsideSidewaysScroll(Control control) =>
        control.GetVisualAncestors().OfType<ScrollViewer>().Any(s => s.HorizontalScrollBarVisibility != Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled && s.Extent.Width > s.Viewport.Width + 1);

    private static string Describe(Control control) => control switch
    {
        TextBlock t => $"текст „{t.Text}“",
        Button b => $"бутон „{(b.Content as string) ?? b.GetVisualDescendants().OfType<TextBlock>().FirstOrDefault()?.Text ?? ToolTip.GetTip(b) as string ?? "?"}“",
        TextBox t => $"поле „{t.PlaceholderText ?? t.Text}“",
        _ => control.GetType().Name,
    };
}

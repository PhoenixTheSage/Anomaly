using System;
using System.Reflection;
using VRageMath;

namespace ClientPlugin.RichHud;

// Master currently publishes public control ID -> Element -> Format, but no
// terminal accessor for formatting. Preserve the server module's GlyphFormat
// type and all its font/size/alignment fields across the assembly boundary.
// Upstream replacement: an append-only terminal glyph-format accessor.
internal static class TerminalStatusStyle
{
    public static void Apply(object control, Color color)
    {
        var element = control?.GetType().GetProperty("Element", BindingFlags.Public | BindingFlags.Instance)?.GetValue(control);
        var property = element?.GetType().GetProperty("Format", BindingFlags.Public | BindingFlags.Instance);
        var format = property?.GetValue(element);
        var withColor = format?.GetType().GetMethod("WithColor", new[] { typeof(Color) });
        if (property == null || !property.CanWrite || withColor == null)
            throw new NotSupportedException("Rich HUD Master lacks the public label formatting contract required by StatusLine.");
        property.SetValue(element, withColor.Invoke(format, new object[] { color }));
    }
}

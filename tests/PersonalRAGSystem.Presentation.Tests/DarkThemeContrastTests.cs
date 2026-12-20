using System.Globalization;
using System.Xml.Linq;

namespace PersonalRAGSystem.Presentation.Tests;

public sealed class DarkThemeContrastTests
{
    private static readonly XNamespace WpfNamespace = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";
    private static readonly XNamespace XNamespace = "http://schemas.microsoft.com/winfx/2006/xaml";

    [Fact]
    public void DarkThemeColors_MeetWcagAaMinimumContrastRatio()
    {
        var stylesPath = Path.GetFullPath(Path.Combine(
            AppContext.BaseDirectory,
            "..", "..", "..", "..", "..",
            "src", "PersonalRAGSystem.Presentation.Wpf", "Resources", "Styles.xaml"));

        Assert.True(File.Exists(stylesPath), $"Styles.xaml not found at {stylesPath}");

        var doc = XDocument.Load(stylesPath);
        var colors = doc.Root!
            .Elements(WpfNamespace + "Color")
            .ToDictionary(
                e => e.Attribute(XNamespace + "Key")!.Value,
                e => ParseHexColor(e.Value.Trim()));

        var surface = colors["DarkSurfaceColor"];
        var assistantBubble = colors["DarkAssistantBubbleColor"];
        var userBubble = colors["DarkUserBubbleColor"];

        var primaryText = colors["DarkTextPrimaryColor"];
        var secondaryText = colors["DarkTextSecondaryColor"];
        var accentText = colors["DarkAccentTextColor"];
        var dangerText = colors["DarkDangerTextColor"];
        var uploadAccent = colors["UploadAccentColor"];
        var askAccent = colors["AskAccentColor"];

        // WCAG 2.1 AA requires >= 4.5:1 for normal text.
        Assert.True(ComputeContrastRatio(primaryText, surface) >= 4.5);
        Assert.True(ComputeContrastRatio(secondaryText, surface) >= 4.5);
        Assert.True(ComputeContrastRatio(accentText, surface) >= 4.5);
        Assert.True(ComputeContrastRatio(dangerText, surface) >= 4.5);
        Assert.True(ComputeContrastRatio(uploadAccent, surface) >= 4.5);
        Assert.True(ComputeContrastRatio(primaryText, askAccent) >= 4.5);

        Assert.True(ComputeContrastRatio(primaryText, assistantBubble) >= 4.5);
        Assert.True(ComputeContrastRatio(secondaryText, assistantBubble) >= 4.5);

        Assert.True(ComputeContrastRatio(primaryText, userBubble) >= 4.5);
        Assert.True(ComputeContrastRatio(secondaryText, userBubble) >= 4.5);
    }

    private static (byte R, byte G, byte B) ParseHexColor(string hex)
    {
        var clean = hex.TrimStart('#');
        if (clean.Length == 8)
            clean = clean[2..]; // Strip alpha

        var r = byte.Parse(clean[0..2], NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        var g = byte.Parse(clean[2..4], NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        var b = byte.Parse(clean[4..6], NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        return (r, g, b);
    }

    private static double ComputeContrastRatio((byte R, byte G, byte B) fg, (byte R, byte G, byte B) bg)
    {
        var l1 = RelativeLuminance(fg);
        var l2 = RelativeLuminance(bg);
        var lighter = Math.Max(l1, l2);
        var darker = Math.Min(l1, l2);
        return (lighter + 0.05) / (darker + 0.05);
    }

    private static double RelativeLuminance((byte R, byte G, byte B) c)
    {
        static double Linearize(byte channel)
        {
            var srgb = channel / 255.0;
            return srgb <= 0.03928
                ? srgb / 12.92
                : Math.Pow((srgb + 0.055) / 1.055, 2.4);
        }

        return (0.2126 * Linearize(c.R)) + (0.7152 * Linearize(c.G)) + (0.0722 * Linearize(c.B));
    }
}

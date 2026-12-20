using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;

namespace PersonalRAGSystem.Presentation.Wpf.Behaviors;

/// <summary>
/// Attached behavior that renders lightweight Markdown (headings, bullets, bold, italic, inline code, code blocks)
/// into a <see cref="TextBlock"/>'s <see cref="TextBlock.Inlines"/>.
/// </summary>
public static partial class MarkdownTextBehavior
{
    public static readonly DependencyProperty MarkdownProperty =
        DependencyProperty.RegisterAttached(
            "Markdown",
            typeof(string),
            typeof(MarkdownTextBehavior),
            new PropertyMetadata(string.Empty, OnMarkdownChanged));

    private static readonly FontFamily CodeFont = new("Consolas");
    private static readonly Brush CodeBackgroundBrush = new SolidColorBrush(Color.FromRgb(24, 23, 48));
    private static readonly Brush CodeForegroundBrush = new SolidColorBrush(Color.FromRgb(165, 180, 252));

    static MarkdownTextBehavior()
    {
        CodeBackgroundBrush.Freeze();
        CodeForegroundBrush.Freeze();
    }

    public static string GetMarkdown(DependencyObject obj) =>
        (string)obj.GetValue(MarkdownProperty);

    public static void SetMarkdown(DependencyObject obj, string value) =>
        obj.SetValue(MarkdownProperty, value);

    private static void OnMarkdownChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not TextBlock textBlock)
            return;

        textBlock.Inlines.Clear();
        var markdown = e.NewValue as string;
        if (string.IsNullOrEmpty(markdown))
            return;

        RenderMarkdown(textBlock, markdown);
    }

    public static void RenderMarkdown(TextBlock textBlock, string markdown)
    {
        ArgumentNullException.ThrowIfNull(textBlock);

        var lines = markdown.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
        var inCodeBlock = false;

        for (var i = 0; i < lines.Length; i++)
        {
            var line = lines[i];
            var trimmed = line.TrimStart();

            if (trimmed.StartsWith("```", StringComparison.Ordinal))
            {
                inCodeBlock = !inCodeBlock;
                continue;
            }

            if (i > 0 && textBlock.Inlines.Count > 0)
                textBlock.Inlines.Add(new LineBreak());

            if (inCodeBlock)
            {
                textBlock.Inlines.Add(new Run(line)
                {
                    FontFamily = CodeFont,
                    Foreground = CodeForegroundBrush,
                    Background = CodeBackgroundBrush
                });
                continue;
            }

            if (TryRenderHeading(textBlock, trimmed))
                continue;

            if (trimmed.StartsWith("- ", StringComparison.Ordinal) || trimmed.StartsWith("* ", StringComparison.Ordinal))
            {
                textBlock.Inlines.Add(new Run("  \u2022 ") { FontWeight = FontWeights.Bold });
                AppendInlineMarkdown(textBlock, trimmed[2..]);
                continue;
            }

            AppendInlineMarkdown(textBlock, line);
        }
    }

    private static bool TryRenderHeading(TextBlock textBlock, string trimmed)
    {
        var level = 0;
        while (level < trimmed.Length && level < 4 && trimmed[level] == '#')
            level++;

        if (level == 0 || level >= trimmed.Length || trimmed[level] != ' ')
            return false;

        var headingText = trimmed[(level + 1)..].Trim();
        var fontSize = level switch
        {
            1 => textBlock.FontSize + 4,
            2 => textBlock.FontSize + 2,
            _ => textBlock.FontSize + 1
        };

        textBlock.Inlines.Add(new Run(headingText)
        {
            FontWeight = FontWeights.SemiBold,
            FontSize = fontSize
        });
        return true;
    }

    private static void AppendInlineMarkdown(TextBlock textBlock, string text)
    {
        var lastIndex = 0;
        foreach (Match match in InlineTokenRegex().Matches(text))
        {
            if (match.Index > lastIndex)
                textBlock.Inlines.Add(new Run(text[lastIndex..match.Index]));

            if (match.Groups["bold"].Success)
            {
                textBlock.Inlines.Add(new Run(match.Groups["bold"].Value) { FontWeight = FontWeights.Bold });
            }
            else if (match.Groups["italic"].Success)
            {
                textBlock.Inlines.Add(new Run(match.Groups["italic"].Value) { FontStyle = FontStyles.Italic });
            }
            else if (match.Groups["code"].Success)
            {
                textBlock.Inlines.Add(new Run($" {match.Groups["code"].Value} ")
                {
                    FontFamily = CodeFont,
                    Foreground = CodeForegroundBrush,
                    Background = CodeBackgroundBrush
                });
            }

            lastIndex = match.Index + match.Length;
        }

        if (lastIndex < text.Length)
            textBlock.Inlines.Add(new Run(text[lastIndex..]));
    }

    [GeneratedRegex(@"(\*\*(?<bold>[^*]+)\*\*|\*(?<italic>[^*\n]+)\*|`(?<code>[^`]+)`)", RegexOptions.Compiled)]
    private static partial Regex InlineTokenRegex();
}

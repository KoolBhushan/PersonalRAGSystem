using System.Text.RegularExpressions;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Media;

namespace PersonalRAGSystem.Presentation.Desktop.Behaviors;

/// <summary>
/// Attached behavior that renders lightweight Markdown (headings, bullets, bold, italic, inline code, code blocks)
/// into an Avalonia <see cref="TextBlock"/>'s <see cref="TextBlock.Inlines"/>.
/// </summary>
public static partial class MarkdownTextBehavior
{
    public static readonly AttachedProperty<string?> MarkdownProperty =
        AvaloniaProperty.RegisterAttached<TextBlock, string?>(
            "Markdown",
            typeof(MarkdownTextBehavior));

    private static readonly FontFamily CodeFont = new("JetBrains Mono, Cascadia Mono, Menlo, Consolas, monospace");
    private static readonly IBrush CodeBackgroundBrush = new SolidColorBrush(Color.FromRgb(24, 23, 48)).ToImmutable();
    private static readonly IBrush CodeForegroundBrush = new SolidColorBrush(Color.FromRgb(165, 180, 252)).ToImmutable();

    static MarkdownTextBehavior()
    {
        MarkdownProperty.Changed.AddClassHandler<TextBlock>((textBlock, e) =>
        {
            textBlock.Inlines?.Clear();
            var markdown = e.NewValue as string;
            if (!string.IsNullOrEmpty(markdown))
                RenderMarkdown(textBlock, markdown);
        });
    }

    public static string? GetMarkdown(TextBlock obj) => obj.GetValue(MarkdownProperty);
    public static void SetMarkdown(TextBlock obj, string? value) => obj.SetValue(MarkdownProperty, value);

    public static void RenderMarkdown(TextBlock textBlock, string markdown)
    {
        ArgumentNullException.ThrowIfNull(textBlock);
        textBlock.Inlines ??= new InlineCollection();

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
                textBlock.Inlines.Add(new Run("  \u2022 ") { FontWeight = FontWeight.Bold });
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
        var baseSize = textBlock.FontSize > 0 ? textBlock.FontSize : 14;
        var fontSize = level switch
        {
            1 => baseSize + 4,
            2 => baseSize + 2,
            _ => baseSize + 1
        };

        textBlock.Inlines!.Add(new Run(headingText)
        {
            FontWeight = FontWeight.SemiBold,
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
                textBlock.Inlines!.Add(new Run(text[lastIndex..match.Index]));

            if (match.Groups["bold"].Success)
            {
                textBlock.Inlines!.Add(new Run(match.Groups["bold"].Value) { FontWeight = FontWeight.Bold });
            }
            else if (match.Groups["italic"].Success)
            {
                textBlock.Inlines!.Add(new Run(match.Groups["italic"].Value) { FontStyle = FontStyle.Italic });
            }
            else if (match.Groups["code"].Success)
            {
                textBlock.Inlines!.Add(new Run($" {match.Groups["code"].Value} ")
                {
                    FontFamily = CodeFont,
                    Foreground = CodeForegroundBrush,
                    Background = CodeBackgroundBrush
                });
            }

            lastIndex = match.Index + match.Length;
        }

        if (lastIndex < text.Length)
            textBlock.Inlines!.Add(new Run(text[lastIndex..]));
    }

    [GeneratedRegex(@"(\*\*(?<bold>[^*]+)\*\*|\*(?<italic>[^*\n]+)\*|`(?<code>[^`]+)`)", RegexOptions.Compiled)]
    private static partial Regex InlineTokenRegex();
}

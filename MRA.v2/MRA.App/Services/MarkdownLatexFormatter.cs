using System.Text.RegularExpressions;
using Microsoft.Maui.Controls.Shapes;

namespace MRA.App.Services;

/// <summary>
/// Fast, lightweight native MAUI FormattedString renderer for Markdown (headings, bold, italic,
/// inline code, lists) and LaTeX math ($...$, $$...$$, Greek symbols, operators, fractions, superscripts).
/// </summary>
public static class MarkdownLatexFormatter
{
    private static readonly (string Pattern, string Replacement)[] LatexMap =
    [
        (@"\\frac\{([^{}]+)\}\{([^{}]+)\}", "($1)/($2)"),
        (@"\\sqrt\{([^{}]+)\}", "√($1)"),
        (@"\\alpha\b", "α"), (@"\\beta\b", "β"), (@"\\gamma\b", "γ"), (@"\\delta\b", "δ"),
        (@"\\epsilon\b", "ε"), (@"\\theta\b", "θ"), (@"\\lambda\b", "λ"), (@"\\mu\b", "μ"),
        (@"\\pi\b", "π"), (@"\\sigma\b", "σ"), (@"\\tau\b", "τ"), (@"\\phi\b", "φ"),
        (@"\\psi\b", "ψ"), (@"\\omega\b", "ω"), (@"\\Delta\b", "Δ"), (@"\\Sigma\b", "Σ"),
        (@"\\Omega\b", "Ω"), (@"\\sum\b", "∑"), (@"\\prod\b", "∏"), (@"\\int\b", "∫"),
        (@"\\infty\b", "∞"), (@"\\partial\b", "∂"), (@"\\nabla\b", "∇"),
        (@"\\leq\b|\\le\b", "≤"), (@"\\geq\b|\\ge\b", "≥"), (@"\\neq\b|\\ne\b", "≠"),
        (@"\\approx\b", "≈"), (@"\\equiv\b", "≡"), (@"\\times\b", "×"), (@"\\cdot\b", "·"),
        (@"\\pm\b", "±"), (@"\\rightarrow\b|\\to\b", "→"), (@"\\leftarrow\b", "←"),
        (@"\\Rightarrow\b", "⇒"), (@"\\in\b", "∈"), (@"\\forall\b", "∀"), (@"\\exists\b", "∃"),
        (@"\^0", "⁰"), (@"\^1", "¹"), (@"\^2", "²"), (@"\^3", "³"), (@"\^4", "⁴"),
        (@"\^5", "⁵"), (@"\^6", "⁶"), (@"\^7", "⁷"), (@"\^8", "⁸"), (@"\^9", "⁹"),
        (@"\^n", "ⁿ"), (@"_0", "₀"), (@"_1", "₁"), (@"_2", "₂"), (@"_i", "ᵢ"), (@"_n", "ₙ"),
        (@"\\text\{([^{}]+)\}", "$1"), (@"\\mathrm\{([^{}]+)\}", "$1"), (@"\\mathbf\{([^{}]+)\}", "$1")
    ];

    private static readonly (Regex Regex, string Replacement)[] CompiledLatexMap = LatexMap
        .Select(x => (new Regex(x.Pattern, RegexOptions.Compiled), x.Replacement))
        .ToArray();

    private static readonly Regex HeadingRegex = new(@"^(#{1,3})\s+(.*)$", RegexOptions.Compiled);
    private static readonly Regex BulletRegex = new(@"^\s*[-*]\s+(.*)$", RegexOptions.Compiled);
    private static readonly Regex InlineTokenRegex = new(@"(\*\*[^*]+\*\*|\*[^*]+\*|`[^`]+`)", RegexOptions.Compiled);
    private static readonly Regex LatexBlockRegex = new(@"\$\$([\s\S]+?)\$\$|\$([^$\n]+?)\$", RegexOptions.Compiled);

    public static FormattedString Format(string rawText, Color? primaryColor = null, Color? accentColor = null)
    {
        var fs = new FormattedString();
        if (string.IsNullOrEmpty(rawText)) return fs;

        var normalized = ConvertLatex(rawText);
        var lines = normalized.Replace("\r\n", "\n").Split('\n');
        var inCodeBlock = false;

        for (int li = 0; li < lines.Length; li++)
        {
            var line = lines[li];
            if (line.TrimStart().StartsWith("```"))
            {
                inCodeBlock = !inCodeBlock;
                continue;
            }

            if (inCodeBlock)
            {
                fs.Spans.Add(new Span
                {
                    Text = "  " + line + (li < lines.Length - 1 ? "\n" : ""),
                    FontFamily = "Consolas",
                    FontSize = 12,
                    TextColor = accentColor
                });
                continue;
            }

            var headingMatch = HeadingRegex.Match(line);
            if (headingMatch.Success)
            {
                var level = headingMatch.Groups[1].Value.Length;
                fs.Spans.Add(new Span
                {
                    Text = headingMatch.Groups[2].Value.Trim() + (li < lines.Length - 1 ? "\n" : ""),
                    FontAttributes = FontAttributes.Bold,
                    FontSize = level == 1 ? 17 : level == 2 ? 15.5 : 14.5,
                    TextColor = primaryColor
                });
                continue;
            }

            var bulletMatch = BulletRegex.Match(line);
            if (bulletMatch.Success)
            {
                fs.Spans.Add(new Span { Text = "  • ", FontAttributes = FontAttributes.Bold, TextColor = accentColor });
                AppendInlineSpans(fs, bulletMatch.Groups[1].Value, accentColor);
            }
            else
            {
                AppendInlineSpans(fs, line, accentColor);
            }

            if (li < lines.Length - 1)
                fs.Spans.Add(new Span { Text = "\n" });
        }

        return fs;
    }

    private static void AppendInlineSpans(FormattedString fs, string line, Color? accentColor)
    {
        int lastIdx = 0;
        foreach (Match m in InlineTokenRegex.Matches(line))
        {
            if (m.Index > lastIdx)
                fs.Spans.Add(new Span { Text = line[lastIdx..m.Index] });

            var tok = m.Value;
            if (tok.StartsWith("**") && tok.EndsWith("**"))
                fs.Spans.Add(new Span { Text = tok[2..^2], FontAttributes = FontAttributes.Bold });
            else if (tok.StartsWith('*') && tok.EndsWith('*'))
                fs.Spans.Add(new Span { Text = tok[1..^1], FontAttributes = FontAttributes.Italic });
            else if (tok.StartsWith('`') && tok.EndsWith('`'))
                fs.Spans.Add(new Span { Text = tok[1..^1], FontFamily = "Consolas", FontSize = 12.5, TextColor = accentColor });

            lastIdx = m.Index + m.Length;
        }
        if (lastIdx < line.Length)
            fs.Spans.Add(new Span { Text = line[lastIdx..] });
    }

    public static string ConvertLatex(string input)
    {
        if (!input.Contains('$')) return input;
        return LatexBlockRegex.Replace(input, m =>
        {
            var expr = m.Groups[1].Success ? m.Groups[1].Value.Trim() : m.Groups[2].Value.Trim();
            foreach (var (rx, rep) in CompiledLatexMap)
                expr = rx.Replace(expr, rep);
            expr = expr.Replace("{", "").Replace("}", "");
            return m.Groups[1].Success ? $"\n    {expr}\n" : expr;
        });
    }

    /// <summary>
    /// Renders Markdown + LaTeX AND real bordered Grid tables when pipe tables (| Col | Col |) are present.
    /// </summary>
    public static View BuildRichContentView(string rawText, Color primaryColor, Color accentColor, double fontScale = 1.0)
    {
        if (string.IsNullOrWhiteSpace(rawText) || !rawText.Contains('|'))
        {
            return new Label
            {
                FormattedText = Format(rawText, primaryColor, accentColor),
                FontSize = 13.5 * fontScale,
                LineBreakMode = LineBreakMode.WordWrap
            };
        }

        var container = new VerticalStackLayout { Spacing = 8 };
        var lines = rawText.Replace("\r\n", "\n").Split('\n');
        var textBuf = new List<string>();
        int i = 0;

        void FlushText()
        {
            if (textBuf.Count == 0) return;
            var block = string.Join("\n", textBuf).Trim();
            textBuf.Clear();
            if (!string.IsNullOrWhiteSpace(block))
            {
                container.Children.Add(new Label
                {
                    FormattedText = Format(block, primaryColor, accentColor),
                    FontSize = 13.5 * fontScale,
                    LineBreakMode = LineBreakMode.WordWrap
                });
            }
        }

        while (i < lines.Length)
        {
            // Detect Markdown table: header row with '|' followed by separator row like |---|---|
            if (i + 1 < lines.Length &&
                lines[i].Contains('|') &&
                Regex.IsMatch(lines[i + 1].Trim(), @"^\|?[\s:\-]+\|[\s:\-\|]+$"))
            {
                FlushText();
                var tableRows = new List<string[]>();
                tableRows.Add(SplitTableRow(lines[i]));
                i += 2; // skip header + separator
                while (i < lines.Length && lines[i].Contains('|') && !string.IsNullOrWhiteSpace(lines[i]))
                {
                    tableRows.Add(SplitTableRow(lines[i]));
                    i++;
                }
                container.Children.Add(BuildTableGrid(tableRows, accentColor));
                continue;
            }

            textBuf.Add(lines[i]);
            i++;
        }

        FlushText();
        return container;
    }

    private static string[] SplitTableRow(string line) =>
        line.Trim().Trim('|').Split('|').Select(c => ConvertLatex(c.Trim())).ToArray();

    private static View BuildTableGrid(List<string[]> rows, Color accentColor)
    {
        int colCount = rows.Max(r => r.Length);
        var grid = new Grid { ColumnSpacing = 1, RowSpacing = 1 };
        for (int c = 0; c < colCount; c++)
            grid.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Auto));

        for (int r = 0; r < rows.Count; r++)
        {
            grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            var isHeader = r == 0;
            for (int c = 0; c < colCount; c++)
            {
                var cellText = c < rows[r].Length ? rows[r][c] : "";
                var cellBorder = new Border
                {
                    Padding = new Thickness(10, 6),
                    StrokeThickness = 0.5,
                    MaximumWidthRequest = 260,
                    Content = new Label
                    {
                        Text = cellText.Replace("**", ""),
                        FontSize = isHeader ? 12.5 : 12,
                        FontAttributes = isHeader ? FontAttributes.Bold : FontAttributes.None,
                        TextColor = isHeader ? accentColor : null,
                        LineBreakMode = LineBreakMode.WordWrap
                    }
                };
                cellBorder.SetDynamicResource(Border.BackgroundColorProperty, isHeader || r % 2 == 0 ? "SurfaceElevatedColor" : "SurfaceColor");
                cellBorder.SetDynamicResource(Border.StrokeProperty, "BorderColor");
                grid.Add(cellBorder, c, r);
            }
        }

        var tableScroll = new ScrollView
        {
            Orientation = ScrollOrientation.Horizontal,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Default,
            Content = new Border
            {
                StrokeShape = new RoundRectangle { CornerRadius = 8 },
                StrokeThickness = 1,
                Content = grid
            }
        };
#if WINDOWS
        // Prevent horizontal table ScrollView from eating vertical mouse-wheel events inside Chat!
        tableScroll.HandlerChanged += (s, _) =>
        {
            if (s is ScrollView mv && mv.Handler?.PlatformView is Microsoft.UI.Xaml.Controls.ScrollViewer sv)
            {
                sv.VerticalScrollMode = Microsoft.UI.Xaml.Controls.ScrollMode.Disabled;
                sv.VerticalScrollBarVisibility = Microsoft.UI.Xaml.Controls.ScrollBarVisibility.Disabled;
                sv.IsVerticalScrollChainingEnabled = true;
            }
        };
#endif
        return tableScroll;
    }
}

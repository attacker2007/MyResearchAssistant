using System.Text.RegularExpressions;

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
}

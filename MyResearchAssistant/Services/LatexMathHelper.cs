using System;
using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.UI;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Media;
using Windows.ApplicationModel.DataTransfer;

namespace MyResearchAssistant.Services
{
    public static class LatexMathHelper
    {
        private static readonly Dictionary<string, string> GreekAndSymbols = new(StringComparer.Ordinal)
        {
            // Greek Lowercase
            { @"\alpha", "α" },
            { @"\beta", "β" },
            { @"\gamma", "γ" },
            { @"\delta", "δ" },
            { @"\epsilon", "ε" },
            { @"\varepsilon", "ε" },
            { @"\zeta", "ζ" },
            { @"\eta", "η" },
            { @"\theta", "θ" },
            { @"\vartheta", "ϑ" },
            { @"\iota", "ι" },
            { @"\kappa", "κ" },
            { @"\lambda", "λ" },
            { @"\mu", "μ" },
            { @"\nu", "ν" },
            { @"\xi", "ξ" },
            { @"\pi", "π" },
            { @"\varpi", "ϖ" },
            { @"\rho", "ρ" },
            { @"\varrho", "ϱ" },
            { @"\sigma", "σ" },
            { @"\varsigma", "ς" },
            { @"\tau", "τ" },
            { @"\upsilon", "υ" },
            { @"\phi", "φ" },
            { @"\varphi", "ϕ" },
            { @"\chi", "χ" },
            { @"\psi", "ψ" },
            { @"\omega", "ω" },

            // Greek Uppercase
            { @"\Gamma", "Γ" },
            { @"\Delta", "Δ" },
            { @"\Theta", "Θ" },
            { @"\Lambda", "Λ" },
            { @"\Xi", "Ξ" },
            { @"\Pi", "Π" },
            { @"\Sigma", "Σ" },
            { @"\Upsilon", "Υ" },
            { @"\Phi", "Φ" },
            { @"\Psi", "Ψ" },
            { @"\Omega", "Ω" },

            // Binary Operators & Relations
            { @"\pm", "±" },
            { @"\mp", "∓" },
            { @"\times", "×" },
            { @"\div", "÷" },
            { @"\cdot", "·" },
            { @"\ast", "*" },
            { @"\star", "⋆" },
            { @"\circ", "∘" },
            { @"\bullet", "•" },
            { @"\leq", "≤" },
            { @"\le", "≤" },
            { @"\geq", "≥" },
            { @"\ge", "≥" },
            { @"\neq", "≠" },
            { @"\ne", "≠" },
            { @"\approx", "≈" },
            { @"\equiv", "≡" },
            { @"\sim", "∼" },
            { @"\simeq", "≃" },
            { @"\cong", "≅" },
            { @"\propto", "∝" },
            { @"\ll", "≪" },
            { @"\gg", "≫" },

            // Sets & Logic
            { @"\in", "∈" },
            { @"\notin", "∉" },
            { @"\ni", "∋" },
            { @"\subset", "⊂" },
            { @"\subseteq", "⊆" },
            { @"\supset", "⊃" },
            { @"\supseteq", "⊇" },
            { @"\cap", "∩" },
            { @"\cup", "∪" },
            { @"\setminus", "∖" },
            { @"\forall", "∀" },
            { @"\exists", "∃" },
            { @"\nexists", "∄" },
            { @"\neg", "¬" },
            { @"\lnot", "¬" },
            { @"\land", "∧" },
            { @"\lor", "∨" },
            { @"\top", "⊤" },
            { @"\bot", "⊥" },
            { @"\emptyset", "∅" },

            // Arrows
            { @"\rightarrow", "→" },
            { @"\to", "→" },
            { @"\leftarrow", "←" },
            { @"\gets", "←" },
            { @"\leftrightarrow", "↔" },
            { @"\Rightarrow", "⇒" },
            { @"\implies", "⇒" },
            { @"\Leftarrow", "⇐" },
            { @"\Leftrightarrow", "⇔" },
            { @"\iff", "⇔" },
            { @"\uparrow", "↑" },
            { @"\downarrow", "↓" },
            { @"\mapsto", "↦" },

            // Calculus & Large Operators
            { @"\partial", "∂" },
            { @"\nabla", "∇" },
            { @"\infty", "∞" },
            { @"\sum", "∑" },
            { @"\prod", "∏" },
            { @"\coprod", "∐" },
            { @"\int", "∫" },
            { @"\iint", "∬" },
            { @"\iiint", "∭" },
            { @"\oint", "∮" },

            // Blackboard Bold Number Sets
            { @"\mathbb{R}", "ℝ" },
            { @"\mathbb{N}", "ℕ" },
            { @"\mathbb{Z}", "ℤ" },
            { @"\mathbb{Q}", "ℚ" },
            { @"\mathbb{C}", "ℂ" },
            { @"\mathbb{P}", "ℙ" },

            // Dots
            { @"\dots", "…" },
            { @"\cdots", "…" },
            { @"\ldots", "…" },
            { @"\vdots", "⋮" },
            { @"\ddots", "⋱" },

            // Miscellaneous
            { @"\degree", "°" },
            { @"\hbar", "ℏ" },
            { @"\ell", "ℓ" },
            { @"\Re", "ℜ" },
            { @"\Im", "ℑ" },
            { @"\aleph", "ℵ" },
            { @"\angle", "∠" },
            { @"\perp", "⊥" },
            { @"\parallel", "∥" }
        };

        private static readonly Dictionary<char, char> SuperscriptMap = new()
        {
            { '0', '⁰' }, { '1', '¹' }, { '2', '²' }, { '3', '³' }, { '4', '⁴' },
            { '5', '⁵' }, { '6', '⁶' }, { '7', '⁷' }, { '8', '⁸' }, { '9', '⁹' },
            { '+', '⁺' }, { '-', '⁻' }, { '=', '⁼' }, { '(', '⁽' }, { ')', '⁾' },
            { 'n', 'ⁿ' }, { 'i', 'ⁱ' }, { 'x', 'ˣ' }, { 'y', 'ʸ' }, { 'a', 'ᵃ' },
            { 'b', 'ᵇ' }, { 'c', 'ᶜ' }, { 'd', 'ᵈ' }, { 'e', 'ᵉ' }, { 'k', 'ᵏ' },
            { 'm', 'ᵐ' }, { 'p', 'ᵖ' }, { 'r', 'ʳ' }, { 't', 'ᵗ' }
        };

        private static readonly Dictionary<char, char> SubscriptMap = new()
        {
            { '0', '₀' }, { '1', '₁' }, { '2', '₂' }, { '3', '₃' }, { '4', '₄' },
            { '5', '₅' }, { '6', '₆' }, { '7', '₇' }, { '8', '₈' }, { '9', '₉' },
            { '+', '₊' }, { '-', '₋' }, { '=', '₌' }, { '(', '₍' }, { ')', '₎' },
            { 'a', 'ₐ' }, { 'e', 'ₑ' }, { 'h', 'ₕ' }, { 'i', 'ᵢ' }, { 'j', 'ⱼ' },
            { 'k', 'ₖ' }, { 'l', 'ₗ' }, { 'm', 'ₘ' }, { 'n', 'ₙ' }, { 'o', 'ₒ' },
            { 'p', 'ₚ' }, { 'r', 'ᵣ' }, { 's', 'ₛ' }, { 't', 'ₜ' }, { 'u', 'ᵤ' },
            { 'v', 'ᵥ' }, { 'x', 'ₓ' }
        };

        /// <summary>
        /// Converts raw LaTeX mathematical code into formatted Unicode mathematical typography.
        /// </summary>
        public static string FormatLatexToUnicode(string latex)
        {
            if (string.IsNullOrWhiteSpace(latex)) return string.Empty;

            var result = latex.Trim();

            // Strip enclosing math delimiters if present
            if (result.StartsWith("$$") && result.EndsWith("$$") && result.Length >= 4)
            {
                result = result.Substring(2, result.Length - 4).Trim();
            }
            else if (result.StartsWith(@"\[") && result.EndsWith(@"\]") && result.Length >= 4)
            {
                result = result.Substring(2, result.Length - 4).Trim();
            }
            else if (result.StartsWith("$") && result.EndsWith("$") && result.Length >= 2)
            {
                result = result.Substring(1, result.Length - 2).Trim();
            }
            else if (result.StartsWith(@"\(") && result.EndsWith(@"\)") && result.Length >= 4)
            {
                result = result.Substring(2, result.Length - 4).Trim();
            }

            // Replace standard environments like \begin{equation}...\end{equation}
            result = Regex.Replace(result, @"\\begin\{(?:equation|align|gather|multline)\*?\}", string.Empty);
            result = Regex.Replace(result, @"\\end\{(?:equation|align|gather|multline)\*?\}", string.Empty);

            // Replace \text{...}, \mathrm{...}, \operatorname{...}
            result = Regex.Replace(result, @"\\(?:text|mathrm|operatorname|operatorname\*|mathbf|mathit)\{([^{}]+)\}", "$1");

            // Replace Fractions: \frac{num}{den} -> (num / den) or num / den
            result = FormatFractions(result);

            // Replace Square Roots: \sqrt[n]{x} -> ⁿ√(x), \sqrt{x} -> √(x)
            result = Regex.Replace(result, @"\\sqrt\[([^\]]+)\]\{([^{}]+)\}", m =>
            {
                var degree = ConvertToSuperscript(m.Groups[1].Value);
                return $"{degree}√({m.Groups[2].Value})";
            });
            result = Regex.Replace(result, @"\\sqrt\{([^{}]+)\}", "√($1)");

            // Replace Accents: \hat{x} -> x̂, \bar{x} -> x̄, \vec{x} -> x⃗, \dot{x} -> ẋ, \ddot{x} -> ẍ
            result = Regex.Replace(result, @"\\hat\{([a-zA-Z])\}", "$1\u0302");
            result = Regex.Replace(result, @"\\bar\{([a-zA-Z])\}", "$1\u0304");
            result = Regex.Replace(result, @"\\vec\{([a-zA-Z])\}", "$1\u0350");
            result = Regex.Replace(result, @"\\dot\{([a-zA-Z])\}", "$1\u0307");
            result = Regex.Replace(result, @"\\ddot\{([a-zA-Z])\}", "$1\u0308");
            result = Regex.Replace(result, @"\\tilde\{([a-zA-Z])\}", "$1\u0303");

            // Replace all Greek and Mathematical Symbol macros
            foreach (var kvp in GreekAndSymbols)
            {
                // Ensure word boundary or delimiter after macro
                result = Regex.Replace(result, Regex.Escape(kvp.Key) + @"(?![a-zA-Z])", kvp.Value);
            }

            // Replace \left( \right) \left[ \right] \left\{ \right\} \{ \}
            result = result.Replace(@"\left(", "(").Replace(@"\right)", ")");
            result = result.Replace(@"\left[", "[").Replace(@"\right]", "]");
            result = result.Replace(@"\left\{", "{").Replace(@"\right\}", "}");
            result = result.Replace(@"\{", "{").Replace(@"\}", "}");
            result = result.Replace(@"\left|", "|").Replace(@"\right|", "|");
            result = result.Replace(@"\|", "∥");
            result = result.Replace(@"\,", " ");
            result = result.Replace(@"\:", " ");
            result = result.Replace(@"\;", " ");
            result = result.Replace(@"\!", string.Empty);
            result = result.Replace(@"\quad", "   ");
            result = result.Replace(@"\qquad", "      ");

            // Replace Superscripts: ^{xyz} or ^x
            result = Regex.Replace(result, @"\^\{([^{}]+)\}", m => ConvertToSuperscript(m.Groups[1].Value));
            result = Regex.Replace(result, @"\^([0-9a-zA-Z\+\-\=])", m => ConvertToSuperscript(m.Groups[1].Value));

            // Replace Subscripts: _{xyz} or _x
            result = Regex.Replace(result, @"\_\{([^{}]+)\}", m => ConvertToSubscript(m.Groups[1].Value));
            result = Regex.Replace(result, @"\_([0-9a-zA-Z\+\-\=])", m => ConvertToSubscript(m.Groups[1].Value));

            // Clean up remaining dangling backslashes before common functions (sin, cos, tan, log, ln, exp, min, max, lim, det)
            result = Regex.Replace(result, @"\\(sin|cos|tan|cot|sec|csc|arcsin|arccos|arctan|sinh|cosh|tanh|log|ln|exp|min|max|inf|sup|lim|det|dim|ker|deg|arg)", "$1");

            // Clean whitespace
            result = Regex.Replace(result, @"\s+", " ").Trim();

            return result;
        }

        private static string FormatFractions(string text)
        {
            // Iteratively resolve nested \frac{a}{b}
            var pattern = @"\\frac\{([^{}]+)\}\{([^{}]+)\}";
            int depth = 0;
            while (Regex.IsMatch(text, pattern) && depth < 5)
            {
                text = Regex.Replace(text, pattern, m =>
                {
                    var num = m.Groups[1].Value.Trim();
                    var den = m.Groups[2].Value.Trim();

                    // If simple single variables/numbers, format cleanly as (num / den) or num/den
                    if (num.Length <= 4 && den.Length <= 4 && !num.Contains(" ") && !den.Contains(" "))
                    {
                        return $"{num}/{den}";
                    }
                    return $"({num} / {den})";
                });
                depth++;
            }
            return text;
        }

        public static string ConvertToSuperscript(string input)
        {
            if (string.IsNullOrEmpty(input)) return string.Empty;
            var sb = new StringBuilder();
            foreach (var ch in input)
            {
                if (SuperscriptMap.TryGetValue(ch, out var sup))
                {
                    sb.Append(sup);
                }
                else
                {
                    sb.Append(ch);
                }
            }
            return sb.ToString();
        }

        public static string ConvertToSubscript(string input)
        {
            if (string.IsNullOrEmpty(input)) return string.Empty;
            var sb = new StringBuilder();
            foreach (var ch in input)
            {
                if (SubscriptMap.TryGetValue(ch, out var sub))
                {
                    sb.Append(sub);
                }
                else
                {
                    sb.Append(ch);
                }
            }
            return sb.ToString();
        }

        /// <summary>
        /// Creates a styled WinUI 3 display card for block mathematical equations ($$...$$ or \[...\]).
        /// Includes academic math typography and a 📋 Copy LaTeX action button.
        /// </summary>
        public static FrameworkElement CreateDisplayMathCard(string rawLatex)
        {
            var formattedMath = FormatLatexToUnicode(rawLatex);
            var cleanLatex = rawLatex.Trim().Trim('$', '\\', '[', ']').Trim();

            var outerBorder = new Border
            {
                Background = (Brush)Application.Current.Resources["LayerFillColorDefaultBrush"],
                BorderBrush = (Brush)Application.Current.Resources["CardStrokeColorDefaultBrush"],
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(14, 10, 14, 10),
                Margin = new Thickness(0, 6, 0, 8),
                HorizontalAlignment = HorizontalAlignment.Stretch
            };

            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            // Math Expression in Academic Serif Font
            var scroll = new ScrollViewer
            {
                HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden,
                HorizontalScrollMode = ScrollMode.Auto,
                VerticalScrollBarVisibility = ScrollBarVisibility.Disabled
            };

            var mathText = new TextBlock
            {
                Text = formattedMath,
                FontFamily = new FontFamily("Cambria Math, Latin Modern Math, STIX Two Math, Times New Roman, Georgia, serif"),
                FontSize = 14.5,
                FontWeight = FontWeights.Normal,
                FontStyle = Windows.UI.Text.FontStyle.Normal,
                VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Center,
                IsTextSelectionEnabled = true,
                TextWrapping = TextWrapping.NoWrap
            };
            scroll.Content = mathText;
            Grid.SetColumn(scroll, 0);
            grid.Children.Add(scroll);

            // Copy LaTeX Button
            var copyBtn = new Button
            {
                Content = "Copy LaTeX",
                FontSize = 10.5,
                Padding = new Thickness(6, 2, 6, 2),
                CornerRadius = new CornerRadius(4),
                Background = new SolidColorBrush(Colors.Transparent),
                BorderThickness = new Thickness(0),
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(8, 0, 0, 0)
            };
            ToolTipService.SetToolTip(copyBtn, "Copy raw LaTeX formula to clipboard");

            copyBtn.Click += (s, e) =>
            {
                var dp = new DataPackage();
                dp.SetText(cleanLatex);
                Clipboard.SetContent(dp);
                copyBtn.Content = "Copied";
                var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
                timer.Tick += (ts, te) =>
                {
                    copyBtn.Content = "Copy LaTeX";
                    timer.Stop();
                };
                timer.Start();
            };

            Grid.SetColumn(copyBtn, 1);
            grid.Children.Add(copyBtn);

            outerBorder.Child = grid;
            return outerBorder;
        }

        /// <summary>
        /// Creates an inline Span containing formatted LaTeX mathematical typography for inline formulas ($...$ or \(...\)).
        /// </summary>
        public static Span CreateInlineMathSpan(string rawLatex)
        {
            var formatted = FormatLatexToUnicode(rawLatex);
            var span = new Span
            {
                FontFamily = new FontFamily("Cambria Math, Latin Modern Math, STIX Two Math, Georgia, serif"),
                FontSize = 13
            };

            var run = new Run
            {
                Text = $" {formatted} "
            };

            span.Inlines.Add(run);
            return span;
        }
    }
}

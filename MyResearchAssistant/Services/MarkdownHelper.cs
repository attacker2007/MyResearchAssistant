using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.UI;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Media;
using Windows.ApplicationModel.DataTransfer;
using Windows.UI;
using Windows.UI.Text;

namespace MyResearchAssistant.Services
{
    public static class MarkdownHelper
    {
        public static readonly DependencyProperty MarkdownProperty =
            DependencyProperty.RegisterAttached(
                "Markdown",
                typeof(string),
                typeof(MarkdownHelper),
                new PropertyMetadata(null, OnMarkdownChanged));

        public static string GetMarkdown(DependencyObject obj) => (string)obj.GetValue(MarkdownProperty);
        public static void SetMarkdown(DependencyObject obj, string value) => obj.SetValue(MarkdownProperty, value);

        public static event Action<string>? CitationClicked;

        public static void OnCitationClicked(string citationText)
        {
            CitationClicked?.Invoke(citationText);
        }

        private static void OnMarkdownChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        {
            if (d is RichTextBlock richText)
            {
                richText.Blocks.Clear();
                var text = e.NewValue as string;
                if (string.IsNullOrWhiteSpace(text)) return;

                RenderMarkdownIntoRichText(richText, text);
            }
        }

        public static void RenderMarkdownIntoRichText(RichTextBlock richText, string markdown)
        {
            richText.Blocks.Clear();
            if (string.IsNullOrWhiteSpace(markdown)) return;

            // Strip any internal model reasoning tags (<think>, ```thought, etc.)
            markdown = AiProviderManager.CleanAiResponse(markdown);
            if (string.IsNullOrWhiteSpace(markdown)) return;

            var lines = markdown.Split(new[] { "\r\n", "\r", "\n" }, StringSplitOptions.None);
            Paragraph? currentParagraph = null;
            bool inCodeBlock = false;
            string codeLanguage = "code";
            var codeBlockBuilder = new StringBuilder();

            bool inMathBlock = false;
            var mathBlockBuilder = new StringBuilder();

            int i = 0;
            while (i < lines.Length)
            {
                var rawLine = lines[i];
                var trimmedLine = rawLine.Trim();

                // 1. Math Block Delimiters ($$ or \[ or \begin{equation} or \begin{align})
                if (inMathBlock)
                {
                    if (trimmedLine.EndsWith("$$") || trimmedLine.EndsWith(@"\]") || trimmedLine.StartsWith(@"\end{equation}") || trimmedLine.StartsWith(@"\end{align}"))
                    {
                        var mathEnd = trimmedLine.TrimEnd('$', '\\', ']');
                        if (!string.IsNullOrWhiteSpace(mathEnd) && !trimmedLine.StartsWith(@"\end{"))
                        {
                            mathBlockBuilder.AppendLine(mathEnd);
                        }
                        var mathCard = LatexMathHelper.CreateDisplayMathCard(mathBlockBuilder.ToString().Trim());
                        var p = new Paragraph { Margin = new Thickness(0, 6, 0, 8) };
                        p.Inlines.Add(new InlineUIContainer { Child = mathCard });
                        richText.Blocks.Add(p);

                        mathBlockBuilder.Clear();
                        inMathBlock = false;
                    }
                    else
                    {
                        mathBlockBuilder.AppendLine(rawLine);
                    }
                    i++;
                    continue;
                }

                // Single line $$...$$ or \[...\]
                if ((trimmedLine.StartsWith("$$") && trimmedLine.EndsWith("$$") && trimmedLine.Length > 2) ||
                    (trimmedLine.StartsWith(@"\[") && trimmedLine.EndsWith(@"\]") && trimmedLine.Length > 2))
                {
                    currentParagraph = null;
                    var mathCard = LatexMathHelper.CreateDisplayMathCard(trimmedLine);
                    var p = new Paragraph { Margin = new Thickness(0, 6, 0, 8) };
                    p.Inlines.Add(new InlineUIContainer { Child = mathCard });
                    richText.Blocks.Add(p);
                    i++;
                    continue;
                }

                // Multi-line $$ or \[ start
                if (trimmedLine == "$$" || trimmedLine == @"\[" || trimmedLine.StartsWith(@"\begin{equation}") || trimmedLine.StartsWith(@"\begin{align}"))
                {
                    currentParagraph = null;
                    inMathBlock = true;
                    mathBlockBuilder.Clear();
                    if (trimmedLine != "$$" && trimmedLine != @"\[")
                    {
                        mathBlockBuilder.AppendLine(rawLine);
                    }
                    i++;
                    continue;
                }

                // 2. Code block delimiter
                if (trimmedLine.StartsWith("```"))
                {
                    if (inCodeBlock)
                    {
                        // Finish code block
                        FrameworkElement container;
                        if (codeLanguage.Equals("latex", StringComparison.OrdinalIgnoreCase) ||
                            codeLanguage.Equals("math", StringComparison.OrdinalIgnoreCase) ||
                            codeLanguage.Equals("tex", StringComparison.OrdinalIgnoreCase))
                        {
                            container = LatexMathHelper.CreateDisplayMathCard(codeBlockBuilder.ToString().Trim());
                        }
                        else
                        {
                            container = CreateCodeBlockCard(codeBlockBuilder.ToString().TrimEnd(), codeLanguage);
                        }

                        var p = new Paragraph { Margin = new Thickness(0, 6, 0, 8) };
                        p.Inlines.Add(new InlineUIContainer { Child = container });
                        richText.Blocks.Add(p);

                        codeBlockBuilder.Clear();
                        inCodeBlock = false;
                        codeLanguage = "code";
                    }
                    else
                    {
                        inCodeBlock = true;
                        var lang = trimmedLine.Substring(3).Trim();
                        codeLanguage = !string.IsNullOrWhiteSpace(lang) ? lang : "code";
                    }
                    i++;
                    continue;
                }

                if (inCodeBlock)
                {
                    codeBlockBuilder.AppendLine(rawLine);
                    i++;
                    continue;
                }

                // 3. Blank lines
                if (string.IsNullOrWhiteSpace(trimmedLine))
                {
                    currentParagraph = null;
                    i++;
                    continue;
                }

                // 3. Horizontal Dividers (---, ***, ___)
                if (IsHorizontalRule(trimmedLine))
                {
                    currentParagraph = null;
                    var dividerContainer = CreateDivider();
                    var p = new Paragraph { Margin = new Thickness(0, 4, 0, 6) };
                    p.Inlines.Add(new InlineUIContainer { Child = dividerContainer });
                    richText.Blocks.Add(p);
                    i++;
                    continue;
                }

                // 4. Markdown Tables
                if (IsTableStart(lines, i))
                {
                    currentParagraph = null;
                    var tableLines = new List<string>();
                    while (i < lines.Length && IsTableRow(lines[i]))
                    {
                        tableLines.Add(lines[i]);
                        i++;
                    }

                    if (tableLines.Count >= 2)
                    {
                        var tableUI = CreateTableUI(tableLines);
                        var p = new Paragraph { Margin = new Thickness(0, 6, 0, 8) };
                        p.Inlines.Add(new InlineUIContainer { Child = tableUI });
                        richText.Blocks.Add(p);
                    }
                    continue;
                }

                // 5. Headings (# to ######)
                var headingMatch = Regex.Match(rawLine, @"^(#{1,6})\s+(.*)$");
                if (headingMatch.Success)
                {
                    currentParagraph = null;
                    int level = headingMatch.Groups[1].Value.Length;
                    string headingText = headingMatch.Groups[2].Value.Trim();

                    var headerP = CreateHeadingParagraph(level, headingText);
                    richText.Blocks.Add(headerP);
                    i++;
                    continue;
                }

                // 6. Blockquotes (> ...)
                if (trimmedLine.StartsWith(">"))
                {
                    currentParagraph = null;
                    var quoteText = trimmedLine.TrimStart('>', ' ').Trim();
                    var quoteUI = CreateBlockquoteCard(quoteText);
                    var p = new Paragraph { Margin = new Thickness(0, 4, 0, 6) };
                    p.Inlines.Add(new InlineUIContainer { Child = quoteUI });
                    richText.Blocks.Add(p);
                    i++;
                    continue;
                }

                // 7. Unordered Lists (- , * , + , • )
                var bulletMatch = Regex.Match(rawLine, @"^(\s*)(?:[\*\-\+\•])\s+(.*)$");
                if (bulletMatch.Success)
                {
                    currentParagraph = null;
                    int indentSpaces = bulletMatch.Groups[1].Value.Length;
                    string bulletContent = bulletMatch.Groups[2].Value;

                    int indentLevel = Math.Min(4, indentSpaces / 2);
                    var bulletP = new Paragraph
                    {
                        Margin = new Thickness(14 + (indentLevel * 14), 2, 0, 2)
                    };

                    string bulletSymbol = indentLevel % 2 == 0 ? "•  " : "◦  ";
                    bulletP.Inlines.Add(new Run { Text = bulletSymbol, FontWeight = FontWeights.Bold });
                    ParseInlines(bulletP, bulletContent);
                    richText.Blocks.Add(bulletP);
                    i++;
                    continue;
                }

                // 8. Ordered Lists (1. , 2. )
                var numberListMatch = Regex.Match(rawLine, @"^(\s*)(\d+)[\.\)]\s+(.*)$");
                if (numberListMatch.Success)
                {
                    currentParagraph = null;
                    int indentSpaces = numberListMatch.Groups[1].Value.Length;
                    string numStr = numberListMatch.Groups[2].Value;
                    string listContent = numberListMatch.Groups[3].Value;

                    int indentLevel = Math.Min(4, indentSpaces / 2);
                    var numP = new Paragraph
                    {
                        Margin = new Thickness(14 + (indentLevel * 14), 2, 0, 2)
                    };

                    numP.Inlines.Add(new Run { Text = $"{numStr}.  ", FontWeight = FontWeights.SemiBold });
                    ParseInlines(numP, listContent);
                    richText.Blocks.Add(numP);
                    i++;
                    continue;
                }

                // 9. Standard Paragraph
                if (currentParagraph == null)
                {
                    currentParagraph = new Paragraph
                    {
                        Margin = new Thickness(0, 3, 0, 5)
                    };
                    richText.Blocks.Add(currentParagraph);
                }
                else
                {
                    currentParagraph.Inlines.Add(new LineBreak());
                }

                ParseInlines(currentParagraph, rawLine);
                i++;
            }

            // Flush any unclosed code block at end of message (e.g. streaming or token-limited reasoning output)
            if (inCodeBlock && codeBlockBuilder.Length > 0)
            {
                FrameworkElement container;
                if (codeLanguage.Equals("latex", StringComparison.OrdinalIgnoreCase) ||
                    codeLanguage.Equals("math", StringComparison.OrdinalIgnoreCase) ||
                    codeLanguage.Equals("tex", StringComparison.OrdinalIgnoreCase))
                {
                    container = LatexMathHelper.CreateDisplayMathCard(codeBlockBuilder.ToString().Trim());
                }
                else
                {
                    container = CreateCodeBlockCard(codeBlockBuilder.ToString().TrimEnd(), codeLanguage);
                }

                var p = new Paragraph { Margin = new Thickness(0, 6, 0, 8) };
                p.Inlines.Add(new InlineUIContainer { Child = container });
                richText.Blocks.Add(p);
            }

            // Flush any unclosed math block at end of message
            if (inMathBlock && mathBlockBuilder.Length > 0)
            {
                var mathCard = LatexMathHelper.CreateDisplayMathCard(mathBlockBuilder.ToString().Trim());
                var p = new Paragraph { Margin = new Thickness(0, 6, 0, 8) };
                p.Inlines.Add(new InlineUIContainer { Child = mathCard });
                richText.Blocks.Add(p);
            }
        }

        private static bool IsHorizontalRule(string line)
        {
            if (line.Length < 3) return false;
            return Regex.IsMatch(line, @"^(?:---+|\*\*\*+|___+)$");
        }

        private static bool IsTableStart(string[] lines, int currentIndex)
        {
            if (currentIndex + 1 >= lines.Length) return false;
            var line1 = lines[currentIndex].Trim();
            var line2 = lines[currentIndex + 1].Trim();

            if (!line1.Contains("|") || !line2.Contains("|")) return false;
            // Line 2 should be separator (e.g. |---|:---|---:|)
            return Regex.IsMatch(line2, @"^\|?[\s\-:]+(\|[\s\-:]+)+\|?$");
        }

        private static bool IsTableRow(string line)
        {
            var trimmed = line.Trim();
            return !string.IsNullOrWhiteSpace(trimmed) && trimmed.Contains("|");
        }

        private static Paragraph CreateHeadingParagraph(int level, string text)
        {
            double fontSize;
            FontWeight weight = FontWeights.Bold;
            Thickness margin;

            switch (level)
            {
                case 1:
                    fontSize = 18;
                    margin = new Thickness(0, 16, 0, 6);
                    break;
                case 2:
                    fontSize = 16;
                    margin = new Thickness(0, 14, 0, 5);
                    break;
                case 3:
                    fontSize = 14;
                    margin = new Thickness(0, 12, 0, 4);
                    break;
                case 4:
                    fontSize = 13;
                    weight = FontWeights.SemiBold;
                    margin = new Thickness(0, 10, 0, 3);
                    break;
                case 5:
                    fontSize = 12.5;
                    weight = FontWeights.SemiBold;
                    margin = new Thickness(0, 8, 0, 2);
                    break;
                default:
                    fontSize = 12;
                    weight = FontWeights.SemiBold;
                    margin = new Thickness(0, 6, 0, 2);
                    break;
            }

            var p = new Paragraph
            {
                FontSize = fontSize,
                FontWeight = weight,
                Margin = margin
            };

            ParseInlines(p, text);
            return p;
        }

        private static FrameworkElement CreateDivider()
        {
            return new Border
            {
                Height = 1,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                Margin = new Thickness(0, 6, 0, 6),
                Background = (Brush)Application.Current.Resources["CardStrokeColorDefaultBrush"]
            };
        }

        private static FrameworkElement CreateBlockquoteCard(string text)
        {
            var border = new Border
            {
                BorderThickness = new Thickness(3, 0, 0, 0),
                BorderBrush = (Brush)Application.Current.Resources["AccentFillColorDefaultBrush"],
                Background = (Brush)Application.Current.Resources["LayerFillColorDefaultBrush"],
                CornerRadius = new CornerRadius(0, 6, 6, 0),
                Padding = new Thickness(12, 8, 12, 8),
                Margin = new Thickness(2, 4, 2, 4),
                HorizontalAlignment = HorizontalAlignment.Stretch
            };

            var quoteRichText = new RichTextBlock
            {
                IsTextSelectionEnabled = true,
                FontSize = 12.5,
                FontStyle = Windows.UI.Text.FontStyle.Italic
            };
            var p = new Paragraph { Margin = new Thickness(0) };
            ParseInlines(p, text);
            quoteRichText.Blocks.Add(p);

            border.Child = quoteRichText;
            return border;
        }

        private static FrameworkElement CreateCodeBlockCard(string code, string language)
        {
            var outerBorder = new Border
            {
                Background = (Brush)Application.Current.Resources["LayerOnAcrylicFillColorDefaultBrush"],
                BorderBrush = (Brush)Application.Current.Resources["CardStrokeColorDefaultBrush"],
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8),
                Margin = new Thickness(0, 4, 0, 6),
                HorizontalAlignment = HorizontalAlignment.Stretch
            };

            var grid = new Grid();
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

            // Header Bar
            var headerGrid = new Grid
            {
                Background = (Brush)Application.Current.Resources["CardBackgroundFillColorSecondaryBrush"],
                Padding = new Thickness(10, 4, 8, 4),
                CornerRadius = new CornerRadius(7, 7, 0, 0)
            };
            headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var langText = new TextBlock
            {
                Text = language.ToUpperInvariant(),
                FontSize = 11,
                FontWeight = FontWeights.SemiBold,
                Foreground = (Brush)Application.Current.Resources["SystemControlPageTextBaseMediumBrush"],
                VerticalAlignment = VerticalAlignment.Center
            };
            Grid.SetColumn(langText, 0);
            headerGrid.Children.Add(langText);

            var copyBtn = new Button
            {
                Content = "Copy",
                FontSize = 11,
                Padding = new Thickness(8, 3, 8, 3),
                CornerRadius = new CornerRadius(4),
                Background = new SolidColorBrush(Colors.Transparent),
                BorderThickness = new Thickness(0)
            };
            copyBtn.Click += (s, e) =>
            {
                var dp = new DataPackage();
                dp.SetText(code);
                Clipboard.SetContent(dp);
                copyBtn.Content = "Copied!";
                var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
                timer.Tick += (ts, te) =>
                {
                    copyBtn.Content = "Copy";
                    timer.Stop();
                };
                timer.Start();
            };
            Grid.SetColumn(copyBtn, 1);
            headerGrid.Children.Add(copyBtn);

            Grid.SetRow(headerGrid, 0);
            grid.Children.Add(headerGrid);

            // Code Content
            var scroll = new ScrollViewer
            {
                HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
                VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
                Padding = new Thickness(12, 10, 12, 10)
            };
            var codeText = new TextBlock
            {
                Text = code,
                FontFamily = new FontFamily("Cascadia Code, Consolas, Courier New, monospace"),
                FontSize = 12,
                IsTextSelectionEnabled = true,
                TextWrapping = TextWrapping.NoWrap
            };
            scroll.Content = codeText;

            Grid.SetRow(scroll, 1);
            grid.Children.Add(scroll);

            outerBorder.Child = grid;
            return outerBorder;
        }

        private static FrameworkElement CreateTableUI(List<string> tableLines)
        {
            if (tableLines.Count < 2) return new Grid();

            // 1. Parse header
            var headerCells = SplitTableRow(tableLines[0]);
            var alignments = ParseTableAlignments(tableLines[1], headerCells.Count);

            // 2. Parse data rows
            var dataRows = new List<List<string>>();
            for (int r = 2; r < tableLines.Count; r++)
            {
                dataRows.Add(SplitTableRow(tableLines[r]));
            }

            var outerBorder = new Border
            {
                Background = (Brush)Application.Current.Resources["CardBackgroundFillColorDefaultBrush"],
                BorderBrush = (Brush)Application.Current.Resources["CardStrokeColorDefaultBrush"],
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(6),
                Margin = new Thickness(0, 6, 0, 8),
                HorizontalAlignment = HorizontalAlignment.Stretch
            };

            var scroll = new ScrollViewer
            {
                HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollMode = ScrollMode.Enabled,
                VerticalScrollBarVisibility = ScrollBarVisibility.Disabled
            };

            var grid = new Grid { HorizontalAlignment = HorizontalAlignment.Stretch };

            // Define columns
            for (int c = 0; c < headerCells.Count; c++)
            {
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MinWidth = 110 });
            }

            // Define rows (Header row + data rows)
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // Header
            for (int r = 0; r < dataRows.Count; r++)
            {
                grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            }

            // Header Background Border
            var headerBg = new Border
            {
                Background = (Brush)Application.Current.Resources["CardBackgroundFillColorSecondaryBrush"],
                BorderBrush = (Brush)Application.Current.Resources["CardStrokeColorDefaultBrush"],
                BorderThickness = new Thickness(0, 0, 0, 1),
                CornerRadius = new CornerRadius(5, 5, 0, 0)
            };
            Grid.SetRow(headerBg, 0);
            Grid.SetColumnSpan(headerBg, Math.Max(1, headerCells.Count));
            grid.Children.Add(headerBg);

            // Render Header Cells
            for (int c = 0; c < headerCells.Count; c++)
            {
                var cellBorder = new Border
                {
                    Padding = new Thickness(10, 8, 10, 8),
                    BorderBrush = (Brush)Application.Current.Resources["CardStrokeColorDefaultBrush"],
                    BorderThickness = new Thickness(0, 0, c < headerCells.Count - 1 ? 1 : 0, 0)
                };

                var cellRichText = new RichTextBlock
                {
                    FontSize = 12.5,
                    FontWeight = FontWeights.Bold,
                    TextAlignment = alignments[c],
                    IsTextSelectionEnabled = true
                };
                var p = new Paragraph { Margin = new Thickness(0) };
                ParseInlines(p, headerCells[c]);
                cellRichText.Blocks.Add(p);
                cellBorder.Child = cellRichText;

                Grid.SetRow(cellBorder, 0);
                Grid.SetColumn(cellBorder, c);
                grid.Children.Add(cellBorder);
            }

            // Render Data Rows
            for (int r = 0; r < dataRows.Count; r++)
            {
                var rowCells = dataRows[r];
                bool isAlt = r % 2 == 1;

                if (isAlt)
                {
                    var rowBg = new Border
                    {
                        Background = (Brush)Application.Current.Resources["LayerFillColorDefaultBrush"],
                        BorderBrush = (Brush)Application.Current.Resources["CardStrokeColorDefaultBrush"],
                        BorderThickness = new Thickness(0, 0, 0, r < dataRows.Count - 1 ? 1 : 0)
                    };
                    Grid.SetRow(rowBg, r + 1);
                    Grid.SetColumnSpan(rowBg, Math.Max(1, headerCells.Count));
                    grid.Children.Add(rowBg);
                }

                for (int c = 0; c < headerCells.Count; c++)
                {
                    var cellText = c < rowCells.Count ? rowCells[c] : string.Empty;

                    var cellBorder = new Border
                    {
                        Padding = new Thickness(10, 6, 10, 6),
                        BorderBrush = (Brush)Application.Current.Resources["CardStrokeColorDefaultBrush"],
                        BorderThickness = new Thickness(0, 0, c < headerCells.Count - 1 ? 1 : 0, r < dataRows.Count - 1 ? 1 : 0)
                    };

                    var cellRichText = new RichTextBlock
                    {
                        FontSize = 12,
                        TextAlignment = alignments[c],
                        IsTextSelectionEnabled = true
                    };
                    var p = new Paragraph { Margin = new Thickness(0) };
                    ParseInlines(p, cellText);
                    cellRichText.Blocks.Add(p);
                    cellBorder.Child = cellRichText;

                    Grid.SetRow(cellBorder, r + 1);
                    Grid.SetColumn(cellBorder, c);
                    grid.Children.Add(cellBorder);
                }
            }

            scroll.Content = grid;
            outerBorder.Child = scroll;
            return outerBorder;
        }

        private static List<string> SplitTableRow(string line)
        {
            var trimmed = line.Trim();
            if (trimmed.StartsWith("|")) trimmed = trimmed.Substring(1);
            if (trimmed.EndsWith("|")) trimmed = trimmed.Substring(0, trimmed.Length - 1);

            return trimmed.Split('|').Select(c => c.Trim()).ToList();
        }

        private static List<TextAlignment> ParseTableAlignments(string separatorLine, int colCount)
        {
            var parts = SplitTableRow(separatorLine);
            var alignments = new List<TextAlignment>();

            for (int i = 0; i < colCount; i++)
            {
                if (i < parts.Count)
                {
                    var p = parts[i].Trim();
                    bool leftColon = p.StartsWith(":");
                    bool rightColon = p.EndsWith(":");

                    if (leftColon && rightColon)
                    {
                        alignments.Add(TextAlignment.Center);
                    }
                    else if (rightColon)
                    {
                        alignments.Add(TextAlignment.Right);
                    }
                    else
                    {
                        alignments.Add(TextAlignment.Left);
                    }
                }
                else
                {
                    alignments.Add(TextAlignment.Left);
                }
            }
            return alignments;
        }

        public static void ParseInlines(Paragraph paragraph, string text)
        {
            if (string.IsNullOrEmpty(text)) return;

            // Robust tokenization regex for inlines:
            // 1. Bold Italic: ***...*** or ___...___
            // 1. Line Breaks: <br> or <br/> or <br />
            // 2. Bold Italic: ***...*** or ___...___
            // 3. Bold: **...** or __...__
            // 4. Italic: *...* or _..._
            // 5. Strikethrough: ~~...~~
            // 6. Inline Code: `...`
            // 7. Inline LaTeX: \(...\) or $...$
            // 8. Source citation: [Source X: ...] or [Source X] or [Paper X]
            // 9. Markdown Link: [Title](url)
            // 10. Auto-URL: https://... or http://...
            var pattern = @"(<br\s*/?>|\*\*\*[^*]+\*\*\*|___[^_]+___|\*\*[^*]+\*\*|__[^_]+__|~~[^~]+~~|\*[^*]+\*|_[^_]+_|`[^`]+`|\\\(.+?\\\)|(?<!\\|\d)\$(?!\s)(?:[^$\n\\]|\\.)+?(?<!\s)\$(?!\d)|\[(?:Source|Doc|Paper)\s+[^\]]+\]|\[[^\]]+\]\([^\)]+\)|https?:\/\/[^\s\)\>]+)";
            var parts = Regex.Split(text, pattern, RegexOptions.IgnoreCase);

            foreach (var part in parts)
            {
                if (string.IsNullOrEmpty(part)) continue;

                // Explicit HTML line break (<br>, <br/>, <br />)
                if (Regex.IsMatch(part, @"^<br\s*/?>$", RegexOptions.IgnoreCase))
                {
                    paragraph.Inlines.Add(new LineBreak());
                }
                // Inline LaTeX with \(...\)
                else if (part.StartsWith(@"\(") && part.EndsWith(@"\)") && part.Length >= 4)
                {
                    var mathSpan = LatexMathHelper.CreateInlineMathSpan(part);
                    paragraph.Inlines.Add(mathSpan);
                }
                // Inline LaTeX with $...$
                else if (part.StartsWith("$") && part.EndsWith("$") && part.Length >= 2)
                {
                    var mathSpan = LatexMathHelper.CreateInlineMathSpan(part);
                    paragraph.Inlines.Add(mathSpan);
                }
                // Bold Italic (***text*** or ___text___)
                else if ((part.StartsWith("***") && part.EndsWith("***") && part.Length >= 6) ||
                         (part.StartsWith("___") && part.EndsWith("___") && part.Length >= 6))
                {
                    var bold = new Bold();
                    var italic = new Italic();
                    italic.Inlines.Add(new Run { Text = part.Substring(3, part.Length - 6) });
                    bold.Inlines.Add(italic);
                    paragraph.Inlines.Add(bold);
                }
                // Bold (**text** or __text__)
                else if ((part.StartsWith("**") && part.EndsWith("**") && part.Length >= 4) ||
                         (part.StartsWith("__") && part.EndsWith("__") && part.Length >= 4))
                {
                    var bold = new Bold();
                    bold.Inlines.Add(new Run { Text = part.Substring(2, part.Length - 4) });
                    paragraph.Inlines.Add(bold);
                }
                // Strikethrough (~~text~~)
                else if (part.StartsWith("~~") && part.EndsWith("~~") && part.Length >= 4)
                {
                    var span = new Span
                    {
                        TextDecorations = TextDecorations.Strikethrough
                    };
                    span.Inlines.Add(new Run { Text = part.Substring(2, part.Length - 4) });
                    paragraph.Inlines.Add(span);
                }
                // Italic (*text* or _text_)
                else if ((part.StartsWith("*") && part.EndsWith("*") && part.Length >= 2) ||
                         (part.StartsWith("_") && part.EndsWith("_") && part.Length >= 2))
                {
                    var italic = new Italic();
                    italic.Inlines.Add(new Run { Text = part.Substring(1, part.Length - 2) });
                    paragraph.Inlines.Add(italic);
                }
                // Inline Code (`code`)
                else if (part.StartsWith("`") && part.EndsWith("`") && part.Length >= 2)
                {
                    var codeSpan = new Span
                    {
                        FontFamily = new FontFamily("Cascadia Code, Consolas, monospace"),
                        FontSize = 11.5
                    };
                    codeSpan.Inlines.Add(new Run { Text = $" {part.Substring(1, part.Length - 2)} " });
                    paragraph.Inlines.Add(codeSpan);
                }
                // Source Citations ([Source X] or [Source X: ...])
                else if ((part.StartsWith("[Source") || part.StartsWith("[Doc") || part.StartsWith("[Paper")) && part.EndsWith("]"))
                {
                    var chipText = part.Trim('[', ']');
                    var link = new Hyperlink();
                    link.Inlines.Add(new Run
                    {
                        Text = $" [{chipText}] ",
                        FontWeight = FontWeights.SemiBold,
                        FontSize = 11.5
                    });
                    link.Click += (s, e) =>
                    {
                        OnCitationClicked(chipText);
                    };
                    paragraph.Inlines.Add(link);
                }
                // Markdown Links ([Text](url))
                else if (part.StartsWith("[") && part.Contains("](") && part.EndsWith(")"))
                {
                    var match = Regex.Match(part, @"^\[([^\]]+)\]\(([^\)]+)\)$");
                    if (match.Success)
                    {
                        var linkText = match.Groups[1].Value;
                        var linkUrl = match.Groups[2].Value;

                        var link = new Hyperlink();
                        link.Inlines.Add(new Run { Text = linkText });
                        link.Click += async (s, e) =>
                        {
                            try
                            {
                                if (Uri.TryCreate(linkUrl, UriKind.Absolute, out var uri))
                                {
                                    await Windows.System.Launcher.LaunchUriAsync(uri);
                                }
                            }
                            catch { }
                        };
                        paragraph.Inlines.Add(link);
                    }
                    else
                    {
                        paragraph.Inlines.Add(new Run { Text = part });
                    }
                }
                // Auto URLs (https://...)
                else if (part.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || part.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
                {
                    var link = new Hyperlink();
                    link.Inlines.Add(new Run { Text = part });
                    link.Click += async (s, e) =>
                    {
                        try
                        {
                            if (Uri.TryCreate(part, UriKind.Absolute, out var uri))
                            {
                                await Windows.System.Launcher.LaunchUriAsync(uri);
                            }
                        }
                        catch { }
                    };
                    paragraph.Inlines.Add(link);
                }
                // Regular text
                else
                {
                    var formatted = (part.Contains('\\') && (part.Contains(@"\alpha") || part.Contains(@"\beta") || part.Contains(@"\gamma") || part.Contains(@"\theta") || part.Contains(@"\lambda") || part.Contains(@"\sigma") || part.Contains(@"\pm") || part.Contains(@"\approx") || part.Contains(@"\le") || part.Contains(@"\ge") || part.Contains(@"\neq") || part.Contains(@"\times") || part.Contains(@"\int") || part.Contains(@"\sum") || part.Contains(@"\infty") || part.Contains(@"\partial") || part.Contains(@"\nabla") || part.Contains(@"\frac") || part.Contains(@"\sqrt")))
                        ? LatexMathHelper.FormatLatexToUnicode(part)
                        : part;

                    if (formatted.Contains('\n'))
                    {
                        var sublines = formatted.Split('\n');
                        for (int li = 0; li < sublines.Length; li++)
                        {
                            if (li > 0) paragraph.Inlines.Add(new LineBreak());
                            var subline = sublines[li].TrimEnd('\r');
                            if (!string.IsNullOrEmpty(subline))
                            {
                                paragraph.Inlines.Add(new Run { Text = subline });
                            }
                        }
                    }
                    else
                    {
                        paragraph.Inlines.Add(new Run { Text = formatted });
                    }
                }
            }
        }
    }
}


using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Shapes;
using WoofDisplayManager.Core.Services;

namespace WoofDisplayManager.App.Controls;

/// <summary>
/// Lightweight reusable WPF renderer for GitHub release Markdown notes (headings, bullets,
/// bold, italic, inline code pills, horizontal dividers) shared by PatchNotesWindow and SettingsView.
/// </summary>
public sealed class MarkdownNotesViewer : StackPanel
{
    private static readonly SolidColorBrush LemonBrush = new(Color.FromRgb(0xF4, 0xF7, 0x38));
    private static readonly SolidColorBrush VioletAccentBrush = new(Color.FromRgb(0xB5, 0x6B, 0xFF));
    private static readonly SolidColorBrush TextWhiteBrush = new(Color.FromRgb(0xFF, 0xFF, 0xFF));
    private static readonly SolidColorBrush BodyTextBrush = new(Color.FromRgb(0xF1, 0xEE, 0xFA));
    private static readonly SolidColorBrush MutedBrush = new(Color.FromRgb(0xB6, 0xAC, 0xD0));
    private static readonly SolidColorBrush DividerBrush = new(Color.FromRgb(0x3A, 0x2C, 0x59));
    private static readonly SolidColorBrush CodeBgBrush = new(Color.FromRgb(0x2A, 0x20, 0x42));
    private static readonly SolidColorBrush CodeBorderBrush = new(Color.FromRgb(0x46, 0x36, 0x6B));
    private static readonly FontFamily CodeFont = new("Consolas, Cascadia Mono, Courier New");

    public static readonly DependencyProperty MarkdownTextProperty =
        DependencyProperty.Register(
            nameof(MarkdownText),
            typeof(string),
            typeof(MarkdownNotesViewer),
            new PropertyMetadata(string.Empty, OnMarkdownTextChanged));

    public static readonly DependencyProperty CompactModeProperty =
        DependencyProperty.Register(
            nameof(CompactMode),
            typeof(bool),
            typeof(MarkdownNotesViewer),
            new PropertyMetadata(false, OnMarkdownTextChanged));

    public string MarkdownText
    {
        get => (string)GetValue(MarkdownTextProperty);
        set => SetValue(MarkdownTextProperty, value);
    }

    public bool CompactMode
    {
        get => (bool)GetValue(CompactModeProperty);
        set => SetValue(CompactModeProperty, value);
    }

    private static void OnMarkdownTextChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is MarkdownNotesViewer viewer)
        {
            RenderInto(viewer, viewer.MarkdownText, viewer.CompactMode);
        }
    }

    public static void RenderInto(Panel targetPanel, string? notesBody, bool compact = false)
    {
        targetPanel.Children.Clear();
        if (string.IsNullOrWhiteSpace(notesBody))
            return;

        var blocks = PatchNotesMarkdownParser.Parse(notesBody);
        double bodyFontSize = compact ? 12.2 : 13.0;
        double lineHeight = compact ? 19.5 : 22.0;

        for (int i = 0; i < blocks.Count; i++)
        {
            var block = blocks[i];
            bool isFirst = i == 0;

            switch (block.Kind)
            {
                case PatchNotesBlockKind.Heading:
                {
                    double headingSize = block.Level <= 2
                        ? (compact ? 13.5 : 15.0)
                        : (compact ? 12.5 : 13.5);

                    var tb = new TextBlock
                    {
                        FontSize = headingSize,
                        FontWeight = FontWeights.Bold,
                        Foreground = LemonBrush,
                        TextWrapping = TextWrapping.Wrap,
                        LineHeight = lineHeight,
                        Margin = new Thickness(0, isFirst ? 0 : (compact ? 10 : 14), 0, compact ? 4 : 6)
                    };
                    AppendInlines(tb.Inlines, block.Inlines, defaultForeground: LemonBrush, forceBold: true, compact);
                    targetPanel.Children.Add(tb);
                    break;
                }

                case PatchNotesBlockKind.Bullet:
                {
                    var row = new Grid
                    {
                        Margin = new Thickness(block.Level > 0 ? 16 : 2, 0, 0, compact ? 5 : 7)
                    };
                    row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(15) });
                    row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

                    var dot = new Ellipse
                    {
                        Width = block.Level > 0 ? 4.5 : 5.5,
                        Height = block.Level > 0 ? 4.5 : 5.5,
                        Fill = block.Level > 0 ? VioletAccentBrush : LemonBrush,
                        VerticalAlignment = VerticalAlignment.Top,
                        HorizontalAlignment = HorizontalAlignment.Left,
                        Margin = new Thickness(2, compact ? 7.5 : 8.5, 0, 0)
                    };
                    Grid.SetColumn(dot, 0);
                    row.Children.Add(dot);

                    var tb = new TextBlock
                    {
                        FontSize = bodyFontSize,
                        Foreground = BodyTextBrush,
                        TextWrapping = TextWrapping.Wrap,
                        LineHeight = lineHeight
                    };
                    AppendInlines(tb.Inlines, block.Inlines, defaultForeground: BodyTextBrush, forceBold: false, compact);
                    Grid.SetColumn(tb, 1);
                    row.Children.Add(tb);

                    targetPanel.Children.Add(row);
                    break;
                }

                case PatchNotesBlockKind.Divider:
                {
                    targetPanel.Children.Add(new Border
                    {
                        Height = 1,
                        Background = DividerBrush,
                        Margin = new Thickness(0, compact ? 7 : 10, 0, compact ? 7 : 10)
                    });
                    break;
                }

                default:
                {
                    var tb = new TextBlock
                    {
                        FontSize = bodyFontSize,
                        Foreground = BodyTextBrush,
                        TextWrapping = TextWrapping.Wrap,
                        LineHeight = lineHeight,
                        Margin = new Thickness(0, 0, 0, compact ? 6 : 8)
                    };
                    AppendInlines(tb.Inlines, block.Inlines, defaultForeground: BodyTextBrush, forceBold: false, compact);
                    targetPanel.Children.Add(tb);
                    break;
                }
            }
        }
    }

    private static void AppendInlines(
        InlineCollection target,
        IReadOnlyList<PatchNotesInline> inlines,
        Brush defaultForeground,
        bool forceBold,
        bool compact)
    {
        foreach (var part in inlines)
        {
            switch (part.Kind)
            {
                case PatchNotesInlineKind.Bold:
                    target.Add(new Run(part.Text)
                    {
                        FontWeight = FontWeights.Bold,
                        Foreground = forceBold ? defaultForeground : TextWhiteBrush
                    });
                    break;

                case PatchNotesInlineKind.Italic:
                    target.Add(new Run(part.Text)
                    {
                        FontStyle = FontStyles.Italic,
                        Foreground = MutedBrush
                    });
                    break;

                case PatchNotesInlineKind.Code:
                {
                    var pill = new Border
                    {
                        Background = CodeBgBrush,
                        BorderBrush = CodeBorderBrush,
                        BorderThickness = new Thickness(1),
                        CornerRadius = new CornerRadius(4),
                        Padding = new Thickness(4.5, 0.5, 4.5, 1),
                        Margin = new Thickness(1, 0, 1, 0),
                        Child = new TextBlock
                        {
                            Text = part.Text,
                            FontFamily = CodeFont,
                            FontSize = compact ? 11.0 : 11.5,
                            Foreground = LemonBrush,
                            VerticalAlignment = VerticalAlignment.Center
                        }
                    };
                    target.Add(new InlineUIContainer(pill)
                    {
                        BaselineAlignment = BaselineAlignment.Center
                    });
                    break;
                }

                default:
                    target.Add(new Run(part.Text)
                    {
                        FontWeight = forceBold ? FontWeights.Bold : FontWeights.Normal,
                        Foreground = defaultForeground
                    });
                    break;
            }
        }
    }
}

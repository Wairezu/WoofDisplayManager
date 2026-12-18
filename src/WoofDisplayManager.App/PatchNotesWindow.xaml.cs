using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Shapes;
using WoofDisplayManager.App.Helpers;
using WoofDisplayManager.Core.Services;
using Wpf.Ui.Controls;
using TextBlock = System.Windows.Controls.TextBlock;

namespace WoofDisplayManager.App;

public partial class PatchNotesWindow : FluentWindow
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

    public PatchNotesWindow(string version, string title, string notesBody)
    {
        InitializeComponent();
        Icon = TrayIconHelper.LoadAppIcon();
        Title = title;
        ModalTitleBar.Title = title;
        VersionBadgeText.Text = $"v{version}";
        HeaderTitleText.Text = title;

        RenderMarkdownNotes(notesBody);
        Loaded += (_, _) => NotesScrollViewer.ScrollToTop();
    }

    private void RenderMarkdownNotes(string notesBody)
    {
        NotesContentPanel.Children.Clear();
        var blocks = PatchNotesMarkdownParser.Parse(notesBody);

        for (int i = 0; i < blocks.Count; i++)
        {
            var block = blocks[i];
            bool isFirst = i == 0;

            switch (block.Kind)
            {
                case PatchNotesBlockKind.Heading:
                {
                    var tb = new TextBlock
                    {
                        FontSize = block.Level <= 2 ? 15.0 : 13.5,
                        FontWeight = FontWeights.Bold,
                        Foreground = LemonBrush,
                        TextWrapping = TextWrapping.Wrap,
                        LineHeight = 22,
                        Margin = new Thickness(0, isFirst ? 0 : 14, 0, 6)
                    };
                    AppendInlines(tb.Inlines, block.Inlines, defaultForeground: LemonBrush, forceBold: true);
                    NotesContentPanel.Children.Add(tb);
                    break;
                }

                case PatchNotesBlockKind.Bullet:
                {
                    var row = new Grid
                    {
                        Margin = new Thickness(block.Level > 0 ? 18 : 2, 0, 0, 7)
                    };
                    row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(16) });
                    row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

                    var dot = new Ellipse
                    {
                        Width = block.Level > 0 ? 4.5 : 6,
                        Height = block.Level > 0 ? 4.5 : 6,
                        Fill = block.Level > 0 ? VioletAccentBrush : LemonBrush,
                        VerticalAlignment = VerticalAlignment.Top,
                        HorizontalAlignment = HorizontalAlignment.Left,
                        Margin = new Thickness(2, 8.5, 0, 0)
                    };
                    Grid.SetColumn(dot, 0);
                    row.Children.Add(dot);

                    var tb = new TextBlock
                    {
                        FontSize = 13,
                        Foreground = BodyTextBrush,
                        TextWrapping = TextWrapping.Wrap,
                        LineHeight = 22
                    };
                    AppendInlines(tb.Inlines, block.Inlines, defaultForeground: BodyTextBrush, forceBold: false);
                    Grid.SetColumn(tb, 1);
                    row.Children.Add(tb);

                    NotesContentPanel.Children.Add(row);
                    break;
                }

                case PatchNotesBlockKind.Divider:
                {
                    NotesContentPanel.Children.Add(new Border
                    {
                        Height = 1,
                        Background = DividerBrush,
                        Margin = new Thickness(0, 10, 0, 10)
                    });
                    break;
                }

                default:
                {
                    var tb = new TextBlock
                    {
                        FontSize = 13,
                        Foreground = BodyTextBrush,
                        TextWrapping = TextWrapping.Wrap,
                        LineHeight = 22,
                        Margin = new Thickness(0, 0, 0, 8)
                    };
                    AppendInlines(tb.Inlines, block.Inlines, defaultForeground: BodyTextBrush, forceBold: false);
                    NotesContentPanel.Children.Add(tb);
                    break;
                }
            }
        }
    }

    private static void AppendInlines(
        InlineCollection target,
        IReadOnlyList<PatchNotesInline> inlines,
        Brush defaultForeground,
        bool forceBold)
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
                        Padding = new Thickness(5, 0.5, 5, 1),
                        Margin = new Thickness(1, 0, 1, 0),
                        Child = new TextBlock
                        {
                            Text = part.Text,
                            FontFamily = CodeFont,
                            FontSize = 11.5,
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

    private void OnCloseClicked(object sender, RoutedEventArgs e)
    {
        DialogResult = true;
        Close();
    }
}

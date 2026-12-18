using WoofDisplayManager.Core.Models;
using WoofDisplayManager.Core.Rendering;
using WoofDisplayManager.Core.Services;
using Xunit;

namespace WoofDisplayManager.Tests;

public sealed class PatchNotesAndDropTests
{
    [Fact]
    public void PatchNotesMarkdownParser_ParsesHeadingsBulletsBoldCodeItalicAndDividersCleanly()
    {
        const string md = """
            ## Novità Principali
            - **Drag & Drop sempre attivo**: ora puoi trascinare file `.png`, `.gif` e `.mp4` senza blocchi.
              - Funziona anche avviando l'app come *Amministratore*.
            ---
            ### Miglioramenti Grafici
            * Nuovo stile **`Lemon & Violet`** nella schermata novità.
            Un paragrafo finale con `codice` inline.
            """;

        var blocks = PatchNotesMarkdownParser.Parse(md);

        Assert.Equal(7, blocks.Count);

        // 0: Heading H2
        Assert.Equal(PatchNotesBlockKind.Heading, blocks[0].Kind);
        Assert.Equal(2, blocks[0].Level);
        Assert.Equal("Novità Principali", string.Concat(blocks[0].Inlines.Select(i => i.Text)));

        // 1: Top-level bullet with bold + code
        Assert.Equal(PatchNotesBlockKind.Bullet, blocks[1].Kind);
        Assert.Equal(0, blocks[1].Level);
        Assert.Contains(blocks[1].Inlines, i => i.Kind == PatchNotesInlineKind.Bold && i.Text == "Drag & Drop sempre attivo");
        Assert.Contains(blocks[1].Inlines, i => i.Kind == PatchNotesInlineKind.Code && i.Text == ".png");
        Assert.Contains(blocks[1].Inlines, i => i.Kind == PatchNotesInlineKind.Code && i.Text == ".gif");
        Assert.Contains(blocks[1].Inlines, i => i.Kind == PatchNotesInlineKind.Code && i.Text == ".mp4");

        // 2: Indented sub-bullet with italic
        Assert.Equal(PatchNotesBlockKind.Bullet, blocks[2].Kind);
        Assert.Equal(1, blocks[2].Level);
        Assert.Contains(blocks[2].Inlines, i => i.Kind == PatchNotesInlineKind.Italic && i.Text == "Amministratore");

        // 3: Divider
        Assert.Equal(PatchNotesBlockKind.Divider, blocks[3].Kind);

        // 4: Heading H3
        Assert.Equal(PatchNotesBlockKind.Heading, blocks[4].Kind);
        Assert.Equal(3, blocks[4].Level);

        // 5: Bullet with **`code`** (no raw ** or ` leaked)
        Assert.Equal(PatchNotesBlockKind.Bullet, blocks[5].Kind);
        Assert.Contains(blocks[5].Inlines, i => i.Kind == PatchNotesInlineKind.Code && i.Text == "Lemon & Violet");

        // 6: Paragraph with inline code
        Assert.Equal(PatchNotesBlockKind.Paragraph, blocks[6].Kind);
        Assert.Contains(blocks[6].Inlines, i => i.Kind == PatchNotesInlineKind.Code && i.Text == "codice");
    }

    [Fact]
    public void PatchNotesMarkdownParser_NeverLeaksRawBoldOrBacktickMarkers()
    {
        const string md = """
            ## [0.6.2] — 2026-12-18
            ### Correzioni
            - **Drag & Drop**: supporta `.png`, `.jpg`, `.gif`, `.mp4` e **`WM_DROPFILES`**.
            - *Schermata novità* leggibile e pulita.
            ---
            Testo con **grassetto** e `codice`.
            """;

        var blocks = PatchNotesMarkdownParser.Parse(md);

        Assert.Equal(6, blocks.Count);
        Assert.Equal(PatchNotesBlockKind.Heading, blocks[0].Kind);
        Assert.Equal(PatchNotesBlockKind.Heading, blocks[1].Kind);
        Assert.Equal(PatchNotesBlockKind.Bullet, blocks[2].Kind);
        Assert.Equal(PatchNotesBlockKind.Bullet, blocks[3].Kind);
        Assert.Equal(PatchNotesBlockKind.Divider, blocks[4].Kind);
        Assert.Equal(PatchNotesBlockKind.Paragraph, blocks[5].Kind);

        foreach (var block in blocks)
        {
            foreach (var inline in block.Inlines)
            {
                Assert.DoesNotContain("**", inline.Text);
                Assert.DoesNotContain("`", inline.Text);
            }
        }

        Assert.Contains(blocks[2].Inlines, i => i.Kind == PatchNotesInlineKind.Code && i.Text == "WM_DROPFILES");
        Assert.Contains(blocks[5].Inlines, i => i.Kind == PatchNotesInlineKind.Bold && i.Text == "grassetto");
        Assert.Contains(blocks[5].Inlines, i => i.Kind == PatchNotesInlineKind.Code && i.Text == "codice");
    }

    [Fact]
    public void PatchNotesMarkdownParser_HandlesEmptyOrWhitespaceInput()
    {
        Assert.Empty(PatchNotesMarkdownParser.Parse(null));
        Assert.Empty(PatchNotesMarkdownParser.Parse(""));
        Assert.Empty(PatchNotesMarkdownParser.Parse("   \r\n  \n "));
    }

    [Fact]
    public void BackgroundMediaHelper_PickDropCandidate_PrefersFirstSupportedMediaFile()
    {
        var files = new[] { @"C:\Users\Me\notes.txt", @"C:\Users\Me\anime.gif", @"C:\Users\Me\photo.png" };
        string? picked = BackgroundMediaHelper.PickDropCandidate(files);
        Assert.Equal(@"C:\Users\Me\anime.gif", picked);

        var videoDrop = new[] { "  ", @"C:\Videos\loop.mp4" };
        Assert.Equal(@"C:\Videos\loop.mp4", BackgroundMediaHelper.PickDropCandidate(videoDrop));

        // When only unsupported files are dropped, returns the first non-empty path so UI reports a clean error
        var unsupportedOnly = new[] { @"C:\Docs\readme.pdf", @"C:\Docs\archive.zip" };
        Assert.Equal(@"C:\Docs\readme.pdf", BackgroundMediaHelper.PickDropCandidate(unsupportedOnly));

        Assert.Null(BackgroundMediaHelper.PickDropCandidate(Array.Empty<string>()));
        Assert.Null(BackgroundMediaHelper.PickDropCandidate(null));
    }

    [Theory]
    [InlineData(DisplayMode.GamingResources, false, false, "Gaming")]
    [InlineData(DisplayMode.AmbientWeather, true, false, "Ambient")]
    [InlineData(DisplayMode.MusicNowPlaying, true, false, "Gaming")]
    [InlineData(DisplayMode.MusicNowPlaying, false, false, "Ambient")]
    [InlineData(DisplayMode.AmbientWeather, true, true, "Gaming")]
    [InlineData(DisplayMode.GamingResources, false, true, "Ambient")]
    public void BackgroundMediaHelper_ResolveDropTarget_MapsActiveModeAndDisplaySelectionAccurately(
        DisplayMode activeMode, bool isDropTargetGaming, bool isOnDisplayTab, string expectedTarget)
    {
        string target = BackgroundMediaHelper.ResolveDropTarget(activeMode, isDropTargetGaming, isOnDisplayTab);
        Assert.Equal(expectedTarget, target);
    }
}

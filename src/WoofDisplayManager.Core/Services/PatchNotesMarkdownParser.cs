namespace WoofDisplayManager.Core.Services;

public enum PatchNotesBlockKind
{
    Heading = 0,
    Bullet = 1,
    Paragraph = 2,
    Divider = 3
}

public enum PatchNotesInlineKind
{
    Plain = 0,
    Bold = 1,
    Italic = 2,
    Code = 3
}

public sealed record PatchNotesInline(PatchNotesInlineKind Kind, string Text);

public sealed record PatchNotesBlock(
    PatchNotesBlockKind Kind,
    IReadOnlyList<PatchNotesInline> Inlines,
    int Level = 0);

/// <summary>
/// Zero-dependency, lightweight Markdown parser for GitHub Release Patch Notes.
/// Converts headings (#/##/###), bullet lists (- / * with indentation), horizontal dividers (---),
/// bold (**text**), italic (*text*), and inline code (`code`) into structured blocks without leaving
/// raw Markdown markers visible in the UI.
/// </summary>
public static class PatchNotesMarkdownParser
{
    public static IReadOnlyList<PatchNotesBlock> Parse(string? markdown)
    {
        var blocks = new List<PatchNotesBlock>();
        if (string.IsNullOrWhiteSpace(markdown))
            return blocks;

        string normalized = markdown.Replace("\r\n", "\n").Replace('\r', '\n');
        string[] lines = normalized.Split('\n');

        foreach (string rawLine in lines)
        {
            string trimmed = rawLine.Trim();
            if (string.IsNullOrEmpty(trimmed))
                continue;

            // Horizontal divider (---, ***, ___)
            if (IsHorizontalRule(trimmed))
            {
                blocks.Add(new PatchNotesBlock(PatchNotesBlockKind.Divider, Array.Empty<PatchNotesInline>()));
                continue;
            }

            // Headings (#, ##, ###)
            if (trimmed.StartsWith('#'))
            {
                int level = 0;
                while (level < trimmed.Length && level < 4 && trimmed[level] == '#')
                    level++;

                if (level > 0 && level < trimmed.Length && trimmed[level] == ' ')
                {
                    string headingText = trimmed[(level + 1)..].Trim();
                    if (!string.IsNullOrEmpty(headingText))
                    {
                        blocks.Add(new PatchNotesBlock(
                            PatchNotesBlockKind.Heading,
                            ParseInlines(headingText),
                            level));
                        continue;
                    }
                }
            }

            // Bullet list (- item, * item, + item, with optional leading indentation)
            int leadingSpaces = CountLeadingSpaces(rawLine);
            if (trimmed.Length >= 2 && (trimmed[0] == '-' || trimmed[0] == '*' || trimmed[0] == '+') && trimmed[1] == ' ')
            {
                string bulletText = trimmed[2..].Trim();
                if (!string.IsNullOrEmpty(bulletText))
                {
                    int indentLevel = leadingSpaces >= 2 ? 1 : 0;
                    blocks.Add(new PatchNotesBlock(
                        PatchNotesBlockKind.Bullet,
                        ParseInlines(bulletText),
                        indentLevel));
                    continue;
                }
            }

            // Regular paragraph
            blocks.Add(new PatchNotesBlock(
                PatchNotesBlockKind.Paragraph,
                ParseInlines(trimmed)));
        }

        return blocks;
    }

    public static IReadOnlyList<PatchNotesInline> ParseInlines(string text)
    {
        var result = new List<PatchNotesInline>();
        if (string.IsNullOrEmpty(text))
            return result;

        int i = 0;
        int plainStart = 0;

        void FlushPlain(int endIndex)
        {
            if (endIndex > plainStart)
                result.Add(new PatchNotesInline(PatchNotesInlineKind.Plain, text[plainStart..endIndex]));
        }

        while (i < text.Length)
        {
            // Inline code: `code`
            if (text[i] == '`')
            {
                int close = text.IndexOf('`', i + 1);
                if (close > i + 1)
                {
                    FlushPlain(i);
                    result.Add(new PatchNotesInline(PatchNotesInlineKind.Code, text[(i + 1)..close]));
                    i = close + 1;
                    plainStart = i;
                    continue;
                }
            }

            // Bold: **text** (supports nested `code` by stripping raw backticks inside bold nicely)
            if (i + 1 < text.Length && text[i] == '*' && text[i + 1] == '*')
            {
                int close = text.IndexOf("**", i + 2, StringComparison.Ordinal);
                if (close > i + 2)
                {
                    FlushPlain(i);
                    string inner = text[(i + 2)..close];
                    // If bold segment contains inline code, split it cleanly so no backticks appear
                    if (inner.Contains('`'))
                    {
                        foreach (var sub in ParseCodeInsideBold(inner))
                            result.Add(sub);
                    }
                    else
                    {
                        result.Add(new PatchNotesInline(PatchNotesInlineKind.Bold, inner));
                    }
                    i = close + 2;
                    plainStart = i;
                    continue;
                }
            }

            // Italic: *text* (only when not preceded/followed by another *)
            if (text[i] == '*' && (i + 1 < text.Length && text[i + 1] != ' ' && text[i + 1] != '*'))
            {
                int close = FindSingleAsteriskClose(text, i + 1);
                if (close > i + 1)
                {
                    FlushPlain(i);
                    result.Add(new PatchNotesInline(PatchNotesInlineKind.Italic, text[(i + 1)..close]));
                    i = close + 1;
                    plainStart = i;
                    continue;
                }
            }

            i++;
        }

        FlushPlain(text.Length);
        return result;
    }

    private static IEnumerable<PatchNotesInline> ParseCodeInsideBold(string inner)
    {
        int i = 0;
        int start = 0;
        while (i < inner.Length)
        {
            if (inner[i] == '`')
            {
                int close = inner.IndexOf('`', i + 1);
                if (close > i + 1)
                {
                    if (i > start)
                        yield return new PatchNotesInline(PatchNotesInlineKind.Bold, inner[start..i]);
                    yield return new PatchNotesInline(PatchNotesInlineKind.Code, inner[(i + 1)..close]);
                    i = close + 1;
                    start = i;
                    continue;
                }
            }
            i++;
        }

        if (start < inner.Length)
            yield return new PatchNotesInline(PatchNotesInlineKind.Bold, inner[start..]);
    }

    private static int FindSingleAsteriskClose(string text, int start)
    {
        for (int idx = start; idx < text.Length; idx++)
        {
            if (text[idx] == '*')
            {
                bool isDouble = (idx + 1 < text.Length && text[idx + 1] == '*');
                if (!isDouble && text[idx - 1] != ' ')
                    return idx;
                if (isDouble)
                    idx++; // Skip **
            }
        }
        return -1;
    }

    private static int CountLeadingSpaces(string line)
    {
        int spaces = 0;
        foreach (char c in line)
        {
            if (c == ' ') spaces++;
            else if (c == '\t') spaces += 2;
            else break;
        }
        return spaces;
    }

    private static bool IsHorizontalRule(string trimmed)
    {
        if (trimmed.Length < 3)
            return false;

        char ch = trimmed[0];
        if (ch != '-' && ch != '*' && ch != '_')
            return false;

        int count = 0;
        foreach (char c in trimmed)
        {
            if (c == ch) count++;
            else if (c != ' ') return false;
        }

        return count >= 3;
    }
}

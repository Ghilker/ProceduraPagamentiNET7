using System.Text.RegularExpressions;
using Box = ProcedureNet7.DrosoPaddleLayout.Box;

namespace ProcedureNet7;

internal static class DrosoPostalSenderLayout
{
    internal sealed record Sender(string? Surname, string? GivenName);
    internal sealed record Reading(Sender Sender, Box SurnameCaption, Box GivenNameCaption, Box Region)
    {
        internal int RowHeight => GivenNameCaption.Top - SurnameCaption.Top;
    }

    private static string Clean(string value) => Regex.Replace(value.Trim().ToUpperInvariant(), @"\s+", " ");

    private static bool IsForm(IReadOnlyCollection<string> lines) => lines.Contains("ACCETTAZIONE ASSICURATA") &&
        lines.Contains("RICEVUTA") && lines.Any(line => Regex.IsMatch(line, @"^NUM\.\s*PASSAPORTO\s*[:.]?\s*(?:$|[A-Z0-9-]+$)"));

    internal static Sender? FromTranscript(string text)
    {
        var lines = text.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries)
            .Select(Clean).Where(line => line.Length > 0).ToArray();
        if (!IsForm(lines) || lines.Count(line => line == "MITTENTE") != 1 ||
            lines.Count(line => line == "COGNOME") != 1 || lines.Count(line => line == "NOME") != 1) return null;
        int i = Array.IndexOf(lines, "MITTENTE");
        return i + 4 < lines.Length && lines[i + 2] == "COGNOME" && lines[i + 4] == "NOME" &&
            IsName(lines[i + 1]) && IsName(lines[i + 3]) ? new(lines[i + 1], lines[i + 3]) : null;
    }

    internal static Reading? FromPage(DrosoPaddlePage page)
    {
        var rows = ReadRows(page);
        if (!IsForm(rows.Select(row => row.Text).ToArray())) return null;
        var surnames = rows.Where(row => row.Text == "COGNOME").ToArray();
        var names = rows.Where(row => row.Text == "NOME").ToArray();
        if (surnames.Length != 1 || names.Length != 1) return null;
        var surname = surnames[0].Bounds;
        var name = names[0].Bounds;
        int rowHeight = name.Top - surname.Top;
        int labelHeight = Math.Max(surname.Height, name.Height);
        if (rowHeight < labelHeight || rowHeight > labelHeight * 5 || Math.Abs(surname.Left - name.Left) > labelHeight)
            return null;

        // Use the two printed captions to scale a crop that includes the handwritten rows above them.
        var region = new Box(Math.Max(0, Math.Min(surname.Left, name.Left) - rowHeight / 6),
            Math.Max(0, surname.Top - rowHeight * 5 / 6),
            Math.Min(page.Width, Math.Max(surname.Right, name.Right) + rowHeight * 22 / 3),
            Math.Min(page.Height, name.Top + name.Height * 3 / 5));
        return new(new(ValueAbove(rows, surname, rowHeight), ValueAbove(rows, name, rowHeight)), surname, name, region);
    }

    internal static Sender FromRegion(DrosoPaddlePage page, Reading reading)
    {
        var region = reading.Region;
        var rows = ReadRows(page).Select(row => (row.Text, Bounds: new Box(row.Bounds.Left + region.Left,
            row.Bounds.Top + region.Top, row.Bounds.Right + region.Left, row.Bounds.Bottom + region.Top))).ToArray();
        return new(ValueAbove(rows, reading.SurnameCaption, reading.RowHeight), ValueAbove(rows, reading.GivenNameCaption, reading.RowHeight));
    }

    private static (string Text, Box Bounds)[] ReadRows(DrosoPaddlePage page) => page.Lines
        .Where(line => line.Score >= .80).Select(line => (Text: Clean(line.Text), Bounds: DrosoPaddleLayout.Bounds(page, line)))
        .Where(row => row.Bounds.HasValue).Select(row => (row.Text, row.Bounds!.Value)).ToArray();

    private static string? ValueAbove(IEnumerable<(string Text, Box Bounds)> rows, Box caption, int rowHeight)
    {
        var values = rows.Where(row => row.Bounds.CenterY >= caption.Top - rowHeight && row.Bounds.CenterY < caption.Top &&
                row.Bounds.Left <= caption.Right + rowHeight / 2 && row.Bounds.Right > caption.Left && IsName(row.Text))
            .Select(row => row.Text).Distinct(StringComparer.Ordinal).ToArray();
        return values.Length == 1 ? values[0] : null;
    }

    private static bool IsName(string value) => value is not ("MITTENTE" or "DESTINATARIO" or "NOME" or "COGNOME" or
            "COMUNE" or "INDIRIZZO" or "RICEVUTA" or "ACCETTAZIONE ASSICURATA" or "PIAZZA" or "VIA") &&
        Regex.IsMatch(value, @"^[\p{L}][\p{L}\p{M} '\u2019-]{1,79}$");
}

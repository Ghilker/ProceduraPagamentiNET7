namespace ProcedureNet7;

// Associates only unambiguous captions and values already read by Paddle.
// It does not change the transcript or create an additional OCR observation.
internal static class DrosoPaddleLayout
{
    internal readonly record struct Box(int Left, int Top, int Right, int Bottom)
    {
        internal int Width => Right - Left;
        internal int Height => Bottom - Top;
        internal long Area => (long)Width * Height;
        internal int CenterY => (Top + Bottom) / 2;
        internal bool Intersects(Box other) =>
            Left < other.Right && Right > other.Left && Top < other.Bottom && Bottom > other.Top;
    }

    internal sealed record PassportExpiryCandidate(DateTime Date, Box Region);

    // Both sides of a card can occupy one scan. Paddle reads the entire scan;
    // the dedicated optical area can be left to it only when every detection
    // below the cut belongs to the three checked TD1 rows.
    internal static int? FindVerifiedPermitOpticalTail(DrosoPaddlePage page)
    {
        if (page.Height <= page.Width || page.Boxes == null || page.Boxes.Count != page.Detected ||
            page.Lines.Count < 4) return null;
        var printed = DrosoDocumentComposition.ResidenceFrontNumber(page.Text);
        if (printed == null) return null;

        var lines = page.Lines.Where(line => line.Score >= .80)
            .Select(line => (line.Text, Bounds: Bounds(page, line))).ToArray();
        if (lines.Length < 4 || lines.Any(line => line.Bounds == null)) return null;
        var optical = lines.OrderBy(line => line.Bounds!.Value.Top).TakeLast(3).ToArray();
        if (DrosoFieldVerification.VerifiedResidenceCardNumber(string.Join("\n", optical.Select(line => line.Text))) != printed)
            return null;

        int opticalTop = optical[0].Bounds!.Value.Top;
        var opticalBoxes = optical.Select(line => line.Bounds!.Value).ToHashSet();
        var detectedOptical = new HashSet<Box>();
        int printedBottom = 0;
        foreach (var polygon in page.Boxes)
        {
            if (Bounds(page, polygon) is not { } box) return null;
            if (box.Bottom <= opticalTop) printedBottom = Math.Max(printedBottom, box.Bottom);
            else if (opticalBoxes.Contains(box)) detectedOptical.Add(box);
            else return null;
        }
        if (detectedOptical.Count != 3 || printedBottom == 0 || opticalTop - printedBottom < page.Height / 50 ||
            lines.Any(line => line.Bounds!.Value.Bottom > printedBottom && !opticalBoxes.Contains(line.Bounds.Value))) return null;
        return printedBottom + (opticalTop - printedBottom) / 2;
    }

    // The box is only a target for a separate OCR read. A nearby caption is
    // not itself evidence that this date is the passport's expiry date.
    internal static PassportExpiryCandidate? FindPassportExpiryCandidate(DrosoPaddlePage page, string opticalExpiry)
    {
        if (opticalExpiry.Length != 6 || !opticalExpiry.All(char.IsAsciiDigit)) return null;

        var dates = page.Lines.Where(line => line.Score >= .80 &&
                System.Text.RegularExpressions.Regex.IsMatch(line.Text, @"(?<!\d)\d{4}(?!\d)"))
            .Select(line => (Date: DrosoFieldVerification.ReadDate(line.Text), Box: Bounds(page, line)))
            .Where(item => item.Date.HasValue && item.Box.HasValue &&
                item.Date.Value.ToString("yyMMdd", System.Globalization.CultureInfo.InvariantCulture) == opticalExpiry)
            .Select(item => (Date: item.Date!.Value, Box: item.Box!.Value)).Distinct().ToArray();
        if (dates.Length != 1) return null;

        var (date, value) = dates[0];
        var captions = page.Lines.Where(line => line.Text.Length <= 90 && line.Text.Count(char.IsLetter) >= 2 &&
                !line.Text.Any(char.IsAsciiDigit) && !line.Text.Contains('\n') && !line.Text.Contains('\r'))
            .Select(line => Bounds(page, line)).Where(box => box.HasValue).Select(box => box!.Value)
            .Where(box => box.Bottom <= value.Top && value.Top - box.Bottom <= Math.Max(box.Height, value.Height) &&
                Math.Min(box.Right, value.Right) - Math.Max(box.Left, value.Left) >= Math.Min(box.Width, value.Width) * 3 / 4 &&
                Math.Abs((box.Left + box.Right) - (value.Left + value.Right)) <= Math.Max(box.Width, value.Width) * 2 / 3)
            .Distinct().ToArray();
        if (captions.Length != 1) return null;

        var caption = captions[0];
        int left = Math.Min(caption.Left, value.Left), right = Math.Max(caption.Right, value.Right);
        int margin = (right - left) / 3;
        // The detector box can include a narrow strip from the adjacent field above.
        return new(date, new Box(Math.Max(0, left - margin), caption.Top + caption.Height / 6,
            Math.Min(page.Width, right + margin), Math.Min(page.Height, value.Bottom + value.Height)));
    }

    internal static Box? Bounds(DrosoPaddlePage page, DrosoPaddleLine line) => Bounds(page, line.Points);

    private static Box? Bounds(DrosoPaddlePage page, int[][] points)
    {
        if (points == null || points.Length < 4 || points.Any(p => p == null || p.Length < 2)) return null;
        var box = new Box(points.Min(p => p[0]), points.Min(p => p[1]),
            points.Max(p => p[0]), points.Max(p => p[1]));
        return box.Left < 0 || box.Top < 0 || box.Right > page.Width || box.Bottom > page.Height ||
            box.Width <= 0 || box.Height <= 0 ? null : box;
    }

    // Security patterns on the reverse of a permit can produce many small detections.
    // This is a coverage check for an already verified TD1, not evidence of a document type.
    internal static bool HasOnlySmallUnrecognizedAreas(DrosoPaddlePage page)
    {
        if (page.Boxes == null || page.Boxes.Count != page.Detected || page.Detected == 0) return false;
        var recognized = page.Lines.Where(line => line.Score >= .80).Select(line => Bounds(page, line))
            .OfType<Box>().Distinct().ToArray();
        if (recognized.Length < 6) return false;
        int medianHeight = recognized.Select(box => box.Height).OrderBy(height => height).ElementAt(recognized.Length / 2);
        long detectedArea = 0, uncoveredArea = 0;
        foreach (var polygon in page.Boxes)
        {
            if (Bounds(page, polygon) is not { } box) return false;
            detectedArea += box.Area;
            if (recognized.Any(line => IntersectionArea(box, line) * 5 >= box.Area * 3)) continue;
            if (box.Width >= medianHeight * 3 && box.Height * 5 >= medianHeight * 3 ||
                box.Height >= medianHeight * 2 && box.Width * 2 >= medianHeight) return false;
            uncoveredArea += box.Area;
        }
        return uncoveredArea * 20 <= detectedArea;
    }

    private static long IntersectionArea(Box a, Box b) =>
        (long)Math.Max(0, Math.Min(a.Right, b.Right) - Math.Max(a.Left, b.Left)) *
        Math.Max(0, Math.Min(a.Bottom, b.Bottom) - Math.Max(a.Top, b.Top));

    internal static IReadOnlyDictionary<int, string> Associate(DrosoPaddlePage page, string[] textLines,
        Func<string, string> clean, Func<string, (string? Key, string Value)> splitField)
    {
        var result = new Dictionary<int, string>();
        var lines = page.Lines.Where(line => line.Score >= .80 && clean(line.Text).Length > 0).ToArray();
        // A multiline or otherwise altered OCR line cannot safely be mapped to a box.
        if (lines.Length != textLines.Length || lines.Where((line, i) => clean(line.Text) != textLines[i]).Any()) return result;

        var boxes = lines.Select(line => Bounds(page, line)).ToArray();
        var fields = textLines.Select(splitField).ToArray();
        var candidates = new Dictionary<int, int[]>();
        for (int i = 0; i < lines.Length; i++)
        {
            if (fields[i].Key == null || fields[i].Value.Length != 0 || boxes[i] is not { } caption) continue;
            var found = new List<int>();
            for (int j = 0; j < lines.Length; j++)
            {
                if (i == j || fields[j].Key != null || boxes[j] is not { } value) continue;
                int overlap = Math.Min(caption.Right, value.Right) - Math.Max(caption.Left, value.Left);
                if (overlap <= 0 || overlap * 2 < Math.Min(caption.Width, value.Width) ||
                    Math.Abs(caption.Left - value.Left) > Math.Max(100, caption.Height * 2) ||
                    value.Top < caption.Top || value.Bottom <= caption.Bottom ||
                    value.Top > caption.Bottom + Math.Max(20, caption.Height * 3 / 2)) continue;
                bool interveningCaption = Enumerable.Range(0, lines.Length).Any(k => k != i && fields[k].Key != null &&
                    boxes[k] is { } other && other.Top > caption.Top && other.Top < value.Top &&
                    Math.Min(caption.Right, other.Right) > Math.Max(caption.Left, other.Left));
                if (interveningCaption) continue;
                found.Add(j);
            }
            if (found.Count > 0) candidates[i] = found.ToArray();
        }

        foreach (var (caption, values) in candidates)
        {
            if (values.Length != 1 || candidates.Any(other => other.Key != caption && other.Value.Contains(values[0]))) continue;
            result[caption] = textLines[values[0]];
        }
        return result;
    }
}

using System.Globalization;
using System.Text.RegularExpressions;
using Box = ProcedureNet7.DrosoPaddleLayout.Box;

namespace ProcedureNet7;

// Finds a postal request timestamp only when its printed components form one local cluster.
internal static class DrosoPostalStampLayout
{
    internal static DateTime? Read(DrosoPaddlePage page, string[] textLines,
        Func<string, string> clean, Func<string, bool> isRequest)
    {
        var source = page.Lines.Where(line => line.Score >= .80 && clean(line.Text).Length > 0).ToArray();
        if (page.Width <= 0 || page.Height <= 0 || source.Length != textLines.Length ||
            source.Where((line, i) => clean(line.Text) != textLines[i]).Any()) return null;

        var boxes = source.Select(line => DrosoPaddleLayout.Bounds(page, line)).ToArray();
        bool Follows(Box first, Box second)
        {
            int height = Math.Max(first.Height, second.Height);
            int gap = Math.Max(0, Math.Max(first.Left, second.Left) - Math.Min(first.Right, second.Right));
            return second.CenterY >= first.CenterY - height / 2 && second.Top <= first.Bottom + height * 2 && gap <= height * 2;
        }
        bool IsOperation(string line) => Regex.IsMatch(line, @"\bOPERAZ\.?\s*\d|\bOP\.\s*\d");
        bool IsTariff(string line) => line.Contains("TARIFFA", StringComparison.Ordinal);
        const string datePattern = @"(?<!\d)\d{2}/\d{2}/\d{4}(?!\d)";
        const string timestampPattern = @"(?<!\d)\d{2}/\d{2}/\d{4}\s+\d{2}:\d{2}(?!\d)";

        var roles = Enumerable.Range(0, textLines.Length).Where(i => boxes[i].HasValue).ToArray();
        var requests = roles.Where(i => isRequest(textLines[i])).Select(i => boxes[i]!.Value).ToArray();
        var operations = roles.Where(i => IsOperation(textLines[i])).Select(i => boxes[i]!.Value).ToArray();
        var tariffs = roles.Where(i => IsTariff(textLines[i])).Select(i => boxes[i]!.Value).ToArray();
        if (requests.Length == 0 || operations.Length == 0 || tariffs.Length == 0) return null;

        DateTime? candidate = null;
        for (int d = 0; d < textLines.Length; d++)
        {
            if (boxes[d] is not { } dateBox) continue;
            var dateMatches = Regex.Matches(textLines[d], timestampPattern);
            if (dateMatches.Count != 1 || !DateTime.TryParseExact(dateMatches[0].Value, "dd/MM/yyyy HH:mm",
                CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)) continue;
            var closeRequests = requests.Where(request => Follows(request, dateBox)).Take(2).ToArray();
            if (closeRequests.Length != 1) continue;
            var request = closeRequests[0];
            var closeOperations = operations.Where(operation => Follows(request, operation) &&
                Follows(operation, dateBox)).Take(2).ToArray();
            var closeTariffs = tariffs.Where(tariff => Follows(dateBox, tariff)).Take(2).ToArray();
            if (closeOperations.Length != 1 || closeTariffs.Length != 1) continue;

            var parts = new[] { request, closeOperations[0], dateBox, closeTariffs[0] };
            int height = parts.Max(part => part.Height);
            var cluster = new Box(parts.Min(part => part.Left) - height, parts.Min(part => part.Top) - height,
                parts.Max(part => part.Right) + height, parts.Max(part => part.Bottom) + height);
            var nearby = roles.Where(i => boxes[i]!.Value.Intersects(cluster)).ToArray();
            if (nearby.Any(i => Regex.IsMatch(textLines[i], @"\b(?:SCADENZA|APPUNTAMENTO|CONVOCAZIONE)\b")) ||
                nearby.Sum(i => Regex.Matches(textLines[i], datePattern).Count) != 1 ||
                nearby.Sum(i => Regex.Matches(textLines[i], @"\bTARIFFA\b").Count) != 1 ||
                nearby.Count(i => IsOperation(textLines[i])) != 1 || nearby.Count(i => isRequest(textLines[i])) != 1) continue;
            if (candidate.HasValue) return null;
            candidate = date.Date;
        }
        return candidate;
    }
}

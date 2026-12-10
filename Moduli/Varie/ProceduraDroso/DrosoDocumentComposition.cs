using System.Text.RegularExpressions;

namespace ProcedureNet7;

// Textual evidence only. A recognised page role does not prove that the image
// has no other, visually hidden or OCR-unread document in the same page.
internal static class DrosoDocumentComposition
{
    internal sealed record Result(bool Mixed, bool HasCategoryConflict, bool HasUnidentifiedPages,
        IReadOnlySet<string> ConfirmedTypes, IReadOnlyList<int> UnidentifiedPages,
        IReadOnlyDictionary<int, PermitBack> LinkedPermitBacks);

    internal sealed record PermitBack(string Number, bool CheckedAgainstFront);

    private const string Receipt = "RICEVUTA";
    private const string Passport = "PASSAPORTO";
    private const string Permit = "PERMESSO_SOGGIORNO";

    // Both inputs contain separate, trustworthy page transcriptions; second may
    // omit pages. Never concatenate alternatives to produce document evidence.
    internal static Result Evaluate(string declaredLabel, IReadOnlyList<DrosoPage> first,
        IReadOnlyList<DrosoPage> second, int pageCount)
    {
        var confirmed = new HashSet<string>(StringComparer.Ordinal);
        var unknown = new HashSet<int>();
        var linkedPermitBacks = new Dictionary<int, PermitBack>();
        if (pageCount is < 1 or > 20 || first == null || second == null ||
            declaredLabel is not (Receipt or Passport or Permit))
            return new(false, false, true, confirmed, Array.Empty<int>(), linkedPermitBacks);

        bool invalid = first.Concat(second).Any(page => page == null || page.Number < 1 || page.Number > pageCount);
        // A residence card front and its TD1 reverse can establish a type even
        // if OCR did not read the Italian heading exactly. A generic ID-card MRZ
        // never does so without the matching, explicitly labelled permit front.
        var readings = first.Select(page => (Page: page, Alternative: false))
            .Concat(second.Select(page => (Page: page, Alternative: true)))
            .Where(item => item.Page != null && item.Page.Number >= 1 && item.Page.Number <= pageCount &&
                !string.IsNullOrWhiteSpace(item.Page.Text)).ToArray();
        var fronts = readings.Select(item => (PageNumber: item.Page.Number, item.Alternative, CardNumber: ResidenceFrontNumber(item.Page.Text)))
            .Where(item => item.CardNumber != null).ToArray();
        var backs = readings.Select(item => (PageNumber: item.Page.Number, item.Alternative,
            CardNumber: DrosoFieldVerification.VerifiedResidenceCardNumber(item.Page.Text), CheckedAgainstFront: false))
            .Where(item => item.CardNumber != null).ToList();
        if (declaredLabel == Permit && pageCount == 2)
        {
            foreach (var front in fronts.Where(item => !item.Alternative &&
                         fronts.Any(other => other.Alternative && other.PageNumber == item.PageNumber && other.CardNumber == item.CardNumber)))
            foreach (var back in readings.Where(item => item.Alternative && item.Page.Number != front.PageNumber &&
                         !backs.Any(known => known.PageNumber == item.Page.Number)))
                if (DrosoFieldVerification.ResidenceBackChecksPrintedNumber(back.Page.Text, front.CardNumber!))
                    backs.Add((back.Page.Number, back.Alternative, front.CardNumber, true));
        }
        bool Uncontested(int number) => first.Count(page => page != null && page.Number == number) <= 1 &&
            second.Count(page => page != null && page.Number == number) <= 1 &&
            readings.Where(item => item.Page.Number == number)
                .All(item => Observe(item.Page, false).Families.All(family => family == Permit));
        var linkedPermit = new HashSet<(int Number, bool Alternative)>();
        foreach (var front in fronts)
        foreach (var back in backs)
        {
            if (front.PageNumber == back.PageNumber || front.CardNumber != back.CardNumber ||
                !Uncontested(front.PageNumber) || !Uncontested(back.PageNumber) ||
                fronts.Where(item => item.PageNumber == front.PageNumber).Select(item => item.CardNumber).Distinct().Count() != 1 ||
                backs.Where(item => item.PageNumber == back.PageNumber).Select(item => item.CardNumber).Distinct().Count() != 1) continue;
            linkedPermit.Add((front.PageNumber, front.Alternative));
            linkedPermit.Add((back.PageNumber, back.Alternative));
            linkedPermitBacks[back.PageNumber] = new(back.CardNumber!, back.CheckedAgainstFront);
        }
        var pages = new List<PageEvidence>();
        bool mixed = false, conflict = false;
        for (int n = 1; n <= pageCount; n++)
        {
            var a = first.Where(page => page != null && page.Number == n).ToArray();
            var b = second.Where(page => page != null && page.Number == n).ToArray();
            bool duplicate = a.Length > 1 || b.Length > 1;
            var observations = a.Where(page => !string.IsNullOrWhiteSpace(page.Text))
                .Select(page => Observe(page, linkedPermit.Contains((page.Number, false))))
                .Concat(b.Where(page => !string.IsNullOrWhiteSpace(page.Text))
                    .Select(page => Observe(page, linkedPermit.Contains((page.Number, true))))).ToArray();
            if (duplicate) unknown.Add(n);
            if (observations.Any(observation => observation.Types.Count > 1)) mixed = true;

            bool disagrees = observations.Length == 2 && observations[0].Families.Count > 0 &&
                observations[1].Families.Count > 0 && !observations[0].Families.Overlaps(observations[1].Families);
            if (disagrees) { conflict = true; unknown.Add(n); }
            // More than one family in a single observation is not automatically
            // mixed when one is only a supporting-form signature.
            if (observations.Any(observation => observation.Families.Count > observation.Types.Count &&
                observation.Families.Count > 1)) unknown.Add(n);

            var pageTypes = new HashSet<string>(StringComparer.Ordinal);
            if (!duplicate && !disagrees)
                foreach (var observation in observations) pageTypes.UnionWith(observation.Types);
            if (!duplicate && !disagrees) confirmed.UnionWith(pageTypes);
            pages.Add(new(n, observations, pageTypes, duplicate || disagrees));
        }

        // Different types evidenced on distinct, non-conflicting physical pages.
        for (int i = 0; i < pages.Count; i++)
            for (int j = i + 1; j < pages.Count; j++)
                if (!pages[i].Ambiguous && !pages[j].Ambiguous &&
                    pages[i].Types.Any(type => pages[j].Types.Any(other => type != other))) mixed = true;

        foreach (var page in pages)
        {
            if (page.Observations.Length == 0) { unknown.Add(page.Number); continue; }
            if (page.Types.Count > 0) continue;
            bool identified = page.Observations.Any(observation =>
                observation.AuxiliaryFamilies.Contains(Passport) && pages.Any(main => main.Number != page.Number &&
                    !main.Ambiguous && main.Types.Contains(Passport)) ||
                observation.AuxiliaryFamilies.Contains(Receipt) && pages.Any(main => main.Number != page.Number &&
                    !main.Ambiguous && main.Types.Contains(Receipt) && SameReceipt(page, main)) ||
                observation.AuxiliaryFamilies.Contains(Permit) && pages.Any(main => main.Number != page.Number &&
                    !main.Ambiguous && main.Types.Contains(Permit) && SamePermit(page, main))) ||
                pages.Any(main => main.Number != page.Number && !main.Ambiguous &&
                    main.Types.Contains(Passport) && SamePassportBooklet(page, main));
            if (!identified) unknown.Add(page.Number);
        }
        return new(mixed, conflict, invalid || unknown.Count > 0, confirmed, unknown.OrderBy(n => n).ToArray(),
            linkedPermitBacks);
    }

    private sealed record Observation(HashSet<string> Types, HashSet<string> Families,
        HashSet<string> AuxiliaryFamilies, string Text);
    private sealed record PageEvidence(int Number, Observation[] Observations, HashSet<string> Types, bool Ambiguous);

    private static Observation Observe(DrosoPage page, bool linkedPermit)
    {
        var types = DrosoFieldVerification.DetectDocumentTypes(new[] { page });
        if (linkedPermit) types.Add(Permit);
        var auxiliary = AuxiliaryFamilies(page.Text);
        var families = new HashSet<string>(types, StringComparer.Ordinal);
        families.UnionWith(auxiliary);
        return new(types, families, auxiliary, page.Text);
    }

    internal static string? ResidenceFrontNumber(string text)
    {
        string value = text.ToUpperInvariant();
        if (!Regex.IsMatch(value, @"\bRESIDENCE\s+PERMIT\b") ||
            !Regex.IsMatch(value, @"\bTYPE\s+OF\s+PERMIT\b") ||
            !Regex.IsMatch(value, @"\b(?:DATE\s+OF\s+EXPIRY|SCADENZA\s+DOCUMENTO)\b")) return null;
        var numbers = Regex.Matches(value, @"(?m)^[ \t]*[A-Z] ?[0-9]{8}[ \t]*$")
            .Select(match => match.Value.Trim().Replace(" ", "")).Distinct(StringComparer.Ordinal).ToArray();
        return numbers.Length == 1 ? numbers[0] : null;
    }

    // This links an interior page to an already recognised passport. It does
    // not extract or update the passport number or any archived field.
    private static bool SamePassportBooklet(PageEvidence interior, PageEvidence main)
    {
        if (interior.Ambiguous || main.Ambiguous ||
            interior.Observations.Concat(main.Observations).Any(observation =>
                observation.Families.Any(family => family != Passport))) return false;

        var labelled = new HashSet<string>(StringComparer.Ordinal);
        bool invalidLabel = false, verifiedMain = false;
        foreach (var observation in main.Observations)
        {
            string[] lines = observation.Text.ToUpperInvariant().Replace("\r", "\n")
                .Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(line => line.Trim()).ToArray();
            for (int i = 0; i < lines.Length; i++)
            {
                var match = Regex.Match(lines[i], @"^BOOKLET\s+NUMBER\s*:?\s*(?<number>[A-Z][0-9]{7})?\s*$");
                if (!match.Success)
                {
                    if (Regex.IsMatch(lines[i], @"^BOOKLET\s+NUMBER\b")) invalidLabel = true;
                    continue;
                }
                string number = match.Groups["number"].Value;
                if (number.Length == 0 && i + 1 < lines.Length) number = lines[i + 1];
                if (!Regex.IsMatch(number, @"^[A-Z][0-9]{7}$")) invalidLabel = true;
                else
                {
                    labelled.Add(number);
                    if (observation.Types.Contains(Passport)) verifiedMain = true;
                }
            }
        }
        if (invalidLabel || !verifiedMain || labelled.Count != 1) return false;

        var repeated = new HashSet<string>(StringComparer.Ordinal);
        bool interiorHeading = false, invalidInterior = false;
        foreach (var observation in interior.Observations)
        {
            string value = observation.Text.ToUpperInvariant();
            bool heading = Regex.IsMatch(value, @"\bMINISTRY\s+OF\s+[A-Z]+\b") &&
                Regex.IsMatch(value, @"\bIMMIGRATION\s+AND\s+PASSPORTS\b");
            var numbers = Regex.Matches(value, @"(?m)^[ \t]*[A-Z][0-9]{7}[ \t]*\r?$")
                .Select(match => match.Value.Trim()).Distinct(StringComparer.Ordinal).ToArray();
            foreach (string number in numbers) repeated.Add(number);
            if (heading && numbers.Length == 1) interiorHeading = true;
            else if (heading) invalidInterior = true;
        }
        return interiorHeading && !invalidInterior && repeated.Count == 1 && labelled.SetEquals(repeated);
    }

    private static HashSet<string> AuxiliaryFamilies(string text)
    {
        var result = new HashSet<string>(StringComparer.Ordinal);
        string value = text.ToUpperInvariant();
        bool has(string pattern) => Regex.IsMatch(value, pattern, RegexOptions.CultureInvariant);
        bool postal = has(@"\bBOLLETTINO(?:\s+DI\s+VERSAMENTO|\s+POSTALE)?\b") &&
            has(@"\b(?:EURO|IMPORTO)\b") && has(@"\b(?:C\s*/\s*C|CONTO\s+CORRENTE|IBAN)\b") &&
            has(@"\b(?:ESEGUITO\s+DA|INTESTATO\s+A|VERSAMENTO)\b");
        bool appointment = has(@"\bAPPUNTAMENTO\s+PER\b") && has(@"\bUFFICIO\b") &&
            has(@"\bDATA\s+E\s+(?:ORA|0RA)\b") && has(@"\b(?:QUESTURA|CONVOCAZIONE)\b");
        bool delivery = has(@"\bRICEVUTA\s+DI\s+RECAPITO\b") && has(@"\bCONVOCAZIONE\b") &&
            has(@"\b(?:UFFICIO|QUESTURA)\b");
        bool receiptNotice = has(@"\bRICHIESTA\s+DI\s+RILASCIO\s*/\s*RINNOVO\b") &&
            has(@"\bCONVOCAZIONE\b") && has(@"\bUFFICIO\b") && has(@"\bQUESTURA\b") &&
            has(@"\bNUMERO\s+ASSICURATA\b");
        if (postal || appointment || delivery || receiptNotice) result.Add(Receipt);
        bool visa = has(@"(?m)^\s*(?:VISA|VISAS|VISTO|VISTI)\s*[:\-]?\s*$") &&
            has(@"\b(?:PASSPORT|PASSEPORT|PASSAPORTO)\b") &&
            has(@"\b(?:VALID\s+UNTIL|VALIDITY|DATE\s+OF\s+EXPIRY|VALIDO\s+FINO|SCADENZA)\b");
        if (visa) result.Add(Passport);
        if (has(@"\bANNOTAZIONI\b") && has(@"\bREMARKS\b") && has(@"\b(?:QUESTURA|RILASCIATO\s+DA)\b") &&
            PermitNumbers(value).Count > 0) result.Add(Permit);
        return result;
    }

    private static bool SameReceipt(PageEvidence first, PageEvidence second)
    {
        var a = DrosoFieldVerification.ReadReceiptCode(first.Observations.Select(observation => observation.Text));
        var b = DrosoFieldVerification.ReadReceiptCode(second.Observations.Select(observation => observation.Text));
        return a.Code != null && a.Code == b.Code && (a.Explicit || b.Explicit);
    }

    private static bool SamePermit(PageEvidence first, PageEvidence second)
    {
        var a = first.Observations.SelectMany(observation => PermitNumbers(observation.Text)).Distinct().ToArray();
        var b = second.Observations.SelectMany(observation => PermitNumbers(observation.Text)).Distinct().ToArray();
        return a.Length == 1 && b.Length == 1 && a[0] == b[0];
    }

    private static HashSet<string> PermitNumbers(string text) =>
        Regex.Matches(text.ToUpperInvariant(), @"\b[A-Z] ?[0-9]{8}\b", RegexOptions.CultureInvariant)
            .Select(match => match.Value.Replace(" ", "")).ToHashSet(StringComparer.Ordinal);
}

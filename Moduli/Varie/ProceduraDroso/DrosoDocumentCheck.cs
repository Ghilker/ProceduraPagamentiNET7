using System.Text.RegularExpressions;

namespace ProcedureNet7;

internal static class DrosoDocumentCheck
{
    internal static void Evaluate(DrosoDocument document, IReadOnlyList<DrosoPage> unlimited,
        IReadOnlyList<DrosoPage> paddle, IReadOnlyList<int> incompletePages, IReadOnlyList<string>? permitReasons,
        IReadOnlySet<int>? reliablePaddlePages = null)
    {
        var composition = DrosoDocumentComposition.Evaluate(document.DeclaredLabel, unlimited, paddle, document.Pages);
        var first = DrosoFieldVerification.Compare(document, unlimited, permitReasons,
            document.DeclaredLabel == "PASSAPORTO" ? paddle.Where(page => reliablePaddlePages?.Contains(page.Number) == true).ToArray() : null);
        var second = DrosoFieldVerification.Compare(document, paddle, permitReasons);
        document.Fields = first;
        document.MixedDocuments = composition.Mixed;

        if (composition.Mixed) return;
        if (composition.HasCategoryConflict)
        {
            document.VerificationNote = "Le letture indicano tipologie incompatibili sulla stessa pagina.";
            document.RetryOcr = true;
            return;
        }

        if (document.DeclaredLabel == "PERMESSO_SOGGIORNO" && document.Pages == 1 &&
            document.AnalysisCompleted && !document.PdfUnreadable && document.Error.Length == 0 && !document.NeedsReview &&
            document.Confidence is > .90 and <= 1 &&
            (document.CorrectedLabel.Length == 0 || document.CorrectedLabel == document.Predicted) &&
            incompletePages.Count == 0 && reliablePaddlePages?.Contains(1) == true &&
            unlimited.Count == 1 && paddle.Count == 1 && unlimited[0].Number == 1 && paddle[0].Number == 1 &&
            unlimited[0].FromOcr && paddle[0].FromOcr && !ReferenceEquals(unlimited[0], paddle[0]) &&
            DrosoFieldVerification.DetectDocumentTypes(unlimited).Count == 0 &&
            DrosoFieldVerification.DetectDocumentTypes(paddle).Count == 0 &&
            NonSubstituteReference(unlimited[0].Text) is string firstReference &&
            NonSubstituteReference(paddle[0].Text) == firstReference)
        {
            document.NonSubstituteSlip = true;
            document.WrongCategory = true;
            return;
        }

        var verifiedPermitBack = FindVerifiedPermitBack(document.Pages, unlimited, incompletePages, reliablePaddlePages, composition);
        if (composition.ConfirmedTypes.Count == 1 &&
            composition.ConfirmedTypes.Contains(document.Predicted) && document.Predicted != document.DeclaredLabel &&
            !document.NeedsReview && document.Confidence is > .90 and <= 1 &&
            (document.CorrectedLabel.Length == 0 || document.CorrectedLabel == document.Predicted))
        {
            bool pagesUnverified = composition.HasUnidentifiedPages || incompletePages.Count > 0 &&
                (document.Predicted != "PERMESSO_SOGGIORNO" || verifiedPermitBack == null);
            bool receiptProved = document.Predicted == "RICEVUTA" &&
                (unlimited.Any(page => DrosoFieldVerification.HasPostalReceiptLayout(page.Text)) ||
                    paddle.Any(page => reliablePaddlePages?.Contains(page.Number) == true &&
                        DrosoFieldVerification.HasPostalReceiptLayout(page.Text)));
            if (!pagesUnverified || receiptProved)
            {
                document.WrongCategory = true;
                document.WrongCategoryWithUnreadablePages = pagesUnverified;
                return;
            }
        }

        // Evaluate both transcripts independently. Keep the primary reading's evidence
        // visible even if one of the conditions below prevents automatic validation.
        bool IsOptional(DrosoField field) => DrosoFieldVerification.IsOptionalField(document.DeclaredLabel, field.Campo);
        var allConflicts = ConflictingFields(first, second).ToHashSet(StringComparer.Ordinal);
        string[] conflicts = allConflicts.Where(field => !DrosoFieldVerification.IsOptionalField(document.DeclaredLabel, field)).ToArray();
        if (conflicts.Length > 0)
        {
            document.VerificationNote = "Dati discordanti fra le letture: " + string.Join(", ", conflicts) + ".";
            document.RetryOcr = true;
            return;
        }

        if (composition.HasUnidentifiedPages || !composition.ConfirmedTypes.Contains(document.DeclaredLabel))
        {
            document.VerificationNote = composition.UnidentifiedPages.Count > 0
                ? "Tipologia o collegamento non dimostrati per le pagine " + string.Join(", ", composition.UnidentifiedPages) + "."
                : "Tipologia dichiarata non confermata dal testo.";
            document.RetryOcr = incompletePages.Count > 0;
            return;
        }
        if (incompletePages.Count > 0 &&
            (document.DeclaredLabel != "PERMESSO_SOGGIORNO" || verifiedPermitBack is not { } back ||
                !UseVerifiedPermitBack(document, second, back.Page, back.Proof)))
        {
            document.VerificationNote = "Trascrizione OCR non verificabile nelle pagine " + string.Join(", ", incompletePages) + ".";
            document.RetryOcr = true;
            return;
        }

        foreach (var field in first.Where(field => field.Esito == DrosoFieldOutcome.DaRettificare ||
                     IsOptional(field) && allConflicts.Contains(field.Campo)).ToArray())
        {
            // Text-only PDF pages are already an exact source. A correction read
            // from an image requires two observations on the same physical page.
            bool disagrees = allConflicts.Contains(field.Campo);
            if (!disagrees)
            {
                var matchingPages = MatchingPages(field).ToHashSet();
                if (unlimited.Any(page => matchingPages.Contains(page.Number) && !page.FromOcr) ||
                    second.Any(other => other.Campo == field.Campo && other.Esito == DrosoFieldOutcome.DaRettificare &&
                        other.ValoreArchivio == field.ValoreArchivio &&
                        SameValue(field.Campo, field.Letto, other.Letto) &&
                        matchingPages.Overlaps(MatchingPages(other)))) continue;
            }
            int position = document.Fields.IndexOf(field);
            document.Fields[position] = field with
            {
                Esito = IsOptional(field) ? DrosoFieldOutcome.NonApplicabile : DrosoFieldOutcome.NonVerificabile,
                ValoreArchivio = null,
                Evidenza = field.Evidenza + (disagrees ? " · Campo facoltativo con letture discordanti."
                    : " · Rettifica senza conferma indipendente sulla stessa pagina.")
            };
        }
    }

    private static string? NonSubstituteReference(string text)
    {
        var lines = text.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries)
            .Select(line => Regex.Replace(line.Trim().ToUpperInvariant(), @"\s+", " ")).Where(line => line.Length > 0).ToArray();
        if (!lines.Any(line => line == "QUESTURA DI") ||
            !lines.Any(line => Regex.IsMatch(line, @"^NON SOSTITUISCE LA COPIA DEL PERMESSO DI SOGGIORNO PER L['’]INTERESSATO[.! ]*$")) ||
            !Regex.IsMatch(string.Join(" ", lines), @"\bIT IS NOT VALID AS COPY OF FOREIGNER['’]S PERMIT OF STAY\b")) return null;
        var candidates = lines.Where(line => Regex.IsMatch(line, @"^NUMERO PRATICA\b")).ToArray();
        var matches = candidates.Select(line => Regex.Match(line, @"^NUMERO PRATICA\s*:\s*(?<reference>\d{2}[A-Z]{2}\d{6})$")).ToArray();
        if (matches.Any(match => !match.Success)) return null;
        var references = matches.Select(match => match.Groups["reference"].Value).Distinct(StringComparer.Ordinal).ToArray();
        return references.Length == 1 ? references[0] : null;
    }

    private static (int Page, DrosoDocumentComposition.PermitBack Proof)? FindVerifiedPermitBack(int pages,
        IReadOnlyList<DrosoPage> unlimited, IReadOnlyList<int> incompletePages, IReadOnlySet<int>? reliablePaddlePages,
        DrosoDocumentComposition.Result composition)
    {
        if (pages != 2 || incompletePages.Count != 1 || composition.LinkedPermitBacks.Count != 1) return null;
        int back = incompletePages[0];
        return reliablePaddlePages?.Contains(back) == true && !unlimited.Any(page => page.Number == back) &&
            composition.LinkedPermitBacks.TryGetValue(back, out var proof) ? (back, proof) : null;
    }

    private static bool UseVerifiedPermitBack(DrosoDocument document, IReadOnlyList<DrosoField> paddleFields,
        int back, DrosoDocumentComposition.PermitBack proof)
    {
        // The complete front still supplies the required fields for validation.
        int index = document.Fields.FindIndex(field => field.Campo == DrosoFieldVerification.Number);
        if (index < 0) return false;
        var field = document.Fields[index];
        string number = proof.Number;
        string backEvidence = proof.CheckedAgainstFront
            ? "Numero stampato letto da entrambi i modelli, con cifre di controllo del retro coerenti."
            : "Numero stampato sul fronte confermato dalla zona ottica del retro e dalle cifre di controllo.";
        string declared = DrosoFieldVerification.Canonical(DrosoFieldVerification.Number, document.Declaration?.Number ?? "");
        if (number != declared)
        {
            // A changed number still requires both OCR engines to read it on the printed front.
            int front = back == 1 ? 2 : 1;
            bool confirmed = field.Esito == DrosoFieldOutcome.DaRettificare && field.ValoreArchivio == number &&
                MatchingPages(field).Contains(front) && paddleFields.Any(other => other.Campo == field.Campo &&
                    other.Esito == DrosoFieldOutcome.DaRettificare && other.ValoreArchivio == number &&
                    MatchingPages(other).Contains(front));
            if (confirmed)
                document.Fields[index] = field with { Evidenza = field.Evidenza + " · " + backEvidence };
            return confirmed;
        }
        if (field.Esito == DrosoFieldOutcome.Coincide)
        {
            document.Fields[index] = field with { Evidenza = field.Evidenza + " · " + backEvidence };
            return true;
        }
        if (field.Esito != DrosoFieldOutcome.NonVerificabile || field.Readings.Count != 0) return false;
        document.Fields[index] = field with
        {
            Letto = number, Pagina = back, Esito = DrosoFieldOutcome.Coincide,
            Evidenza = backEvidence
        };
        return true;
    }

    private static IEnumerable<int> MatchingPages(DrosoField field) =>
        field.Readings.Where(reading => SameValue(field.Campo, field.Letto, reading.Value)).Select(reading => reading.Page);

    internal static IEnumerable<string> ConflictingFields(IReadOnlyList<DrosoField> first, IReadOnlyList<DrosoField> second)
    {
        foreach (var field in first.Where(field => field.Pagina > 0 && !string.IsNullOrWhiteSpace(field.Letto)))
        {
            if (second.Any(other => other.Campo == field.Campo && other.Pagina > 0 &&
                !string.IsNullOrWhiteSpace(other.Letto) && ReadingsConflict(field, other)))
                yield return field.Campo;
        }
    }

    private static bool ReadingsConflict(DrosoField first, DrosoField second)
    {
        static IEnumerable<DrosoFieldReading> Values(DrosoField field) => field.Readings.Count == 0
            ? new[] { new DrosoFieldReading(field.Pagina, field.Letto, false) }
            : field.Readings;
        foreach (var left in Values(first))
        foreach (var right in Values(second))
        {
            string a = DrosoFieldVerification.Canonical(first.Campo, left.Value);
            string b = DrosoFieldVerification.Canonical(first.Campo, right.Value);
            if (a.Length > 0 && b.Length > 0)
            {
                if (a != b) return true;
                continue;
            }
            // A checked MRZ provides month/day and two digits of the year.
            // It can contradict a full date, but cannot supply its century.
            if (left.CheckedOpticalDate && right.CheckedOpticalDate && left.Value != right.Value) return true;
            if (left.CheckedOpticalDate && b.Length == 10 && left.Value != ShortDate(b)) return true;
            if (right.CheckedOpticalDate && a.Length == 10 && right.Value != ShortDate(a)) return true;
        }
        return false;
    }

    private static string ShortDate(string date) => date[2..4] + date[5..7] + date[8..10];

    private static bool SameValue(string field, string first, string second)
    {
        string left = DrosoFieldVerification.Canonical(field, first);
        string right = DrosoFieldVerification.Canonical(field, second);
        return left.Length > 0 && right.Length > 0 ? left == right :
            string.Equals(first.Trim(), second.Trim(), StringComparison.OrdinalIgnoreCase);
    }
}

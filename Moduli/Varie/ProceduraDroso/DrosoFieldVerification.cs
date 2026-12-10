using System.Globalization;
using System.Text.RegularExpressions;

namespace ProcedureNet7;

public sealed class DrosoDeclaration
{
    public int VersionId { get; set; }
    public int VersionsAtDate { get; set; }
    public string? CategoryCode { get; set; }
    public string? PermitType { get; set; }
    public string? PermitReason { get; set; }
    public string? Number { get; set; }
    public string? Issuer { get; set; }
    public string? Issued { get; set; }
    public string? Expiry { get; set; }
    public string? Requested { get; set; }
    public string? Appointment { get; set; }
    public string? PostalNumber { get; set; }
    public string? PostalCode { get; set; }
    public string? Passport { get; set; }
    public string? FirstName { get; set; }
    public string? Surname { get; set; }
    public string? Birth { get; set; }
    public string? ReceiptException { get; set; }
}

public enum DrosoFieldOutcome { NonVerificabile, Coincide, Discordante, NonApplicabile, DaRettificare }

public sealed record DrosoField(string Campo, string Dichiarato, string Letto, int Pagina, string Evidenza,
    DrosoFieldOutcome Esito)
{
    [System.ComponentModel.Browsable(false)]
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? ValoreArchivio { get; init; }
    internal IReadOnlyList<DrosoFieldReading> Readings { get; init; } = Array.Empty<DrosoFieldReading>();
}

internal sealed record DrosoFieldReading(int Page, string Value, bool CheckedOpticalDate);
internal sealed record DrosoPage(int Number, string Text, bool FromOcr = false, DrosoPaddlePage? Layout = null,
    DateTime? VerifiedPrintedPassportExpiry = null, string? VerifiedReceiptGivenName = null);

internal static class DrosoFieldVerification
{
    private sealed record Reading(string Field, string Value, int Page, string Evidence);
    private sealed record PassportHolderEvidence(int Page, string GivenName, string Surname, string Number, DateTime Birth);
    private static DrosoFieldReading[] Observations(IEnumerable<Reading> source) => source
        .Where(item => !string.IsNullOrWhiteSpace(item.Value))
        .Select(item => new DrosoFieldReading(item.Page, item.Value,
            item.Field is Birth or Expiry && item.Evidence.StartsWith("Zona ottica", StringComparison.Ordinal) &&
            item.Value.Length == 6 && item.Value.All(char.IsAsciiDigit)))
        .Distinct().ToArray();
    internal const string Surname = "Cognome", Name = "Nome", Birth = "Data di nascita", Fiscal = "Codice fiscale",
        Number = "Numero documento", Expiry = "Scadenza", Issued = "Data rilascio", Issuer = "Ente di rilascio",
        Reason = "Motivo del permesso", Permit = "Tipo permesso", Request = "Data richiesta",
        Appointment = "Data appuntamento", Postal = "Numero assicurata", Code = "Codice username", Passport = "Passaporto di riferimento";
    internal static bool IsOptionalField(string category, string field) =>
        category == "PASSAPORTO" && field is Number or Issuer or Issued ||
        category == "RICEVUTA" && field is Appointment or Postal or Code;

    private static readonly Dictionary<string, string> Headers = new(StringComparer.Ordinal)
    {
        ["COGNOME"] = Surname, ["SURNAME"] = Surname, ["NOM"] = Surname, ["NOME"] = Name, ["GIVEN NAMES"] = Name,
        ["PRÉNOMS"] = Name, ["GIVEN NAME"] = Name, ["NOMI"] = Name,
        ["DATA DI NASCITA"] = Birth, ["DATA NASCITA"] = Birth, ["DATE OF BIRTH"] = Birth, ["DATE DE NAISSANCE"] = Birth,
        ["CODICE FISCALE"] = Fiscal, ["COD. FISCALE"] = Fiscal, ["TAX CODE"] = Fiscal, ["FISCAL CODE"] = Fiscal,
        ["NUMERO DOCUMENTO"] = Number, ["NUMERO DEL DOCUMENTO"] = Number, ["DOCUMENT NO"] = Number,
        ["NUMERO PASSAPORTO"] = Number, ["PASSPORT NO"] = Number, ["PASSPORT NUMBER"] = Number,
        ["NUMERO PERMESSO"] = Number, ["PERMIT NO"] = Number, ["DOCUMENT NUMBER"] = Number, ["N. DOCUMENTO"] = Number,
        ["PASSAPORTO N"] = Number, ["PASSEPORT N°"] = Number,
        ["DATA DI SCADENZA"] = Expiry, ["DATA SCADENZA"] = Expiry, ["SCADENZA"] = Expiry, ["DATE OF EXPIRY"] = Expiry,
        ["VALID UNTIL"] = Expiry, ["VALIDO FINO AL"] = Expiry, ["DATE D'EXPIRATION"] = Expiry,
        ["SCADENZA DOCUMENTO"] = Expiry, ["CARD EXPIRY"] = Expiry,
        ["DATA DI RILASCIO"] = Issued, ["DATA RILASCIO"] = Issued, ["DATE OF ISSUE"] = Issued, ["DATE DE DÉLIVRANCE"] = Issued,
        ["ENTE DI RILASCIO"] = Issuer, ["ENTE RILASCIO"] = Issuer, ["AUTORITÀ"] = Issuer,
        ["AUTHORITY"] = Issuer, ["ISSUING AUTHORITY"] = Issuer, ["AUTORITÉ"] = Issuer,
        ["TIPO DI PERMESSO"] = Permit, ["TIPO PERMESSO"] = Permit, ["TYPE OF PERMIT"] = Permit,
        ["MOTIVO DEL PERMESSO"] = Reason, ["MOTIVO DEL SOGGIORNO"] = Reason, ["MOTIVO"] = Reason, ["MOTIVAZIONE"] = Reason,
        ["DATA RICHIESTA"] = Request, ["DATA DI RICHIESTA"] = Request, ["DATA RICHIESTA RILASCIO/RINNOVO"] = Request,
        ["DATA APPUNTAMENTO"] = Appointment, ["DATA DI APPUNTAMENTO"] = Appointment, ["DATA DI CONVOCAZIONE"] = Appointment,
        ["NUMERO ASSICURATA"] = Postal, ["NUMERO DELL'ASSICURATA"] = Postal, ["N. ASSICURATA"] = Postal, ["ASSICURATA N"] = Postal,
        ["CODICE ASSICURATA"] = Postal, ["CODICE DELL'ASSICURATA"] = Postal, ["CODICE USERNAME"] = Code,
        ["PASSAPORTO DI RIFERIMENTO"] = Passport, ["NUMERO PASSAPORTO DI RIFERIMENTO"] = Passport,
        ["NUM. PASSAPORTO"] = Passport, ["NR. PASSAPORTO"] = Passport
    };
    private static readonly string[] OrderedHeaders = Headers.Keys.OrderByDescending(x => x.Length).ToArray();
    private static readonly Regex FiscalPattern = new(@"\b[A-Z]{6}[0-9LMNPQRSTUV]{2}[A-EHLMPRST][0-9LMNPQRSTUV]{2}[A-Z][0-9LMNPQRSTUV]{3}[A-Z]\b",
        RegexOptions.CultureInvariant);
    private static readonly string[] DateFormats = { "yyyy-MM-dd", "dd/MM/yyyy", "d/M/yyyy", "dd.MM.yyyy", "dd-MM-yyyy",
        "dd MM yyyy", "dd MMM yyyy", "dd MMMM yyyy" };
    private static string Clean(string value) => string.Join(" ", value.Trim().ToUpperInvariant().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    private static bool IsPostalRequestLabel(string line) =>
        line.Contains("RICHIESTA DI RILASCIO/RINNOVO", StringComparison.Ordinal) ||
        Regex.IsMatch(line, @"^RICHIESTA DI [A-Z]{3,15}\s*/\s*RINNOVO\s*/\s*CONVERSIONE(?:\s*/|\b)");
    internal const string PassportExpiryField = "Scadenza del passaporto";

    internal static DateTime? ReadDate(string value)
    {
        string text = Clean(value);
        foreach (var culture in new[] { CultureInfo.InvariantCulture, CultureInfo.GetCultureInfo("it-IT") })
            if (DateTime.TryParseExact(text, DateFormats, culture, DateTimeStyles.None, out var date)) return date.Date;
        return null;
    }

    internal static string Canonical(string field, string value)
    {
        string text = Clean(value);
        if (field == Postal && Regex.IsMatch(text, @"^[0-9]{11}-[0-9]$")) return text.Remove(11, 1);
        if (field is Expiry or Birth or Issued or Request or Appointment or PassportExpiryField)
            return ReadDate(text)?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? "";
        if (field == Fiscal && !Regex.IsMatch(text, @"^[A-Z]{6}[0-9LMNPQRSTUV]{2}[A-EHLMPRST][0-9LMNPQRSTUV]{2}[A-Z][0-9LMNPQRSTUV]{3}[A-Z]$")) return "";
        if (field == Reason && text is "STUDENTE" or "STUDIO" or "MOTIVI DI STUDIO") return "MOTIVI DI STUDIO";
        if (field == Reason && text is "SOGGIORNANTE DI LUNGO PERIODO - UE" or "SOGGIORNANTE DI LUNGO PERIODO-UE" or
            "UE PER SOGGIORNANTI DI LUNGO PERIODO" or "PERMESSO DI SOGGIORNO UE PER SOGGIORNANTI DI LUNGO PERIODO")
            return "PERMESSO DI SOGGIORNO UE PER SOGGIORNANTI DI LUNGO PERIODO";
        if (field is Number or Passport or Postal or Code &&
            (!Regex.IsMatch(text, @"^[A-Z0-9]+(?:[-/][A-Z0-9]+)*$") || !text.Any(char.IsAsciiDigit))) return "";
        if (field == Permit) return text switch
        {
            "CON SCADENZA" or "TEMPORANEO" or "TEMPO DETERMINATO" or "PERMESSO DI SOGGIORNO TEMPORANEO" => "01",
            "ILLIMITATA" or "ILLIMITATO" or "TEMPO INDETERMINATO" or "PERMESSO DI SOGGIORNO ILLIMITATO" => "02",
            "LUNGA PERMANENZA UE" or "SOGGIORNANTE DI LUNGO PERIODO - UE" or "SOGGIORNANTE DI LUNGO PERIODO-UE" or "UE PER SOGGIORNANTI DI LUNGO PERIODO"
                or "PERMESSO DI SOGGIORNO UE PER SOGGIORNANTI DI LUNGO PERIODO" => "03",
            _ => ""
        };
        return text;
    }

    // Used only to flag an uncertain transcription. Never write a substituted glyph.
    private static string ComparableGlyphs(string value) =>
        value.Replace('O', '0').Replace('I', '1').Replace('L', '1').Replace('Z', '2')
            .Replace('S', '5').Replace('G', '6').Replace('B', '8');

    internal static bool ContainsMixedDocuments(IReadOnlyList<DrosoPage> pages) => DetectDocumentTypes(pages).Count > 1;

    internal static HashSet<string> DetectDocumentTypes(IReadOnlyList<DrosoPage> pages)
    {
        bool passport = false, receipt = false, permit = false;
        foreach (var page in pages)
        {
            var lines = page.Text.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries)
                .Select(Clean).Where(line => line.Length > 0).ToArray();
            receipt |= HasPostalReceiptLayout(lines);
            bool passportLabels = lines.Any(line => Regex.IsMatch(line, @"\bPASSPORT\s+(?:NO|NUMBER)\b")) &&
                lines.Any(line => Regex.IsMatch(line, @"\b(?:NAME|NAMES|SURNAME)\b")) &&
                lines.Any(line => Regex.IsMatch(line, @"\bBIRTH\b")) &&
                lines.Any(line => Regex.IsMatch(line, @"\bEXPIR")) &&
                lines.Any(line => Regex.IsMatch(line, @"\bNATIONALITY\b")) &&
                !lines.Any(line => Regex.IsMatch(line, @"\bVISA\b"));
            for (int i = 0; i < lines.Length; i++)
            {
                if (i + 1 < lines.Length && ReadPassportZone(lines[i], lines[i + 1], page.Number, new()))
                    passport = true;
                // A shortened name row can identify the document type even
                // when it carries too little text to establish the holder.
                if (i + 1 < lines.Length && Regex.IsMatch(lines[i], @"^P[A-Z<][A-Z]{3}[A-Z<]{2,38}<<[A-Z<]{2,}$") &&
                    PassportNumericRowIsVerified(lines[i + 1]))
                    passport = true;
                if (passportLabels && i + 1 < lines.Length &&
                    Regex.IsMatch(lines[i], @"^P[A-Z<][A-Z]{3}[A-Z<]{10,43}$") &&
                    Regex.IsMatch(lines[i + 1], @"^[A-Z0-9<]{44}$") &&
                    CheckDigit(lines[i + 1][21..27], lines[i + 1][27]) &&
                    CheckDigit(lines[i + 1][..10] + lines[i + 1][13..20] + lines[i + 1][21..43], lines[i + 1][43]))
                    passport = true;
                // With a truncated last MRZ character, retain independent checks for document,
                // birth and expiry. Labels and the P-type first line distinguish a passport from a visa.
                if (passportLabels && i + 1 < lines.Length &&
                    Regex.IsMatch(lines[i], @"^P[A-Z<][A-Z]{3}[A-Z<]{10,43}$") &&
                    Regex.IsMatch(lines[i + 1], @"^[A-Z0-9<]{28,44}$") &&
                    Regex.IsMatch(lines[i + 1][10..13], @"^[A-Z<]{3}$") &&
                    Regex.IsMatch(lines[i + 1][13..19].Replace('O', '0'), @"^[0-9]{6}$") &&
                    Regex.IsMatch(lines[i + 1][21..27].Replace('O', '0'), @"^[0-9]{6}$") &&
                    CheckDigit(lines[i + 1][..9], lines[i + 1][9]) &&
                    CheckDigit(lines[i + 1][13..19].Replace('O', '0'), lines[i + 1][19] == 'O' ? '0' : lines[i + 1][19]) &&
                    CheckDigit(lines[i + 1][21..27].Replace('O', '0'), lines[i + 1][27] == 'O' ? '0' : lines[i + 1][27]))
                    passport = true;
                if (lines[i].Contains("ACCETTAZIONE ASSICURATA", StringComparison.Ordinal) &&
                    (lines.Any(line => line.Contains("RICHIESTA DI RILASCIO/RINNOVO", StringComparison.Ordinal)) ||
                     lines.Any(line => line.Contains("SCADENZA RICEVUTA", StringComparison.Ordinal)) &&
                     lines.Any(line => line.Contains("RICEVUTA", StringComparison.Ordinal)) &&
                     lines.Any(line => Regex.IsMatch(line, @"\bNUM\.?\s*PASSAPORTO\b"))))
                    receipt = true;
                if (lines[i] == "PERMESSO DI SOGGIORNO" && i + 1 < lines.Length &&
                    Regex.IsMatch(lines[i + 1], @"^[A-Z] ?[0-9]{8}$"))
                    permit = true;
            }
        }
        var types = new HashSet<string>(StringComparer.Ordinal);
        if (passport) types.Add("PASSAPORTO");
        if (receipt) types.Add("RICEVUTA");
        if (permit) types.Add("PERMESSO_SOGGIORNO");
        return types;
    }

    internal static bool HasPostalReceiptLayout(string text) => HasPostalReceiptLayout(text
        .Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries)
        .Select(Clean).Where(line => line.Length > 0).ToArray());

    private static bool HasPostalReceiptLayout(string[] lines) => lines.Contains("RICEVUTA") &&
        lines.Any(line => Regex.IsMatch(line, @"^SCADENZA(?: RICEVUTA)?(?:$|[: .])")) &&
        lines.Zip(lines.Skip(1)).Any(pair => pair.Second == "PASSWORD" && Regex.IsMatch(pair.First, @"^[0-9]{11}-?[0-9]$")) &&
        lines.Any(line => SplitField(line, receipt: true).Key == Passport);

    internal static List<DrosoField> Compare(DrosoDocument document, IReadOnlyList<DrosoPage> pages,
        IReadOnlyList<string>? permitReasons = null, IReadOnlyList<DrosoPage>? passportOpticalPages = null)
    {
        var result = new List<DrosoField>();
        var expected = document.Declaration;
        if (expected == null || expected.VersionId <= 0 || expected.VersionsAtDate != 1 ||
            DrosoSession.Category(expected.CategoryCode?.Trim() ?? "") != document.DeclaredLabel)
        {
            result.Add(new("Dichiarazione", "", "", 0, "Specifiche assenti, non univoche o non coerenti con la categoria.", DrosoFieldOutcome.NonVerificabile));
            return result;
        }
        bool receipt = document.DeclaredLabel == "RICEVUTA";
        bool passport = document.DeclaredLabel == "PASSAPORTO";
        result.Add(new("Categoria", document.CategoriaCaricata, document.CategoriaProposta, 0,
            $"Classificazione visiva · {document.Confidence:P1}", document.ClassificationMatches ? DrosoFieldOutcome.Coincide :
            document.Predicted != document.DeclaredLabel ? DrosoFieldOutcome.Discordante : DrosoFieldOutcome.NonVerificabile));
        if (!receipt && !passport && document.DeclaredLabel != "PERMESSO_SOGGIORNO")
        {
            result.Add(new("Categoria", document.DeclaredLabel, "", 0, "Categoria non gestita.", DrosoFieldOutcome.NonVerificabile));
            return result;
        }
        var readings = new List<Reading>();
        var appointmentBlocks = new List<Reading>();
        var passportHolders = new List<PassportHolderEvidence>();
        if (passport && passportOpticalPages != null)
            foreach (var page in pages)
                if (AddPassportMultilingualSections(page, passportOpticalPages, readings) is { } holder)
                    passportHolders.Add(holder);
        foreach (var page in pages)
        {
            var lines = page.Text.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries)
                .Select(Clean).Where(x => x.Length > 0).ToArray();
            string? printedPermitNumber = !receipt && !passport ? DrosoDocumentComposition.ResidenceFrontNumber(page.Text) : null;
            if (printedPermitNumber != null)
                readings.Add(new(Number, printedPermitNumber, page.Number, "Numero stampato sul fronte del permesso."));
            var layoutValues = !receipt && page.Layout is { } layout
                ? layout.Number == page.Number
                    ? DrosoPaddleLayout.Associate(layout, lines, Clean, line => SplitField(line, receipt))
                    : new Dictionary<int, string>()
                : null;
            bool postalReceipt = receipt && lines.Any(l => Regex.IsMatch(l, @"\bASSICURATA\b"));
            var sender = !postalReceipt ? null : page.Layout is { } senderLayout
                ? (senderLayout.Number == page.Number ? DrosoPostalSenderLayout.FromPage(senderLayout)?.Sender : null)
                : DrosoPostalSenderLayout.FromTranscript(page.Text);
            if (sender?.Surname is { } senderSurname)
                readings.Add(new(Surname, senderSurname, page.Number, "Cognome nella riga sopra l'etichetta del mittente."));
            if (sender != null && (page.VerifiedReceiptGivenName ?? sender.GivenName) is { } senderName)
                readings.Add(new(Name, senderName, page.Number, page.VerifiedReceiptGivenName == null
                    ? "Nome nella riga sopra l'etichetta del mittente." : "Nome del mittente confermato dalla lettura del riquadro."));
            if (postalReceipt && page.Layout is { } postalLayout && postalLayout.Number == page.Number &&
                DrosoPostalStampLayout.Read(postalLayout, lines, Clean, IsPostalRequestLabel) is DateTime layoutDate)
                readings.Add(new(Request, layoutDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), page.Number,
                    "Timbro postale della richiesta verificato mediante posizione delle righe."));
            for (int i = 0; i < lines.Length; i++)
            {
                string line = lines[i];
                if (receipt && line == "APPUNTAMENTO PER")
                {
                    bool office = false;
                    for (int j = i + 1; j < Math.Min(lines.Length, i + 7); j++)
                    {
                        string next = lines[j];
                        if (Regex.IsMatch(next, @"\b(?:SCADENZA|RICHIESTA|CONVOCAZIONE|APPUNTAMENTO)\b")) break;
                        if (next.StartsWith("UFFICIO :", StringComparison.Ordinal) || next.StartsWith("UFFICIO:", StringComparison.Ordinal)) { office = true; continue; }
                        if (next.StartsWith("COMUNE :", StringComparison.Ordinal) || next.StartsWith("COMUNE:", StringComparison.Ordinal) ||
                            next.StartsWith("INDIRIZZO :", StringComparison.Ordinal) || next.StartsWith("INDIRIZZO:", StringComparison.Ordinal)) continue;
                        var appointment = Regex.Match(next, @"^DATA E (?:ORA|0RA)\s*:\s*(?<date>\d{2}/\d{2}/\d{4})\s+(?<time>\d{2}:\d{2})$");
                        if (office && appointment.Success && DateTime.TryParseExact(appointment.Groups["date"].Value + " " +
                                appointment.Groups["time"].Value, "dd/MM/yyyy HH:mm", CultureInfo.InvariantCulture,
                                DateTimeStyles.None, out var date))
                            appointmentBlocks.Add(new(Appointment, date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                                page.Number, "Data e ora nel blocco appuntamento · " + next));
                        break;
                    }
                }
                // Some OCR tables merge operation number, timestamp and tariff into one cell.
                // Require the postal request and tariff nearby; an arbitrary date is not a request date.
                if (postalReceipt && page.Layout == null && line.Contains("OPERAZ", StringComparison.Ordinal) &&
                    !line.Contains("APPUNTAMENTO", StringComparison.Ordinal) && !line.Contains("CONVOCAZIONE", StringComparison.Ordinal))
                {
                    int start = Math.Max(0, i - 8);
                    var context = lines.Skip(start).Take(Math.Min(lines.Length - start, i - start + 3)).ToArray();
                    int requestIndex = Array.FindLastIndex(context, i - start, i - start + 1, IsPostalRequestLabel);
                    var match = Regex.Match(line, @"\bOPERAZ\.?\s*\d{1,6}\s*(?<date>\d{2}/\d{2}/\d{4})\s+\d{2}:\d{2}");
                    if (match.Success && requestIndex >= 0 &&
                        context.Any(l => l.Contains("TARIFFA", StringComparison.Ordinal)) &&
                        !context.Any(l => l.Contains("APPUNTAMENTO", StringComparison.Ordinal) || l.Contains("CONVOCAZIONE", StringComparison.Ordinal)) &&
                        !context.Skip(requestIndex).Take(i - start - requestIndex + 2).Any(l => l.Contains("SCADENZA", StringComparison.Ordinal)) &&
                        ReadDate(match.Groups["date"].Value) is DateTime postalDate)
                        readings.Add(new(Request, postalDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), page.Number, "Timbro postale della richiesta · " + line));
                }
                // Table reading order differs: the tariff may precede or follow the stamp.
                if (postalReceipt && page.Layout == null)
                {
                    // Paddle can place the date and the time of one postal stamp on
                    // two adjacent lines. Do not join arbitrary text or pages.
                    bool splitStamp = Regex.IsMatch(line, @"^\d{2}/\d{2}/\d{4}$") &&
                        i + 1 < lines.Length && Regex.IsMatch(lines[i + 1], @"^\d{2}:\d{2}$");
                    string stampLine = splitStamp ? line + " " + lines[i + 1] : line;
                    foreach (Match candidate in Regex.Matches(stampLine, @"(?<!\d)\d{2}/\d{2}/\d{4}\s+\d{2}:\d{2}(?!\d)"))
                    {
                        if (!DateTime.TryParseExact(candidate.Value, "dd/MM/yyyy HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var stamp)) continue;
                        int start = Math.Max(0, i - 10);
                        int requestLine = -1;
                        for (int j = start; j < i; j++)
                            if (IsPostalRequestLabel(lines[j])) requestLine = j;
                        if (requestLine >= 0)
                        {
                            var stampContext = lines.Skip(requestLine).Take(Math.Min(lines.Length - requestLine,
                                i - requestLine + (splitStamp ? 4 : 2))).ToArray();
                            bool operation = stampContext.Any(l => l.Contains("OPERAZ", StringComparison.Ordinal) || Regex.IsMatch(l, @"\bOP\.\s*\d"));
                            bool postalStamp = stampContext.Any(l => Regex.IsMatch(l, @"\bFRAZ\.?\s*\d")) &&
                                stampContext.Any(l => Regex.IsMatch(l, @"\bSEZ\.?\s*\d")) &&
                                stampContext.Any(l => Regex.IsMatch(l, @"\bCAUSALE\s*:\s*AVO\b"));
                            if ((operation || postalStamp) &&
                                stampContext.Any(l => l.Contains("TARIFFA", StringComparison.Ordinal)) &&
                                !stampContext.Any(l => l.Contains("APPUNTAMENTO", StringComparison.Ordinal) ||
                                    l.Contains("CONVOCAZIONE", StringComparison.Ordinal) || l.Contains("SCADENZA", StringComparison.Ordinal)))
                                readings.Add(new(Request, stamp.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), page.Number, "Timbro postale della richiesta · " + stampLine));
                        }
                    }
                }
                if (passport && Regex.IsMatch(line, @"^P[A-Z<][A-Z]{3}[A-Z<]*<"))
                {
                    if (i + 1 < lines.Length && line.Length <= 44 && lines[i + 1].Length == 44)
                    {
                        if (!ReadPassportZone(line, lines[i + 1], page.Number, readings))
                            result.Add(new("Zona ottica passaporto", "", "", page.Number, "Dati della zona ottica incoerenti.", DrosoFieldOutcome.NonVerificabile));
                        i++;
                    }
                    continue;
                }
                if (!receipt && !passport)
                {
                    if (Regex.IsMatch(line, @"^COGNOMI NOMI\s*/\s*S[U\u00D9\uFFFD]RNAMES FORENAMES$") && i + 2 < lines.Length &&
                        lines.Skip(i + 1).Take(2).All(v => Regex.IsMatch(v, @"^[\p{L}][\p{L} '\-]*$") && SplitField(v, false).Key == null))
                    {
                        readings.Add(new(Surname, lines[i+1], page.Number, line + " · " + lines[i+1]));
                        string name = lines[i + 2];
                        bool joined = TryJoinPermitGivenName(page, pages, lines, i, out string joinedName);
                        if (joined) name = joinedName;
                        readings.Add(new(Name, name, page.Number, line + " · " + name));
                        i += joined ? 3 : 2;
                        continue;
                    }
                    if (line == "PERMESSO DI SOGGIORNO" && i + 1 < lines.Length && Regex.IsMatch(lines[i+1], @"^[A-Z] ?[0-9]{8}$") &&
                        lines[i + 1].Replace(" ", "") != printedPermitNumber)
                        readings.Add(new(Number, lines[i+1].Replace(" ", ""), page.Number, line + " · " + lines[i+1]));
                    if (i > 0 && lines[i-1] == "ANNOTAZIONI / REMARKS" && FiscalPattern.Match(line) is { Success: true } cfNote && cfNote.Value == line)
                        readings.Add(new(Fiscal, line, page.Number, "Annotazioni · " + line));
                    if (Canonical(Permit, line).Length > 0)
                    {
                        readings.Add(new(Permit, line, page.Number, line));
                        if (Canonical(Permit, line) == "03") readings.Add(new(Reason, line, page.Number, line));
                    }
                    if (i + 1 < lines.Length && Canonical(Permit, line + " " + lines[i + 1]).Length > 0)
                    {
                        string combined = line + " " + lines[i + 1];
                        readings.Add(new(Permit, combined, page.Number, line + " · " + lines[i + 1]));
                        if (Canonical(Permit, combined) == "03") readings.Add(new(Reason, combined, page.Number, line + " · " + lines[i + 1]));
                    }
                    foreach (Match cf in FiscalPattern.Matches(line))
                        if (cf.Value != document.CodiceFiscale.Trim().ToUpperInvariant())
                            result.Add(new(Fiscal, document.CodiceFiscale, cf.Value, page.Number, line, DrosoFieldOutcome.Discordante));
                    if (line.StartsWith("P<", StringComparison.Ordinal))
                    {
                        result.Add(new("Zona ottica passaporto", "", "", page.Number, "Zona ottica di un passaporto sul permesso.", DrosoFieldOutcome.NonVerificabile));
                        continue;
                    }
                    string cardLine = Regex.Replace(line, @"\s+", "");
                    if (cardLine.Length >= 15 && cardLine[0] is 'I' or 'A' or 'C' && cardLine.Contains("<<") &&
                        Regex.IsMatch(cardLine, @"^[IAC][A-Z<][A-Z]{3}[A-Z0-9<]+$"))
                    {
                        if (i + 2 >= lines.Length || !ReadCardZone(cardLine, lines[i + 1], lines[i + 2], page.Number, readings))
                            result.Add(new("Zona ottica carta", "", "", page.Number, "Blocco incompatibile, incompleto o cifre di controllo errate.", DrosoFieldOutcome.NonVerificabile));
                        else i += 2;
                        continue;
                    }
                }
                var (key, value) = SplitField(line, receipt);
                if (key == null) continue;
                if (receipt && key is not (Request or Passport or Appointment or Postal or Code or Name or Surname)) continue;
                if (sender != null && (key is Name or Surname)) continue;
                if (passport && key is not (Surname or Name or Expiry or Number or Issued or Issuer)) continue;
                if (value.Length == 0)
                {
                    if (layoutValues != null)
                    {
                        if (layoutValues.TryGetValue(i, out string? spatialValue)) value = spatialValue;
                    }
                    else if (i + 1 < lines.Length)
                    {
                        var next = SplitField(lines[i + 1], receipt);
                        if (line.EndsWith('/') && next.Key == key) continue;
                        bool addressHeading = receipt && (key is Name or Surname) &&
                            Regex.IsMatch(lines[i + 1], @"^(?:VIA(?:\s*/\s*PIAZZA)?|VIALE|PIAZZA|CORSO|LARGO|STRADA|INDIRIZZO|C\.?\s*A\.?\s*P\.?|COMUNE|PROV\.?|N\.?\s*CIV\.?)$");
                        if (next.Key == null && !addressHeading) value = lines[i + 1];
                    }
                }
                if (key == Permit && value.Length > 0 && Canonical(Permit, value).Length == 0)
                {
                    int continuation = i + 1 < lines.Length && lines[i + 1] == value ? i + 2 : i + 1;
                    if (continuation < lines.Length && Canonical(Permit, value + " " + lines[continuation]).Length > 0)
                        value += " " + lines[continuation];
                }
                if (key == Permit && value is "STUDENTE" or "STUDIO" or "MOTIVI DI STUDIO") key = Reason;
                if (document.DeclaredLabel == "PERMESSO_SOGGIORNO" && key == Expiry && value is "ILLIMITATA" or "ILLIMITATO")
                    key = Permit;
                readings.Add(new(key, value, page.Number, value.Length == 0 ? line : $"{key} · {value}"));
            }
        }
        if (passport)
            foreach (var page in pages.Where(page => page.VerifiedPrintedPassportExpiry.HasValue))
                readings.Add(new(Expiry, page.VerifiedPrintedPassportExpiry!.Value.Date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                    page.Number, "Riquadro della scadenza con riscontro della zona ottica."));

        // Front and back can supply the printed century if they carry the same document number.
        foreach (var item in readings.Where(x => x.Field is Birth or Expiry && x.Evidence.StartsWith("Zona ottica") && x.Value.Length == 6).ToArray())
        {
            var identifiers = readings.Where(x => x.Field == Number && x.Page == item.Page && x.Value.Length > 0)
                .Select(x => x.Value).ToHashSet(StringComparer.Ordinal);
            var linkedPages = readings.Where(x => x.Field == Number && identifiers.Contains(x.Value)).Select(x => x.Page).ToHashSet();
            var printedDates = readings.Where(x => (x.Page == item.Page || linkedPages.Contains(x.Page)) && x.Field == item.Field && x != item)
                .Select(x => Canonical(x.Field, x.Value)).Where(x => x.Length == 10).Distinct().ToArray();
            if (printedDates.Length == 0 && (item.Field is Birth or Expiry) && Regex.IsMatch(item.Value, @"^[0-9]{6}$") &&
                Canonical(Number, expected.Number ?? "") is string declaredNumber && declaredNumber.Length > 0 &&
                Canonical(Fiscal, document.CodiceFiscale) is string studentFiscal && studentFiscal.Length > 0 &&
                readings.Any(r => r.Field == Number && r.Page == item.Page && r.Evidence.StartsWith("Zona ottica", StringComparison.Ordinal) &&
                    Canonical(Number, r.Value) == declaredNumber))
            {
                // Link the century only through the student's printed CF and the
                // independently checked MRZ document number; never guess a century.
                var fiscalPages = readings.Where(r => r.Field == Fiscal && Canonical(Fiscal, r.Value) == studentFiscal)
                    .Select(r => r.Page).ToHashSet();
                printedDates = readings.Where(r => r.Field == item.Field && fiscalPages.Contains(r.Page) && r != item)
                    .Select(r => Canonical(item.Field, r.Value)).Where(value => value.Length == 10 &&
                        value.Substring(2, 2) + value.Substring(5, 2) + value.Substring(8, 2) == item.Value).Distinct().ToArray();
            }
            if (printedDates.Length != 1) continue;
            string value = printedDates[0][..2] + item.Value[..2] + "-" + item.Value[2..4] + "-" + item.Value[4..];
            readings[readings.IndexOf(item)] = item with { Value = value };
        }

        void Check(string field, string? value, bool required = true, bool editable = true,
            IReadOnlyList<Reading>? source = null)
        {
            bool optionalDocumentField = !required && IsOptionalField(document.DeclaredLabel, field);
            var found = (source ?? readings).Where(x => x.Field == field).ToList();
            if (!required) found.RemoveAll(x => x.Value.Length == 0);
            void Add(DrosoField item) => result.Add(item with { Readings = Observations(found) });
            if (!required && found.Count == 0)
            {
                Add(new(field, value?.Trim() ?? "", "", 0, "", DrosoFieldOutcome.NonApplicabile));
                return;
            }
            string wanted = field == Permit ? value?.Trim() ?? "" : Canonical(field, value ?? "");
            var distinct = found.GroupBy(x => Canonical(field, x.Value)).ToList();
            if (distinct.Count == 1 && distinct[0].Key.Length != 0)
            {
                var first = found[0];
                string read = distinct[0].Key;
                bool additionalGivenNames = passport && field == Name && wanted.Length > 0 &&
                    read.StartsWith(wanted + " ", StringComparison.Ordinal) && passportHolders.Any(holder =>
                        found.All(item => item.Page == holder.Page) && Canonical(Name, holder.GivenName) == read &&
                        Canonical(Surname, holder.Surname) == Canonical(Surname, expected.Surname ?? "") &&
                        Canonical(Number, holder.Number) == Canonical(Number, expected.Number ?? "") &&
                        ReadDate(expected.Birth ?? "") == holder.Birth);
                bool match = read == wanted || additionalGivenNames;
                if (!match && field is Number or Passport or Postal or Code &&
                    ComparableGlyphs(read) == ComparableGlyphs(wanted) &&
                    found.All(r => pages.Any(p => p.Number == r.Page && p.FromOcr)))
                {
                    Add(new(field, value!.Trim(), first.Value, first.Page,
                        first.Evidence + " · Caratteri OCR ambigui rispetto al dichiarato. Nessuna rettifica automatica.",
                        optionalDocumentField ? DrosoFieldOutcome.NonApplicabile : DrosoFieldOutcome.NonVerificabile));
                    return;
                }
                string? replacement = null;
                if (editable && !match)
                {
                    if (field == Reason)
                    {
                        var matches = permitReasons?.Where(r => Canonical(Reason, r) == read).ToArray();
                        if (matches is { Length: 1 }) replacement = matches[0];
                    }
                    else replacement = read;
                }
                string evidence = field == Reason && !match && replacement == null
                    ? first.Evidence + " · Motivo senza corrispondenza univoca nel catalogo." : first.Evidence;
                if (additionalGivenNames) evidence += " · Numero e nascita concordano; il passaporto riporta ulteriori nomi propri.";
                Add(new(field, value?.Trim() ?? "", first.Value, first.Page, evidence,
                    match ? DrosoFieldOutcome.Coincide : replacement != null ? DrosoFieldOutcome.DaRettificare :
                    wanted.Length == 0 || editable ? DrosoFieldOutcome.NonVerificabile : DrosoFieldOutcome.Discordante)
                    { ValoreArchivio = replacement });
                return;
            }
            bool mixedScripts = passport && (field is Name or Surname) && distinct.Count > 1 &&
                found.Any(reading => Regex.IsMatch(reading.Value, @"[\u0600-\u06FF\u0750-\u077F\u08A0-\u08FF]")) &&
                found.Any(reading => Regex.IsMatch(reading.Value, @"[A-Z]"));
            Add(new(field, value?.Trim() ?? "", string.Join(" / ", found.Select(x => x.Value).Distinct().Take(4)),
                found.FirstOrDefault()?.Page ?? 0, distinct.Count > 1 ? (mixedScripts
                ? "Scritture diverse: traslitterazione non verificata; " : "Valori diversi: ") +
                string.Join(", ", found.Select(x => $"pag. {x.Page} {x.Value}").Distinct().Take(4)) :
                "Dato assente, incompleto o non interpretabile sul documento.",
                optionalDocumentField ? DrosoFieldOutcome.NonApplicabile : DrosoFieldOutcome.NonVerificabile));
        }
        if (passport)
        {
            Check(Name, expected.FirstName, editable: false);
            Check(Surname, expected.Surname, editable: false);
            var expiries = readings.Where(x => x.Field == Expiry).ToArray();
            var dates = expiries.Select(x => ReadDate(x.Value)).Distinct().ToArray();
            DateTime? expiry = dates.Length == 1 ? dates[0] : null;
            var outcome = expiry.HasValue ? DrosoFieldOutcome.Coincide : DrosoFieldOutcome.NonVerificabile;
            string evidence = expiry.HasValue ? expiries[0].Evidence : "Scadenza assente, ambigua o illeggibile.";
            result.Add(new(PassportExpiryField, "Data leggibile e univoca",
                expiry.HasValue ? expiry.Value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) :
                    string.Join(" / ", expiries.Select(x => x.Value).Distinct().Take(4)),
                expiries.FirstOrDefault()?.Page ?? 0, evidence, outcome) { Readings = Observations(expiries) });
            if (readings.Any(r => r.Field is Name or Surname) && !PassportFieldsLinked(readings))
                result.Add(new("Collegamento pagine", "", "", 0, "Nome, cognome e scadenza provengono da pagine senza un numero di passaporto comune.", DrosoFieldOutcome.NonVerificabile));
            Check(Expiry, expected.Expiry);
            foreach (var (field, declared) in new[] { (Number, expected.Number), (Issuer, expected.Issuer), (Issued, expected.Issued) })
                if (readings.Any(r => r.Field == field)) Check(field, declared, false);
            return result;
        }
        if (receipt)
        {
            Check(Request, expected.Requested);
            Check(Passport, expected.Passport);
            var request = result.Single(f => f.Campo == Request);
            var reference = result.Single(f => f.Campo == Passport);
            bool passportCorrection = reference.Esito == DrosoFieldOutcome.DaRettificare;
            var passportPages = readings.Where(r => r.Field == Passport && Canonical(Passport, r.Value) == Canonical(Passport, reference.Letto))
                .Select(r => r.Page).ToHashSet();
            var identity = readings.Where(r => passportPages.Contains(r.Page) && (r.Field is Name or Surname) &&
                Regex.IsMatch(r.Value, @"^[\p{L}][\p{L}\p{M} '\-]{1,79}$")).ToArray();
            if (passportCorrection)
            {
                Check(Name, expected.FirstName, editable: false, source: identity);
                Check(Surname, expected.Surname, editable: false, source: identity);
            }
            else if (reference.Esito == DrosoFieldOutcome.Coincide &&
                !string.IsNullOrWhiteSpace(expected.FirstName) && !string.IsNullOrWhiteSpace(expected.Surname))
            {
                foreach (int page in passportPages)
                {
                    var names = identity.Where(r => r.Page == page && r.Field == Name)
                        .Select(r => Canonical(Name, r.Value)).Distinct(StringComparer.Ordinal).ToArray();
                    var surnames = identity.Where(r => r.Page == page && r.Field == Surname)
                        .Select(r => Canonical(Surname, r.Value)).Distinct(StringComparer.Ordinal).ToArray();
                    if (names.Length != 1 || surnames.Length != 1 || names[0].Length == 0 || surnames[0].Length == 0) continue;
                    if (names[0] != Canonical(Name, expected.FirstName) || surnames[0] != Canonical(Surname, expected.Surname))
                        result.Add(new("Titolare ricevuta", "", "", page,
                            "Nome e cognome leggibili sulla pagina del passaporto sono discordanti.", DrosoFieldOutcome.Discordante));
                }
            }
            if (passportCorrection && result.Any(f => f.Campo == Name && f.Esito == DrosoFieldOutcome.Coincide) &&
                result.Any(f => f.Campo == Surname && f.Esito == DrosoFieldOutcome.Coincide) &&
                !passportPages.Any(page => identity.Any(r => r.Page == page && r.Field == Name &&
                        Canonical(Name, r.Value) == Canonical(Name, expected.FirstName ?? "")) &&
                    identity.Any(r => r.Page == page && r.Field == Surname &&
                        Canonical(Surname, r.Value) == Canonical(Surname, expected.Surname ?? ""))))
                result.Add(new("Collegamento titolare ricevuta", "", "", 0,
                    "Nome e cognome non sono verificati sulla pagina del passaporto di riferimento.", DrosoFieldOutcome.NonVerificabile));

            var receiptCodes = pages.GroupBy(page => page.Number).ToDictionary(group => group.Key,
                group => ReadReceiptCode(group.Select(page => page.Text)));
            bool SameReceipt(int first, int second)
            {
                var a = receiptCodes[first];
                var b = receiptCodes[second];
                return a.Code != null && a.Code == b.Code && (a.Explicit || b.Explicit);
            }
            var linkedAppointments = new List<Reading>();
            if (request.Esito is DrosoFieldOutcome.Coincide or DrosoFieldOutcome.DaRettificare &&
                reference.Esito is DrosoFieldOutcome.Coincide or DrosoFieldOutcome.DaRettificare)
            {
                var requestPages = readings.Where(r => r.Field == Request && Canonical(Request, r.Value) == Canonical(Request, request.Letto))
                    .Select(r => r.Page).ToHashSet();
                bool linked = requestPages.Overlaps(passportPages) || requestPages.Any(requestPage =>
                    passportPages.Any(passportPage => SameReceipt(requestPage, passportPage)));
                if (!linked)
                    result.Add(new("Collegamento pagine ricevuta", "", "", 0,
                        "Data e passaporto non sono sulla stessa pagina né collegati da un numero assicurata univoco.",
                        DrosoFieldOutcome.NonVerificabile));
            }
            if (request.Esito is DrosoFieldOutcome.Coincide or DrosoFieldOutcome.DaRettificare &&
                reference.Esito is DrosoFieldOutcome.Coincide or DrosoFieldOutcome.DaRettificare)
            {
                var appointmentRequestPages = readings.Where(item => item.Field == Request &&
                        Canonical(Request, item.Value) == Canonical(Request, request.Letto))
                    .Select(item => item.Page).ToHashSet();
                var anchorPages = appointmentRequestPages.Intersect(passportPages).ToHashSet();
                foreach (int requestPage in appointmentRequestPages)
                foreach (int passportPage in passportPages)
                {
                    if (SameReceipt(requestPage, passportPage))
                    {
                        anchorPages.Add(requestPage);
                        anchorPages.Add(passportPage);
                    }
                }
                foreach (var appointment in readings.Where(item => item.Field == Appointment).Concat(appointmentBlocks))
                {
                    bool linked = anchorPages.Contains(appointment.Page) || anchorPages.Any(anchor => SameReceipt(appointment.Page, anchor));
                    if (linked) linkedAppointments.Add(appointment);
                }
            }
            Check(Appointment, expected.Appointment, false, source: linkedAppointments);
            Check(Postal, expected.PostalNumber, false);
            Check(Code, expected.PostalCode, false);
            return result;
        }

        bool fiscalPresent = readings.Any(x => x.Field == Fiscal);
        Check(Fiscal, document.CodiceFiscale, fiscalPresent, false);
        Check(Surname, expected.Surname, !fiscalPresent, false);
        Check(Name, expected.FirstName, !fiscalPresent, false);
        Check(Birth, expected.Birth, !fiscalPresent, false);
        Check(Number, expected.Number); Check(Reason, expected.PermitReason);
        var reasons = readings.Where(reading => reading.Field == Reason).ToArray();
        if (reasons.Length > 0 && reasons.All(reading => Canonical(Reason, reading.Value) == "MOTIVI DI STUDIO"))
            readings.Add(new(Permit, "CON SCADENZA", reasons[0].Page,
                "Tipo con scadenza dalla dicitura documentale per studio · " + reasons[0].Value));
        Check(Permit, expected.PermitType);
        var type = result.Single(f => f.Campo == Permit);
        string? effectiveType = type.ValoreArchivio ?? expected.PermitType?.Trim();
        if (effectiveType is "02" or "03") Check(Expiry, expected.Expiry, required: false);
        else if (effectiveType == "01" || readings.Any(r => r.Field == Expiry)) Check(Expiry, expected.Expiry);
        else result.Add(new(Expiry, "", "", 0, "Non richiesta per il tipo dichiarato.", DrosoFieldOutcome.NonApplicabile));
        bool MatchesHolder(IEnumerable<Reading> group)
        {
            bool Matches(string field, string? value) => !string.IsNullOrWhiteSpace(value) &&
                group.Any(r => r.Field == field && r.Value == Clean(value));
            return Matches(Fiscal, document.CodiceFiscale) || Matches(Surname, expected.Surname) && Matches(Name, expected.FirstName) &&
                group.Any(r => r.Field == Birth && ReadDate(r.Value) is DateTime birth && birth == ReadDate(expected.Birth ?? ""));
        }
        var holderPages = readings.GroupBy(r => r.Page).Where(MatchesHolder).Select(g => g.Key).ToHashSet();
        var numberField = result.Single(f => f.Campo == Number);
        var linkedNumbers = readings.Where(r => r.Field == Number && (numberField.Esito == DrosoFieldOutcome.Coincide ||
            numberField.Esito == DrosoFieldOutcome.DaRettificare && holderPages.Contains(r.Page))).Select(r => r.Value).ToHashSet();
        foreach (var page in pages)
        {
            bool linked = holderPages.Contains(page.Number) || readings.Any(r =>
                r.Page == page.Number && r.Field == Number && linkedNumbers.Contains(r.Value));
            if (!linked)
                result.Add(new("Collegamento pagina", "", "", page.Number, "Pagina senza identificativo verificato del titolare o del documento.", DrosoFieldOutcome.NonVerificabile));
        }
        return result;
    }

    // At least one page must explicitly identify the number as an insured mailing.
    // A formatted barcode near PASSWORD only corroborates that same number.
    internal static (string? Code, bool Explicit) ReadReceiptCode(IEnumerable<string> transcriptions)
    {
        var codes = new HashSet<string>(StringComparer.Ordinal);
        bool explicitCode = false;
        foreach (string text in transcriptions)
        {
            var lines = text.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries)
                .Select(Clean).Where(line => line.Length > 0).ToArray();
            for (int i = 0; i < lines.Length; i++)
            {
                var (field, value) = SplitField(lines[i], receipt: true);
                if (field == Postal)
                {
                    if (value.Length == 0 && i + 1 < lines.Length) value = lines[i + 1];
                    string code = Canonical(Postal, value);
                    if (!Regex.IsMatch(code, @"^[0-9]{12}$")) return (null, false);
                    codes.Add(code);
                    explicitCode = true;
                }
                else if (i + 1 < lines.Length && lines[i + 1] == "PASSWORD" &&
                    Regex.IsMatch(lines[i], @"^[0-9]{11}-[0-9]$"))
                    codes.Add(Canonical(Postal, lines[i]));
            }
        }
        return codes.Count == 1 ? (codes.Single(), explicitCode) : (null, false);
    }

    private static bool PassportFieldsLinked(List<Reading> readings)
    {
        var pages = readings.Select(r => r.Page).Distinct().ToArray();
        if (pages.Length == 1) return true;
        return readings.Where(r => r.Field == Number && Canonical(Number, r.Value).Length > 0).GroupBy(r => r.Value)
            .Any(g => pages.All(p => g.Any(r => r.Page == p)));
    }

    private static bool ReadPassportZone(string upper, string lower, int page, List<Reading> readings)
    {
        // An OCR may omit only the trailing fillers of the name row.
        if (upper.Length < 44 && upper.EndsWith('<')) upper = upper.PadRight(44, '<');
        if (!Regex.IsMatch(upper, @"^P[A-Z<][A-Z]{3}[A-Z<]{39}$") || !PassportNumericRowIsVerified(lower)) return false;
        var names = upper[5..].TrimEnd('<').Split("<<", 2);
        if (names.Length != 2 || names.Any(string.IsNullOrEmpty)) return false;
        void Add(string field, string value) => readings.Add(new(field, value, page, "Zona ottica · " + value));
        Add(Surname, names[0].Replace('<', ' ')); Add(Name, names[1].Replace('<', ' '));
        Add(Number, lower[..9].TrimEnd('<')); Add(Expiry, lower[21..27]);
        return true;
    }

    // The short date is evidence only after every passport MRZ check digit has passed.
    internal static string? ReadVerifiedPassportExpirySuffix(string text)
    {
        var lines = text.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries)
            .Select(Clean).Where(line => line.Length > 0).ToArray();
        var dates = new HashSet<(string Document, string Expiry)>();
        for (int i = 0; i + 1 < lines.Length; i++)
        {
            if (!lines[i].StartsWith('P') || lines[i + 1].Length != 44) continue;
            var found = new List<Reading>();
            if (!ReadPassportZone(lines[i], lines[i + 1], 0, found)) continue;
            dates.Add((found.Single(item => item.Field == Number).Value, found.Single(item => item.Field == Expiry).Value));
        }
        return dates.Count == 1 ? dates.Single().Expiry : null;
    }

    // Read a four-digit-year date only from a specific printed passport-expiry caption.
    internal static DateTime? ReadPrintedPassportExpiry(string text)
    {
        var lines = text.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries)
            .Select(Clean).Where(line => line.Length > 0).ToArray();
        var dates = new HashSet<DateTime>();
        bool invalid = false;
        for (int i = 0; i < lines.Length; i++)
        {
            string line = lines[i];
            int separator = line.LastIndexOf(" / ", StringComparison.Ordinal);
            if (separator > 0)
            {
                string prefix = line[..separator];
                if (!Regex.IsMatch(prefix, @"^[\p{L}\p{M} .'\-]{2,80}$") ||
                    Regex.IsMatch(prefix, @"\b(?:ISSUE|ISSUANCE|RILASCIO|ENTRY|ENTRATA)\b")) continue;
                line = line[(separator + 3)..];
            }
            var caption = Regex.Match(line, @"^(?:DATE OF EXPIRY|DATE OF EXPIRATION|EXPIRY DATE|EXPIRATION DATE|DATE D'EXPIRATION|VALID UNTIL|(?:DATA DI |DATA )?SCADENZA(?: DEL PASSAPORTO| DOCUMENTO)?)(?:\s*[:.]\s*|\s+|$)(?<date>.*)$");
            if (!caption.Success) continue;
            string value = caption.Groups["date"].Value.Trim();
            if (value.Length == 0 && i + 1 < lines.Length) value = lines[i + 1];
            if (ReadDate(value) is DateTime date) dates.Add(date.Date);
            else invalid = true;
        }
        return !invalid && dates.Count == 1 ? dates.Single() : null;
    }

    private static bool PassportNumericRowIsVerified(string row) =>
        Regex.IsMatch(row, @"^[A-Z0-9<]{44}$") && Regex.IsMatch(row[10..13], @"^[A-Z<]{3}$") &&
        row[13..19].All(char.IsAsciiDigit) && row[21..27].All(char.IsAsciiDigit) &&
        CheckDigit(row[..9], row[9]) && CheckDigit(row[13..19], row[19]) && CheckDigit(row[21..27], row[27]) &&
        CheckDigit(row[..10] + row[13..20] + row[21..43], row[43]);

    private static (string? Key, string Value) SplitField(string line, bool receipt)
    {
        // A bilingual caption can precede a value on the same line or on the following line.
        line = Regex.Replace(line, @"^\d{1,2}[.)]\s+", "");
        // Some receipt scans turn the final O of this printed caption into G.
        // Correct only the caption, never the number on the following line.
        if (receipt && line == "NUM. PASSAPORTG.") line = "NUM. PASSAPORTO.";
        if (receipt)
        {
            // Some scans join the end of a printed date directly to the passport caption.
            // Extract only the explicitly labelled number; do not infer a request date from this line.
            var joined = Regex.Match(line, @"^[\p{L}\p{M} .:/-]{0,80}(?<date>\d{2}/\d{2}/\d{4})NUM\.\s*PASSAPORTO:\s*(?<number>[A-Z0-9]{6,12})$");
            if (joined.Success && !line[..joined.Groups["date"].Index].Contains("RICHIESTA", StringComparison.Ordinal) &&
                ReadDate(joined.Groups["date"].Value) != null &&
                joined.Groups["number"].Value.Any(char.IsAsciiDigit))
                return (Passport, joined.Groups["number"].Value);
        }
        string? field = null;
        while (line.Length > 0)
        {
            string? header = OrderedHeaders.FirstOrDefault(h => line.StartsWith(h, StringComparison.Ordinal) &&
                (line.Length == h.Length || line[h.Length] is ' ' or ':' or '.' or '/'));
            if (header == null && field == null)
            {
                int separator = line.IndexOf(" / ", StringComparison.Ordinal);
                if (separator > 0 && Regex.IsMatch(line[..separator], @"^[\p{L} .'\-]{2,80}$") &&
                    !Regex.IsMatch(line[..separator], @"\b(?:FATHER|MOTHER|SPOUSE|GUARDIAN)\b"))
                {
                    string suffix = line[(separator + 3)..].TrimStart();
                    header = OrderedHeaders.FirstOrDefault(h => suffix.StartsWith(h, StringComparison.Ordinal) &&
                        (suffix.Length == h.Length || suffix[h.Length] is ' ' or ':' or '.' or '/'));
                    if (header != null) line = suffix;
                }
            }
            if (header == null) return (null, "");
            string key = receipt && header is "NUMERO PASSAPORTO" or "PASSAPORTO N" or "PASSPORT NO" or "PASSPORT NUMBER" or "PASSEPORT N°"
                ? Passport : Headers[header];
            if (field != null && key != field) return (null, "");
            field = key;
            string rest = line[header.Length..].TrimStart(' ', ':', '.');
            if (!rest.StartsWith('/'))
            {
                // Paddle can omit all separators in the English/Swahili/French captions.
                bool translatedCaption = field == Surname && rest == "JINA LA UKOO NOM" ||
                    field == Name && rest is "MAJINA ALIYOPEWA PRÉNOMS" or "MAJINA ALIYOPEWA PRENOMS";
                return (field, translatedCaption ? "" : rest);
            }
            line = rest[1..].TrimStart();
        }
        return (field, "");
    }

    // The section values come exclusively from this page's OCR. A verified TD3
    // on the same physical page corroborates them; it is not another reading of
    // the printed values and it never selects a value from the declaration.
    private static PassportHolderEvidence? AddPassportMultilingualSections(DrosoPage page,
        IReadOnlyList<DrosoPage> opticalPages, List<Reading> readings)
    {
        var candidates = new List<(List<Reading> Readings, string BirthSuffix)>();
        foreach (var opticalPage in opticalPages.Where(item => item.Number == page.Number))
        {
            var opticalLines = opticalPage.Text.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries)
                .Select(Clean).Where(line => line.Length > 0).ToArray();
            for (int i = 0; i + 1 < opticalLines.Length; i++)
            {
                if (!Regex.IsMatch(opticalLines[i], @"^P[A-Z<][A-Z]{3}[A-Z<]+<<[A-Z<]+$")) continue;
                var optical = new List<Reading>();
                string numericRow = opticalLines[i + 1];
                if (!ReadPassportZone(opticalLines[i], numericRow, page.Number, optical)) return null;
                candidates.Add((optical, numericRow[13..19]));
            }
        }
        if (candidates.Count != 1) return null;
        var (source, birthSuffix) = candidates[0];
        string? number = source.SingleOrDefault(item => item.Field == Number)?.Value;
        string? surname = source.SingleOrDefault(item => item.Field == Surname)?.Value;
        string? name = source.SingleOrDefault(item => item.Field == Name)?.Value;
        string? expiry = source.SingleOrDefault(item => item.Field == Expiry)?.Value;
        if (number == null || surname == null || name == null || expiry == null) return null;

        var lines = page.Text.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries)
            .Select(Clean).Where(line => line.Length > 0).ToArray();
        bool numberPrinted = false;
        bool Caption(string line) => Regex.IsMatch(line, @"^[\p{L}][\p{L} .'-]{2,45}\s*/");
        string? Section(string pattern, bool permitNumber, bool date)
        {
            var headings = Enumerable.Range(0, lines.Length).Where(i => Regex.IsMatch(lines[i], pattern)).ToArray();
            if (headings.Length != 1) return null;
            var values = new List<string>();
            for (int i = headings[0] + 1; i < lines.Length && !Caption(lines[i]); i++)
            {
                string value = lines[i];
                if (permitNumber && value == number) { numberPrinted = true; continue; }
                if (date ? ReadDate(value) != null : Regex.IsMatch(value, @"^[\p{L}][\p{L} '\-]*$")) values.Add(value);
                else return null;
            }
            return values.Count == 1 ? values[0] : null;
        }
        string? printedSurname = Section(@"^SURNAME\s*/", true, false);
        string? printedName = Section(@"^GIVEN\s+NAMES?\s*/", false, false);
        string? printedExpiry = Section(@"^DATE\s+OF\s+EXPIRY\s*/", false, true);
        if (printedSurname == null || printedName == null || printedExpiry == null ||
            Canonical(Surname, printedSurname) != Canonical(Surname, surname) ||
            Canonical(Name, printedName) != Canonical(Name, name) ||
            ReadDate(printedExpiry)?.ToString("yyMMdd", CultureInfo.InvariantCulture) != expiry) return null;
        readings.Add(new(Surname, printedSurname, page.Number, "Sezione cognome multilingue confermata dalla zona ottica."));
        readings.Add(new(Name, printedName, page.Number, "Sezione nome multilingue confermata dalla zona ottica."));
        readings.Add(new(Expiry, printedExpiry, page.Number, "Sezione scadenza multilingue confermata dalla zona ottica."));
        var birth = ReadDate(Section(@"^DATE\s+OF\s+BIRTH\s*/", false, true) ?? "");
        return numberPrinted && Canonical(Number, number).Length > 0 && birth is DateTime value &&
            value.ToString("yyMMdd", CultureInfo.InvariantCulture) == birthSuffix
            ? new PassportHolderEvidence(page.Number, printedName, printedSurname, number, value)
            : null;
    }

    private static bool TryJoinPermitGivenName(DrosoPage front, IReadOnlyList<DrosoPage> pages,
        string[] lines, int caption, out string name)
    {
        name = "";
        if (front.Layout is not { } layout || layout.Number != front.Number || caption + 3 >= lines.Length ||
            !Regex.IsMatch(lines[caption + 2], @"^[\p{L}][\p{L}'\-]*$") ||
            !Regex.IsMatch(lines[caption + 3], @"^[\p{L}][\p{L}'\-]*$")) return false;
        var source = layout.Lines.Where(item => item.Score >= .80 && Clean(item.Text).Length > 0).ToArray();
        if (source.Length != lines.Length || source.Where((item, index) => Clean(item.Text) != lines[index]).Any()) return false;
        var boxes = source.Select(item => DrosoPaddleLayout.Bounds(layout, item)).ToArray();
        if (boxes[caption] is not { } heading || boxes[caption + 1] is not { } surname ||
            boxes[caption + 2] is not { } first || boxes[caption + 3] is not { } second) return false;
        int verticalOverlap = Math.Min(first.Bottom, second.Bottom) - Math.Max(first.Top, second.Top);
        int horizontalOverlap = Math.Max(0, first.Right - second.Left);
        if (surname.CenterY <= heading.CenterY || first.CenterY <= surname.CenterY ||
            first.Left >= second.Left || verticalOverlap * 4 < Math.Min(first.Height, second.Height) * 3 ||
            horizontalOverlap * 4 > Math.Min(first.Width, second.Width) ||
            second.Left - first.Right > Math.Max(first.Height, second.Height) * 2 ||
            first.Left < heading.Left - heading.Height || second.Right > heading.Right + heading.Height ||
            Math.Abs(surname.Left - first.Left) > Math.Max(surname.Height, first.Height) * 2) return false;
        // A third plausible token at the same baseline makes the two-token reconstruction incomplete.
        if (Enumerable.Range(0, lines.Length).Any(index => index != caption + 2 && index != caption + 3 &&
            boxes[index] is { } other && Regex.IsMatch(lines[index], @"^[\p{L}][\p{L}'\-]*$") &&
            Math.Min(first.Bottom, other.Bottom) - Math.Max(first.Top, other.Top) >= Math.Min(first.Height, other.Height) * 3 / 4 &&
            other.Left >= first.Left && other.Left <= heading.Right + heading.Height)) return false;
        if (layout.Lines.Where(item => item.Score < .80).Select(item => DrosoPaddleLayout.Bounds(layout, item))
            .OfType<DrosoPaddleLayout.Box>().Any(other =>
                Math.Min(first.Bottom, other.Bottom) - Math.Max(first.Top, other.Top) >= Math.Min(first.Height, other.Height) * 3 / 4 &&
                other.Left >= first.Left && other.Left <= heading.Right + heading.Height)) return false;

        string? number = DrosoDocumentComposition.ResidenceFrontNumber(front.Text);
        if (number == null) return false;
        string combined = lines[caption + 2] + " " + lines[caption + 3];
        bool matched = false;
        foreach (var reverse in pages.Where(page => page.Number != front.Number))
        {
            var reverseLines = reverse.Text.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries)
                .Select(Clean).Where(line => line.Length > 0).ToArray();
            for (int i = 0; i + 2 < reverseLines.Length; i++)
            {
                if (!Regex.Replace(reverseLines[i], @"\s+", "").StartsWith("CRITA", StringComparison.Ordinal)) continue;
                var optical = new List<Reading>();
                if (!ReadCardZone(reverseLines[i], reverseLines[i + 1], reverseLines[i + 2], reverse.Number, optical)) return false;
                string? opticalNumber = optical.SingleOrDefault(item => item.Field == Number)?.Value;
                string? opticalSurname = optical.SingleOrDefault(item => item.Field == Surname)?.Value;
                string? opticalName = optical.SingleOrDefault(item => item.Field == Name)?.Value;
                if (opticalNumber != number || Clean(opticalSurname ?? "") != lines[caption + 1] ||
                    Clean(opticalName ?? "") != combined) return false;
                matched = true;
            }
        }
        if (!matched) return false;
        name = combined;
        return true;
    }

    // A CRITA residence-card MRZ contributes document-type evidence only after
    // all existing TD1 check digits pass. It never substitutes data characters.
    internal static string? VerifiedResidenceCardNumber(string text)
    {
        var lines = text.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries)
            .Select(Clean).Where(line => line.Length > 0).ToArray();
        var numbers = new HashSet<string>(StringComparer.Ordinal);
        for (int i = 0; i + 2 < lines.Length; i++)
        {
            string top = Regex.Replace(lines[i], @"\s+", "");
            if (!top.StartsWith("CRITA", StringComparison.Ordinal)) continue;
            var readings = new List<Reading>();
            if (!ReadCardZone(lines[i], lines[i + 1], lines[i + 2], 0, readings)) continue;
            var number = readings.SingleOrDefault(item => item.Field == Number)?.Value;
            if (number != null && Regex.IsMatch(number, @"^[A-Z][0-9]{8}$")) numbers.Add(number);
        }
        return numbers.Count == 1 ? numbers.Single() : null;
    }

    // Both readings of the printed front must have provided printedNumber.
    // Verify the link against the original control digits, without using this
    // interpretation to read fields from the back or change its transcript.
    internal static bool ResidenceBackChecksPrintedNumber(string text, string printedNumber)
    {
        if (!Regex.IsMatch(printedNumber, @"^[A-Z][0-9]{8}$")) return false;
        var lines = text.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries)
            .Select(Clean).Where(line => line.Length > 0).ToArray();
        int checkedRows = 0;
        for (int i = 0; i + 2 < lines.Length; i++)
        {
            string top = Regex.Replace(lines[i], @"\s+", "");
            if (top.Length is < 29 or > 30 || top[..5] is not ("CRITA" or "CR1TA") ||
                top[6..14] != printedNumber[1..]) continue;
            bool sameLetter = top[5] == printedNumber[0];
            bool ambiguousGlyph = (top[5], printedNumber[0]) is ('1', 'I') or ('0', 'O');
            if (!sameLetter && !ambiguousGlyph) continue;
            if (top[..5] == "CRITA" && sameLetter) continue;
            if (ReadCardZone("CRITA" + printedNumber + top[14..], lines[i + 1], lines[i + 2], 0, new()))
                checkedRows++;
        }
        return checkedRows == 1;
    }

    private static bool ReadCardZone(string top, string middle, string bottom, int page, List<Reading> readings)
    {
        // Spaces and excess/missing trailing fillers are formatting only. All document,
        // date and composite checks must still pass; no data glyph is substituted.
        top = Regex.Replace(top, @"\s+", "");
        middle = Regex.Replace(middle, @"\s+", "");
        if (Regex.IsMatch(top, @"^[IAC][A-Z<][A-Z]{3}[A-Z0-9<]{9}[0-9]<{14}$")) top += "<";
        if (Regex.IsMatch(middle, @"^[0-9]{7}[MF<][0-9]{7}[A-Z<]{3}<{10}[0-9]$")) middle = middle[..^1] + '<' + middle[^1];
        else if (Regex.IsMatch(middle, @"^[0-9]{7}[MF<][0-9]{7}[A-Z<]{3}<{12}[0-9]$")) middle = middle[..29] + middle[^1];
        if (bottom.Length == 29 && Regex.IsMatch(bottom, @"^[A-Z<]+<<[A-Z<]+<$")) bottom += "<";
        if (!new[] { top, middle, bottom }.All(s => Regex.IsMatch(s, @"^[A-Z0-9<]{30}$")) ||
            !CheckDigit(top[5..14], top[14]) || !CheckDigit(middle[..6], middle[6]) ||
            !CheckDigit(middle[8..14], middle[14]) || !CheckDigit(top[5..] + middle[..7] + middle[8..15] + middle[18..29], middle[29])) return false;
        var names = bottom.TrimEnd('<').Split("<<", 2);
        if (names.Length != 2) return false;
        void Add(string field, string value) => readings.Add(new(field, value, page, "Zona ottica · " + value));
        Add(Number, top[5..14].TrimEnd('<')); Add(Birth, middle[..6]); Add(Expiry, middle[8..14]);
        Add(Surname, names[0].Replace('<', ' ')); Add(Name, names[1].Replace('<', ' '));
        return true;
    }

    private static bool CheckDigit(string chars, char check)
    {
        int sum = 0;
        for (int i = 0; i < chars.Length; i++)
            sum += (chars[i] == '<' ? 0 : char.IsAsciiDigit(chars[i]) ? chars[i] - '0' : chars[i] - 'A' + 10) *
                ((i % 3) switch { 0 => 7, 1 => 3, _ => 1 });
        return check == '0' + sum % 10;
    }
}

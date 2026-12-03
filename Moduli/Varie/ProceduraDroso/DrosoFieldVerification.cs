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
}

internal sealed record DrosoPage(int Number, string Text, bool FromOcr = false);

internal static class DrosoFieldVerification
{
    private sealed record Reading(string Field, string Value, int Page, string Evidence);
    internal const string Surname = "Cognome", Name = "Nome", Birth = "Data di nascita", Fiscal = "Codice fiscale",
        Number = "Numero documento", Expiry = "Scadenza", Issued = "Data rilascio", Issuer = "Ente di rilascio",
        Reason = "Motivo del permesso", Permit = "Tipo permesso", Request = "Data richiesta",
        Appointment = "Data appuntamento", Postal = "Numero assicurata", Code = "Codice username", Passport = "Passaporto di riferimento";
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
    internal const string PassportExpiryField = "Scadenza del passaporto";

    internal static DateTime? ReadDate(string value)
    {
        string text = Clean(value);
        foreach (var culture in new[] { CultureInfo.InvariantCulture, CultureInfo.GetCultureInfo("it-IT") })
            if (DateTime.TryParseExact(text, DateFormats, culture, DateTimeStyles.None, out var date)) return date.Date;
        return null;
    }

    private static string Canonical(string field, string value)
    {
        string text = Clean(value);
        if (field == Postal && Regex.IsMatch(text, @"^[0-9]{11}-[0-9]$")) return text.Remove(11, 1);
        if (field is Expiry or Birth or Issued or Request or Appointment)
            return ReadDate(text)?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? "";
        if (field == Fiscal && !Regex.IsMatch(text, @"^[A-Z]{6}[0-9LMNPQRSTUV]{2}[A-EHLMPRST][0-9LMNPQRSTUV]{2}[A-Z][0-9LMNPQRSTUV]{3}[A-Z]$")) return "";
        if (field == Reason && text is "STUDENTE" or "STUDIO" or "MOTIVI DI STUDIO") return "MOTIVI DI STUDIO";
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

    internal static bool ContainsMixedDocuments(IReadOnlyList<DrosoPage> pages)
    {
        bool passport = false, receipt = false, permit = false;
        foreach (var page in pages)
        {
            var lines = page.Text.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries)
                .Select(Clean).Where(line => line.Length > 0).ToArray();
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
        return (passport ? 1 : 0) + (receipt ? 1 : 0) + (permit ? 1 : 0) > 1;
    }

    internal static List<DrosoField> Compare(DrosoDocument document, IReadOnlyList<DrosoPage> pages,
        IReadOnlyList<string>? permitReasons = null)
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
        foreach (var page in pages)
        {
            var lines = page.Text.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries)
                .Select(Clean).Where(x => x.Length > 0).ToArray();
            bool postalReceipt = receipt && lines.Any(l => Regex.IsMatch(l, @"\bASSICURATA\b"));
            for (int i = 0; i < lines.Length; i++)
            {
                string line = lines[i];
                // Some OCR tables merge operation number, timestamp and tariff into one cell.
                // Require the postal request and tariff nearby; an arbitrary date is not a request date.
                if (postalReceipt && line.Contains("OPERAZ", StringComparison.Ordinal) &&
                    !line.Contains("APPUNTAMENTO", StringComparison.Ordinal) && !line.Contains("CONVOCAZIONE", StringComparison.Ordinal))
                {
                    var context = lines.Skip(Math.Max(0, i - 8)).Take(Math.Min(9, i + 1)).ToArray();
                    var match = Regex.Match(line, @"\bOPERAZ\.?\s*\d{1,6}\s*(?<date>\d{2}/\d{2}/\d{4})\s+\d{2}:\d{2}");
                    if (match.Success && context.Any(l => l.Contains("RICHIESTA DI RILASCIO/RINNOVO", StringComparison.Ordinal)) &&
                        context.Any(l => l.Contains("TARIFFA", StringComparison.Ordinal)) &&
                        ReadDate(match.Groups["date"].Value) is DateTime postalDate)
                        readings.Add(new(Request, postalDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), page.Number, "Timbro postale della richiesta · " + line));
                }
                // The postal transaction stamp ends with its timestamp immediately above the tariff.
                if (postalReceipt && i >= 6 && i + 1 < lines.Length &&
                    lines[i-6].StartsWith("RICHIESTA DI RILASCIO/RINNOVO", StringComparison.Ordinal) &&
                    lines[i-5] == "TOTALE €" && lines[i+1].StartsWith("TARIFFA €", StringComparison.Ordinal) &&
                    DateTime.TryParseExact(line, "dd/MM/yyyy HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var stamp) &&
                    !lines.Skip(i-4).Take(4).Any(l => l.Contains("APPUNTAMENTO") || l.Contains("CONVOCAZIONE")))
                    readings.Add(new(Request, stamp.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), page.Number, "Timbro postale della richiesta · " + line));
                if (passport && Regex.IsMatch(line, @"^P[A-Z<][A-Z]{3}[A-Z<]*<"))
                {
                    if (i + 1 < lines.Length && line.Length == 44 && lines[i + 1].Length == 44)
                    {
                        if (!ReadPassportZone(line, lines[i + 1], page.Number, readings))
                            result.Add(new("Zona ottica passaporto", "", "", page.Number, "Dati della zona ottica incoerenti.", DrosoFieldOutcome.NonVerificabile));
                        i++;
                    }
                    continue;
                }
                if (!receipt && !passport)
                {
                    if (line == "COGNOMI NOMI / SURNAMES FORENAMES" && i + 2 < lines.Length &&
                        lines.Skip(i + 1).Take(2).All(v => Regex.IsMatch(v, @"^[\p{L}][\p{L} '\-]*$") && SplitField(v, false).Key == null))
                    {
                        readings.Add(new(Surname, lines[i+1], page.Number, line + " · " + lines[i+1]));
                        readings.Add(new(Name, lines[i+2], page.Number, line + " · " + lines[i+2]));
                        i += 2;
                        continue;
                    }
                    if (line == "PERMESSO DI SOGGIORNO" && i + 1 < lines.Length && Regex.IsMatch(lines[i+1], @"^[A-Z] ?[0-9]{8}$"))
                        readings.Add(new(Number, lines[i+1].Replace(" ", ""), page.Number, line + " · " + lines[i+1]));
                    if (i > 0 && lines[i-1] == "ANNOTAZIONI / REMARKS" && FiscalPattern.Match(line) is { Success: true } cfNote && cfNote.Value == line)
                        readings.Add(new(Fiscal, line, page.Number, "Annotazioni · " + line));
                    if (Canonical(Permit, line).Length > 0) readings.Add(new(Permit, line, page.Number, line));
                    if (i + 1 < lines.Length && Canonical(Permit, line + " " + lines[i + 1]).Length > 0)
                        readings.Add(new(Permit, line + " " + lines[i + 1], page.Number, line + " · " + lines[i + 1]));
                    foreach (Match cf in FiscalPattern.Matches(line))
                        if (cf.Value != document.CodiceFiscale.Trim().ToUpperInvariant())
                            result.Add(new(Fiscal, document.CodiceFiscale, cf.Value, page.Number, line, DrosoFieldOutcome.Discordante));
                    if (line.StartsWith("P<", StringComparison.Ordinal))
                    {
                        result.Add(new("Zona ottica passaporto", "", "", page.Number, "Zona ottica di un passaporto sul permesso.", DrosoFieldOutcome.NonVerificabile));
                        continue;
                    }
                    if (line.Length >= 15 && line[0] is 'I' or 'A' or 'C' && line.Contains("<<") && !line.Contains(' '))
                    {
                        if (i + 2 >= lines.Length || !ReadCardZone(line, lines[i + 1], lines[i + 2], page.Number, readings))
                            result.Add(new("Zona ottica carta", "", "", page.Number, "Blocco incompatibile, incompleto o cifre di controllo errate.", DrosoFieldOutcome.NonVerificabile));
                        else i += 2;
                        continue;
                    }
                }
                var (key, value) = SplitField(line, receipt);
                if (key == null) continue;
                if (receipt && key is not (Request or Passport or Appointment or Postal or Code)) continue;
                if (passport && key is not (Surname or Name or Expiry or Number or Issued or Issuer)) continue;
                if (value.Length == 0 && i + 1 < lines.Length)
                {
                    var next = SplitField(lines[i + 1], receipt);
                    if (line.EndsWith('/') && next.Key == key) continue;
                    if (next.Key == null) value = lines[i + 1];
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
        // Front and back can supply the printed century if they carry the same document number.
        foreach (var item in readings.Where(x => x.Field is Birth or Expiry && x.Evidence.StartsWith("Zona ottica") && x.Value.Length == 6).ToArray())
        {
            var identifiers = readings.Where(x => x.Field == Number && x.Page == item.Page && x.Value.Length > 0)
                .Select(x => x.Value).ToHashSet(StringComparer.Ordinal);
            var linkedPages = readings.Where(x => x.Field == Number && identifiers.Contains(x.Value)).Select(x => x.Page).ToHashSet();
            var printedDates = readings.Where(x => (x.Page == item.Page || linkedPages.Contains(x.Page)) && x.Field == item.Field && x != item)
                .Select(x => Canonical(x.Field, x.Value)).Where(x => x.Length == 10).Distinct().ToArray();
            if (printedDates.Length != 1) continue;
            string value = printedDates[0][..2] + item.Value[..2] + "-" + item.Value[2..4] + "-" + item.Value[4..];
            readings[readings.IndexOf(item)] = item with { Value = value };
        }

        void Check(string field, string? value, bool required = true, bool editable = true)
        {
            var found = readings.Where(x => x.Field == field).ToList();
            if (!required) found.RemoveAll(x => x.Value.Length == 0);
            if (!required && found.Count == 0)
            {
                result.Add(new(field, value?.Trim() ?? "", "", 0, "", DrosoFieldOutcome.NonApplicabile));
                return;
            }
            string wanted = field == Permit ? value?.Trim() ?? "" : Canonical(field, value ?? "");
            var distinct = found.GroupBy(x => Canonical(field, x.Value)).ToList();
            if (distinct.Count == 1 && distinct[0].Key.Length != 0)
            {
                var first = found[0];
                string read = distinct[0].Key;
                var match = read == wanted;
                if (!match && field is Number or Passport or Postal or Code &&
                    ComparableGlyphs(read) == ComparableGlyphs(wanted) &&
                    found.All(r => pages.Any(p => p.Number == r.Page && p.FromOcr)))
                {
                    result.Add(new(field, value!.Trim(), first.Value, first.Page,
                        first.Evidence + " · Caratteri OCR ambigui rispetto al dichiarato. Confrontare lo stampato.",
                        DrosoFieldOutcome.NonVerificabile));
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
                result.Add(new(field, value?.Trim() ?? "", first.Value, first.Page, evidence,
                    match ? DrosoFieldOutcome.Coincide : replacement != null ? DrosoFieldOutcome.DaRettificare :
                    wanted.Length == 0 || editable ? DrosoFieldOutcome.NonVerificabile : DrosoFieldOutcome.Discordante)
                    { ValoreArchivio = replacement });
                return;
            }
            result.Add(new(field, value?.Trim() ?? "", string.Join(" / ", found.Select(x => x.Value).Distinct().Take(4)),
                found.FirstOrDefault()?.Page ?? 0, distinct.Count > 1 ? "Valori diversi: " +
                string.Join(", ", found.Select(x => $"pag. {x.Page} {x.Value}").Distinct().Take(4)) :
                "Dato assente, incompleto o non interpretabile sul documento.",
                DrosoFieldOutcome.NonVerificabile));
        }
        if (passport)
        {
            Check(Name, expected.FirstName, editable: false);
            Check(Surname, expected.Surname, editable: false);
            var expiries = readings.Where(x => x.Field == Expiry).ToArray();
            var dates = expiries.Select(x => ReadDate(x.Value)).Distinct().ToArray();
            DateTime? expiry = dates.Length == 1 ? dates[0] : null;
            DateTime today = DateTime.Today;
            var outcome = !expiry.HasValue ? DrosoFieldOutcome.NonVerificabile :
                expiry.Value < today ? DrosoFieldOutcome.Discordante : DrosoFieldOutcome.Coincide;
            string evidence = outcome switch
            {
                DrosoFieldOutcome.Coincide => expiries[0].Evidence,
                DrosoFieldOutcome.Discordante => "Passaporto scaduto · " + expiries[0].Evidence,
                _ => "Scadenza assente, ambigua o illeggibile."
            };
            result.Add(new(PassportExpiryField, $"Valido al {today:dd/MM/yyyy}",
                expiry.HasValue ? expiry.Value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) :
                    string.Join(" / ", expiries.Select(x => x.Value).Distinct().Take(4)),
                expiries.FirstOrDefault()?.Page ?? 0, evidence, outcome));
            if (readings.Any(r => r.Field is Name or Surname) && !PassportFieldsLinked(readings))
                result.Add(new("Collegamento pagine", "", "", 0, "Nome, cognome e scadenza provengono da pagine senza un numero di passaporto comune.", DrosoFieldOutcome.NonVerificabile));
            Check(Expiry, expected.Expiry);
            foreach (var (field, declared) in new[] { (Number, expected.Number), (Issuer, expected.Issuer), (Issued, expected.Issued) })
                if (readings.Any(r => r.Field == field)) Check(field, declared, false);
            return result;
        }
        if (receipt)
        {
            if (!string.IsNullOrWhiteSpace(expected.ReceiptException))
                result.Add(new("Eccezione dichiarata", expected.ReceiptException, "", 0, "Verificare la motivazione della richiesta.", DrosoFieldOutcome.NonVerificabile));
            Check(Request, expected.Requested);
            Check(Passport, expected.Passport);
            Check(Appointment, expected.Appointment, false);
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
        Check(Permit, expected.PermitType);
        var type = result.Single(f => f.Campo == Permit);
        string? effectiveType = type.ValoreArchivio ?? expected.PermitType?.Trim();
        if (effectiveType == "01" || effectiveType is not ("02" or "03") && readings.Any(r => r.Field == Expiry)) Check(Expiry, expected.Expiry);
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

    private static bool PassportFieldsLinked(List<Reading> readings)
    {
        var pages = readings.Select(r => r.Page).Distinct().ToArray();
        if (pages.Length == 1) return true;
        return readings.Where(r => r.Field == Number && Canonical(Number, r.Value).Length > 0).GroupBy(r => r.Value)
            .Any(g => pages.All(p => g.Any(r => r.Page == p)));
    }

    private static bool ReadPassportZone(string upper, string lower, int page, List<Reading> readings)
    {
        if (!Regex.IsMatch(upper, @"^P[A-Z<][A-Z]{3}[A-Z<]{39}$") || !Regex.IsMatch(lower, @"^[A-Z0-9<]{44}$") ||
            !CheckDigit(lower[21..27], lower[27]) || !CheckDigit(lower[..10] + lower[13..20] + lower[21..43], lower[43])) return false;
        var names = upper[5..].TrimEnd('<').Split("<<", 2);
        if (names.Length != 2 || names.Any(string.IsNullOrEmpty)) return false;
        void Add(string field, string value) => readings.Add(new(field, value, page, "Zona ottica · " + value));
        Add(Surname, names[0].Replace('<', ' ')); Add(Name, names[1].Replace('<', ' '));
        Add(Number, lower[..9].TrimEnd('<')); Add(Expiry, lower[21..27]);
        return true;
    }

    private static (string? Key, string Value) SplitField(string line, bool receipt)
    {
        // A bilingual caption can precede a value on the same line or on the following line.
        line = Regex.Replace(line, @"^\d{1,2}[.)]\s+", "");
        string? field = null;
        while (line.Length > 0)
        {
            string? header = OrderedHeaders.FirstOrDefault(h => line.StartsWith(h, StringComparison.Ordinal) &&
                (line.Length == h.Length || line[h.Length] is ' ' or ':' or '.' or '/'));
            if (header == null) return (null, "");
            string key = receipt && header is "NUMERO PASSAPORTO" or "PASSAPORTO N" or "PASSPORT NO" or "PASSPORT NUMBER" or "PASSEPORT N°"
                ? Passport : Headers[header];
            if (field != null && key != field) return (null, "");
            field = key;
            string rest = line[header.Length..].TrimStart(' ', ':', '.');
            if (!rest.StartsWith('/')) return (field, rest);
            line = rest[1..].TrimStart();
        }
        return (field, "");
    }

    private static bool ReadCardZone(string top, string middle, string bottom, int page, List<Reading> readings)
    {
        // Only a missing trailing filler after the checked document number can be restored.
        if (Regex.IsMatch(top, @"^[IAC][A-Z<][A-Z]{3}[A-Z0-9<]{9}[0-9]<{14}$")) top += "<";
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

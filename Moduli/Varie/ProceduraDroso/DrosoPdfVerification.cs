using System.Security.Cryptography;
using iText.Kernel.Pdf;
using iText.Kernel.Pdf.Canvas.Parser;
using iText.Kernel.Pdf.Canvas.Parser.Data;
using iText.Kernel.Pdf.Canvas.Parser.Listener;

namespace ProcedureNet7;

internal static class DrosoPdfVerification
{
    internal static async Task AnalyzeAsync(DrosoSession session, IProgress<string> progress, CancellationToken token,
        IReadOnlyList<DrosoDocument>? subset = null, DrosoDebugTrace? trace = null)
    {
        Task<(string? Url, string Message)>? service = null;
        using var paddle = new DrosoPaddleOcr(token);
        var documents = (subset ?? session.Documents).Where(d => d.AppliedStatus.Length == 0).ToArray();
        try
        {
            for (int i = 0; i < documents.Length; i++)
            {
                token.ThrowIfCancellationRequested();
                var doc = documents[i];
                ResetVerification(doc);
                progress.Report($"Verifica {i + 1}/{documents.Length} · allegato {doc.IdAllegato}");
                trace?.WriteDocument(doc, "INIZIO VERIFICA");
                if (!doc.AnalysisCompleted || doc.PdfUnreadable || doc.Error.Length > 0 ||
                    doc.Declaration == null && trace == null)
                {
                    doc.VerificationNote = doc.Error.Length > 0 ? doc.Error : doc.Declaration == null
                        ? "Dichiarazione assente. Per i confronti occorre estrarre la pratica dal database."
                        : "Analisi del file non completata.";
                }
                else
                {
                    doc.StatusUpdateNote = "";
                    byte[]? bytes = null;
                    try { bytes = await File.ReadAllBytesAsync(doc.Path, token); }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                    {
                        doc.VerificationNote = "PDF della sessione non disponibile. Eseguire una nuova estrazione.";
                        trace?.Write($"ALLEGATO {doc.IdAllegato} · ERRORE PDF", ex.ToString());
                    }
                    if (bytes != null)
                    {
                        if (!Convert.ToHexString(SHA256.HashData(bytes)).Equals(doc.Sha256, StringComparison.OrdinalIgnoreCase))
                            doc.VerificationNote = "PDF modificato dopo la classificazione. Eseguire una nuova estrazione.";
                        else
                            await Task.Run(() => ReadAsync(doc, bytes, () => service ??= CheckDrosoOcrAsync(progress), null,
                                token, session.PermitReasons, trace, (number, image) => paddle.Read(number, image),
                                () => paddle.LastError + (paddle.Diagnostics.Length > 0 ? "\n" + paddle.Diagnostics : ""),
                                () => service = null, paddle.ReadOrientation), token);
                    }
                }
                trace?.WriteDocument(doc, "ESITO VERIFICA");
                session.Save();
            }
        }
        finally { session.Save(); }
    }

    private static async Task<(string? Url, string Message)> CheckDrosoOcrAsync(IProgress<string> progress)
    {
        var service = await DomicilioUnlimitedOcrRuntime.CheckAsync(progress).ConfigureAwait(false);
        if (service.Url == null) return service;
        var endpoint = DomicilioUnlimitedOcr.GetEndpoint(service.Url);
        if (endpoint != null && await DomicilioUnlimitedOcr.IsOfficialFilterEnabledAsync(endpoint).ConfigureAwait(false)) return service;
        return (null, "Il server Unlimited-OCR non conferma il filtro antiripetizione ufficiale. Riavviare il servizio con il filtro abilitato e riprovare.");
    }

    internal static async Task ReadAsync(DrosoDocument doc, byte[] bytes, Func<Task<(string? Url, string Message)>> endpoint,
        HttpClient? client, CancellationToken token, IReadOnlyList<string>? permitReasons = null, DrosoDebugTrace? trace = null,
        Func<int, byte[], DrosoPaddlePage?>? readPaddle = null, Func<string>? paddleError = null, Action? serviceFailed = null,
        Func<byte[], DrosoPageOrientation?>? readOrientation = null)
    {
        ResetVerification(doc);
        var unlimited = new List<DrosoPage>();
        var paddle = new List<DrosoPage>();
        var reliablePaddlePages = new HashSet<int>();
        var incomplete = new List<int>();
        try
        {
            using var input = new MemoryStream(bytes, false);
            using var pdf = new PdfDocument(new PdfReader(input));
            int count = pdf.GetNumberOfPages();
            if (count != doc.Pages || count is < 1 or > 20)
            {
                doc.VerificationNote = "Numero di pagine diverso dall'analisi visiva o non gestito.";
                return;
            }

            using var renderer = new DomicilioPdfOcr(bytes, count, null, null, null, token);
            (string? Url, string Message)? service = null;
            bool expiryRegionAvailable = doc.DeclaredLabel == "PASSAPORTO" && doc.ClassificationMatches;
            bool allowPermitOpticalTail = count == 1 && doc.DeclaredLabel == "PERMESSO_SOGGIORNO" && doc.ClassificationMatches;
            bool senderRegionAvailable = doc.DeclaredLabel == "RICEVUTA" && doc.ClassificationMatches;
            for (int number = 1; number <= count; number++)
            {
                token.ThrowIfCancellationRequested();
                var page = pdf.GetPage(number);
                string native = "";
                bool needsOcr = true;
                try
                {
                    var strategy = new PageText(page.GetCropBox());
                    native = PdfTextExtractor.GetTextFromPage(page, strategy);
                    needsOcr = strategy.RequiresRendering || string.IsNullOrWhiteSpace(native) || page.GetAnnotsSize() != 0 ||
                        page.GetResources().GetResource(PdfName.ExtGState) != null ||
                        pdf.GetCatalog().GetPdfObject().ContainsKey(PdfName.OCProperties);
                }
                catch (Exception ex) when (ex is not OperationCanceledException and not OutOfMemoryException)
                {
                    trace?.Write($"ALLEGATO {doc.IdAllegato} · PAGINA {number} · ERRORE TESTO PDF", ex.ToString());
                }
                trace?.Write($"ALLEGATO {doc.IdAllegato} · PAGINA {number} · TESTO PDF", native);
                if (!needsOcr)
                {
                    var text = new DrosoPage(number, native);
                    unlimited.Add(text);
                    paddle.Add(text);
                    continue;
                }

                service ??= await endpoint().WaitAsync(token);
                var read = DrosoPageOcr.Read(number, renderer.RenderPagePng, service.Value.Url ?? "", client,
                    (n, image) =>
                    {
                        if (readPaddle == null) return null;
                        trace?.Write($"ALLEGATO {doc.IdAllegato} · PAGINA {n} · PADDLE OCR · INIZIO", "");
                        try { return readPaddle(n, image); }
                        finally { trace?.Write($"ALLEGATO {doc.IdAllegato} · PAGINA {n} · PADDLE OCR · FINE", ""); }
                    },
                    paddleError, token, trace == null ? null : message => trace.Write($"ALLEGATO {doc.IdAllegato} · OCR", message),
                    readOrientation, expiryRegionAvailable, allowPermitOpticalTail, senderRegionAvailable);
                if (read.ExpiryRegionRead) expiryRegionAvailable = false;
                if (read.SenderRegionRead) senderRegionAvailable = false;
                if (service.Value.Url == null || DomicilioUnlimitedOcr.IsServiceFailure(read.Warning)) serviceFailed?.Invoke();
                trace?.Write($"ALLEGATO {doc.IdAllegato} · PAGINA {number} · TESTO OCR",
                    (read.Warning == null ? "" : "AVVISO: " + read.Warning + Environment.NewLine) + read.Text);
                if (read.Warning == null && !read.Truncated && !string.IsNullOrWhiteSpace(read.Text))
                    unlimited.Add(new(number, read.Text, true, VerifiedPrintedPassportExpiry: read.VerifiedPrintedPassportExpiry));
                else
                    incomplete.Add(number);
                if (read.Paddle is { } secondary && !string.IsNullOrWhiteSpace(secondary.Text))
                {
                    paddle.Add(new(number, secondary.Text, true, secondary, read.VerifiedPrintedPassportExpiry,
                        read.VerifiedReceiptGivenName));
                    if (secondary.PredominantlyUnrecognized)
                    {
                        trace?.Write($"ALLEGATO {doc.IdAllegato} · PAGINA {number} · OCR PARZIALE",
                            "PaddleOCR non ha riconosciuto in modo attendibile la maggior parte delle aree rilevate.");
                        if (!incomplete.Contains(number)) incomplete.Add(number);
                        if (doc.DeclaredLabel == "PERMESSO_SOGGIORNO" && DrosoPaddleLayout.HasOnlySmallUnrecognizedAreas(secondary) &&
                            DrosoFieldVerification.VerifiedResidenceCardNumber(secondary.Text) != null)
                        {
                            reliablePaddlePages.Add(number);
                            trace?.Write($"ALLEGATO {doc.IdAllegato} · PAGINA {number} · RISCONTRO ZONA OTTICA",
                                "Controlli TD1 validi. Le aree residue sono piccole rispetto alle righe riconosciute.");
                        }
                    }
                    else reliablePaddlePages.Add(number);
                }
                else if (!incomplete.Contains(number))
                    incomplete.Add(number);
            }
            token.ThrowIfCancellationRequested();
            DrosoDocumentCheck.Evaluate(doc, unlimited, paddle, incomplete, permitReasons, reliablePaddlePages);
            if (service is { Url: null } failed && !doc.MixedDocuments)
            {
                doc.RetryOcr = true;
                doc.VerificationNote = failed.Message;
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException and not OutOfMemoryException)
        {
            ResetVerification(doc);
            trace?.Write($"ALLEGATO {doc.IdAllegato} · ERRORE", ex.ToString());
            doc.VerificationNote = "PDF non verificabile: " + ex.Message;
        }
    }

    private static void ResetVerification(DrosoDocument doc)
    {
        doc.Fields = new();
        doc.VerificationNote = "";
        doc.RetryOcr = false;
        doc.MixedDocuments = false;
        doc.WrongCategory = false;
        doc.NonSubstituteSlip = false;
        doc.WrongCategoryWithUnreadablePages = false;
    }

    // A passport photograph, scanned body or hidden text layer requires reading the
    // rendered page. A digitally generated text-only document can be read with iText.
    private sealed class PageText : LocationTextExtractionStrategy
    {
        private readonly iText.Kernel.Geom.Rectangle crop;
        internal PageText(iText.Kernel.Geom.Rectangle crop) => this.crop = crop;
        public bool RequiresRendering { get; private set; }
        public override ICollection<EventType> GetSupportedEvents() => new[] { EventType.RENDER_TEXT, EventType.RENDER_IMAGE, EventType.RENDER_PATH };
        public override void EventOccurred(IEventData data, EventType type)
        {
            if (type is EventType.RENDER_IMAGE or EventType.RENDER_PATH)
                RequiresRendering = true;
            if (data is TextRenderInfo text)
            {
                var color = text.GetFillColor();
                if (text.GetTextRenderMode() != 0 || color is not (iText.Kernel.Colors.DeviceGray or iText.Kernel.Colors.DeviceRgb) ||
                    color.GetColorValue().Any(component => component > .25f) ||
                    !crop.Contains(text.GetAscentLine().GetBoundingRectangle()) || !crop.Contains(text.GetDescentLine().GetBoundingRectangle()))
                    RequiresRendering = true;
            }
            base.EventOccurred(data, type);
        }
    }
}

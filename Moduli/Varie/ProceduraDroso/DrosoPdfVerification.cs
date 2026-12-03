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
        var documents = (subset ?? session.Documents).Where(d => d.AppliedStatus.Length == 0).ToArray();
        try
        {
            for (int i = 0; i < documents.Length; i++)
            {
                token.ThrowIfCancellationRequested();
                var doc = documents[i];
                doc.Fields = new(); doc.VerificationNote = ""; doc.RetryOcr = false; doc.MixedDocuments = false;
                trace?.WriteDocument(doc, "INIZIO VERIFICA");
                if (!doc.AnalysisCompleted || doc.PdfUnreadable || doc.Error.Length > 0 || doc.Declaration == null && trace == null)
                {
                    doc.VerificationNote = doc.Error.Length > 0 ? doc.Error : doc.Declaration == null
                        ? "Dichiarazione assente. Per i confronti occorre estrarre la pratica dal database."
                        : "Analisi del file non completata.";
                    trace?.WriteDocument(doc, "VERIFICA NON ESEGUITA");
                    continue;
                }
                progress.Report($"Verifica dati {i + 1}/{documents.Length} · allegato {doc.IdAllegato}");
                doc.StatusUpdateNote = "";
                byte[] bytes;
                try { bytes = await File.ReadAllBytesAsync(doc.Path, token); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    doc.VerificationNote = "PDF della sessione non disponibile. Eseguire una nuova estrazione.";
                    trace?.Write($"ALLEGATO {doc.IdAllegato} · ERRORE PDF", ex.ToString());
                    trace?.WriteDocument(doc, "ERRORE PDF");
                    continue;
                }
                if (!Convert.ToHexString(SHA256.HashData(bytes)).Equals(doc.Sha256, StringComparison.OrdinalIgnoreCase))
                {
                    doc.VerificationNote = "PDF modificato dopo la classificazione. Eseguire una nuova estrazione.";
                    trace?.WriteDocument(doc, "ERRORE PDF");
                    continue;
                }
                await Task.Run(async () =>
                {
                    await ReadAsync(doc, bytes, () => service ??= DomicilioUnlimitedOcrRuntime.CheckAsync(progress), null, token, session.PermitReasons, trace);
                }, token);
                trace?.WriteDocument(doc, "ESITO VERIFICA");
                if (doc.RetryOcr && service?.IsCompletedSuccessfully == true && service.Result.Url != null) service = null;
            }
        }
        finally { session.Save(); }
    }

    internal static async Task ReadAsync(DrosoDocument doc, byte[] bytes, Func<Task<(string? Url, string Message)>> endpoint,
        HttpClient? client, CancellationToken token, IReadOnlyList<string>? permitReasons = null, DrosoDebugTrace? trace = null)
    {
        var pages = new List<DrosoPage>();
        bool incompleteOcr = false;
        doc.Fields = new(); doc.VerificationNote = ""; doc.RetryOcr = false; doc.MixedDocuments = false;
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
            DomicilioPdfOcr? ocr = null;
            try
            {
                for (int n = 1; n <= count; n++)
                {
                    token.ThrowIfCancellationRequested();
                    var page = pdf.GetPage(n);
                    string native = "";
                    bool fromOcr;
                    try
                    {
                        var strategy = new PageText(page.GetCropBox());
                        native = PdfTextExtractor.GetTextFromPage(page, strategy);
                        fromOcr = strategy.RequiresRendering || string.IsNullOrWhiteSpace(native) || page.GetAnnotsSize() != 0 ||
                            page.GetResources().GetResource(PdfName.ExtGState) != null ||
                            pdf.GetCatalog().GetPdfObject().ContainsKey(PdfName.OCProperties);
                    }
                    catch (Exception ex) when (ex is not OperationCanceledException and not OutOfMemoryException)
                    {
                        // Missing fonts or malformed text streams need not make the rendered page unreadable.
                        trace?.Write($"ALLEGATO {doc.IdAllegato} · PAGINA {n} · ERRORE TESTO PDF", ex.ToString());
                        native = "";
                        fromOcr = true;
                    }
                    trace?.Write($"ALLEGATO {doc.IdAllegato} · PAGINA {n} · TESTO PDF", native);
                    if (fromOcr)
                    {
                        if (ocr == null)
                        {
                            var service = await endpoint().WaitAsync(token);
                            if (service.Url == null)
                            {
                                doc.RetryOcr = true; doc.VerificationNote = service.Message;
                                return;
                            }
                            ocr = new DomicilioPdfOcr(bytes, count, service.Url, client, null, token,
                                trace == null ? null : message => trace.Write($"ALLEGATO {doc.IdAllegato} · OCR", message),
                                retryIncompletePages: true);
                        }
                        var read = ocr.ReadPage(n);
                        trace?.Write($"ALLEGATO {doc.IdAllegato} · PAGINA {n} · TESTO OCR",
                            (read.Warning == null ? "" : "AVVISO: " + read.Warning + Environment.NewLine) + read.Text);
                        if (read.Warning != null || string.IsNullOrWhiteSpace(read.Text))
                        {
                            incompleteOcr = true;
                            doc.RetryOcr |= DomicilioUnlimitedOcr.IsServiceFailure(read.Warning);
                            if (doc.VerificationNote.Length == 0)
                                doc.VerificationNote = $"Pagina {n} · {read.Warning ?? "Testo illeggibile."}";
                            continue;
                        }
                        native = read.Text;
                    }
                    pages.Add(new(n, native, fromOcr));
                }
            }
            finally { ocr?.Dispose(); }
        }
        catch (Exception ex) when (ex is not OperationCanceledException and not OutOfMemoryException)
        {
            trace?.Write($"ALLEGATO {doc.IdAllegato} · ERRORE", ex.ToString());
            doc.VerificationNote = "PDF non verificabile: " + ex.Message;
            return;
        }
        token.ThrowIfCancellationRequested();
        doc.MixedDocuments = DrosoFieldVerification.ContainsMixedDocuments(pages);
        if (incompleteOcr && !doc.MixedDocuments) doc.RetryOcr = true;
        doc.Fields = DrosoFieldVerification.Compare(doc, pages, permitReasons);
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

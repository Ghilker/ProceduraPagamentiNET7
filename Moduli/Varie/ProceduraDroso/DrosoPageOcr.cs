using System.Text.Json;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Formats.Jpeg;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;

namespace ProcedureNet7;

// The two readings remain independent; callers decide whether their evidence is sufficient.
internal sealed record DrosoPageOcrResult(int Page, string Text, string? Warning, bool Truncated,
    DrosoPaddlePage? Paddle, string? PaddleWarning, DateTime? VerifiedPrintedPassportExpiry = null,
    bool ExpiryRegionRead = false, string? VerifiedReceiptGivenName = null, bool SenderRegionRead = false);

internal static class DrosoPageOcr
{
    private const int MaxImageBytes = 20 * 1024 * 1024;
    private const int MaxTokens = 16384;
    private const int OrientationThumbnailSize = 768;
    private const double MinOrientationConfidence = .90;

    // The renderer owns the PDF and its lifetime. Only one full page is retained
    // during this call; neither images nor incomplete readings are cached.
    internal static DrosoPageOcrResult Read(int page, Func<int, byte[]?> renderPng, string endpoint,
        HttpClient? client, Func<int, byte[], DrosoPaddlePage?> paddleRead, Func<string>? paddleError,
        CancellationToken token, Action<string>? trace = null, Func<byte[], DrosoPageOrientation?>? readOrientation = null,
        bool allowPassportExpiryRegion = false, bool allowPermitOpticalTail = false, bool allowReceiptSenderRegion = false)
    {
        token.ThrowIfCancellationRequested();
        byte[]? png;
        try { png = renderPng(page); }
        catch (Exception ex) when (ex is not OperationCanceledException and not OutOfMemoryException)
        {
            trace?.Invoke($"Pagina {page}: errore nel rendering completo. {ex}");
            return new(page, "", "Rendering della pagina non riuscito.", false, null, "Pagina non disponibile per PaddleOCR.");
        }
        token.ThrowIfCancellationRequested();
        if (png == null || png.Length == 0)
            return new(page, "", "Rendering della pagina non disponibile.", false, null, "Pagina non disponibile per PaddleOCR.");

        if (readOrientation != null)
        {
            try { png = OrientPage(png, readOrientation, angle => trace?.Invoke($"Pagina {page}: {angle}")); }
            catch (Exception ex) when (ex is not OperationCanceledException and not OutOfMemoryException)
            {
                trace?.Invoke($"Pagina {page}: orientamento non determinato. {ex}");
            }
        }
        token.ThrowIfCancellationRequested();

        // A single page is in flight. Most pages are read concurrently; a portrait
        // permit scan can use Paddle's layout to plan the region read by Unlimited.
        object traceGate = new();
        void WriteTrace(string message)
        {
            if (trace == null) return;
            lock (traceGate) trace(message);
        }
        var paddleTask = Task.Run(() =>
        {
            DrosoPaddlePage? reading = null;
            string? error = null;
            try
            {
                token.ThrowIfCancellationRequested();
                WriteTrace($"Pagina {page}: inizio PaddleOCR sulla pagina completa.");
                reading = paddleRead(page, png);
                token.ThrowIfCancellationRequested();
                if (reading == null)
                {
                    error = paddleError?.Invoke();
                    if (string.IsNullOrWhiteSpace(error)) error = "PaddleOCR non ha restituito la pagina.";
                    WriteTrace($"Pagina {page}: {error}");
                }
                else if (trace != null) WriteTrace($"Pagina {page}: rilevazioni e righe riconosciute da PaddleOCR.\n" + JsonSerializer.Serialize(reading));
            }
            catch (Exception ex) when (ex is not OperationCanceledException and not OutOfMemoryException)
            {
                error = "PaddleOCR non disponibile: " + ex.Message;
                WriteTrace($"Pagina {page}: errore PaddleOCR. {ex}");
            }
            return (Reading: reading, Warning: error);
        }, CancellationToken.None);

        byte[]? jpeg = null;
        int width = 0, height = 0;
        string text = "";
        string? warning = null;
        bool truncated = false;
        (DrosoPaddlePage? Reading, string? Warning) paddleResult = default;
        try
        {
            token.ThrowIfCancellationRequested();
            try
            {
                using var image = SixLabors.ImageSharp.Image.Load<Bgra32>(png);
                width = image.Width; height = image.Height;
                if (allowPermitOpticalTail && height > width &&
                    paddleTask.GetAwaiter().GetResult().Reading is { } permit && permit.Number == page &&
                    permit.Width == width && permit.Height == height &&
                    DrosoPaddleLayout.FindVerifiedPermitOpticalTail(permit) is int cut)
                {
                    image.Mutate(context => context.Crop(new SixLabors.ImageSharp.Rectangle(0, 0, width, cut)));
                    WriteTrace($"Pagina {page}: zona ottica TD1 letta e verificata da PaddleOCR; " +
                        $"Unlimited-OCR legge tutta la parte stampata sopra la riga {cut}.");
                }
                using var buffer = new MemoryStream();
                image.SaveAsJpeg(buffer, new JpegEncoder { Quality = 85 });
                jpeg = buffer.ToArray();
            }
            catch (Exception ex) when (ex is not OperationCanceledException and not OutOfMemoryException)
            {
                WriteTrace($"Pagina {page}: errore nella preparazione dell'immagine completa. {ex}");
                warning = "Immagine della pagina non leggibile.";
            }
            token.ThrowIfCancellationRequested();
            if (jpeg is { Length: > MaxImageBytes })
                warning = "L'immagine supera il limite OCR di 20 MB.";
            else if (jpeg != null)
            {
                var (pages, ocrWarning, ocrTruncated) = DomicilioUnlimitedOcr.ReadDocument(endpoint, new[] { jpeg }, client, token,
                    trace == null ? null : message => WriteTrace($"Pagina {page}: {message}"), maxTokens: MaxTokens,
                    cropMode: true, detectRepetition: true, useOfficialFilter: true, streamResponse: true);
                text = pages is { Length: 1 } ? pages[0] : "";
                warning = ocrWarning;
                truncated = ocrTruncated;
                if (string.IsNullOrWhiteSpace(text) && warning == null)
                    warning = "Unlimited-OCR non ha riconosciuto testo nella pagina.";
                if (warning != null) WriteTrace($"Pagina {page}: {warning}");
            }
        }
        finally
        {
            // Never leave a worker using the page or its trace after returning.
            paddleResult = paddleTask.GetAwaiter().GetResult();
        }
        token.ThrowIfCancellationRequested();
        if (paddleResult.Reading != null && width > 0 && height > 0 &&
            (paddleResult.Reading.Number != page || paddleResult.Reading.Width != width || paddleResult.Reading.Height != height))
        {
            paddleResult = (null, "PaddleOCR ha restituito una pagina o dimensioni non corrispondenti.");
            WriteTrace($"Pagina {page}: {paddleResult.Warning}");
        }
        DateTime? expiry = null;
        bool expiryRegionRead = false;
        if (allowPassportExpiryRegion && warning == null && !truncated &&
            paddleResult.Reading is { PredominantlyUnrecognized: false } layout &&
            DrosoFieldVerification.ReadPrintedPassportExpiry(text) == null &&
            DrosoFieldVerification.ReadVerifiedPassportExpirySuffix(layout.Text) is { } opticalExpiry &&
            DrosoPaddleLayout.FindPassportExpiryCandidate(layout, opticalExpiry) is { } candidate)
        {
            expiryRegionRead = true;
            expiry = CheckPassportExpiryRegion(png, candidate, endpoint, client, token,
                trace == null ? null : message => WriteTrace($"Pagina {page}: {message}"));
        }
        string? receiptName = null;
        bool senderRegionRead = false;
        if (allowReceiptSenderRegion && warning == null && !truncated &&
            paddleResult.Reading is { PredominantlyUnrecognized: false } receiptPage &&
            DrosoPostalSenderLayout.FromTranscript(text) is { Surname: not null, GivenName: not null } sender &&
            DrosoPostalSenderLayout.FromPage(receiptPage) is { } senderLayout &&
            senderLayout.Sender.Surname == sender.Surname && senderLayout.Sender.GivenName != sender.GivenName)
        {
            senderRegionRead = true;
            receiptName = CheckReceiptSenderRegion(page, png, sender, senderLayout, paddleRead, token, WriteTrace);
        }
        return new(page, text, warning, truncated, paddleResult.Reading, paddleResult.Warning, expiry, expiryRegionRead,
            receiptName, senderRegionRead);
    }

    private static string? CheckReceiptSenderRegion(int page, byte[] png, DrosoPostalSenderLayout.Sender sender,
        DrosoPostalSenderLayout.Reading layout, Func<int, byte[], DrosoPaddlePage?> paddleRead, CancellationToken token,
        Action<string> trace)
    {
        try
        {
            token.ThrowIfCancellationRequested();
            var box = layout.Region;
            using var image = SixLabors.ImageSharp.Image.Load<Bgra32>(png);
            image.Mutate(context => context.Crop(new SixLabors.ImageSharp.Rectangle(box.Left, box.Top, box.Width, box.Height)));
            using var buffer = new MemoryStream();
            image.SaveAsPng(buffer);
            trace($"Pagina {page}: rilettura PaddleOCR del riquadro mittente ({box.Left},{box.Top},{box.Right},{box.Bottom}).");
            var read = paddleRead(page, buffer.ToArray());
            token.ThrowIfCancellationRequested();
            if (read == null || read.Number != page || read.Width != box.Width || read.Height != box.Height) return null;
            trace($"Pagina {page}: rilevazioni e righe del solo riquadro mittente PaddleOCR.\n" + JsonSerializer.Serialize(read));
            if (DrosoPostalSenderLayout.FromRegion(read, layout) != sender) return null;
            trace($"Pagina {page}: nome e cognome del mittente confermati.");
            return sender.GivenName;
        }
        catch (Exception ex) when (ex is not OperationCanceledException and not OutOfMemoryException)
        {
            trace($"Pagina {page}: riquadro mittente non verificabile. {ex}");
            return null;
        }
    }

    private static DateTime? CheckPassportExpiryRegion(byte[] png, DrosoPaddleLayout.PassportExpiryCandidate candidate,
        string endpoint, HttpClient? client, CancellationToken token, Action<string>? trace)
    {
        try
        {
            var box = candidate.Region;
            using var image = SixLabors.ImageSharp.Image.Load<Bgra32>(png);
            image.Mutate(context => context.Crop(new SixLabors.ImageSharp.Rectangle(box.Left, box.Top, box.Width, box.Height)));
            using var buffer = new MemoryStream();
            image.SaveAsJpeg(buffer, new JpegEncoder { Quality = 85 });
            trace?.Invoke($"Verifica del solo riquadro di scadenza ({box.Left},{box.Top},{box.Right},{box.Bottom}).");
            var (pages, warning, truncated) = DomicilioUnlimitedOcr.ReadDocument(endpoint, new[] { buffer.ToArray() },
                client, token, trace, maxTokens: 4096, cropMode: true, detectRepetition: true,
                useOfficialFilter: true, streamResponse: true);
            if (warning == null && !truncated && pages is { Length: 1 } &&
                DrosoFieldVerification.ReadPrintedPassportExpiry(pages[0]) == candidate.Date)
            {
                trace?.Invoke("La scadenza stampata e la zona ottica concordano.");
                return candidate.Date;
            }
            trace?.Invoke(warning ?? "Il riquadro non conferma la scadenza della zona ottica.");
        }
        catch (Exception ex) when (ex is not OperationCanceledException and not OutOfMemoryException)
        {
            trace?.Invoke($"Riquadro della scadenza non verificabile. {ex}");
        }
        return null;
    }

    private static byte[] OrientPage(byte[] png, Func<byte[], DrosoPageOrientation?> readOrientation, Action<string> trace)
    {
        using var image = SixLabors.ImageSharp.Image.Load<Bgra32>(png);
        using var thumbnail = Math.Max(image.Width, image.Height) > OrientationThumbnailSize
            ? image.Clone(context => context.Resize(new ResizeOptions
            {
                Mode = ResizeMode.Max, Size = new SixLabors.ImageSharp.Size(OrientationThumbnailSize, OrientationThumbnailSize)
            }))
            : image.Clone();
        using var buffer = new MemoryStream();
        thumbnail.SaveAsJpeg(buffer, new JpegEncoder { Quality = 85 });
        var estimate = readOrientation(buffer.ToArray());
        if (estimate is not { } orientation)
        {
            trace("Stima dell'orientamento PaddleOCR non disponibile.");
            return png;
        }
        trace($"Orientamento proposto: {orientation.Angle}° antiorario, confidenza {orientation.Confidence:P1}.");
        if (orientation.Confidence < MinOrientationConfidence ||
            orientation.Angle is not (90 or 180 or 270)) return png;

        // Paddle reports the corrective angle counterclockwise, ImageSharp clockwise.
        var rotation = orientation.Angle switch
        {
            90 => RotateMode.Rotate270,
            180 => RotateMode.Rotate180,
            _ => RotateMode.Rotate90
        };
        image.Mutate(context => context.Rotate(rotation));
        buffer.SetLength(0);
        image.SaveAsPng(buffer);
        trace($"Pagina ruotata di {orientation.Angle}° antiorario prima di entrambe le letture.");
        return buffer.ToArray();
    }
}

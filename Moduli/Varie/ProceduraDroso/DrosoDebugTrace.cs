using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Diagnostics;

namespace ProcedureNet7;

internal sealed class DrosoDebugTrace : IDisposable
{
    private readonly StreamWriter writer;
    private readonly object gate = new();
    private readonly Dictionary<long, Performance> performance = new();
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() }
    };
    internal string Path { get; }

    private sealed class Performance
    {


        internal readonly long Started = Stopwatch.GetTimestamp();
        internal long? RequestStarted;
        internal readonly Dictionary<string, long> PaddleStarted = new(StringComparer.Ordinal);
        internal int Requests, MeasuredRequests, PaddleReads, MeasuredPaddleReads;
        internal double RequestMs, PaddleMs;
    }

    internal DrosoDebugTrace(string directory)
    {
        Directory.CreateDirectory(directory);
        Path = System.IO.Path.Combine(directory, $"debug-droso-{DateTime.Now:yyyyMMdd-HHmmss}-{Guid.NewGuid():N}.txt");
        writer = new StreamWriter(new FileStream(Path, FileMode.CreateNew, FileAccess.Write, FileShare.Read), new UTF8Encoding(true))
        {
            AutoFlush = true
        };
        Write("INIZIO", "Debug completo della simulazione. Il file contiene dati personali presenti nei documenti.");
    }

    internal void Write(string title, string content)
    {
        lock (gate)
        {
            var summary = TrackPerformance(title, content);
            writer.WriteLine($"[{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}] {title}");
            writer.WriteLine(content);
            writer.WriteLine();
            if (summary != null)
            {
                writer.WriteLine($"[{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}] {summary.Value.Title}");
                writer.WriteLine(summary.Value.Content);
                writer.WriteLine();
            }
        }
    }

    private (string Title, string Content)? TrackPerformance(string title, string content)
    {
        const string prefix = "ALLEGATO ";
        if (!title.StartsWith(prefix, StringComparison.Ordinal)) return null;
        int separator = title.IndexOf(" · ", prefix.Length, StringComparison.Ordinal);
        if (separator < 0 || !long.TryParse(title[prefix.Length..separator], out long id)) return null;
        string stage = title[(separator + 3)..];
        if (stage == "INIZIO VERIFICA")
        {
            performance[id] = new Performance();
            return null;
        }
        if (!performance.TryGetValue(id, out var item)) return null;
        long now = Stopwatch.GetTimestamp();
        static double Elapsed(long start, long end) => (end - start) * 1000d / Stopwatch.Frequency;
        if (stage == "OCR")
        {
            int newline = content.IndexOf('\n');
            string firstLine = content[..Math.Min(256, newline < 0 ? content.Length : newline)];
            if (firstLine.Contains("Richiesta a Unlimited-OCR-2.", StringComparison.Ordinal))
            {
                item.Requests++;
                item.RequestStarted = now;
            }
            else if (item.RequestStarted is long started &&
                (firstLine.Contains("HTTP ", StringComparison.Ordinal) || firstLine.Contains("Errore durante la richiesta OCR:", StringComparison.Ordinal)))
            {
                item.RequestMs += Elapsed(started, now);
                item.MeasuredRequests++;
                item.RequestStarted = null;
            }
        }
        int paddleAt = stage.IndexOf(" · PADDLE OCR", StringComparison.Ordinal);
        if (paddleAt >= 0)
        {
            string page = stage[..paddleAt];
            string phase = stage[(paddleAt + " · PADDLE OCR".Length)..];
            if (phase == " · INIZIO") item.PaddleStarted[page] = now;
            else if (phase == " · FINE")
            {
                item.PaddleReads++;
                if (item.PaddleStarted.Remove(page, out long started))
                {
                    item.PaddleMs += Elapsed(started, now);
                    item.MeasuredPaddleReads++;
                }
            }
        }
        if (stage is not ("ESITO VERIFICA" or "VERIFICA NON ESEGUITA" or "ERRORE PDF" or "VERIFICA INTERROTTA")) return null;
        performance.Remove(id);
        var stats = new
        {
            Fase = "Verifica",
            DurataVerificaMs = Math.Round(Elapsed(item.Started, now), 1),
            VerificaInterrotta = stage == "VERIFICA INTERROTTA",
            RichiesteUnlimited = item.Requests,
            RichiesteUnlimitedConDurata = item.MeasuredRequests,
            RichiesteUnlimitedSenzaDurata = item.Requests - item.MeasuredRequests,
            DurataRichiesteUnlimitedMs = item.MeasuredRequests > 0 ? Math.Round(item.RequestMs, 1) : (double?)null,
            LetturePaddle = item.PaddleReads,
            LetturePaddleConDurata = item.MeasuredPaddleReads,
            DurataLetturePaddleMs = item.MeasuredPaddleReads > 0 ? Math.Round(item.PaddleMs, 1) : (double?)null
        };
        return ($"ALLEGATO {id} · RIEPILOGO PRESTAZIONI", JsonSerializer.Serialize(stats, JsonOptions));
    }

    internal void WriteDocument(DrosoDocument document, string stage)
    {
        Write($"ALLEGATO {document.IdAllegato} · {stage}", JsonSerializer.Serialize(new
        {
            document.IdAllegato, document.FileId, document.Bytes, document.CodiceFiscale, document.Coorte,
            document.Path, document.Sha256, document.SubmittedAt, document.SelectedStatusId, document.DeclaredLabel,
            document.Predicted, document.CorrectedLabel, document.Confidence, document.Margin, document.Pages,
            document.NeedsReview, document.AnalysisCompleted, document.Error, document.PdfUnreadable, document.DeclarationHash, document.Declaration,
            document.MixedDocuments, document.WrongCategory, document.WrongCategoryWithUnreadablePages, document.VerificationNote, document.RetryOcr,
            document.ProposedStatus, document.StatusReason, document.Fields
        }, JsonOptions));
    }

    public void Dispose()
    {
        lock (gate)
        {
            foreach (long id in performance.Keys.ToArray())
            {
                var summary = TrackPerformance($"ALLEGATO {id} · VERIFICA INTERROTTA", "");
                if (summary == null) continue;
                writer.WriteLine($"[{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}] {summary.Value.Title}");
                writer.WriteLine(summary.Value.Content);
                writer.WriteLine();
            }
            writer.Dispose();
        }
    }
}

internal sealed class DrosoDebugProgress : IProgress<string>
{
    private readonly Action<string> report;
    internal DrosoDebugProgress(Action<string> report) => this.report = report;
    public void Report(string value) => report(value);
}

using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace ProcedureNet7;

internal sealed class DrosoDebugTrace : IDisposable
{
    private readonly StreamWriter writer;
    private readonly object gate = new();
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() }
    };
    internal string Path { get; }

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
            writer.WriteLine($"[{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}] {title}");
            writer.WriteLine(content);
            writer.WriteLine();
        }
    }

    internal void WriteDocument(DrosoDocument document, string stage)
    {
        Write($"ALLEGATO {document.IdAllegato} · {stage}", JsonSerializer.Serialize(new
        {
            document.IdAllegato, document.FileId, document.Bytes, document.CodiceFiscale, document.Coorte,
            document.Path, document.Sha256, document.SubmittedAt, document.SelectedStatusId, document.DeclaredLabel,
            document.Predicted, document.CorrectedLabel, document.Confidence, document.Margin, document.Pages,
            document.NeedsReview, document.AnalysisCompleted, document.Error, document.PdfUnreadable, document.DeclarationHash, document.Declaration,
            document.MixedDocuments, document.VerificationNote, document.RetryOcr,
            document.ProposedStatus, document.StatusReason, document.Fields
        }, JsonOptions));
    }

    public void Dispose()
    {
        lock (gate) writer.Dispose();
    }
}

internal sealed class DrosoDebugProgress : IProgress<string>
{
    private readonly Action<string> report;
    internal DrosoDebugProgress(Action<string> report) => this.report = report;
    public void Report(string value) => report(value);
}

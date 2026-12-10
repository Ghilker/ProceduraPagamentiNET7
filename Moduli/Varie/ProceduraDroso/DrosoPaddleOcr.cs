using System.Diagnostics;
using System.Collections.Concurrent;
using System.Text;
using System.Text.Json;

namespace ProcedureNet7;

internal sealed record DrosoPaddleLine(string Text, double Score, int[][] Points);
internal readonly record struct DrosoPageOrientation(int Angle, double Confidence);
internal sealed record DrosoPaddlePage(int Number, int Width, int Height, IReadOnlyList<DrosoPaddleLine> Lines,
    int Detected = 0, IReadOnlyList<int[][]>? Boxes = null)
{
    private const double MinEvidenceScore = .80;
    internal string Text => string.Join("\n", Lines.Where(line => line.Score >= MinEvidenceScore).Select(line => line.Text));

    // A real page result includes detector boxes. Compare the number of distinct
    // reliable readings to the detector count, without treating isolated misses
    // as proof that the page or a particular field is unreadable.
    internal bool PredominantlyUnrecognized => Detected > 0 && Lines.Where(line => line.Score >= MinEvidenceScore)
        .Select(line => (Left: line.Points.Min(point => point[0]), Top: line.Points.Min(point => point[1]),
            Right: line.Points.Max(point => point[0]), Bottom: line.Points.Max(point => point[1])))
        .Distinct().Count() * 2 < Detected;
}

// One local worker per run. Images and transcriptions are exchanged only over its pipes.
internal sealed class DrosoPaddleOcr : IDisposable
{
    private readonly CancellationToken cancellation;
    private Process? process;
    private readonly ConcurrentQueue<string> diagnostics = new();
    private bool unavailable;
    private bool orientationAvailable;
    private int sequence;
    internal string LastError { get; private set; } = "";
    internal string Diagnostics => string.Join("\n", diagnostics.ToArray());

    internal DrosoPaddleOcr(CancellationToken cancellation) => this.cancellation = cancellation;

    internal DrosoPageOrientation? ReadOrientation(byte[] thumbnail)
    {
        if (unavailable) return null;
        try
        {
            EnsureStarted();
            if (!orientationAvailable) return null;
            using var response = Request("orientation", thumbnail, TimeSpan.FromSeconds(5));
            int angle = response.RootElement.GetProperty("angle").GetInt32();
            double confidence = response.RootElement.GetProperty("confidence").GetDouble();
            if (angle is not (0 or 90 or 180 or 270) || !double.IsFinite(confidence) || confidence is < 0 or > 1)
                throw new InvalidDataException("Stima dell'orientamento PaddleOCR non valida.");
            return new(angle, confidence);
        }
        catch (Exception ex) when (ex is not OperationCanceledException and not OutOfMemoryException)
        {
            // Restart the worker for the next operation after a broken pipe or malformed response.
            diagnostics.Enqueue("Orientamento PaddleOCR non disponibile: " + ex.Message);
            Stop();
            return null;
        }
    }

    internal DrosoPaddlePage? Read(int pageNumber, byte[] image, bool arabic = false)
    {
        if (unavailable) return null;
        try
        {
            EnsureStarted();
            string script = arabic ? "arabic" : "latin";
            using var response = Request(script, image, TimeSpan.FromMinutes(3));
            var root = response.RootElement;
            int width = root.GetProperty("width").GetInt32(), height = root.GetProperty("height").GetInt32();
            int detected = root.GetProperty("detected").GetInt32();
            if (width <= 0 || height <= 0 || (long)width * height > 20_000_000 || detected is < 0 or > 2000)
                throw new InvalidDataException("Dimensioni della pagina PaddleOCR non valide.");
            int[][] ReadPoints(JsonElement polygon) => polygon.EnumerateArray()
                .Select(point => point.EnumerateArray().Select(value => value.GetInt32()).ToArray()).ToArray();
            bool ValidPoints(int[][] points) => points.Length == 4 &&
                points.All(point => point.Length == 2 && point[0] >= 0 && point[1] >= 0 && point[0] <= width && point[1] <= height);
            var boxes = root.GetProperty("boxes").EnumerateArray().Select(ReadPoints).ToArray();
            if (boxes.Length != detected || boxes.Any(points => !ValidPoints(points)))
                throw new InvalidDataException("Coordinate delle rilevazioni PaddleOCR non valide.");
            var lines = new List<DrosoPaddleLine>();
            foreach (var item in root.GetProperty("lines").EnumerateArray())
            {
                string text = (item.GetProperty("text").GetString() ?? "").Replace('\r', ' ').Replace('\n', ' ').Trim();
                double score = item.GetProperty("score").GetDouble();
                int[][] points = ReadPoints(item.GetProperty("points"));
                if (text.Length is < 1 or > 4096 || !double.IsFinite(score) || score is < 0 or > 1 ||
                    !ValidPoints(points) ||
                    lines.Count >= 2000)
                    throw new InvalidDataException("Righe o coordinate PaddleOCR non valide.");
                lines.Add(new(text, score, points));
            }
            if (detected < lines.Count) throw new InvalidDataException("Numero di rilevazioni PaddleOCR incoerente.");
            return new(pageNumber, width, height, lines, detected, boxes);
        }
        catch (Exception ex) when (ex is not OperationCanceledException and not OutOfMemoryException)
        {
            LastError = "PaddleOCR locale non disponibile o risposta non valida: " + ex.Message;
            unavailable = true;
            Stop();
            return null;
        }
    }

    private JsonDocument Request(string script, byte[] image, TimeSpan timeout)
    {
        int id = ++sequence;
        process!.StandardInput.WriteLine(JsonSerializer.Serialize(new { id, script, image = Convert.ToBase64String(image) }));
        process.StandardInput.Flush();
        var response = JsonDocument.Parse(ReadLine(timeout));
        var root = response.RootElement;
        if (root.TryGetProperty("id", out var responseId) && responseId.TryGetInt32(out int received) && received == id &&
            root.TryGetProperty("script", out var responseScript) && responseScript.GetString() == script)
            return response;
        string? error = root.TryGetProperty("error", out var detail) ? detail.GetString() : null;
        response.Dispose();
        throw new InvalidDataException(error ?? "Risposta PaddleOCR non valida.");
    }

    private void EnsureStarted()
    {
        if (process != null) return;
        string root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DrosoDocLab");
        string pointer = Path.Combine(root, "paddle-runtime.txt");
        string python = Environment.GetEnvironmentVariable("DROSO_PADDLE_PYTHON")?.Trim() ?? "";
        if (python.Length == 0 && File.Exists(pointer)) python = File.ReadAllText(pointer).Trim().TrimStart('\uFEFF');
        if (python.Length == 0) python = Path.Combine(root, "paddle", "Scripts", "python.exe");
        string script = Path.Combine(DrosoRuntime.AssetsDirectory, "scripts", "paddle_ocr_worker.py");
        if (!File.Exists(python) || !File.Exists(script))
            throw new FileNotFoundException("Preparare il runtime PaddleOCR con setup-paddle.ps1.");
        var start = new ProcessStartInfo(python)
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true,
            RedirectStandardOutput = true, RedirectStandardError = true,
            StandardInputEncoding = new UTF8Encoding(false), StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8
        };
        start.ArgumentList.Add(script);
        start.Environment["PYTHONIOENCODING"] = "utf-8";
        process = Process.Start(start) ?? throw new InvalidOperationException("Impossibile avviare PaddleOCR.");
        // Drain runtime diagnostics so they cannot block the worker's pipes.
        process.ErrorDataReceived += (sender, args) =>
        {
            if (string.IsNullOrWhiteSpace(args.Data)) return;
            diagnostics.Enqueue(args.Data[..Math.Min(args.Data.Length, 500)]);
            while (diagnostics.Count > 30 && diagnostics.TryDequeue(out _)) { }
        };
        process.BeginErrorReadLine();
        using var ready = JsonDocument.Parse(ReadLine(TimeSpan.FromMinutes(3)));
        if (!ready.RootElement.TryGetProperty("ready", out var value) || value.ValueKind != JsonValueKind.True)
            throw new InvalidDataException("Inizializzazione PaddleOCR non riuscita: " +
                (ready.RootElement.TryGetProperty("error", out var error) ? error.GetString() : "risposta non valida"));
        orientationAvailable = ready.RootElement.TryGetProperty("orientation", out var supported) &&
            supported.ValueKind == JsonValueKind.True;
    }

    private string ReadLine(TimeSpan timeout) => process!.StandardOutput.ReadLineAsync()
        .WaitAsync(timeout, cancellation).GetAwaiter().GetResult() ?? throw new EndOfStreamException("PaddleOCR terminato.");

    private void Stop()
    {
        if (process == null) return;
        try { if (!process.HasExited) process.Kill(entireProcessTree: true); }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception) { }
        finally { process.Dispose(); process = null; }
    }

    public void Dispose() => Stop();
}

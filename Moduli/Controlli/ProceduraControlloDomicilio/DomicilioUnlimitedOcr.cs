using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace ProcedureNet7
{
    internal static class DomicilioUnlimitedOcr
    {
        private const string HttpFailure = "Il servizio Unlimited-OCR ha restituito un errore HTTP. Verificare manualmente il documento.";
        private const string TransportFailure = "Impossibile completare la lettura Unlimited-OCR del documento. Verificare manualmente il documento.";
        internal static bool IsServiceFailure(string? warning) =>
            warning == HttpFailure || warning == TransportFailure;
        private const string ModelName = "Unlimited-OCR-2";
        // SGLang 0.5.20's official DeepseekOCRNoRepeatNGramLogitProcessor.to_str().
        // This is a fixed reference to SGLang's built-in class, not user-supplied code.
        private const string OfficialNoRepeatProcessor = "{\"callable\": \"80049559000000000000008c2a73676c616e672e7372742e73616d706c696e672e637573746f6d5f6c6f6769745f70726f636573736f72948c26446565707365656b4f43524e6f5265706561744e4772616d4c6f67697450726f636573736f729493942e\"}";
        private const int MaxResponseBytes = 8 * 1024 * 1024;
        private const string InvalidResponse = "La risposta Unlimited-OCR è incompleta o non rispetta il formato e il numero delle pagine attesi. Verificare manualmente il documento.";
        private const string RepeatedResponse = "La risposta Unlimited-OCR contiene ripetizioni anomale e deve essere riletta.";
        internal static bool IsRepeatedResponse(string? warning) => warning == RepeatedResponse;
        private static readonly HttpClient Client = new(new HttpClientHandler
        {
            AllowAutoRedirect = false,
            UseProxy = false
        }) { Timeout = Timeout.InfiniteTimeSpan, MaxResponseContentBufferSize = MaxResponseBytes };
        private static readonly TimeSpan RegexTimeout = TimeSpan.FromSeconds(1);
        private const RegexOptions Options = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;

        internal static Uri? GetEndpoint(string url)
        {
            return Uri.TryCreate(url, UriKind.Absolute, out var uri) &&
                (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp && uri.IsLoopback) &&
                uri.UserInfo.Length == 0 && uri.Query.Length == 0 && uri.Fragment.Length == 0 &&
                uri.AbsolutePath.EndsWith("/v1/chat/completions", StringComparison.Ordinal)
                ? uri : null;
        }

        internal static async Task<bool> IsModelAvailableAsync(Uri endpoint, HttpClient? client = null)
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(2));
            try
            {
                var http = client ?? Client;
                if (endpoint.IsLoopback)
                {
                    // The model list is available before local SGLang finishes its warmup.
                    using var ready = await http.GetAsync(new Uri(endpoint, "../../ready"), timeout.Token).ConfigureAwait(false);
                    if (!ready.IsSuccessStatusCode) return false;
                }

                using var response = await http.GetAsync(new Uri(endpoint, "../models"), timeout.Token)
                    .ConfigureAwait(false);
                if (!response.IsSuccessStatusCode) return false;
                using var stream = await response.Content.ReadAsStreamAsync(timeout.Token).ConfigureAwait(false);
                using var json = await JsonDocument.ParseAsync(stream, cancellationToken: timeout.Token).ConfigureAwait(false);
                return json.RootElement.ValueKind == JsonValueKind.Object &&
                    json.RootElement.TryGetProperty("data", out var models) && models.ValueKind == JsonValueKind.Array &&
                    models.EnumerateArray().Any(model => model.ValueKind == JsonValueKind.Object &&
                        model.TryGetProperty("id", out var id) && id.ValueKind == JsonValueKind.String && id.GetString() == ModelName);
            }
            catch (Exception ex) when (ex is HttpRequestException or IOException or OperationCanceledException or JsonException)
            {
                return false;
            }
        }

        internal static async Task<bool> IsOfficialFilterEnabledAsync(Uri endpoint, HttpClient? client = null)
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(2));
            try
            {
                using var response = await (client ?? Client).GetAsync(new Uri(endpoint, "../../server_info"), timeout.Token).ConfigureAwait(false);
                if (!response.IsSuccessStatusCode) return false;
                using var stream = await response.Content.ReadAsStreamAsync(timeout.Token).ConfigureAwait(false);
                using var json = await JsonDocument.ParseAsync(stream, cancellationToken: timeout.Token).ConfigureAwait(false);
                return json.RootElement.ValueKind == JsonValueKind.Object &&
                    json.RootElement.TryGetProperty("enable_custom_logit_processor", out var enabled) && enabled.ValueKind == JsonValueKind.True;
            }
            catch (Exception ex) when (ex is HttpRequestException or IOException or OperationCanceledException or JsonException)
            {
                return false;
            }
        }

        internal static (string[]? Pages, string? Warning, bool Truncated) ReadDocument(string endpoint,
            IReadOnlyList<byte[]> jpegPages, HttpClient? client = null, CancellationToken token = default,
            Action<string>? trace = null) => ReadDocument(endpoint, jpegPages, client, token, trace, null, true, false, false);

        internal static (string[]? Pages, string? Warning, bool Truncated) ReadDocument(string endpoint,
            IReadOnlyList<byte[]> jpegPages, HttpClient? client = null, CancellationToken token = default,
            Action<string>? trace = null, int? maxTokens = null, bool cropMode = true, bool detectRepetition = false,
            bool useOfficialFilter = false, bool streamResponse = false)
        {
            var uri = GetEndpoint(endpoint);
            if (uri == null)
                return (null, "L'URL Unlimited-OCR deve terminare con /v1/chat/completions e usare HTTPS o HTTP locale. Verificare manualmente il documento.", false);
            if (jpegPages.Count == 0 || jpegPages.Any(page => page == null || page.Length == 0))
                return (null, "Le immagini delle pagine per Unlimited-OCR sono mancanti. Verificare manualmente il documento.", false);

            try
            {
                var content = new List<object>();
                foreach (var page in jpegPages)
                    content.Add(new { type = "image_url", image_url = new { url = "data:image/jpeg;base64," + Convert.ToBase64String(page) } });
                content.Add(new { type = "text", text = string.Concat(Enumerable.Repeat("<PAGE><image>", jpegPages.Count)) + "Multi page parsing." });
                int budget = maxTokens ?? (int)Math.Min(32768L, Math.Max(4096L, jpegPages.Count * 2048L));
                var payload = new Dictionary<string, object>
                {
                    ["model"] = ModelName,
                    ["messages"] = new[] { new { role = "user", content } },
                    ["max_tokens"] = budget,
                    ["temperature"] = 0,
                    ["skip_special_tokens"] = false,
                    ["images_config"] = new { crop_mode = cropMode },
                    ["stream"] = streamResponse
                };
                if (useOfficialFilter)
                {
                    payload["custom_logit_processor"] = OfficialNoRepeatProcessor;
                    payload["custom_params"] = new { ngram_size = 35, window_size = jpegPages.Count > 1 ? 1024 : 128 };
                }
                trace?.Invoke($"Richiesta a {ModelName}. Pagine: {jpegPages.Count}, max_tokens: {budget}, modalità riquadri: {cropMode}, filtro ufficiale: {useOfficialFilter}.");
                using var request = new HttpRequestMessage(HttpMethod.Post, uri)
                {
                    Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json")
                };
                using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(token);
                cancellation.CancelAfter(TimeSpan.FromMinutes(5));
                using var response = (client ?? Client).SendAsync(request, HttpCompletionOption.ResponseHeadersRead,
                    cancellation.Token).GetAwaiter().GetResult();
                if (streamResponse && response.IsSuccessStatusCode)
                    return ReadStreamingResponse(response, jpegPages.Count, detectRepetition, trace, cancellation);
                if (!response.IsSuccessStatusCode && trace == null)
                    return (null, HttpFailure, false);
                if (response.Content.Headers.ContentLength > MaxResponseBytes && trace == null)
                {
                    return (null, InvalidResponse, false);
                }
                using var stream = response.Content.ReadAsStreamAsync(cancellation.Token).GetAwaiter().GetResult();
                using var buffer = new MemoryStream();
                var chunk = new byte[8192];
                int count;
                try
                {
                    while ((count = stream.ReadAsync(chunk.AsMemory(), cancellation.Token).GetAwaiter().GetResult()) != 0)
                    {
                        if (buffer.Length + count > MaxResponseBytes)
                        {
                            if (trace != null)
                            {
                                trace($"HTTP {(int)response.StatusCode}. Risposta oltre il limite di {MaxResponseBytes} byte: il contenuto viene registrato per intero a frammenti.");
                                var decoder = Encoding.UTF8.GetDecoder();
                                var chars = new char[Encoding.UTF8.GetMaxCharCount((int)buffer.Length)];
                                void SaveFragment(byte[] bytes, int length, bool flush)
                                {
                                    int written = decoder.GetChars(bytes, 0, length, chars, 0, flush);
                                    if (written > 0) trace("Frammento della risposta OCR:\n" + new string(chars, 0, written));
                                }
                                byte[] first = buffer.ToArray();
                                SaveFragment(first, first.Length, false);
                                SaveFragment(chunk, count, false);
                                while ((count = stream.ReadAsync(chunk.AsMemory(), cancellation.Token).GetAwaiter().GetResult()) != 0)
                                    SaveFragment(chunk, count, false);
                                SaveFragment(Array.Empty<byte>(), 0, true);
                            }
                            return (null, InvalidResponse, false);
                        }
                        buffer.Write(chunk, 0, count);
                    }
                }
                catch (Exception ex) when (ex is IOException or OperationCanceledException)
                {
                    if (buffer.Length > 0) trace?.Invoke("Risposta ricevuta prima dell'interruzione:\n" + Encoding.UTF8.GetString(buffer.ToArray()));
                    throw;
                }
                trace?.Invoke($"HTTP {(int)response.StatusCode}. Risposta del modello:\n" + Encoding.UTF8.GetString(buffer.ToArray()));
                if (!response.IsSuccessStatusCode) return (null, HttpFailure, false);
                using var json = JsonDocument.Parse(buffer.ToArray());
                var root = json.RootElement;
                if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("choices", out var choices) ||
                    choices.ValueKind != JsonValueKind.Array || choices.GetArrayLength() != 1)
                    return (null, InvalidResponse, false);
                var choice = choices[0];
                if (trace != null && choice.ValueKind == JsonValueKind.Object &&
                    choice.TryGetProperty("message", out var rawMessage) && rawMessage.ValueKind == JsonValueKind.Object &&
                    rawMessage.TryGetProperty("content", out var rawText) && rawText.ValueKind == JsonValueKind.String)
                    trace("Testo generato dal modello, anche se incompleto:\n" + rawText.GetString());
                if (choice.ValueKind != JsonValueKind.Object || !choice.TryGetProperty("finish_reason", out var finish) ||
                    finish.ValueKind != JsonValueKind.String)
                    return (null, InvalidResponse, false);
                string? answer = choice.TryGetProperty("message", out var message) && message.ValueKind == JsonValueKind.Object &&
                    message.TryGetProperty("content", out var text) && text.ValueKind == JsonValueKind.String ? text.GetString() : null;
                return FinishReading(answer, finish.GetString(), jpegPages.Count, detectRepetition, trace);
            }
            catch (Exception ex) when (ex is HttpRequestException or IOException or OperationCanceledException or
                JsonException or RegexMatchTimeoutException)
            {
                trace?.Invoke("Errore durante la richiesta OCR:\n" + ex);
                token.ThrowIfCancellationRequested();
                return (null, TransportFailure, false);
            }
        }

        private static (string[]? Pages, string? Warning, bool Truncated) ReadStreamingResponse(
            HttpResponseMessage response, int pageCount, bool detectRepetition, Action<string>? trace, CancellationTokenSource cancellation)
        {
            if (response.Content.Headers.ContentType?.MediaType != "text/event-stream")
                return (null, InvalidResponse, false);
            using var stream = response.Content.ReadAsStreamAsync(cancellation.Token).GetAwaiter().GetResult();
            using var reader = new StreamReader(stream, Encoding.UTF8);
            var answer = new StringBuilder();
            string? finish = null;
            bool done = false, repeated = false, valid = true;
            int nextCheck = 1024;
            long receivedBytes = 0;
            try
            {
                string? line;
                while ((line = reader.ReadLineAsync(cancellation.Token).AsTask().GetAwaiter().GetResult()) != null)
                {
                    receivedBytes += Encoding.UTF8.GetByteCount(line) + 1;
                    if (receivedBytes > MaxResponseBytes) { valid = false; break; }
                    if (!line.StartsWith("data:", StringComparison.Ordinal)) continue;
                    string data = line[5..].Trim();
                    if (data == "[DONE]") { done = true; break; }
                    using var json = JsonDocument.Parse(data);
                    var item = json.RootElement;
                    if (item.ValueKind != JsonValueKind.Object || !item.TryGetProperty("choices", out var choices) ||
                        choices.ValueKind != JsonValueKind.Array || choices.GetArrayLength() > 1)
                    { valid = false; break; }
                    if (choices.GetArrayLength() == 0) continue;

                    var choice = choices[0];
                    if (choice.ValueKind != JsonValueKind.Object || finish != null ||
                        !choice.TryGetProperty("delta", out var delta) || delta.ValueKind != JsonValueKind.Object)
                    { valid = false; break; }
                    if (delta.TryGetProperty("content", out var fragment))
                    {
                        if (fragment.ValueKind is not (JsonValueKind.String or JsonValueKind.Null)) { valid = false; break; }
                        if (fragment.ValueKind == JsonValueKind.String) answer.Append(fragment.GetString());
                    }
                    if (choice.TryGetProperty("finish_reason", out var result))
                    {
                        if (result.ValueKind is not (JsonValueKind.String or JsonValueKind.Null)) { valid = false; break; }
                        finish = result.GetString();
                    }
                    if (detectRepetition && answer.Length >= nextCheck)
                    {
                        nextCheck = answer.Length + 512;
                        if (HasIrrecoverableStreamRepetition(answer.ToString()))
                        {
                            repeated = true;
                            cancellation.Cancel();
                            break;
                        }
                    }
                }
            }
            finally
            {
                if (trace != null)
                {
                    var captured = new { choices = new[] { new { finish_reason = finish, message = new { content = answer.ToString() } } },
                        stream_completed = done, stream_interrupted_for_repetition = repeated };
                    trace($"HTTP {(int)response.StatusCode}. Risposta del modello:\n" + JsonSerializer.Serialize(captured));
                }
            }
            if (repeated)
            {
                trace?.Invoke("Generazione interrotta per ripetizione certa; il testo parziale resta nel debug.");
                return (null, RepeatedResponse, true);
            }
            return valid && done ? FinishReading(answer.ToString(), finish, pageCount, detectRepetition, trace)
                : (null, InvalidResponse, false);
        }

        private static (string[]? Pages, string? Warning, bool Truncated) FinishReading(string? text, string? finish,
            int pageCount, bool detectRepetition, Action<string>? trace)
        {
            if (detectRepetition && text != null &&
                (HasRepeatedOutput(text) || finish == "length" && HasRepeatedLayoutBlocks(text)))
                return (null, RepeatedResponse, true);
            if (finish == "length")
                return (null, "La risposta Unlimited-OCR è incompleta perché il modello ha raggiunto il limite di testo. Verificare manualmente il documento.", true);
            if (finish != "stop" || text == null) return (null, InvalidResponse, false);
            if (trace != null)
            {
                int graphics = Regex.Matches(text, @"<BLOCK>(?:image|figure|picture|chart|img|seal)(?:\s*\[|\s*<FORK>)", Options, RegexTimeout).Count;
                if (graphics > 0) trace($"Blocchi grafici o timbri esclusi dal testo: {graphics}. Verificare le coordinate nella risposta grezza.");
                foreach (Match seal in Regex.Matches(text, @"<BLOCK>seal(?:\s*\[[^]]*\])?\s*<FORK>(?<text>[\s\S]*?)(?=<BLOCK>|<PAGE>|\z)", Options, RegexTimeout))
                {
                    string sealText = WebUtility.HtmlDecode(seal.Groups["text"].Value).Trim();
                    if (sealText.Length > 0) trace("Testo OCR attribuito a un timbro, escluso dalla validazione:\n" + sealText);
                }
            }
            var pages = ParsePages(text, pageCount);
            return pages == null ? (null, InvalidResponse, false) : (pages, null, false);
        }

        private static bool HasIrrecoverableStreamRepetition(string text)
        {
            if (text.Contains(new string('<', 45), StringComparison.Ordinal)) return true;
            // Only interrupt on complete blocks repeating the exact same text and rectangle.
            // Repeated rows at different positions may belong to a legitimate table.
            var blocks = Regex.Matches(text, @"<BLOCK>[a-z_]+\s*\[\s*(?:\d{1,5}\s*,\s*){3}\d{1,5}\s*\]\s*<FORK>[\s\S]{1,1024}?(?=<BLOCK>|<PAGE>)",
                Options, RegexTimeout).Cast<Match>().TakeLast(68).ToArray();
            for (int period = 1; period <= 4 && blocks.Length >= 64 + period; period++)
            {
                int start = blocks.Length - 64;
                bool repeats = Enumerable.Range(start, 64).All(i => blocks[i].Index == blocks[i - 1].Index + blocks[i - 1].Length &&
                    blocks[i].Value == blocks[i - period].Value);
                if (repeats) return true;
            }
            return false;
        }

        private static bool HasRepeatedOutput(string text)
        {
            // A machine-readable travel-document row has at most 44 characters.
            // Fillers within a row are legitimate; a longer uninterrupted run cannot
            // be a complete row, even when the response finished with "stop".
            if (text.Contains(new string('<', 45), StringComparison.Ordinal)) return true;
            string tail = text.Length > 8192 ? text[^8192..] : text;
            return Regex.IsMatch(tail, @"(?s)(.{8,80}?)\1{7,}", RegexOptions.CultureInvariant, RegexTimeout);
        }

        private static bool HasRepeatedLayoutBlocks(string text)
        {
            // Detect pathological loops even when the model changes each bounding box.
            // This signal is used only for output already marked incomplete; complete
            // documents with repeated rows continue through the ordinary parser.
            var blocks = new List<string?>();
            int position = 0;
            while (true)
            {
                int start = text.IndexOf("<BLOCK>", position, StringComparison.OrdinalIgnoreCase);
                if (start < 0) break;
                int fork = text.IndexOf("<FORK>", start + 7, StringComparison.OrdinalIgnoreCase);
                int next = text.IndexOf("<BLOCK>", start + 7, StringComparison.OrdinalIgnoreCase);
                if (fork < 0 || next >= 0 && fork > next) break;
                int end = next >= 0 ? next : text.Length;
                string header = text[(start + 7)..fork].Trim();
                int box = header.IndexOf('[');
                if (box >= 0) header = header[..box].Trim();
                int length = end - fork - 6;
                blocks.Add(length > 1024 ? null : header.ToUpperInvariant() + "\n" + text.Substring(fork + 6, length).Trim());
                position = end;
                if (next < 0) break;
            }
            for (int period = 1; period <= 4; period++)
            {
                int repeated = 0;
                for (int i = period; i < blocks.Count; i++)
                {
                    repeated = blocks[i] != null && blocks[i] == blocks[i - period] ? repeated + 1 : 0;
                    if (repeated >= 64) return true;
                }
            }
            return false;
        }

        private static string[]? ParsePages(string raw, int expectedPages)
        {
            raw = Replace(raw, @"<[|｜]/?[a-zA-Z_]+[|｜]>", string.Empty).Trim();
            var markers = Regex.Matches(raw, @"<PAGE>", Options, RegexTimeout);
            if (markers.Count != expectedPages || raw[..markers[0].Index].Trim().Length != 0)
                return null;
            var pages = new string[expectedPages];
            for (var page = 0; page < pages.Length; page++)
            {
                var start = markers[page].Index + markers[page].Length;
                var end = page + 1 < pages.Length ? markers[page + 1].Index : raw.Length;
                var segment = raw[start..end];
                var blocks = Regex.Split(segment, @"<BLOCK>", Options, RegexTimeout);
                if (Replace(blocks[0], @"<MERGE>", string.Empty).Trim().Length != 0) return null;
                var text = new List<string>();
                foreach (var block in blocks.Skip(1))
                {
                    var fork = block.IndexOf("<FORK>", StringComparison.OrdinalIgnoreCase);
                    if (fork < 0) return null;
                    var header = Regex.Match(block[..fork],
                        @"^\s*(?<label>[a-z_]+)(?:\s*(?:<LEVEL\d+>|\[\s*-?\d+(?:\s*[,，]\s*-?\d+){3,}\s*\]))*\s*$", Options, RegexTimeout);
                    if (!header.Success) return null;
                    var label = header.Groups["label"].Value.ToLowerInvariant();
                    if (label.StartsWith("cross_")) label = label[6..];
                    else if (label.StartsWith("append_")) label = label[7..];
                    if (label is "image" or "figure" or "picture" or "chart" or "img" or "seal") continue;
                    if (label is not ("text" or "title" or "header" or "footer" or "page_number" or "table" or
                        "image_caption" or "image_footnote" or "page_footnote" or "equation" or "ref_text" or "aside_text" or "algorithm" or "other"))
                        return null;
                    var rawBody = block[(fork + 6)..];
                    var body = Replace(rawBody, @"<MERGE>", string.Empty);
                    if (Regex.IsMatch(body, @"</?(?:PAGE|BLOCK|FORK|LEVEL)\b", Options, RegexTimeout)) return null;
                    var subjectTable = label == "table" && Regex.IsMatch(body,
                        @"\b(?:RUOLO|LOCATORI|CONDUTTORI)\b", Options, RegexTimeout);
                    var roles = subjectTable ? ReadTableRoles(rawBody) : Array.Empty<string>();
                    body = Replace(body, @"</t[dh]\s*>", " ");
                    body = Replace(body, @"<br\s*/?>|</(?:tr|p|div)\s*>", "\n");
                    // Strip known layout markup, not arbitrary angle-bracket text from the document or MRZ.
                    body = WebUtility.HtmlDecode(Replace(body, @"</?(?:table|thead|tbody|tfoot|tr|th|td|p|div|span|b|strong|i|em|u|sup|sub|br)\b[^>]*>", " "));
                    body = Replace(body, @"[ \t\f\v]+", " ").Trim();
                    // ReadTableRoles proves roles from cells. A flattened table row must not
                    // become a second role claim when an empty or merged cell lost its position.
                    if (label == "table")
                        body = Replace(body, @"(?m)^[ \t]*(?=(?:\d{3}\b|N[.°º]?[ \t]+CODICE\b|(?:LOCATORE|CONDUTTORE)[ \t]*:))", "| ");
                    if (body.Length > 0 && body.ToLowerInvariant() is not ("[non-text]" or "[unreadable]" or "[image]" or "[figure]"))
                        text.Add(body);
                    text.AddRange(roles);
                }
                // Cross/append blocks remain on their original page: no Markdown merge.
                pages[page] = string.Join("\n", text);
            }
            return pages;
        }

        private static IEnumerable<string> ReadTableRoles(string html)
        {
            // Accept just a complete, rectangular table with plain cells and explicit role headings.
            // In particular, colspan and rowspan would make column positions unreliable.
            const string cells = @"(?:<td>[^<]*</td>|<th>[^<]*</th>)";
            const string row = @"<tr>\s*(?:" + cells + @"\s*)+</tr>";
            if (!Regex.IsMatch(html, @"^\s*<table>\s*(?:" + row + @"\s*)+</table>\s*$", Options, RegexTimeout))
                yield break;

            var rows = Regex.Matches(html, row, Options, RegexTimeout).Cast<Match>()
                .Select(match => Regex.Matches(match.Value, @"<t[dh]>([^<]*)</t[dh]>", Options, RegexTimeout)
                    .Cast<Match>().Select(cell => WebUtility.HtmlDecode(cell.Groups[1].Value).Trim()).ToArray())
                .ToArray();
            var headings = rows[0];
            if (rows.Any(columns => columns.Length != headings.Length)) yield break;
            const string fiscalCode = @"^[A-Z]{6}[0-9]{2}[A-Z][0-9]{2}[A-Z][0-9]{3}[A-Z]$";
            if (Regex.IsMatch(string.Join("|", headings),
                @"^N[.°º]?\|CODICE\s+FISCALE\|RUOLO(?:\|N[.°º]?\|CODICE\s+FISCALE\|RUOLO)?$", Options, RegexTimeout))
            {
                foreach (var values in rows.Skip(1))
                {
                    if (values.Any(value => value.Length > 0 && !Regex.IsMatch(value, fiscalCode, Options, RegexTimeout) &&
                        !Regex.IsMatch(value, @"^(?:\d{3}|\d{11}|[ABCD])$", Options, RegexTimeout))) yield break;
                    for (var column = 0; column < values.Length; column += 3)
                        if (Regex.IsMatch(values[column], @"^\d{3}$", Options, RegexTimeout) &&
                            Regex.IsMatch(values[column + 1], fiscalCode, Options, RegexTimeout) &&
                            Regex.IsMatch(values[column + 2], @"^[ABCD]$", Options, RegexTimeout))
                            yield return string.Join(" ", values, column, 3);
                }
                yield break;
            }
            if (headings.Count(value => value.Equals("Locatori", StringComparison.OrdinalIgnoreCase)) != 1 ||
                headings.Count(value => value.Equals("Conduttori", StringComparison.OrdinalIgnoreCase)) != 1)
                yield break;

            var lessor = Array.FindIndex(headings, value => value.Equals("Locatori", StringComparison.OrdinalIgnoreCase));
            var tenant = Array.FindIndex(headings, value => value.Equals("Conduttori", StringComparison.OrdinalIgnoreCase));
            foreach (var values in rows.Skip(1))
            {
                if (values.Any(value => value.Length > 0 && !Regex.IsMatch(value, fiscalCode, Options, RegexTimeout) &&
                    !Regex.IsMatch(value, @"^\d{11}$", Options, RegexTimeout))) yield break;
                if (Regex.IsMatch(values[lessor], fiscalCode, Options, RegexTimeout)) yield return $"Locatore: {values[lessor]}";
                if (Regex.IsMatch(values[tenant], fiscalCode, Options, RegexTimeout)) yield return $"Conduttore: {values[tenant]}";
            }
        }

        private static string Replace(string value, string pattern, string replacement) =>
            Regex.Replace(value, pattern, replacement, Options, RegexTimeout);
    }
}

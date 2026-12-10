using System.Data;
using System.Data.SqlClient;
using System.Globalization;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Xml.Linq;

namespace ProcedureNet7;

internal sealed record EsitoVerificaSerbenco(string CodiceFiscale, bool Ok, string Dettaglio);

internal sealed class VerificaSerbencoApi
{
    private sealed record Risposta(bool? Success, int? Code, string? Message, bool? Indeterminate);

    private readonly HttpClient client;
    private readonly Uri endpoint;
    private bool accessoNegato;

    internal VerificaSerbencoApi(HttpClient client, Uri endpoint, string chiave)
    {
        this.client = client;
        this.endpoint = endpoint;
        client.DefaultRequestHeaders.Add("X-Serbenco-Verifica-Key", chiave);
    }

    internal static HttpClient CreaClient() =>
        new(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false })
        {
            Timeout = TimeSpan.FromMinutes(2),
            MaxResponseContentBufferSize = 32768
        };

    internal static VerificaSerbencoApi DaAmbiente(HttpClient client, SqlConnection connessione)
    {
        string? endpoint = Environment.GetEnvironmentVariable("VerificaDomanda__Endpoint");
        string? chiave = Environment.GetEnvironmentVariable("VerificaDomanda__ApiKey")?.Trim();
        if (string.IsNullOrWhiteSpace(endpoint) && string.IsNullOrWhiteSpace(chiave))
        {
            string? percorso = ImpostazionePostazione("VerificaDomanda__ConfigFile");
            if (!string.IsNullOrWhiteSpace(percorso))
            {
                using var file = File.OpenRead(percorso);
                var variabili = XDocument.Load(file).Descendants("aspNetCore").SingleOrDefault()?
                    .Element("environmentVariables")?.Elements("environmentVariable");
                string? Leggi(string nome) =>
                    (string?)variabili?.SingleOrDefault(v => (string?)v.Attribute("name") == nome)?.Attribute("value");
                endpoint = Leggi("VerificaDomanda__Endpoint");
                chiave = Leggi("VerificaDomanda__ApiKey")?.Trim();
            }
        }
        if (string.IsNullOrEmpty(chiave) || chiave.Any(char.IsControl) ||
            !Uri.TryCreate(endpoint, UriKind.Absolute, out var url) ||
            !(url.Scheme == Uri.UriSchemeHttps || url.IsLoopback && url.Scheme == Uri.UriSchemeHttp))
            throw new InvalidOperationException("Configurare VerificaDomanda__ConfigFile con il percorso del web.config di Serbenco oppure impostare VerificaDomanda__Endpoint e VerificaDomanda__ApiKey.");

        // L'API riceve solo un ID numerico, che può riferirsi ad altri studenti in un altro database.
        string database = $"{connessione.DataSource}/{connessione.Database}";
        if (!string.Equals(ImpostazionePostazione("VerificaDomanda__Database")?.Trim(),
                database, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException($"La connessione attiva ({database}) deve corrispondere al server/database dell’API configurato in VerificaDomanda__Database.");
        return new VerificaSerbencoApi(client, url, chiave);
    }

    private static string? ImpostazionePostazione(string nome) =>
        Environment.GetEnvironmentVariable(nome) ?? Environment.GetEnvironmentVariable(nome, EnvironmentVariableTarget.User);

    private static bool CodiceValido(string codice) =>
        codice.Length == 16 && codice.All(char.IsAsciiLetterOrDigit);

    internal static async Task<Dictionary<string, int?>> LeggiDomandeAsync(
        SqlConnection connessione, string anno, IEnumerable<string> codici)
    {
        var domande = new Dictionary<string, int?>(StringComparer.OrdinalIgnoreCase);
        foreach (var gruppo in codici.Where(CodiceValido).Distinct().Chunk(500))
        {
            using var comando = connessione.CreateCommand();
            comando.Parameters.Add("@anno", SqlDbType.Char, 8).Value = anno;
            var parametri = new List<string>(gruppo.Length);
            foreach (var cf in gruppo)
            {
                string nome = "@cf" + parametri.Count;
                comando.Parameters.Add(nome, SqlDbType.Char, 16).Value = cf;
                parametri.Add(nome);
            }
            comando.CommandText = $"""
                SELECT Cod_fiscale, CASE WHEN COUNT_BIG(*) = 1 THEN MIN(Id_Domanda) END
                FROM dbo.Domanda
                WHERE Anno_accademico = @anno AND Tipo_bando IN ('LZ', 'L2')
                    AND Cod_fiscale IN ({string.Join(", ", parametri)})
                GROUP BY Cod_fiscale
                """;
            using var reader = await comando.ExecuteReaderAsync();
            while (await reader.ReadAsync())
                domande.Add(reader.GetString(0).Trim(), reader.IsDBNull(1) ? null : reader.GetInt32(1));
        }
        return domande;
    }

    internal async Task<EsitoVerificaSerbenco> VerificaCodiceAsync(string cf, IReadOnlyDictionary<string, int?> domande)
    {
        if (!CodiceValido(cf))
            return new(cf, false, "Verifica non avviata. Codice fiscale mancante o non valido.");
        if (!domande.TryGetValue(cf, out int? idDomanda))
            return new(cf, false, "Verifica non avviata. Nessuna domanda LZ/L2 per l’anno selezionato.");
        if (idDomanda == null)
            return new(cf, false, "Verifica non avviata. Più domande LZ/L2 per l’anno selezionato.");

        const string negato = "Verifica non avviata. Accesso all’API negato.";
        if (accessoNegato)
            return new(cf, false, negato);
        try
        {
            using var form = new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["idDomanda"] = idDomanda.Value.ToString(CultureInfo.InvariantCulture)
            });
            using var risposta = await client.PostAsync(endpoint, form);
            if (risposta.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
            {
                accessoNegato = true;
                return new(cf, false, negato);
            }
            if (risposta.Content.Headers.ContentType?.MediaType == "application/json")
            {
                var esito = await risposta.Content.ReadFromJsonAsync<Risposta>();
                if (risposta.StatusCode == HttpStatusCode.OK && esito is { Success: true, Code: 0, Indeterminate: false })
                    return new(cf, true, "Verifica eseguita.");
                if (risposta.StatusCode == HttpStatusCode.OK && esito is { Success: false, Code: -1, Indeterminate: false })
                    return new(cf, false, "Verifica non riuscita (codice -1).");
                if (risposta.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.Conflict or HttpStatusCode.ServiceUnavailable
                    && esito is { Success: false, Code: null, Indeterminate: false } && !string.IsNullOrWhiteSpace(esito.Message))
                    return new(cf, false, "Verifica non avviata. " + esito.Message);
            }
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or IOException or JsonException or InvalidOperationException)
        {
            // Una chiamata interrotta può aver già eseguito la Verifica sul server.
        }
        return new(cf, false, "Esito della Verifica da accertare. Controllare in SerbencoWEB prima di rilanciarla.");
    }
}

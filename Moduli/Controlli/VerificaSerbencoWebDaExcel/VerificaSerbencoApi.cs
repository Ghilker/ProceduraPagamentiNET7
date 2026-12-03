using System.Data.SqlClient;
using System.Globalization;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Xml.Linq;

namespace ProcedureNet7;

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

    internal async Task<EsitoVerificaExcel> VerificaAsync(string cf, int idDomanda)
    {
        const string negato = "Verifica non avviata. Accesso all’API negato.";
        if (accessoNegato)
            return new(cf, false, negato);
        try
        {
            using var form = new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["idDomanda"] = idDomanda.ToString(CultureInfo.InvariantCulture)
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

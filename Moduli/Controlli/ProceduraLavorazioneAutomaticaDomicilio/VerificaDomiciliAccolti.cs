using System.Data.SqlClient;
using System.Text;
using System.Xml;
using DomicilioAutomation;

namespace ProcedureNet7;

internal static class VerificaDomiciliAccolti
{
    internal static async Task<(int Ok, int Nok)> EseguiAsync(
        IReadOnlyList<IstanzaDomicilioRecord> istanze, IReadOnlyList<DomicilioAutomationResult> risultati,
        SqlConnection connessione, string anno, string percorsoLog)
    {
        var accolte = risultati.Where(r => r.Outcome == "ACCOLTA").Select(r => r.NumIstanza).ToHashSet();
        var studenti = istanze.Where(i => accolte.Contains(i.NumIstanza))
            .OrderBy(i => i.NumIstanza)
            .GroupBy(i => i.CodFiscale.Trim().ToUpperInvariant())
            .ToList();

        using var file = new FileStream(percorsoLog, FileMode.CreateNew, FileAccess.Write, FileShare.Read);
        using var log = new StreamWriter(file, new UTF8Encoding(true)) { AutoFlush = true };
        log.WriteLine("CODICE_FISCALE;ISTANZE_ACCOLTE;ESITO;DETTAGLIO");
        if (studenti.Count == 0)
            return (0, 0);

        void ScriviEsito(IGrouping<string, IstanzaDomicilioRecord> studente, EsitoVerificaSerbenco esito)
        {
            string numeri = string.Join(", ", studente.Select(i => i.NumIstanza));
            log.WriteLine(string.Join(";", DomicilioAutomaticReport.Escape(studente.Key), numeri,
                esito.Ok ? "OK" : "NOK", DomicilioAutomaticReport.Escape(esito.Dettaglio)));
        }

        using var client = VerificaSerbencoApi.CreaClient();
        VerificaSerbencoApi api;
        Dictionary<string, int?> domande;
        try
        {
            api = VerificaSerbencoApi.DaAmbiente(client, connessione);
            domande = await VerificaSerbencoApi.LeggiDomandeAsync(connessione, anno, studenti.Select(s => s.Key));
        }
        catch (Exception ex) when (ex is InvalidOperationException or SqlException or IOException or
            UnauthorizedAccessException or XmlException or ArgumentException or FormatException or System.Security.SecurityException)
        {
            var motivo = ex switch
            {
                SqlException => "Ricerca delle domande nel database non riuscita.",
                InvalidOperationException => ex.Message,
                _ => "Impossibile leggere la configurazione dell’API SerbencoWEB."
            };
            foreach (var studente in studenti)
                ScriviEsito(studente, new(studente.Key, false, "Verifica non avviata. " + motivo));
            return (0, studenti.Count);
        }

        int ok = 0;
        foreach (var studente in studenti)
        {
            var esito = await api.VerificaCodiceAsync(studente.Key, domande);
            ScriviEsito(studente, esito);
            if (esito.Ok) ok++;
        }
        return (ok, studenti.Count - ok);
    }
}

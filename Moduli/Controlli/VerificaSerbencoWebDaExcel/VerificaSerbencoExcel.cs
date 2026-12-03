using System.Data;
using System.Data.SqlClient;
using ClosedXML.Excel;

namespace ProcedureNet7;

internal sealed record EsitoVerificaExcel(string CodiceFiscale, bool Ok, string Dettaglio);

internal static class VerificaSerbencoExcel
{
    internal static List<string> LeggiCodici(string percorso)
    {
        using var libro = new XLWorkbook(percorso);
        var foglio = libro.Worksheet(1);
        var prima = foglio.FirstRowUsed(XLCellsUsedOptions.Contents)
            ?? throw new InvalidDataException("Il primo foglio è vuoto.");
        var intestazioni = prima.CellsUsed(XLCellsUsedOptions.Contents)
            .Where(c => c.GetString().Trim().Replace(" ", "").Replace("_", "").ToUpperInvariant()
                is "CF" or "CODICEFISCALE" or "CODFISCALE")
            .ToList();
        int colonna;
        if (intestazioni.Count == 1)
            colonna = intestazioni[0].Address.ColumnNumber;
        else if (intestazioni.Count == 0 && foglio.ColumnsUsed(XLCellsUsedOptions.Contents).Count() == 1)
            colonna = prima.FirstCellUsed()!.Address.ColumnNumber;
        else
            throw new InvalidDataException("Indicare una sola colonna con intestazione «Codice fiscale» nel primo foglio.");

        var codici = foglio.RowsUsed(XLCellsUsedOptions.Contents)
            .Skip(intestazioni.Count)
            .Select(r => r.Cell(colonna).GetString().Trim().ToUpperInvariant())
            .ToList();
        if (codici.Count == 0)
            throw new InvalidDataException("Il primo foglio non contiene studenti.");
        if (codici.Count >= XLHelper.MaxRowNumber)
            throw new InvalidDataException("Dividere l’elenco in due file per lasciare spazio all’intestazione del report.");
        return codici;
    }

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

    internal static async Task<List<EsitoVerificaExcel>> EseguiAsync(
        IReadOnlyList<string> codici, IReadOnlyDictionary<string, int?> domande,
        VerificaSerbencoApi api, IProgress<int>? avanzamento = null)
    {
        var righe = new List<EsitoVerificaExcel>(codici.Count);
        var giaVerificati = new Dictionary<string, EsitoVerificaExcel>();
        int ultimoAvanzamento = -1;
        foreach (var cf in codici)
        {
            if (!giaVerificati.TryGetValue(cf, out var riga))
            {
                if (!CodiceValido(cf))
                    riga = new(cf, false, "Verifica non avviata. Codice fiscale mancante o non valido.");
                else if (!domande.TryGetValue(cf, out int? idDomanda))
                    riga = new(cf, false, "Verifica non avviata. Nessuna domanda LZ/L2 per l’anno selezionato.");
                else if (idDomanda == null)
                    riga = new(cf, false, "Verifica non avviata. Più domande LZ/L2 per l’anno selezionato.");
                else
                    riga = await api.VerificaAsync(cf, idDomanda.Value);
                giaVerificati.Add(cf, riga);
            }
            righe.Add(riga);
            int percentuale = (int)(100L * righe.Count / codici.Count);
            if (percentuale != ultimoAvanzamento)
            {
                avanzamento?.Report(percentuale);
                ultimoAvanzamento = percentuale;
            }
        }
        return righe;
    }

    internal static void ScriviEsiti(Stream destinazione, IReadOnlyList<EsitoVerificaExcel> righe)
    {
        using var libro = new XLWorkbook();
        var foglio = libro.AddWorksheet("Esiti");
        foglio.Cell(1, 1).Value = "Codice fiscale";
        foglio.Cell(1, 2).Value = "Esito";
        foglio.Cell(1, 3).Value = "Dettaglio";
        for (int i = 0; i < righe.Count; i++)
        {
            var riga = righe[i];
            foglio.Cell(i + 2, 1).Value = riga.CodiceFiscale;
            foglio.Cell(i + 2, 2).Value = riga.Ok ? "OK" : "NOK";
            foglio.Cell(i + 2, 3).Value = riga.Dettaglio;
        }
        foglio.Range("A1:C1").Style.Font.Bold = true;
        foglio.RangeUsed()!.SetAutoFilter();
        foglio.SheetView.FreezeRows(1);
        foglio.Column(1).Width = 23;
        foglio.Column(2).Width = 10;
        foglio.Column(3).Width = 82;
        libro.SaveAs(destinazione);
    }
}

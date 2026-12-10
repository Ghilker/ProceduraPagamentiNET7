using ClosedXML.Excel;

namespace ProcedureNet7;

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

    internal static async Task<List<EsitoVerificaSerbenco>> EseguiAsync(
        IReadOnlyList<string> codici, IReadOnlyDictionary<string, int?> domande,
        VerificaSerbencoApi api, IProgress<int>? avanzamento = null)
    {
        var righe = new List<EsitoVerificaSerbenco>(codici.Count);
        var giaVerificati = new Dictionary<string, EsitoVerificaSerbenco>();
        int ultimoAvanzamento = -1;
        foreach (var cf in codici)
        {
            if (!giaVerificati.TryGetValue(cf, out var riga))
            {
                riga = await api.VerificaCodiceAsync(cf, domande);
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

    internal static void ScriviEsiti(Stream destinazione, IReadOnlyList<EsitoVerificaSerbenco> righe)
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

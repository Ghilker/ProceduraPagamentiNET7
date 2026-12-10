using ClosedXML.Excel;

namespace ProcedureNet7;

internal static class ExcelVincitoriCi
{
    private const string FormatoEuro = "#,##0.00 \"€\"";

    internal static void Salva(string percorso, string anno, VincitoriCi vincitori)
    {
        using var libro = new XLWorkbook();
        var foglio = libro.Worksheets.Add("Vincitori CI");
        var titolo = foglio.Range("A1:N1").Merge();
        titolo.FirstCell().Value = $"Da idonei a vincitori - Contributo mobilità internazionale {anno[..4]}/{anno[4..]}";
        titolo.Style.Font.Bold = true;
        titolo.Style.Font.FontSize = 16;
        titolo.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
        foglio.Row(1).Height = 24;

        string[] intestazioni =
        {
            "Posizione", "Codice studente", "Num. domanda", "Codice fiscale", "Cognome", "Nome",
            "Tipologia studente", "ISEEDSU", "Coefficiente di merito", "In attesa di esser selezionato",
            "Durata mobilità", "Importo in base alla durata del soggiorno", "Spese viaggio", "Importo attribuito"
        };
        double[] larghezze = { 11, 14, 14, 21, 24, 24, 18, 17, 15, 16, 12, 21, 16, 19 };
        for (int i = 0; i < intestazioni.Length; i++)
        {
            foglio.Cell(3, i + 1).Value = intestazioni[i];
            foglio.Column(i + 1).Width = larghezze[i];
        }
        var intestazione = foglio.Range("A3:N3");
        intestazione.Style.Font.Bold = true;
        intestazione.Style.Font.FontColor = XLColor.White;
        intestazione.Style.Fill.BackgroundColor = XLColor.FromHtml("#4472C4");
        intestazione.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
        intestazione.Style.Alignment.Vertical = XLAlignmentVerticalValues.Center;
        intestazione.Style.Alignment.WrapText = true;
        foglio.Row(3).Height = 48;

        int riga = 4;
        ScriviGruppo(foglio, ref riga, vincitori.AnniSuccessivi, "Anni Successivi");
        ScriviGruppo(foglio, ref riga, vincitori.PrimiAnni, "Primi Anni");
        foglio.Range(riga, 1, riga, 11).Merge().FirstCell().Value = "Totale";
        for (int col = 12; col <= 14; col++)
        {
            var cella = foglio.Cell(riga, col);
            if (riga == 4)
                cella.Value = 0;
            else
                cella.FormulaA1 = $"SUM({foglio.Cell(4, col).Address}:{foglio.Cell(riga - 1, col).Address})";
        }
        var totale = foglio.Range(riga, 1, riga, 14);
        totale.Style.Font.Bold = true;
        totale.Style.Border.TopBorder = XLBorderStyleValues.Medium;
        foglio.Row(riga).Height = 21;
        foglio.Range(4, 12, riga, 14).Style.NumberFormat.Format = FormatoEuro;
        if (riga > 4)
        {
            foglio.Range(4, 8, riga - 1, 8).Style.NumberFormat.Format = FormatoEuro;
            foglio.Range(4, 9, riga - 1, 9).Style.NumberFormat.Format = "0.00#";
            foglio.Range(4, 1, riga - 1, 14).Style.Border.InsideBorder = XLBorderStyleValues.Thin;
        }
        foglio.PageSetup.PageOrientation = XLPageOrientation.Landscape;
        foglio.PageSetup.FitToPages(1, 0);
        foglio.PageSetup.SetRowsToRepeatAtTop(1, 3);

        string temporaneo = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(percorso))!, Path.GetRandomFileName());
        var stream = new FileStream(temporaneo, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None);
        try
        {
            using (stream)
                libro.SaveAs(stream, new SaveOptions { EvaluateFormulasBeforeSaving = true });
            File.Move(temporaneo, percorso, overwrite: true);
        }
        finally
        {
            File.Delete(temporaneo);
        }
    }

    private static void ScriviGruppo(IXLWorksheet foglio, ref int riga, IReadOnlyList<CandidatoCi> gruppo, string tipologia)
    {
        for (int i = 0; i < gruppo.Count; i++, riga++)
        {
            var candidato = gruppo[i];
            foglio.Cell(riga, 1).Value = i + 1;
            foglio.Cell(riga, 2).Value = candidato.CodiceStudente;
            foglio.Cell(riga, 3).Value = candidato.Domanda;
            foglio.Cell(riga, 4).Value = candidato.CodiceFiscale;
            foglio.Cell(riga, 5).Value = candidato.Cognome;
            foglio.Cell(riga, 6).Value = candidato.Nome;
            foglio.Cell(riga, 7).Value = tipologia;
            if (candidato.Isee.HasValue)
                foglio.Cell(riga, 8).Value = candidato.Isee.Value;
            if (candidato.Merito.HasValue)
                foglio.Cell(riga, 9).Value = candidato.Merito.Value;
            if (candidato.InAttesa)
                foglio.Cell(riga, 10).Value = "SI";
            if (!candidato.InAttesa && candidato.Durata.HasValue)
            {
                foglio.Cell(riga, 11).Value = candidato.MesiFinanziati;
                foglio.Cell(riga, 12).FormulaA1 = $"{CandidatoCi.TariffaMensile}*K{riga}";
            }
            else
                foglio.Cell(riga, 12).Value = candidato.ImportoBase;
            foglio.Cell(riga, 13).Value = CandidatoCi.SpeseViaggio;
            foglio.Cell(riga, 14).FormulaA1 = $"L{riga}+M{riga}";
        }
    }
}

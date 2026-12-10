namespace ProcedureNet7;

internal sealed class FormVincitoriContributoIntegrativo : Form
{
    private readonly MasterForm master;
    private readonly TextBox anno = new() { PlaceholderText = "20252026" };
    private readonly NumericUpDown fondo = new()
    {
        DecimalPlaces = 2,
        ThousandsSeparator = true,
        Maximum = 9_999_999_999.99m
    };

    internal FormVincitoriContributoIntegrativo(MasterForm master)
    {
        this.master = master;
        FormBorderStyle = FormBorderStyle.None;
        Dock = DockStyle.Fill;

        var titolo = new Label { Text = "Vincitori del contributo integrativo", AutoSize = true, Location = new Point(16, 16) };
        var lblAnno = new Label { Text = "Anno accademico", AutoSize = true, Location = new Point(16, 61) };
        var lblFondo = new Label { Text = "Fondo disponibile (€)", AutoSize = true, Location = new Point(16, 101) };
        anno.SetBounds(180, 57, 150, 26);
        fondo.SetBounds(180, 97, 150, 26);
        var avvia = new Button { Text = "Genera Excel…" };
        avvia.SetBounds(16, 148, 135, 32);
        avvia.Click += GeneraExcel;
        Controls.AddRange(new Control[] { titolo, lblAnno, anno, lblFondo, fondo, avvia });
    }

    private void GeneraExcel(object? sender, EventArgs e)
    {
        string aa = anno.Text.Trim();
        if (aa.Length == 9 && aa[4] == '/')
            aa = aa.Remove(4, 1);
        if (aa.Length != 8 || !aa.All(char.IsAsciiDigit) || int.Parse(aa[4..]) != int.Parse(aa[..4]) + 1)
        {
            MessageBox.Show(this, "Inserire due anni consecutivi, per esempio 20252026.");
            anno.Focus();
            return;
        }
        decimal importo = fondo.Value;
        if (importo <= 0 || decimal.Round(importo, 2) != importo)
        {
            MessageBox.Show(this, "Inserire un fondo maggiore di zero con al massimo due decimali.");
            fondo.Focus();
            return;
        }
        using var dialog = new SaveFileDialog
        {
            Title = "Salva l’elenco dei vincitori",
            Filter = "File Excel (*.xlsx)|*.xlsx",
            DefaultExt = "xlsx",
            FileName = $"Vincitori CI {aa[..4]}-{aa[4..]}.xlsx"
        };
        if (dialog.ShowDialog(this) != DialogResult.OK)
            return;

        string percorso = dialog.FileName;
        master.RunBackgroundWorker(connessione =>
        {
            var idonei = VincitoriContributoIntegrativo.LeggiIdonei(connessione, aa);
            var vincitori = VincitoriContributoIntegrativo.Seleziona(idonei, importo);
            ExcelVincitoriCi.Salva(percorso, aa, vincitori);
            Logger.LogInfo(100, $"Vincitori CI {aa}: {vincitori.AnniSuccessivi.Count} anni successivi, "
                + $"{vincitori.PrimiAnni.Count} primi anni. File salvato in {percorso}");
        });
    }
}

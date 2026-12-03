using System.Data;
using System.Net.Http;

namespace ProcedureNet7;

internal sealed class FormVerificaSerbencoWebDaExcel : Form
{
    private const string FiltroExcel = "File Excel (*.xlsx)|*.xlsx";
    private readonly MasterForm master;
    private readonly TextBox anno = new() { PlaceholderText = "20252026" };
    private readonly TextBox sorgente = new() { ReadOnly = true };
    private readonly Button avvia = new() { Text = "Avvia verifica" };
    private readonly Label stato = new() { AutoEllipsis = true };

    internal FormVerificaSerbencoWebDaExcel(MasterForm master)
    {
        this.master = master;
        FormBorderStyle = FormBorderStyle.None;
        Dock = DockStyle.Fill;
        var titolo = new Label { Text = "Verifica SerbencoWEB da Excel", AutoSize = true };
        titolo.Location = new Point(16, 16);
        var etichettaAnno = new Label { Text = "Anno accademico", AutoSize = true, Location = new Point(16, 60) };
        anno.SetBounds(160, 56, 110, 26);
        var etichettaFile = new Label { Text = "Elenco studenti (.xlsx)", AutoSize = true, Location = new Point(16, 104) };
        sorgente.SetBounds(160, 100, 440, 26);
        var sfoglia = new Button { Text = "Sfoglia…" };
        sfoglia.SetBounds(610, 98, 100, 30);
        sfoglia.Click += (_, _) =>
        {
            using var dialog = new OpenFileDialog { Filter = FiltroExcel };
            if (dialog.ShowDialog(this) == DialogResult.OK)
                sorgente.Text = dialog.FileName;
        };
        var guida = new Label
        {
            Text = "Primo foglio Excel. Usa una colonna «Codice fiscale» oppure un elenco a colonna singola senza intestazione.",
            Location = new Point(16, 145),
            Size = new Size(740, 45)
        };
        avvia.SetBounds(16, 195, 145, 34);
        avvia.Click += Avvia;
        stato.SetBounds(16, 247, 740, 65);
        Controls.AddRange(new Control[] { titolo, etichettaAnno, anno, etichettaFile, sorgente, sfoglia, guida, avvia, stato });
    }

    private async void Avvia(object? sender, EventArgs e)
    {
        string aa = anno.Text.Trim();
        if (aa.Length == 9 && aa[4] == '/')
            aa = aa.Remove(4, 1);
        if (aa.Length != 8 || !aa.All(char.IsAsciiDigit) || int.Parse(aa[4..]) != int.Parse(aa[..4]) + 1)
        {
            stato.Text = "Inserire due anni consecutivi, per esempio 20252026.";
            return;
        }
        if (!File.Exists(sorgente.Text))
        {
            stato.Text = "Selezionare il file Excel con i codici fiscali.";
            return;
        }
        if (master.MainConnection is not { State: ConnectionState.Open } connessione)
        {
            stato.Text = "Connettersi al database usato dalla Verifica di SerbencoWEB.";
            return;
        }

        bool occupato = false;
        try
        {
            master.SetProcedureBusy(true);
            occupato = true;
            master.FormClosing += AttendiVerifica;
            Enabled = false;
            using var client = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false })
            {
                Timeout = TimeSpan.FromMinutes(2),
                MaxResponseContentBufferSize = 32768
            };
            var api = VerificaSerbencoApi.DaAmbiente(client, connessione);
            string ingresso = sorgente.Text;
            stato.Text = "Lettura dell’elenco e ricerca delle domande…";
            var codici = await Task.Run(() => VerificaSerbencoExcel.LeggiCodici(ingresso));
            var domande = await VerificaSerbencoExcel.LeggiDomandeAsync(connessione, aa, codici);
            using var dialog = new SaveFileDialog
            {
                Title = "Scegliere un nuovo file per gli esiti e avviare la Verifica",
                Filter = FiltroExcel, DefaultExt = "xlsx", OverwritePrompt = false,
                FileName = $"Esiti_Verifica_{aa}_{DateTime.Now:yyyyMMdd_HHmmss}.xlsx",
                InitialDirectory = Path.GetDirectoryName(ingresso)
            };
            using var file = ScegliNuovoFile(dialog);
            if (file == null)
            {
                stato.Text = "Verifica non avviata.";
                return;
            }

            var avanzamento = new Progress<int>(p => stato.Text = $"Verifica in corso… {p}%");
            var esiti = await Task.Run(() => VerificaSerbencoExcel.EseguiAsync(codici, domande, api, avanzamento));
            string percorso = file.Name;
            FileStream destinazione = file;
            while (true)
            {
                try
                {
                    using (destinazione)
                        await Task.Run(() => VerificaSerbencoExcel.ScriviEsiti(destinazione, esiti));
                    break;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    MessageBox.Show(master, $"Salvataggio non riuscito. Scegliere un altro file per salvare gli esiti già elaborati.\n{ex.Message}");
                    var nuovo = ScegliNuovoFile(dialog);
                    if (nuovo == null)
                    {
                        stato.Text = "Verifiche elaborate. Salvataggio degli esiti annullato.";
                        return;
                    }
                    destinazione = nuovo;
                    percorso = nuovo.Name;
                }
            }
            int ok = esiti.Count(r => r.Ok);
            stato.Text = $"{esiti.Count} righe. OK {ok}, NOK {esiti.Count - ok}. File salvato in {percorso}";
            Logger.LogInfo(100, stato.Text);
        }
        catch (Exception ex)
        {
            stato.Text = ex.Message;
            Logger.LogError(null, stato.Text);
        }
        finally
        {
            if (occupato)
            {
                Enabled = true;
                master.FormClosing -= AttendiVerifica;
                master.SetProcedureBusy(false);
            }
        }
    }

    private FileStream? ScegliNuovoFile(SaveFileDialog dialog)
    {
        while (dialog.ShowDialog(master) == DialogResult.OK)
        {
            try
            {
                return new FileStream(dialog.FileName, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                MessageBox.Show(master, $"Scegliere un nuovo file in una cartella scrivibile.\n{ex.Message}");
            }
        }
        return null;
    }

    private void AttendiVerifica(object? sender, FormClosingEventArgs e)
    {
        e.Cancel = true;
        stato.Text = "Attendere il salvataggio degli esiti prima di chiudere.";
    }
}

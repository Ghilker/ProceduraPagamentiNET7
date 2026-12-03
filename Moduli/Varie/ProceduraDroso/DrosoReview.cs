using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using Docnet.Core;
using Docnet.Core.Converters;
using Docnet.Core.Models;

namespace ProcedureNet7;

internal static class DrosoReview
{
    internal static void ShowFields(Form owner, DrosoSession session, DrosoDocument document)
    {
        using var form = new Form { Text = $"Confronto dati · {document.IdAllegato}", Size = new Size(1100, 710), StartPosition = FormStartPosition.CenterParent };
        var tabs = new TableLayoutPanel { Dock = DockStyle.Fill, RowCount = 3, ColumnCount = 1 };
        tabs.RowStyles.Add(new(SizeType.Percent, 43)); tabs.RowStyles.Add(new(SizeType.AutoSize)); tabs.RowStyles.Add(new(SizeType.Percent, 57));
        var grid = new DataGridView { Dock = DockStyle.Fill, ReadOnly = true, AllowUserToAddRows = false,
            AutoGenerateColumns = true, RowHeadersVisible = false, MultiSelect = false,
            SelectionMode = DataGridViewSelectionMode.FullRowSelect, AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill };
        grid.DataSource = document.Fields.OrderBy(f => f.Esito is DrosoFieldOutcome.Coincide or DrosoFieldOutcome.NonApplicabile).ToList();
        grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "NotaUfficio", HeaderText = "Nota ufficio" });
        grid.CellFormatting += (_, e) =>
        {
            if (e.RowIndex < 0 || grid.Rows[e.RowIndex].DataBoundItem is not DrosoField f) return;
            if (e.ColumnIndex == grid.Columns["NotaUfficio"]!.Index)
            { e.Value = document.FieldNote(f); e.FormattingApplied = true; }
            else if (grid.Columns[e.ColumnIndex].DataPropertyName == nameof(DrosoField.Esito) && f.Esito == DrosoFieldOutcome.DaRettificare)
            { e.Value = document.AppliedStatus == "05" ? "Rettifica salvata" : "Rettifica proposta"; e.FormattingApplied = true; }
        };
        tabs.Controls.Add(grid, 0, 0);
        var bar = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true };
        var page = new NumericUpDown { Minimum = 1, Maximum = Math.Max(1, document.Pages), Width = 60 };
        bar.Controls.Add(new Label { Text = "Pagina", AutoSize = true }); bar.Controls.Add(page);
        var annotate = new Button { AutoSize = true, Text = "Annota campo selezionato" }; bar.Controls.Add(annotate);
        annotate.Click += (_, _) =>
        {
            if (grid.CurrentRow?.DataBoundItem is not DrosoField field) return;
            using var editor = new Form { Text = $"Nota ufficio · {field.Campo}", ClientSize = new Size(480, 150), StartPosition = FormStartPosition.CenterParent };
            var note = new TextBox { Multiline = true, MaxLength = 1000, Dock = DockStyle.Fill, Text = document.FieldNote(field) };
            var save = new Button { Text = "Salva nella sessione", Dock = DockStyle.Bottom, DialogResult = DialogResult.OK };
            editor.Controls.Add(note); editor.Controls.Add(save);
            if (editor.ShowDialog(form) != DialogResult.OK) return;
            string key = DrosoDocument.ReviewKey(field), previous = document.FieldNote(field);
            if (note.Text.Trim().Length == 0) document.FieldReviews.Remove(key); else document.FieldReviews[key] = note.Text.Trim();
            try { session.Save(); grid.InvalidateRow(grid.CurrentRow.Index); }
            catch (Exception ex)
            {
                if (previous.Length == 0) document.FieldReviews.Remove(key); else document.FieldReviews[key] = previous;
                MessageBox.Show(editor.Owner ?? form, ex.Message, "Salvataggio nota", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        };
        var message = new Label { Text = document.StatusReason, AutoSize = true, MaximumSize = new Size(850, 0) };
        bar.Controls.Add(message); tabs.Controls.Add(bar, 0, 1);
        var preview = new PictureBox { Dock = DockStyle.Fill, SizeMode = PictureBoxSizeMode.Zoom, BackColor = Color.White };
        tabs.Controls.Add(preview, 0, 2); form.Controls.Add(tabs);
        void Render()
        {
            var old = preview.Image; preview.Image = null; old?.Dispose();
            try
            {
                if (!File.Exists(document.Path) || !string.Equals(DrosoSession.Hash(document.Path), document.Sha256, StringComparison.OrdinalIgnoreCase))
                {
                    message.Text = "Originale della sessione assente o modificato."; return;
                }
                using var pdf = DocLib.Instance.GetDocReader(document.Path, new PageDimensions(1100, 1400));
                using var sheet = pdf.GetPageReader((int)page.Value - 1);
                var pixels = sheet.GetImage(new NaiveTransparencyRemover());
                var bitmap = new Bitmap(sheet.GetPageWidth(), sheet.GetPageHeight(), PixelFormat.Format32bppArgb);
                try
                {
                    var locked = bitmap.LockBits(new Rectangle(0, 0, bitmap.Width, bitmap.Height), ImageLockMode.WriteOnly, bitmap.PixelFormat);
                    try { Marshal.Copy(pixels, 0, locked.Scan0, pixels.Length); }
                    finally { bitmap.UnlockBits(locked); }
                    preview.Image = bitmap;
                }
                catch { bitmap.Dispose(); throw; }
            }
            catch (Exception ex) { message.Text = "Anteprima non disponibile · " + ex.Message; }
        }
        void SelectPage()
        {
            if (grid.CurrentRow?.DataBoundItem is DrosoField { Pagina: > 0 } field && field.Pagina <= page.Maximum)
                page.Value = field.Pagina;
        }
        page.ValueChanged += (_, _) => Render();
        grid.SelectionChanged += (_, _) => SelectPage();
        form.Shown += (_, _) => { SelectPage(); if (preview.Image == null) Render(); };
        try { form.ShowDialog(owner); }
        finally { preview.Image?.Dispose(); }
    }

    internal static void RecordOffice(Form owner, DrosoSession session, DrosoDocument doc)
    {
        using var form = new Form { Text = $"Rilevazione ufficio · {doc.IdAllegato}", ClientSize = new Size(480, 190),
            StartPosition = FormStartPosition.CenterParent, FormBorderStyle = FormBorderStyle.FixedDialog, MaximizeBox = false };
        var panel = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(12), ColumnCount = 2, RowCount = 4 };
        var outcome = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Dock = DockStyle.Fill };
        outcome.Items.AddRange(new[] { "", "Validato", "Da approfondire", "Respinto" });
        outcome.SelectedIndex = Math.Max(0, outcome.Items.IndexOf(doc.OfficeOutcome));
        panel.Controls.Add(new Label { Text = "Esito indipendente dell'ufficio", AutoSize = true }, 0, 0); panel.Controls.Add(outcome, 1, 0);
        NumericUpDown Minutes(string title, decimal? value, int row, out CheckBox recorded)
        {
            var check = new CheckBox { Text = title, AutoSize = true, Checked = value.HasValue };
            var number = new NumericUpDown { DecimalPlaces = 1, Increment = 0.1m, Maximum = 10000, Value = value ?? 0, Enabled = check.Checked };
            check.CheckedChanged += (_, _) => number.Enabled = check.Checked;
            panel.Controls.Add(check, 0, row); panel.Controls.Add(number, 1, row); recorded = check;
            return number;
        }
        var manual = Minutes("Minuti manuali misurati", doc.OfficeMinutes, 1, out var manualMeasured);
        var assisted = Minutes("Minuti con Droso misurati", doc.AssistedMinutes, 2, out var assistedMeasured);
        var save = new Button { Text = "Salva nella sessione", AutoSize = true, DialogResult = DialogResult.OK };
        panel.Controls.Add(save, 1, 3); form.Controls.Add(panel); form.AcceptButton = save;
        if (form.ShowDialog(owner) != DialogResult.OK) return;
        var previous = (doc.OfficeOutcome, doc.OfficeMinutes, doc.AssistedMinutes);
        doc.OfficeOutcome = (string)outcome.SelectedItem!;
        doc.OfficeMinutes = manualMeasured.Checked ? manual.Value : null;
        doc.AssistedMinutes = assistedMeasured.Checked ? assisted.Value : null;
        try { session.Save(); }
        catch { (doc.OfficeOutcome, doc.OfficeMinutes, doc.AssistedMinutes) = previous; throw; }
    }

    internal static string PilotSummary(DrosoSession session)
    {
        var rows = session.Documents;
        var compared = rows.Where(d => d.ProposedStatus == "05" && d.OfficeOutcome.Length > 0).ToArray();
        var timed = rows.Where(d => d.OfficeMinutes.HasValue && d.AssistedMinutes.HasValue).ToArray();
        return $"Proposte 05 su allegati estratti: {rows.Count(d => d.ProposedStatus == "05")}/{rows.Count}. " +
            $"Proposte 05 fermate dall’ufficio: {compared.Count(d => d.OfficeOutcome != "Validato")}/{compared.Length} confrontate. " +
            $"Minuti netti risparmiati: {timed.Sum(d => d.OfficeMinutes - d.AssistedMinutes):0.#} su {timed.Length} misure appaiate.";
    }
}

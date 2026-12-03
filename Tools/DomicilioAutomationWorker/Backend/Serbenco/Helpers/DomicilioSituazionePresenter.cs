#nullable enable
using DirStudio.Data.Enums;
using DirStudio.Data.Models;
using DirStudio.Data.Validation;
using DirStudio.Data.ViewModels;
using DirStudio.DataHelper.Helpers;
using Serbenco.Models;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace Serbenco.Helpers
{
    /// <summary>Affianca ogni operazione al suo preciso elemento della gerarchia registrata.</summary>
    public static class DomicilioSituazionePresenter
    {
        public static List<DomicilioConfrontoGruppo> Build(int id, IReadOnlyList<Domicilio> domicili,
            IReadOnlyList<Comuni> comuni, IReadOnlyList<IstanzaDomicilioOperazione> operations,
            IReadOnlyList<DomicilioOperazioneLavorazioneViewModel> cards)
        {
            var groups = new List<DomicilioConfrontoGruppo>();
            var rows = new Dictionary<string, (DomicilioConfrontoGruppo Group, DomicilioConfrontoRiga Row)>();
            var proposed = new Dictionary<int, (DomicilioConfrontoGruppo Group, DomicilioConfrontoRiga Row)>();
            DomicilioConfrontoRiga Row(DomicilioConfrontoGruppo group, string key, string title, string type, bool existing, string parent = "")
            {
                var row = new DomicilioConfrontoRiga { NumIstanza = id, Chiave = key, Titolo = title, Tipo = type, Esistente = existing, Padre = parent };
                group.Righe.Add(row); rows[key] = (group, row); return row;
            }
            void Field(DomicilioConfrontoRiga row, string label, object? value)
            {
                var text = value is DateTime date ? date.ToString("dd/MM/yyyy") : value is bool boolean ? boolean ? "Sì" : "No" : Convert.ToString(value, CultureInfo.GetCultureInfo("it-IT"));
                row.Campi.Add(new() { Etichetta = label, Valore = string.IsNullOrWhiteSpace(text) ? "Non indicato" : text });
            }
            void Documents(DomicilioConfrontoRiga row, IEnumerable<Allegati>? attachments, bool locazione = false)
            {
                foreach (var a in attachments ?? Enumerable.Empty<Allegati>())
                    row.Allegati.Add(new() { Id = a.IdAllegato, Proposto = false,
                        Descrizione = row.Tipo == "Proroga" ? "Documento della proroga"
                            : a.CodTipoAllegato == TipologiaAllegatoEnum.LearningAgreement.ToCodice() ? "Learning Agreement"
                            : a.CodTipoAllegato == TipologiaAllegatoEnum.ContrattoSubentroLocazione.ToCodice() ? "Documento del subentro"
                            : locazione ? "Registrazione del contratto (Agenzia delle Entrate)" : "Documento del contratto" });
            }
            foreach (var d in domicili.OrderBy(d => d.Id))
            {
                var group = new DomicilioConfrontoGruppo { Titolo = $"{d.Indirizzo} {d.NumeroCivico}" }; groups.Add(group);
                var row = Row(group, $"d:{d.Id}", "Domicilio", "Domicilio", true);
                var comune = comuni.FirstOrDefault(c => c.CodComune == d.CodComune);
                Field(row, "Titolo", d.TipoTitoloDomicilio == TipoTitoloDomicilioEnum.A_Titolo_Gratuito ? "A titolo gratuito" : "A titolo oneroso");
                Field(row, "Provincia", comune?.CodProvincia); Field(row, "Comune", comune?.Descrizione ?? d.CodComune);
                Field(row, "Indirizzo", d.Indirizzo); Field(row, "Numero civico", d.NumeroCivico); Field(row, "CAP", d.Cap);
                Field(row, "Data di inizio", DomicilioStartForDisplay(d)); Field(row, "Data di fine", DomicilioEndForDisplay(d));
                Field(row, "Dati contratto dichiarati", d.InserimentoDatiContratto);
                foreach (var c in d.Contratti.OrderBy(c => c.DataInizio).ThenBy(c => c.Id))
                {
                    var contract = Row(group, $"c:{c.Id}", string.IsNullOrWhiteSpace(c.NumeroSerieContratto) ? $"Contratto — {c.DenominazioneEnte}" : $"Contratto {c.NumeroSerieContratto}", "Contratto", true, row.Chiave);
                    Field(contract, "Tipo di contratto", c.TipoContrattoTitoloOneroso == TipologiaContrattoATitoloOneroso.ContrattoDiLocazione ? "Contratto di locazione" : "Altro tipo di rapporto");
                    Field(contract, "Numero di serie", c.NumeroSerieContratto); Field(contract, "Registrazione", c.DataRegistrazioneContratto);
                    Field(contract, "Decorrenza", c.DataInizio); Field(contract, "Scadenza contrattuale", c.DataFine);
                    var end = c.Proroghe.Select(p => (DateTime?)p.DataScadenza).Append(c.DataFine).Max();
                    Field(contract, "Scadenza con proroghe", end); Field(contract, "Cessazione", c.DataCessazione);
                    Field(contract, "Serie del subentro", c.NumeroSerieSubentro); Field(contract, "Decorrenza del subentro", c.DataInizioSubentro);
                    if (c.TipoContrattoTitoloOneroso != TipologiaContrattoATitoloOneroso.ContrattoDiLocazione)
                    {
                        var enti = new[] { "Ente pubblico/privato", "Istituto religioso", "Fondazione/associazione", "Erasmus/Socrates" };
                        Field(contract, "Tipo di ente", c.TipoEnte.HasValue && (int)c.TipoEnte.Value >= 0 && (int)c.TipoEnte.Value < enti.Length ? enti[(int)c.TipoEnte.Value] : null);
                        Field(contract, "Denominazione", c.DenominazioneEnte); Field(contract, "Rata mensile (€)", c.ImportoRata);
                    }
                    Documents(contract, c.AllegatiAttivi, c.TipoContrattoTitoloOneroso == TipologiaContrattoATitoloOneroso.ContrattoDiLocazione);
                    foreach (var p in c.Proroghe.OrderBy(p => p.DataDecorrenza).ThenBy(p => p.Id))
                    {
                        var extension = Row(group, $"p:{p.Id}", $"Proroga {p.NumeroSerieProroga}", "Proroga", true, contract.Chiave);
                        Field(extension, "Numero di protocollo", p.NumeroSerieProroga); Field(extension, "Decorrenza", p.DataDecorrenza); Field(extension, "Scadenza", p.DataScadenza);
                        Documents(extension, p.AllegatoAttivo == null ? null : new[] { p.AllegatoAttivo });
                    }
                }
            }
            foreach (var op in operations.OrderBy(o => o.Ordine))
            {
                var card = cards.Single(c => c.Id == op.Id);
                card.Effetto = Effect(op, domicili);
                var key = op.Entita == IstanzaDomicilioEntita.Domicilio ? $"d:{op.IdDomicilio}" : op.Entita == IstanzaDomicilioEntita.Contratto ? $"c:{op.IdContratto}" : $"p:{op.IdProroga}";
                if (op.Operazione != IstanzaDomicilioOperazioneTipo.Inserimento && rows.TryGetValue(key, out var existing))
                { existing.Row.Operazioni.Add(card); proposed[op.Id] = existing; continue; }

                (DomicilioConfrontoGruppo Group, DomicilioConfrontoRiga Row) parent = default;
                if (op.IdOperazionePadre.HasValue) proposed.TryGetValue(op.IdOperazionePadre.Value, out parent);
                else if (op.Entita != IstanzaDomicilioEntita.Domicilio)
                    rows.TryGetValue(op.Entita == IstanzaDomicilioEntita.Contratto ? $"d:{op.IdDomicilio}" : $"c:{op.IdContratto}", out parent);
                var group = parent.Group;
                if (group == null)
                {
                    group = new() { Titolo = op.Entita == IstanzaDomicilioEntita.Domicilio && op.Operazione == IstanzaDomicilioOperazioneTipo.Inserimento ? $"Nuovo domicilio — operazione {op.Ordine}" : $"Riferimento non disponibile — operazione {op.Ordine}" };
                    groups.Add(group);
                }
                var target = Row(group, $"op:{op.Id}", $"{op.Entita} — operazione {op.Ordine}", op.Entita.ToString(), false, parent.Row?.Chiave ?? "");
                if (op.Operazione != IstanzaDomicilioOperazioneTipo.Inserimento) target.Assenza = "Il dato originario non è più disponibile. Verifica gli errori dell'istanza.";
                if (parent.Row != null && op.Entita == IstanzaDomicilioEntita.Proroga)
                {
                    group.Righe.Remove(target);
                    var index = group.Righe.IndexOf(parent.Row) + 1;
                    while (index < group.Righe.Count && group.Righe[index].Padre == parent.Row.Chiave) index++;
                    group.Righe.Insert(index, target);
                }
                target.Operazioni.Add(card); proposed[op.Id] = (group, target);
            }
            foreach (var row in groups.SelectMany(g => g.Righe).Where(r => r.Tipo == "Proroga" && r.Esistente))
                if (rows.TryGetValue(row.Padre, out var parent))
                    foreach (var cessation in parent.Row.Operazioni.Where(c => operations.Any(o => o.Id == c.Id && IstanzaDomicilioLavorazioneRules.IsCessation(o))))
                        row.EffettiCollegati.Add($"Questa proroga verrà chiusa insieme al contratto, per effetto dell'operazione {cessation.Ordine} di cessazione.");
            return groups;
        }

        private static DateTime? DomicilioStartForDisplay(Domicilio domicile)
        {
            if (domicile.DataInizio.HasValue || !domicile.CanHaveContracts()) return domicile.DataInizio;

            return domicile.Contratti.Where(c => c.DataFineValidita == null && !c.IsDeleted && c.DataInizio != default)
                .Select(c => (DateTime?)c.DataInizio).Min();
        }

        private static DateTime? DomicilioEndForDisplay(Domicilio domicile)
        {
            if (domicile.DataFine.HasValue || !domicile.CanHaveContracts()) return domicile.DataFine;

            // An inferred display value must never become a stored domicile closure.
            return domicile.Contratti.Where(c => c.DataFineValidita == null && !c.IsDeleted).Select(contract =>
            {
                var naturalEnd = contract.Proroghe.Where(p => p.DataFineValidita == null && !p.IsDeleted)
                    .Select(p => (DateTime?)p.DataScadenza).Append(contract.DataFine).Max();
                return contract.DataCessazione.HasValue && (!naturalEnd.HasValue || contract.DataCessazione.Value < naturalEnd.Value)
                    ? contract.DataCessazione : naturalEnd;
            }).Max();
        }

        private static string Effect(IstanzaDomicilioOperazione op, IReadOnlyList<Domicilio> domicili)
        {
            string Date(DateTime? d) => d?.ToString("dd/MM/yyyy") ?? "data da indicare";
            try
            {
                if (op.Entita == IstanzaDomicilioEntita.Contratto)
                {
                    var p = IstanzaDomicilioLavorazioneRules.Read<ContrattoIstanzaPayload>(op);
                    var contract = domicili.SelectMany(d => d.Contratti).FirstOrDefault(c => c.Id == op.IdContratto);
                    if (IstanzaDomicilioLavorazioneRules.IsCessation(op))
                        return $"Cessa questo contratto il {Date(p.DataCessazione)}."
                            + (contract?.Proroghe.Any() == true ? " Le proroghe collegate e i loro documenti vengono chiusi e non sono più inclusi nella copertura registrata." : "");
                    if (p.AddSubentro) return op.Operazione == IstanzaDomicilioOperazioneTipo.Inserimento
                        ? $"Aggiunge un nuovo contratto e registra il subentro con decorrenza {Date(p.DataInizioSubentro)}."
                        : $"Registra il subentro con decorrenza {Date(p.DataInizioSubentro)} su questo contratto.";
                    return op.Operazione == IstanzaDomicilioOperazioneTipo.Inserimento ? "Aggiunge questo contratto al domicilio indicato."
                        : "Aggiorna questo contratto con i dati riportati sotto."
                            + (p.TipoContrattoTitoloOneroso.HasValue && p.TipoContrattoTitoloOneroso != TipologiaContrattoATitoloOneroso.ContrattoDiLocazione
                                && contract?.TipoContrattoTitoloOneroso == TipologiaContrattoATitoloOneroso.ContrattoDiLocazione
                                    ? " I documenti della locazione e le eventuali proroghe vengono chiusi perché il rapporto cambia tipologia." : "");
                }
                if (op.Entita == IstanzaDomicilioEntita.Proroga)
                {
                    var p = IstanzaDomicilioLavorazioneRules.Read<ProrogaIstanzaPayload>(op);
                    return op.Operazione == IstanzaDomicilioOperazioneTipo.Inserimento ? $"Aggiunge una proroga al contratto indicato, dal {Date(p.DataDecorrenza)} al {Date(p.DataScadenza)}." : "Aggiorna questa proroga con le date e gli estremi riportati sotto.";
                }
                var d = IstanzaDomicilioLavorazioneRules.Read<DomicilioIstanzaPayload>(op);
                if (op.Operazione == IstanzaDomicilioOperazioneTipo.Chiusura) return $"Imposta la fine di questo domicilio al {Date(d.DataFine)}.";
                return op.Operazione == IstanzaDomicilioOperazioneTipo.Inserimento ? "Aggiunge un nuovo domicilio alla situazione dello studente." : "Aggiorna questo domicilio con i dati riportati sotto. I contratti restano collegati al domicilio.";
            }
            catch (System.Text.Json.JsonException) { return "Dati dell'operazione non leggibili: verifica gli errori dell'istanza."; }
        }
    }
}

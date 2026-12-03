#nullable enable
using DirStudio.Data.Enums;
using DirStudio.Data.Models;
using DirStudio.Data.Validation;
using DirStudio.Data.ViewModels;
using DirStudio.Helpers;
using Serbenco.Models;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Serbenco.Helpers
{
    /// <summary>Read-only presentation of the registered data after the complete request is applied.</summary>
    public static class DomicilioLavorazioneAnteprima
    {
        public static string Message(int id, int operations, bool accepted, string? reason = null)
            => $"Istanza domicilio n. {id}, {(accepted ? "accettata" : "respinta")}."
                + (accepted ? "" : $" Motivazione: {reason}");

        public static void Populate(IstanzaDomicilioViewModel model, IReadOnlyList<IstanzaDomicilioOperazione> operations)
        {
            model.CoperturaAttuale = DomicilioCoperturaCalculator.Calcola(model.AnnoAccademico, model.DomiciliAttuali);
            model.CoperturaProposta = null;
            model.AvvisoCoperturaProposta = null;
            if (model.Errori.Count > 0)
                model.AvvisoCoperturaProposta = "La copertura dopo l'accettazione sarà disponibile quando saranno risolti i problemi bloccanti.";
            else
            {
                try { model.CoperturaProposta = DomicilioCoperturaCalculator.Calcola(model.AnnoAccademico, Project(model.DomiciliAttuali, operations)); }
                catch (Exception ex) when (ex is JsonException || ex is InvalidOperationException || ex is ArgumentException)
                { model.AvvisoCoperturaProposta = "Non è possibile ricostruire la copertura proposta: verifica i dati e i collegamenti delle operazioni."; }
            }
            model.MessaggioAccettazione = Message(model.NumIstanza, operations.Count, true);
            model.EffettiAccettazione = model.Operazioni.OrderBy(o => o.Ordine)
                .Select(o => string.IsNullOrWhiteSpace(o.Effetto) ? o.Titolo : $"{o.Titolo}: {o.Effetto}").ToList();
            if (model.BloccoDomicilioAttivo)
            {
                model.EffettiAccettazione.Add("Verrà rimosso il blocco per la verifica del domicilio (VVC).");
                if (model.AltriBlocchiPagamentoAttivi)
                    model.EffettiAccettazione.Add("La domanda resterà bloccata per il pagamento perché sono presenti altri blocchi attivi.");
            }
            model.Segnalazioni = model.Errori.Select(e => Signal(e, "errore", operations, model))
                .Concat(model.Avvisi.Select(e => Signal(e, "avviso", operations, model))).ToList();
        }

        private static DomicilioSegnalazioneLavorazione Signal(string message, string type,
            IReadOnlyList<IstanzaDomicilioOperazione> operations, IstanzaDomicilioViewModel model)
        {
            var targets = new HashSet<int>();
            var order = Regex.Match(message, @"\boperazione\s+(\d+)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
            if (order.Success && int.TryParse(order.Groups[1].Value, out var ordinal))
                foreach (var operation in operations.Where(o => o.Ordine == ordinal)) targets.Add(operation.Id);
            var attachment = Regex.Match(message, @"\ballegato\s+(\d+)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
            if (attachment.Success && decimal.TryParse(attachment.Groups[1].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var id))
                foreach (var operation in operations.Where(o => o.IdAllegatoContratto == id || o.IdAllegatoSubentro == id || o.IdAllegatoProroga == id || o.IdAllegatoLearningAgreement == id)) targets.Add(operation.Id);
            // Only link an unambiguous series reference. A cross-contract conflict belongs to the whole request.
            foreach (var row in model.Situazione.SelectMany(g => g.Righe))
                foreach (var serie in row.Campi.Where(c => c.Etichetta == "Numero di serie" && c.Valore != "Non indicato"))
                    if (Regex.IsMatch(message, @"\bserie\s+" + Regex.Escape(serie.Valore) + @"(?=$|[\s.,;:])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant))
                        foreach (var operation in row.Operazioni) targets.Add(operation.Id);
            foreach (var operation in model.Operazioni)
                foreach (var field in operation.Campi.Where(f => f.Nome.Contains("NumeroSerie", StringComparison.Ordinal) && !string.IsNullOrWhiteSpace(f.Valore)))
                    if (Regex.IsMatch(message, @"\bserie\s+" + Regex.Escape(field.Valore!) + @"(?=$|[\s.,;:])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant))
                        targets.Add(operation.Id);
            var lower = message.ToLowerInvariant();
            return new DomicilioSegnalazioneLavorazione
            {
                Messaggio = message, Tipo = type, IdOperazione = targets.Count == 1 ? targets.Single() : null,
                Categoria = lower.Contains("cambiat") || lower.Contains("originario") || lower.Contains("non è più disponibile")
                    ? "Dati registrati cambiati"
                    : lower.Contains("allegat") || lower.Contains("document") || lower.Contains("pdf") ? "Documenti da verificare"
                    : lower.Contains("data") || lower.Contains("date") || lower.Contains("period") || lower.Contains("scaden") || lower.Contains("sovrapp") || lower.Contains("cessazione")
                        ? "Date e periodi da verificare" : "Dati dell'operazione da verificare"
            };
        }

        // Detached clones avoid changing tracked entities or treating an unapplied preview as authoritative data.
        public static List<Domicilio> Project(IReadOnlyCollection<Domicilio> source, IReadOnlyList<IstanzaDomicilioOperazione> operations)
        {
            var result = source.Where(d => !d.IsDeleted && d.DataFineValidita == null).Select(d => new Domicilio
            {
                Id = d.Id, TipoTitoloDomicilio = d.TipoTitoloDomicilio, DataInizio = d.DataInizio, DataFine = d.DataFine,
                Contratti = d.Contratti.Where(c => !c.IsDeleted && c.DataFineValidita == null).Select(c => new Contratto
                {
                    Id = c.Id, IdDomicilio = d.Id, DataInizio = c.DataInizio, DataFine = c.DataFine,
                    DataCessazione = c.DataCessazione, DataInizioSubentro = c.DataInizioSubentro,
                    TipoContrattoTitoloOneroso = c.TipoContrattoTitoloOneroso,
                    Proroghe = c.Proroghe.Where(p => !p.IsDeleted && p.DataFineValidita == null)
                        .Select(p => new Proroga { Id = p.Id, IdContratto = c.Id, DataDecorrenza = p.DataDecorrenza, DataScadenza = p.DataScadenza }).ToList()
                }).ToList()
            }).ToList();
            var insertedDomicili = new Dictionary<int, Domicilio>();
            var insertedContratti = new Dictionary<int, Contratto>();
            var visited = new HashSet<int>();
            // Match IstanzaDomicilioManager: explicit contract closures, domiciles, contracts, extensions.
            foreach (var operation in operations.Where(o => o.DataFineValidita == null)
                .OrderBy(o => o.Entita == IstanzaDomicilioEntita.Contratto && o.Operazione == IstanzaDomicilioOperazioneTipo.Chiusura
                    ? 0 : o.Entita == IstanzaDomicilioEntita.Domicilio ? 1 : o.Entita == IstanzaDomicilioEntita.Contratto ? 2 : 3)
                .ThenBy(o => o.Ordine))
            {
                if (!visited.Add(operation.Id)) throw new InvalidOperationException("Operazione duplicata.");
                var insertion = operation.Operazione == IstanzaDomicilioOperazioneTipo.Inserimento;
                Domicilio? domicile = operation.IdOperazionePadre.HasValue && operation.Entita == IstanzaDomicilioEntita.Contratto
                    ? insertedDomicili.GetValueOrDefault(operation.IdOperazionePadre.Value)
                    : result.FirstOrDefault(d => d.Id == operation.IdDomicilio);
                if (operation.Entita == IstanzaDomicilioEntita.Domicilio)
                {
                    var payload = IstanzaDomicilioLavorazioneRules.Read<DomicilioIstanzaPayload>(operation);
                    if (insertion)
                    {
                        domicile = new Domicilio { Id = -operation.Id };
                        result.Add(domicile); insertedDomicili.Add(operation.Id, domicile);
                    }
                    if (domicile == null) throw new InvalidOperationException("Domicilio non disponibile.");
                    if (operation.Operazione != IstanzaDomicilioOperazioneTipo.Chiusura && !payload.Chiusura)
                    { domicile.TipoTitoloDomicilio = payload.TipoTitoloDomicilio; domicile.DataInizio = payload.DataInizio; }
                    domicile.DataFine = payload.DataFine;
                    continue;
                }
                Contratto? contract = operation.IdOperazionePadre.HasValue && operation.Entita == IstanzaDomicilioEntita.Proroga
                    ? insertedContratti.GetValueOrDefault(operation.IdOperazionePadre.Value)
                    : domicile?.Contratti.FirstOrDefault(c => c.Id == operation.IdContratto);
                if (operation.Entita == IstanzaDomicilioEntita.Contratto)
                {
                    var payload = IstanzaDomicilioLavorazioneRules.Read<ContrattoIstanzaPayload>(operation);
                    if (domicile == null) throw new InvalidOperationException("Domicilio del contratto non disponibile.");
                    if (insertion)
                    {
                        contract = new Contratto { Id = -operation.Id, IdDomicilio = domicile.Id };
                        domicile.Contratti.Add(contract); insertedContratti.Add(operation.Id, contract);
                    }
                    if (contract == null) throw new InvalidOperationException("Contratto non disponibile.");
                    var fullUpdate = insertion || payload.TipoContrattoTitoloOneroso.HasValue;
                    if (fullUpdate)
                    {
                        if (!payload.TipoContrattoTitoloOneroso.HasValue || !payload.DataInizioContratto.HasValue || !payload.DataFineContratto.HasValue)
                            throw new InvalidOperationException("Periodo contrattuale incompleto.");
                        contract.DataInizio = payload.DataInizioContratto.Value;
                        contract.DataFine = payload.DataFineContratto;
                        contract.TipoContrattoTitoloOneroso = payload.TipoContrattoTitoloOneroso.Value;
                    }
                    if (payload.AddSubentro) contract.DataInizioSubentro = payload.DataInizioSubentro;
                    if (IstanzaDomicilioLavorazioneRules.IsCessation(operation)) contract.DataCessazione = payload.DataCessazione;
                    // SaveOrUpdateContratto closes extensions on cessation or a change to another relationship type.
                    if (IstanzaDomicilioLavorazioneRules.IsCessation(operation) || contract.TipoContrattoTitoloOneroso != TipologiaContrattoATitoloOneroso.ContrattoDiLocazione)
                        contract.Proroghe.Clear();
                    continue;
                }
                if (operation.Entita != IstanzaDomicilioEntita.Proroga || operation.Operazione == IstanzaDomicilioOperazioneTipo.Chiusura)
                    throw new InvalidOperationException("Tipo di operazione non disponibile per la proiezione.");
                if (contract == null || !contract.CanAddEvents()) throw new InvalidOperationException("Contratto della proroga non disponibile.");
                var extensionPayload = IstanzaDomicilioLavorazioneRules.Read<ProrogaIstanzaPayload>(operation);
                var extension = contract.Proroghe.FirstOrDefault(p => p.Id == operation.IdProroga);
                if (insertion)
                { extension = new Proroga { Id = -operation.Id, IdContratto = contract.Id }; contract.Proroghe.Add(extension); }
                if (extension == null || !extensionPayload.DataDecorrenza.HasValue || !extensionPayload.DataScadenza.HasValue)
                    throw new InvalidOperationException("Periodo della proroga incompleto.");
                extension.DataDecorrenza = extensionPayload.DataDecorrenza.Value;
                extension.DataScadenza = extensionPayload.DataScadenza.Value;
            }
            return result;
        }

        public static List<DomicilioCorrezioneStorico> ReadHistory(int requestId, IEnumerable<Documentazione> notes,
            IReadOnlyCollection<IstanzaDomicilioOperazione> operations, IReadOnlyCollection<Domicilio> domicili, IReadOnlyCollection<Comuni> comuni)
        {
            var history = new List<DomicilioCorrezioneStorico>();
            var prefix = $"[Istanza domicilio {requestId}] ";
            foreach (var note in notes.Where(n => n.Nota?.StartsWith(prefix, StringComparison.Ordinal) == true).OrderByDescending(n => n.DataValidita))
            {
                var match = Regex.Match(note.Nota, @"Correzione operazione (\d+) \(ID (\d+)\)\. Motivo: ([\s\S]*?)\nPrima: ([\s\S]*?)\nDopo: ([\s\S]*)$");
                if (!match.Success || !int.TryParse(match.Groups[1].Value, out var ordinal) || !int.TryParse(match.Groups[2].Value, out var id)) continue;
                var op = operations.FirstOrDefault(o => o.Id == id);
                var item = new DomicilioCorrezioneStorico { Data = note.DataValidita, Operatore = note.Utente, Motivazione = match.Groups[3].Value.Trim(), OrdineOperazione = ordinal, IdOperazione = id };
                if (op != null)
                {
                    DomicilioOperazioneLavorazioneViewModel Present(string json) => DomicilioOperationEditor.Present(new IstanzaDomicilioOperazione
                    {
                        Id = op.Id, Ordine = op.Ordine, Entita = op.Entita, Operazione = op.Operazione,
                        IdDomicilio = op.IdDomicilio, IdContratto = op.IdContratto, IdProroga = op.IdProroga,
                        IdOperazionePadre = op.IdOperazionePadre, PayloadJson = json
                    }, operations, domicili, comuni);
                    var before = Present(match.Groups[4].Value);
                    var after = Present(match.Groups[5].Value);
                    foreach (var field in after.Campi)
                    {
                        var previous = before.Campi.FirstOrDefault(f => f.Nome == field.Nome);
                        if (previous != null && previous.ValoreVisualizzato != field.ValoreVisualizzato)
                            item.Campi.Add(new DomicilioCorrezioneCampoStorico { Etichetta = field.Etichetta, Precedente = previous.ValoreVisualizzato, Valore = field.ValoreVisualizzato });
                    }
                }
                history.Add(item);
            }
            return history;
        }
    }
}

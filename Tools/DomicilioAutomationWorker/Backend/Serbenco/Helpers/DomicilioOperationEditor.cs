#nullable enable
using DirStudio.DataHelper.Helpers;
using DirStudio.Data.Enums;
using DirStudio.Data.Models;
using DirStudio.Data.Validation;
using DirStudio.Data.ViewModels;
using Serbenco.Models;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Serbenco.Helpers
{
    public static class DomicilioOperationEditor
    {
        private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
        public static string Version(IstanzaDomicilioOperazione op) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(op.PayloadJson)));
        private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

        // The form never controls flags, relationships, source versions or attachment IDs.
        public static string Correct(IstanzaDomicilioOperazione op, DomicilioCorrezioneRequest request)
        {
            if (!string.Equals(Version(op), request.Versione, StringComparison.Ordinal))
                throw new IstanzaLavorazioneException("L'operazione è stata modificata in un'altra finestra. Ricarica il dettaglio.", 409);
            switch (op.Entita)
            {
                case IstanzaDomicilioEntita.Domicilio:
                {
                    var p = IstanzaDomicilioLavorazioneRules.Read<DomicilioIstanzaPayload>(op);
                    if (op.Operazione != IstanzaDomicilioOperazioneTipo.Chiusura)
                    {
                        p.CodProvinciaDomicilio = Clean(request.Domicilio.CodProvinciaDomicilio);
                        p.CodComuneDomicilio = Clean(request.Domicilio.CodComuneDomicilio);
                        p.IndirizzoDomicilio = Clean(request.Domicilio.IndirizzoDomicilio);
                        p.NumCivicoDomicilio = Clean(request.Domicilio.NumCivicoDomicilio);
                        p.CapDomicilio = Clean(request.Domicilio.CapDomicilio);
                        p.TipoTitoloDomicilio = request.Domicilio.TipoTitoloDomicilio;
                        p.DataInizio = request.Domicilio.DataInizio;
                    }
                    p.DataFine = request.Domicilio.DataFine;
                    return JsonSerializer.Serialize(p, Json);
                }
                case IstanzaDomicilioEntita.Contratto:
                {
                    var p = IstanzaDomicilioLavorazioneRules.Read<ContrattoIstanzaPayload>(op);
                    if (IstanzaDomicilioLavorazioneRules.IsCessation(op)) p.DataCessazione = request.Contratto.DataCessazione;
                    else
                    {
                        if (op.Operazione == IstanzaDomicilioOperazioneTipo.Inserimento || p.TipoContrattoTitoloOneroso.HasValue)
                        {
                            p.TipoContrattoTitoloOneroso = request.Contratto.TipoContrattoTitoloOneroso;
                            p.DataRegistrazioneContratto = request.Contratto.DataRegistrazioneContratto;
                            p.DataInizioContratto = request.Contratto.DataInizioContratto;
                            p.DataFineContratto = request.Contratto.DataFineContratto;
                            p.NumeroSerieContratto = Clean(request.Contratto.NumeroSerieContratto);
                            p.TipoEnte = request.Contratto.TipoEnte;
                            p.DenominazioneEnte = Clean(request.Contratto.DenominazioneEnte);
                            p.ImportoMensileRata = request.Contratto.ImportoMensileRata;
                        }
                        if (p.AddSubentro)
                        {
                            p.NumeroSerieSubentro = Clean(request.Contratto.NumeroSerieSubentro);
                            p.DataInizioSubentro = request.Contratto.DataInizioSubentro;
                        }
                    }
                    return JsonSerializer.Serialize(p, Json);
                }
                case IstanzaDomicilioEntita.Proroga:
                {
                    var p = IstanzaDomicilioLavorazioneRules.Read<ProrogaIstanzaPayload>(op);
                    p.NumeroSerieProroga = Clean(request.Proroga.NumeroSerieProroga);
                    p.DataDecorrenza = request.Proroga.DataDecorrenza;
                    p.DataScadenza = request.Proroga.DataScadenza;
                    return JsonSerializer.Serialize(p, Json);
                }
                default: throw new IstanzaLavorazioneException("Tipo di operazione non valido.");
            }
        }

        public static DomicilioOperazioneLavorazioneViewModel Present(IstanzaDomicilioOperazione op, IReadOnlyCollection<IstanzaDomicilioOperazione> operations, IReadOnlyCollection<Domicilio> domicili, IReadOnlyCollection<Comuni> comuni)
        {
            var model = new DomicilioOperazioneLavorazioneViewModel { Id = op.Id, Ordine = op.Ordine, Versione = Version(op),
                Titolo = OperationTitle(op), Entita = op.Entita.ToString(), NuovaEntita = op.Operazione == IstanzaDomicilioOperazioneTipo.Inserimento };
            var d = domicili.FirstOrDefault(x => x.Id == op.IdDomicilio);
            var c = d?.Contratti.FirstOrDefault(x => x.Id == op.IdContratto);
            var r = c?.Proroghe.FirstOrDefault(x => x.Id == op.IdProroga);
            var parent = operations.FirstOrDefault(x => x.Id == op.IdOperazionePadre);
            var root = op;
            var visited = new HashSet<int>();
            while (root.IdOperazionePadre.HasValue && visited.Add(root.Id))
            {
                var next = operations.FirstOrDefault(x => x.Id == root.IdOperazionePadre);
                if (next == null) break;
                root = next;
            }
            var groupDomicilio = domicili.FirstOrDefault(x => x.Id == root.IdDomicilio) ?? d;
            model.Gruppo = groupDomicilio != null ? $"Domicilio: {groupDomicilio.Indirizzo} {groupDomicilio.NumeroCivico}" : $"Nuovo domicilio (operazione {root.Ordine})";
            model.Collegamento = parent != null ? $"Collegata all'operazione {parent.Ordine}: nuovo {parent.Entita.ToString().ToLowerInvariant()}." :
                d != null ? $"{d.Indirizzo} {d.NumeroCivico} · {comuni.FirstOrDefault(x => x.CodComune == d.CodComune)?.Descrizione ?? d.CodComune}" : "Nuovo domicilio";
            if (c != null) model.Collegamento += $" · Contratto {c.NumeroSerieContratto}";
            void Field(string name, string label, object? value, object? previous = null, string type = "text", int max = 100, Dictionary<string, string>? options = null)
            {
                string? Format(object? item, bool input) => item is DateTime date ? date.ToString(input ? "yyyy-MM-dd" : "dd/MM/yyyy") : item is Enum e ? Convert.ToInt32(e).ToString(CultureInfo.InvariantCulture) : Convert.ToString(item, CultureInfo.InvariantCulture);
                var prev = Format(previous, false);
                if (prev != null && options?.TryGetValue(prev, out var labelPrev) == true) prev = labelPrev;
                model.Campi.Add(new DomicilioCampoLavorazione { Nome = name, Etichetta = label, Valore = Format(value, true), Precedente = prev, Tipo = type, LunghezzaMassima = max, Opzioni = options ?? new() });
            }
            var contractDocumentLabel = "Documento del contratto proposto";
            try
            {
                switch (op.Entita)
                {
                    case IstanzaDomicilioEntita.Domicilio:
                    {
                        var p = IstanzaDomicilioLavorazioneRules.Read<DomicilioIstanzaPayload>(op);
                        if (op.Operazione != IstanzaDomicilioOperazioneTipo.Chiusura)
                        {
                            Field("Domicilio.CodProvinciaDomicilio", "Provincia", p.CodProvinciaDomicilio, comuni.FirstOrDefault(x => x.CodComune == d?.CodComune)?.CodProvincia, options: comuni.Where(x => !string.IsNullOrWhiteSpace(x.CodProvincia)).Select(x => x.CodProvincia).Distinct().OrderBy(x => x).ToDictionary(x => x, x => x));
                            Field("Domicilio.CodComuneDomicilio", "Comune", p.CodComuneDomicilio, d?.CodComune, options: comuni.GroupBy(x => x.CodComune).OrderBy(x => x.First().Descrizione).ToDictionary(x => x.Key, x => $"{x.First().Descrizione} ({x.First().CodProvincia})"));
                            Field("Domicilio.IndirizzoDomicilio", "Indirizzo", p.IndirizzoDomicilio, d?.Indirizzo, max: 75);
                            Field("Domicilio.NumCivicoDomicilio", "Numero civico", p.NumCivicoDomicilio, d?.NumeroCivico, max: 40);
                            Field("Domicilio.CapDomicilio", "CAP", p.CapDomicilio, d?.Cap, max: 5);
                            Field("Domicilio.TipoTitoloDomicilio", "Titolo del domicilio", p.TipoTitoloDomicilio, d?.TipoTitoloDomicilio, options: new() { ["0"] = "A titolo gratuito", ["1"] = "A titolo oneroso" });
                            Field("Domicilio.DataInizio", "Data di inizio (domicilio gratuito)", p.DataInizio, d?.DataInizio, "date");
                        }
                        Field("Domicilio.DataFine", "Data di fine", p.DataFine, d?.DataFine, "date");
                        var startField = model.Campi.FirstOrDefault(f => f.Nome == "Domicilio.DataInizio");
                        if (startField != null) startField.Pertinente = p.TipoTitoloDomicilio == TipoTitoloDomicilioEnum.A_Titolo_Gratuito || startField.Modificato;
                        break;
                    }
                    case IstanzaDomicilioEntita.Contratto:
                    {
                        var p = IstanzaDomicilioLavorazioneRules.Read<ContrattoIstanzaPayload>(op);
                        contractDocumentLabel = p.TipoContrattoTitoloOneroso == TipologiaContrattoATitoloOneroso.ContrattoDiLocazione
                            ? "Registrazione del contratto proposta (Agenzia delle Entrate)" : "Contratto proposto";
                        if (IstanzaDomicilioLavorazioneRules.IsCessation(op))
                        {
                            Field("Contratto.DataCessazione", "Data di cessazione", p.DataCessazione, c?.DataCessazione, "date");
                        }
                        else
                        {
                            if (op.Operazione == IstanzaDomicilioOperazioneTipo.Inserimento || p.TipoContrattoTitoloOneroso.HasValue)
                            {
                                Field("Contratto.TipoContrattoTitoloOneroso", "Tipo di contratto", p.TipoContrattoTitoloOneroso, c?.TipoContrattoTitoloOneroso, options: new() { ["0"] = "Contratto di locazione", ["1"] = "Altro tipo di rapporto" });
                                Field("Contratto.DataInizioContratto", "Decorrenza", p.DataInizioContratto, c?.DataInizio, "date");
                                Field("Contratto.DataFineContratto", "Scadenza", p.DataFineContratto, c?.DataFine, "date");
                                Field("Contratto.DataRegistrazioneContratto", "Registrazione (locazione)", p.DataRegistrazioneContratto, c?.DataRegistrazioneContratto, "date");
                                Field("Contratto.NumeroSerieContratto", "Numero di serie (locazione)", p.NumeroSerieContratto, c?.NumeroSerieContratto);
                                Field("Contratto.TipoEnte", "Tipo di ente (altro rapporto)", p.TipoEnte, c?.TipoEnte, options: new() { ["0"] = "Ente pubblico/privato", ["1"] = "Istituto religioso", ["2"] = "Fondazione/associazione", ["3"] = "Erasmus/Socrates" });
                                Field("Contratto.DenominazioneEnte", "Denominazione (altro rapporto)", p.DenominazioneEnte, c?.DenominazioneEnte, max: 60);
                                Field("Contratto.ImportoMensileRata", "Rata mensile (altro rapporto)", p.ImportoMensileRata, c?.ImportoRata, "number");
                            }
                            if (p.AddSubentro)
                            {
                                Field("Contratto.NumeroSerieSubentro", "Numero di serie del subentro", p.NumeroSerieSubentro, c?.NumeroSerieSubentro);
                                Field("Contratto.DataInizioSubentro", "Decorrenza del subentro", p.DataInizioSubentro, c?.DataInizioSubentro, "date");
                            }
                        }
                        foreach (var field in model.Campi)
                        {
                            if (field.Nome is "Contratto.DataRegistrazioneContratto" or "Contratto.NumeroSerieContratto")
                                field.Pertinente = p.TipoContrattoTitoloOneroso == TipologiaContrattoATitoloOneroso.ContrattoDiLocazione;
                            if (field.Nome is "Contratto.TipoEnte" or "Contratto.DenominazioneEnte" or "Contratto.ImportoMensileRata")
                                field.Pertinente = p.TipoContrattoTitoloOneroso.HasValue && p.TipoContrattoTitoloOneroso != TipologiaContrattoATitoloOneroso.ContrattoDiLocazione;
                        }
                        break;
                    }
                    case IstanzaDomicilioEntita.Proroga:
                    {
                        var p = IstanzaDomicilioLavorazioneRules.Read<ProrogaIstanzaPayload>(op);
                        Field("Proroga.NumeroSerieProroga", "Numero di protocollo", p.NumeroSerieProroga, r?.NumeroSerieProroga, max: 50);
                        Field("Proroga.DataDecorrenza", "Decorrenza", p.DataDecorrenza, r?.DataDecorrenza, "date");
                        Field("Proroga.DataScadenza", "Scadenza", p.DataScadenza, r?.DataScadenza, "date");
                        break;
                    }
                }
            }
            catch (JsonException) { model.Errore = "I dati dell'operazione non sono leggibili. È possibile respingere la richiesta con una motivazione."; model.Campi.Clear(); }
            void Attachment(decimal? id, string label, bool proposed = true)
            {
                if (id.HasValue && !model.Allegati.Any(x => x.Id == id)) model.Allegati.Add(new() { Id = id.Value, Descrizione = label, Proposto = proposed });
            }
            Attachment(op.IdAllegatoContratto, contractDocumentLabel);
            Attachment(op.IdAllegatoSubentro, "Subentro proposto");
            Attachment(op.IdAllegatoLearningAgreement, "Learning Agreement proposto");
            Attachment(op.IdAllegatoProroga, "Proroga proposta");
            foreach (var a in c?.AllegatiAttivi ?? new List<Allegati>()) Attachment(a.IdAllegato,
                a.CodTipoAllegato == TipologiaAllegatoEnum.LearningAgreement.ToCodice() ? "Learning Agreement registrato"
                    : a.CodTipoAllegato == TipologiaAllegatoEnum.ContrattoSubentroLocazione.ToCodice() ? "Documento del subentro attuale"
                    : c?.TipoContrattoTitoloOneroso == TipologiaContrattoATitoloOneroso.ContrattoDiLocazione
                        ? "Registrazione del contratto attuale (Agenzia delle Entrate)" : "Documento del contratto attuale", false);
            Attachment(r?.AllegatoAttivo?.IdAllegato, "Documento della proroga attuale", false);
            return model;
        }

        public static string OperationTitle(IstanzaDomicilioOperazione op)
        {
            if (op.Entita == IstanzaDomicilioEntita.Domicilio)
                return op.Operazione switch
                {
                    IstanzaDomicilioOperazioneTipo.Inserimento => "Aggiunta di un nuovo domicilio",
                    IstanzaDomicilioOperazioneTipo.Chiusura => "Registrazione della fine del domicilio",
                    _ => "Modifica del domicilio"
                };
            if (op.Entita == IstanzaDomicilioEntita.Proroga)
                return op.Operazione == IstanzaDomicilioOperazioneTipo.Inserimento ? "Aggiunta di una nuova proroga" : "Modifica della proroga";
            if (IstanzaDomicilioLavorazioneRules.IsCessation(op)) return "Registrazione della cessazione del contratto";
            try
            {
                var p = IstanzaDomicilioLavorazioneRules.Read<ContrattoIstanzaPayload>(op);
                if (p.AddSubentro && op.Operazione != IstanzaDomicilioOperazioneTipo.Inserimento && !p.TipoContrattoTitoloOneroso.HasValue)
                    return "Registrazione del subentro nel contratto";
                var title = op.Operazione == IstanzaDomicilioOperazioneTipo.Inserimento ? "Aggiunta di un nuovo contratto" : "Modifica del contratto";
                return p.AddSubentro ? title + " con subentro" : title;
            }
            catch (JsonException) { return "Modifica del contratto"; }
        }
    }
}

#nullable enable
using DirStudio.Data.Models;
using DirStudio.Data.ViewModels;
using DirStudio.Helpers;
using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Linq;

namespace Serbenco.Models
{
    public class IstanzaDomicilioViewModel
    {
        public int NumIstanza { get; set; }
        public string AnnoAccademico { get; set; } = "";
        public string CodFiscale { get; set; } = "";
        public decimal NumDomanda { get; set; }
        public string TipoBando { get; set; } = "";
        public string StudenteNome { get; set; } = "";
        public string StudenteCognome { get; set; } = "";
        public string CodiceStudente { get; set; } = "";
        public DateTime DataValidita { get; set; }
        public List<DomicilioOperazioneLavorazioneViewModel> Operazioni { get; set; } = new();
        public List<string> Errori { get; set; } = new();
        public List<string> Avvisi { get; set; } = new();
        public List<Domicilio> DomiciliAttuali { get; set; } = new();
        public List<DomicilioConfrontoGruppo> Situazione { get; set; } = new();
        public DomicilioCoperturaRiepilogo? CoperturaAttuale { get; set; }
        public DomicilioCoperturaRiepilogo? CoperturaProposta { get; set; }
        public string? AvvisoCoperturaProposta { get; set; }
        public bool BloccoDomicilioAttivo { get; set; }
        public bool AltriBlocchiPagamentoAttivi { get; set; }
        public string MessaggioAccettazione { get; set; } = "";
        public List<string> EffettiAccettazione { get; set; } = new();
        public List<DomicilioCorrezioneStorico> StoricoCorrezioni { get; set; } = new();
        public List<DomicilioSegnalazioneLavorazione> Segnalazioni { get; set; } = new();
        public bool CanAccept => Operazioni.Count > 0 && Errori.Count == 0;
    }

    public sealed class DomicilioOperazioneLavorazioneViewModel
    {
        public int Id { get; set; }
        public int Ordine { get; set; }
        public string Titolo { get; set; } = "";
        public string Collegamento { get; set; } = "";
        public string Gruppo { get; set; } = "";
        public string Versione { get; set; } = "";
        public string Effetto { get; set; } = "";
        public string Entita { get; set; } = "";
        public bool NuovaEntita { get; set; }
        public List<DomicilioCampoLavorazione> Campi { get; set; } = new();
        public IEnumerable<DomicilioCampoLavorazione> CampiEvidenza => Campi.Where(c => c.Pertinente && (NuovaEntita || c.Modificato));
        public List<DomicilioAllegatoLavorazione> Allegati { get; set; } = new();
        public string? Errore { get; set; }
    }

    public sealed class DomicilioCampoLavorazione
    {
        public string Nome { get; set; } = "";
        public string Etichetta { get; set; } = "";
        public string? Precedente { get; set; }
        public string? Valore { get; set; }
        public string Tipo { get; set; } = "text";
        public int LunghezzaMassima { get; set; } = 100;
        public Dictionary<string, string> Opzioni { get; set; } = new();
        public bool Pertinente { get; set; } = true;
        public string ValoreVisualizzato => string.IsNullOrWhiteSpace(Valore) ? "Non indicato"
            : Opzioni.TryGetValue(Valore, out var label) ? label
            : Tipo == "date" && DateTime.TryParseExact(Valore, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)
                ? date.ToString("dd/MM/yyyy") : Valore;
        public bool Modificato => !string.Equals(string.IsNullOrWhiteSpace(Precedente) ? "Non indicato" : Precedente.Trim(), ValoreVisualizzato.Trim(), StringComparison.Ordinal);
    }

    public sealed class DomicilioCorrezioneStorico
    {
        public DateTime Data { get; set; }
        public string Operatore { get; set; } = "";
        public string Motivazione { get; set; } = "";
        public int IdOperazione { get; set; }
        public int OrdineOperazione { get; set; }
        public List<DomicilioCorrezioneCampoStorico> Campi { get; set; } = new();
    }

    public sealed class DomicilioSegnalazioneLavorazione
    {
        public string Messaggio { get; set; } = "";
        public string Tipo { get; set; } = "errore";
        public string Categoria { get; set; } = "Verifica dell'istanza";
        public int? IdOperazione { get; set; }
    }

    public sealed class DomicilioCorrezioneCampoStorico
    {
        public string Etichetta { get; set; } = "";
        public string Precedente { get; set; } = "";
        public string Valore { get; set; } = "";
    }

    public sealed class DomicilioAllegatoLavorazione
    {
        public decimal Id { get; set; }
        public string Descrizione { get; set; } = "";
        public bool Proposto { get; set; }
    }

    public sealed class DomicilioCorrezioneRequest
    {
        [Range(1, int.MaxValue)] public int NumIstanza { get; set; }
        [Range(1, int.MaxValue)] public int IdOperazione { get; set; }
        [Required, StringLength(64, MinimumLength = 64)] public string Versione { get; set; } = "";
        [Required, StringLength(1000)] public string Motivazione { get; set; } = "";
        public DomicilioIstanzaPayload Domicilio { get; set; } = new();
        public ContrattoIstanzaPayload Contratto { get; set; } = new();
        public ProrogaIstanzaPayload Proroga { get; set; } = new();
    }

    public sealed class DomicilioConfrontoGruppo
    {
        public string Titolo { get; set; } = "";
        public List<DomicilioConfrontoRiga> Righe { get; set; } = new();
    }
    public sealed class DomicilioConfrontoRiga
    {
        public int NumIstanza { get; set; }
        public string Chiave { get; set; } = "";
        public string Padre { get; set; } = "";
        public string Assenza { get; set; } = "Questo elemento non è ancora presente nei dati registrati.";
        public string Titolo { get; set; } = "";
        public string Tipo { get; set; } = "";
        public bool Esistente { get; set; }
        public List<string> EffettiCollegati { get; set; } = new();
        public List<DomicilioCampoAttuale> Campi { get; set; } = new();
        public List<DomicilioAllegatoLavorazione> Allegati { get; set; } = new();
        public List<DomicilioOperazioneLavorazioneViewModel> Operazioni { get; set; } = new();
    }
    public sealed class DomicilioCampoAttuale
    {
        public string Etichetta { get; set; } = "";
        public string Valore { get; set; } = "";
    }
    public sealed class DomicilioOperazioneScheda
    {
        public int NumIstanza { get; set; }
        public DomicilioOperazioneLavorazioneViewModel Operazione { get; set; } = new();
        public DomicilioConfrontoRiga? RiferimentoAttuale { get; set; }
    }
}

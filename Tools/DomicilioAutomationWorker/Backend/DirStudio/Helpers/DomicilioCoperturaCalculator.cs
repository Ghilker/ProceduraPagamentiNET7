using System;
using System.Collections.Generic;
using System.Linq;
using DirStudio.Data.Models;
using System.Globalization;

namespace DirStudio.Helpers;

public static class DomicilioCoperturaCalculator
{
    public static DomicilioCoperturaRiepilogo? Calcola(string? annoAccademico, IEnumerable<Domicilio> domicili)
    {
        if (annoAccademico?.Length != 8
            || !int.TryParse(annoAccademico.AsSpan(0, 4), NumberStyles.None, CultureInfo.InvariantCulture, out var annoInizio)
            || !int.TryParse(annoAccademico.AsSpan(4, 4), NumberStyles.None, CultureInfo.InvariantCulture, out var annoFine)
            || annoInizio < 1 || annoFine > 9999 || annoFine != annoInizio + 1)
            return null;

        var riepilogo = new DomicilioCoperturaRiepilogo
        {
            InizioPeriodo = new DateTime(annoInizio, 10, 1),
            FinePeriodo = new DateTime(annoFine, 9, 30)
        };
        var giorni = new HashSet<DateTime>();

        foreach (var domicilio in domicili.Where(d => d.CanHaveContracts() && !d.IsDeleted && d.DataFineValidita == null))
        {
            foreach (var contratto in domicilio.Contratti.Where(c => !c.IsDeleted && c.DataFineValidita == null))
            {
                var inizioContratto = contratto.DataInizio.Date;
                if (contratto.DataInizioSubentro.HasValue && contratto.DataInizioSubentro.Value.Date > inizioContratto)
                    inizioContratto = contratto.DataInizioSubentro.Value.Date;
                if (domicilio.DataInizio.HasValue && domicilio.DataInizio.Value.Date > inizioContratto)
                    inizioContratto = domicilio.DataInizio.Value.Date;

                AggiungiPeriodo(contratto.DataInizio.Date, contratto.DataFine ?? contratto.DataCessazione);
                foreach (var proroga in contratto.Proroghe.Where(p => !p.IsDeleted && p.DataFineValidita == null))
                    AggiungiPeriodo(proroga.DataDecorrenza.Date, proroga.DataScadenza);

                void AggiungiPeriodo(DateTime inizio, DateTime? fine)
                {
                    if (!fine.HasValue || contratto.DataInizio == default || fine.Value.Date < inizio)
                    {
                        riepilogo.PeriodiIncompleti = true;
                        return;
                    }

                    var termine = fine.Value.Date;
                    if (contratto.DataCessazione.HasValue && contratto.DataCessazione.Value.Date < termine)
                        termine = contratto.DataCessazione.Value.Date;
                    if (domicilio.DataFine.HasValue && domicilio.DataFine.Value.Date < termine)
                        termine = domicilio.DataFine.Value.Date;

                    if (inizio < inizioContratto)
                        inizio = inizioContratto;
                    var dal = inizio < riepilogo.InizioPeriodo ? riepilogo.InizioPeriodo : inizio;
                    var al = termine > riepilogo.FinePeriodo ? riepilogo.FinePeriodo : termine;
                    // L'unione dei giorni evita di sommare due volte contratti e proroghe sovrapposti.
                    for (var giorno = dal; giorno <= al; giorno = giorno.AddDays(1))
                        giorni.Add(giorno);
                }
            }
        }

        if (giorni.Count > 0)
        {
            riepilogo.InizioCopertura = giorni.Min();
            riepilogo.FineCopertura = giorni.Max();
        }
        for (var indice = 0; indice < 12; indice++)
        {
            var mese = riepilogo.InizioPeriodo.AddMonths(indice);
            riepilogo.Mesi.Add(new DomicilioCoperturaMese
            {
                Mese = mese,
                GiorniCoperti = giorni.Count(g => g.Year == mese.Year && g.Month == mese.Month)
            });
        }
        return riepilogo;
    }
}

public sealed class DomicilioCoperturaRiepilogo
{
    public DateTime InizioPeriodo { get; init; }
    public DateTime FinePeriodo { get; init; }
    public DateTime? InizioCopertura { get; set; }
    public DateTime? FineCopertura { get; set; }
    public bool PeriodiIncompleti { get; set; }
    public List<DomicilioCoperturaMese> Mesi { get; } = new();
    public int MesiCoperti => Mesi.Count(m => m.Coperto);
    public bool RequisitoRaggiunto => MesiCoperti >= 10;
}

public sealed class DomicilioCoperturaMese
{
    public DateTime Mese { get; init; }
    public int GiorniCoperti { get; init; }
    public bool Coperto => GiorniCoperti >= 15;
}

using System.Data;
using System.Data.SqlClient;

namespace ProcedureNet7;

internal sealed record CandidatoCi(long Domanda, string CodiceStudente, string CodiceFiscale, string Cognome,
    string Nome, string Tipo, short? AnnoCorso, int Posizione, decimal? Isee, decimal? Merito, bool InAttesa, int? Durata)
{
    internal const int TariffaMensile = 510;
    internal const int MesiMassimi = 10;
    internal const int SpeseViaggio = 150;
    internal int MesiFinanziati => InAttesa ? MesiMassimi : Math.Min(Durata ?? MesiMassimi, MesiMassimi);
    internal int ImportoBase => MesiFinanziati * TariffaMensile;
    internal int ImportoAttribuito => ImportoBase + SpeseViaggio;
}

internal sealed record VincitoriCi(IReadOnlyList<CandidatoCi> AnniSuccessivi, IReadOnlyList<CandidatoCi> PrimiAnni);

internal static class VincitoriContributoIntegrativo
{
    internal static List<CandidatoCi> LeggiIdonei(SqlConnection connessione, string annoAccademico)
    {
        const string query = """
            SELECT DISTINCT s.Codice_Studente, g.Num_domanda, g.Cod_fiscale, s.Cognome, s.Nome,
                   g.Anno_corso, g.TipoStudenteCriterio, g.Posizione, g.ISEEDSU, g.CoefficienteMerito,
                   vci.attesa_ci, vci.durata_ci
            FROM dbo.Graduatorie AS g
            INNER JOIN dbo.vEsiti_concorsiCI AS vc ON vc.Anno_accademico = g.Anno_accademico
                AND vc.Num_domanda = g.Num_domanda AND vc.Cod_tipo_esito = '1'
            INNER JOIN dbo.vSpecifiche_ci AS vci ON vci.anno_accademico = g.Anno_accademico
                AND vci.num_domanda = g.Num_domanda
            INNER JOIN dbo.Studente AS s ON s.Cod_fiscale = g.Cod_fiscale
            WHERE g.Anno_accademico = @anno AND g.Cod_beneficio = 'CI'
                AND g.Cod_tipo_graduat = '1' AND g.Cod_tipo_esito = '1'
            """;
        using var comando = new SqlCommand(query, connessione);
        comando.Parameters.Add("@anno", SqlDbType.Char, 8).Value = annoAccademico;
        using var reader = comando.ExecuteReader();
        var idonei = new List<CandidatoCi>();
        while (reader.Read())
        {
            long domanda = Convert.ToInt64(reader["Num_domanda"]);
            bool inAttesa = Convert.ToString(reader["attesa_ci"])?.Trim() switch
            {
                "0" => false,
                "1" => true,
                _ => throw new InvalidDataException($"Domanda {domanda}: attesa_ci deve essere 0 o 1.")
            };
            int? durata = null;
            if (!inAttesa && reader["durata_ci"] != DBNull.Value)
            {
                if (!int.TryParse(Convert.ToString(reader["durata_ci"]), out int mesi) || mesi < 0)
                    throw new InvalidDataException($"Domanda {domanda}: durata della mobilità non valida.");
                durata = mesi;
            }
            idonei.Add(new CandidatoCi(domanda, Convert.ToString(reader["Codice_Studente"])!.Trim(),
                ((string)reader["Cod_fiscale"]).Trim(), ((string)reader["Cognome"]).Trim(),
                ((string)reader["Nome"]).Trim(), Convert.ToString(reader["TipoStudenteCriterio"])!.Trim(),
                reader["Anno_corso"] as short?, Convert.ToInt32(reader["Posizione"]),
                reader["ISEEDSU"] as decimal?, reader["CoefficienteMerito"] as decimal?, inAttesa, durata));
        }
        return idonei;
    }

    internal static VincitoriCi Seleziona(IReadOnlyList<CandidatoCi> idonei, decimal fondo)
    {
        var primiAnni = new List<CandidatoCi>();
        var successivi = new List<CandidatoCi>();
        var dottorandiSuccessivi = new List<CandidatoCi>();
        var domande = new HashSet<long>();
        foreach (var candidato in idonei)
        {
            if (!domande.Add(candidato.Domanda))
                throw new InvalidDataException($"Domanda {candidato.Domanda}: più righe di graduatoria con dati diversi.");
            switch (candidato.Tipo)
            {
                case "0":
                case "3" when candidato.AnnoCorso == 1:
                    primiAnni.Add(candidato);
                    break;
                case "1":
                    if (candidato.Merito == null)
                        throw new InvalidDataException($"Domanda {candidato.Domanda}: coefficiente di merito mancante.");
                    successivi.Add(candidato);
                    break;
                case "3" when candidato.AnnoCorso.HasValue:
                    dottorandiSuccessivi.Add(candidato);
                    break;
                default:
                    throw new InvalidDataException($"Domanda {candidato.Domanda}: verificare tipologia studente e anno di corso.");
            }
            if (candidato.Tipo != "1" && candidato.Isee == null)
                throw new InvalidDataException($"Domanda {candidato.Domanda}: ISEEDSU mancante.");
        }

        if (dottorandiSuccessivi.Count > 0)
        {
            int totaleAnniSuccessivi = successivi.Count + dottorandiSuccessivi.Count;
            int quota = (int)decimal.Ceiling(100m * dottorandiSuccessivi.Count / totaleAnniSuccessivi);
            primiAnni.AddRange(OrdinaPerIsee(dottorandiSuccessivi).Take(quota));
        }

        decimal fondoPrimiAnni = decimal.Round(fondo * 0.10m, 2, MidpointRounding.AwayFromZero);
        var perMerito = successivi.OrderByDescending(c => c.Merito).ThenBy(c => c.Posizione).ThenBy(c => c.Domanda);
        return new VincitoriCi(Assegna(perMerito, fondo - fondoPrimiAnni), Assegna(OrdinaPerIsee(primiAnni), fondoPrimiAnni));
    }

    private static IOrderedEnumerable<CandidatoCi> OrdinaPerIsee(IEnumerable<CandidatoCi> idonei) =>
        idonei.OrderBy(c => c.Isee).ThenBy(c => c.Posizione).ThenBy(c => c.Domanda);

    private static List<CandidatoCi> Assegna(IEnumerable<CandidatoCi> graduatoria, decimal residuo)
    {
        var vincitori = new List<CandidatoCi>();
        foreach (var candidato in graduatoria)
        {
            if (candidato.ImportoAttribuito > residuo)
                break;
            vincitori.Add(candidato);
            residuo -= candidato.ImportoAttribuito;
        }
        return vincitori;
    }
}

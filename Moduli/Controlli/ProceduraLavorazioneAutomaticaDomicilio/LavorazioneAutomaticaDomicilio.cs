using System.Data.SqlClient;

namespace ProcedureNet7
{
    internal sealed class LavorazioneAutomaticaDomicilio : BaseProcedure<ArgsLavorazioneAutomaticaDomicilio>
    {
        public string? OutputPath { get; private set; }

        public LavorazioneAutomaticaDomicilio(MasterForm? masterForm, SqlConnection? connection) : base(masterForm, connection) { }

        public override void RunProcedure(ArgsLavorazioneAutomaticaDomicilio args)
        {
            ArgumentNullException.ThrowIfNull(args);
            using var analyzer = new ControlloDomicilio(_masterForm, CONNECTION);
            var requests = analyzer.Analyze(new ArgsControlloDomicilio
            {
                _selectedAA = args.AnnoAccademico, _folderPath = args.CartellaCsv
            }, forAutomation: true, useOcr: args.UsaOcr, unlimitedOcrUrl: args.UnlimitedOcrUrl);
            Logger.LogInfo(90, args.Simulazione ? "Simulazione: nessuna istanza verrà modificata." : "Avvio accoglimento delle sole istanze idonee.");
            var results = DomicilioAutomaticEngine.Run(requests, args.Simulazione,
                args.Simulazione ? null : new DomicilioAutomaticProcessExecutor(CONNECTION!,
                    ReferenceEquals(_masterForm?.MainConnection, CONNECTION)
                        ? _masterForm?.MainConnectionString : CONNECTION?.ConnectionString));
            string anno = args.AnnoAccademico.Trim();
            OutputPath = DomicilioAutomaticReport.Export(requests, results, args.Simulazione, args.CartellaCsv, anno);
            string riepilogoVerifica = "";
            if (!args.Simulazione)
            {
                string log = Path.ChangeExtension(OutputPath, "Verifica_Serbenco.csv");
                Logger.LogInfo(99, $"Export istanze salvato in {OutputPath}. Avvio verifica SerbencoWEB. Log: {log}");
                var (ok, nok) = VerificaDomiciliAccolti.EseguiAsync(requests, results, CONNECTION!, anno, log)
                    .GetAwaiter().GetResult();
                riepilogoVerifica = $". Verifica SerbencoWEB: OK {ok}, NOK {nok}. Log: {log}";
            }
            Logger.LogInfo(100, $"{(args.Simulazione ? "Simulazione" : "Lavorazione")} completata. CSV: {OutputPath}. " +
                string.Join("; ", results.GroupBy(x => x.Outcome).Select(x => $"{x.Key}: {x.Count()}")) + riepilogoVerifica);
        }
    }
}

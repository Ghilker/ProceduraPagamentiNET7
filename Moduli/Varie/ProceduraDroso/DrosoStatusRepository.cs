using System.Data;
using System.Data.SqlClient;
using System.Data.SqlTypes;
using static ProcedureNet7.DrosoFieldVerification;

namespace ProcedureNet7
{
    internal sealed record DrosoStatusResult(bool Applied, DateTime? StatusDate, int? CurrentStatusId, string CurrentStatus);

    internal static class DrosoStatusRepository
    {
        public static async Task ApplyAsync(SqlConnection connection, DrosoSession session,
            IProgress<string> progress, CancellationToken cancellation, IReadOnlyList<DrosoDocument>? subset = null)
        {
            cancellation.ThrowIfCancellationRequested();
            // Local and older sessions need no database connection, even when they
            // contain a completed classification or a manually entered identifier.
            var documents = subset ?? session.Documents;
            bool hasPending = documents.Any(document => string.IsNullOrEmpty(document.AppliedStatus)
                && UnavailableReason(session, document) is null);
            if (!hasPending)
            {
                await ApplyOutcomesAsync(session, (_, _) => throw new InvalidOperationException("Nessun allegato aggiornabile."),
                    progress, cancellation, documents);
                return;
            }
            if (string.IsNullOrWhiteSpace(session.SourceServer)
                || !string.Equals(connection.DataSource, session.SourceServer, StringComparison.OrdinalIgnoreCase)
                || !string.Equals(connection.Database, session.SourceDatabase, StringComparison.OrdinalIgnoreCase))
            {
                foreach (var document in documents.Where(document => string.IsNullOrEmpty(document.AppliedStatus)))
                    document.StatusUpdateNote = "Server o database diversi da quelli di estrazione, oppure origine incompleta: stato non aggiornato.";
                session.Save();
                progress.Report("Server o database diversi da quelli di estrazione, oppure origine incompleta: nessuno stato aggiornato.");
                return;
            }
            if (connection.State != ConnectionState.Open)
                throw new InvalidOperationException("Collegare prima ProcedureNet7 al database di origine della sessione.");

            // Clone the already authenticated connection once, without reading or
            // persisting its credentials. Classification never runs in a transaction.
            using var worker = (SqlConnection)((ICloneable)connection).Clone();
            await worker.OpenAsync(cancellation);
            if (!string.Equals(worker.DataSource, session.SourceServer, StringComparison.OrdinalIgnoreCase)
                || !string.Equals(worker.Database, session.SourceDatabase, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("La connessione non corrisponde al server e database della sessione.");
            await ApplyOutcomesAsync(session, async (document, token) =>
            {
                using var transaction = worker.BeginTransaction(IsolationLevel.Serializable);
                using var command = CreateInsertCommand(worker, transaction, document, session.FilesDatabase);
                DrosoStatusResult result;
                using (var reader = await command.ExecuteReaderAsync(token))
                {
                    if (!await reader.ReadAsync(token))
                        throw new InvalidDataException("Esito del salvataggio dello stato assente.");
                    result = new(reader.GetBoolean(0), reader.IsDBNull(1) ? null : reader.GetDateTime(1),
                        reader.IsDBNull(2) ? null : reader.GetInt32(2), reader.IsDBNull(3) ? "" : reader.GetString(3));
                }
                token.ThrowIfCancellationRequested();
                transaction.Commit();
                return result;
            }, progress, cancellation, documents);
        }

        internal static async Task ApplyOutcomesAsync(DrosoSession session,
            Func<DrosoDocument, CancellationToken, Task<DrosoStatusResult>> write,
            IProgress<string> progress, CancellationToken cancellation, IReadOnlyList<DrosoDocument>? subset = null)
        {
            int applied = 0, skipped = 0;
            try
            {
                foreach (var document in subset ?? session.Documents)
                {
                    cancellation.ThrowIfCancellationRequested();
                    if (!string.IsNullOrEmpty(document.AppliedStatus))
                    {
                        skipped++;
                        continue;
                    }
                    string? reason = UnavailableReason(session, document);
                    if (reason is not null)
                    {
                        document.StatusUpdateNote = reason;
                        skipped++;
                        continue;
                    }
                    try
                    {
                        DrosoStatusResult result = await write(document, cancellation);
                        if (result.Applied)
                        {
                            if (result.StatusDate is null || result.CurrentStatus != document.ProposedStatus)
                                throw new InvalidDataException("Conferma SQL dello stato non coerente con l'esito richiesto.");
                            document.AppliedStatus = result.CurrentStatus;
                            document.AppliedStatusId = result.CurrentStatusId;
                            document.AppliedAt = result.StatusDate;
                            document.StatusUpdateNote = result.CurrentStatus == "04" ? "04 — Respinto: più tipologie di documento nello stesso file."
                                : document.Fields.Any(f => f.Esito == DrosoFieldOutcome.DaRettificare)
                                ? "05 — Validato con rettifiche registrate." : "05 — Validato dopo il confronto dei dati.";
                            applied++;
                        }
                        else
                        {
                            document.StatusUpdateNote = "Dati, PDF o stato cambiati dopo l'estrazione. Eseguire una nuova estrazione.";
                            skipped++;
                        }
                    }
                    catch
                    {
                        // A lost acknowledgement can occur after commit: do not
                        // claim rollback or reapply without the SQL version guard.
                        document.StatusUpdateNote = "Salvataggio SQL non confermato: verificare lo stato corrente prima di riprovare.";
                        throw;
                    }
                    progress.Report($"Stati: {applied} salvati, {skipped} non applicati, {applied + skipped}/{subset?.Count ?? session.Documents.Count} esaminati.");
                }
                progress.Report($"Aggiornamento stati terminato: {applied} salvati, {skipped} non applicati.");
            }
            finally
            {
                // Preserve completed rows on cancellation/error together with the
                // original classification, confidence and checkpoint identity.
                session.Save();
            }
        }

        private static string? UnavailableReason(DrosoSession session, DrosoDocument document)
        {
            if (string.IsNullOrWhiteSpace(session.SourceDatabase))
                return "Sessione locale o senza origine database: stato non aggiornato.";
            if (!session.FreshExtraction)
                return "Per scrivere nel database occorre una nuova estrazione.";
            if (document.OfficeOutcome is "Respinto" or "Da approfondire")
                return "Validazione sospesa per l'esito registrato dall'ufficio.";
            if (document.Fields.Any(f => document.FieldNote(f).Length > 0))
                return "Validazione sospesa per la nota di revisione su un campo.";
            if (string.IsNullOrWhiteSpace(session.CheckpointSha256) && !document.PdfUnreadable)
                return "Modello dell'analisi non identificato: stato non aggiornato.";
            return DocumentUnavailableReason(document);
        }

        private static string? DocumentUnavailableReason(DrosoDocument document)
        {
            if (document.ProposedStatus is not ("05" or "04"))
                return document.RetryOcr ? "Da riprovare · " + document.StatusReason : "Da verificare · " + document.StatusReason;
            if (document.FileId is not > 0 || !IsDigest(document.Sha256) || !IsDigest(document.DeclarationHash))
                return "Identità del PDF o della dichiarazione assente.";
            if (document.IdAllegato <= 0 || document.IdAllegato > 999999999999999999
                || string.IsNullOrWhiteSpace(document.CodiceFiscale) || document.CodiceFiscale.Trim().Length != 16)
                return "Identità database dell'allegato assente o non valida: stato non aggiornato.";
            if (document.SelectedStatusId is not > 0 or > int.MaxValue || document.SubmittedAt is not DateTime selected
                || selected < SqlDateTime.MinValue.Value || selected > SqlDateTime.MaxValue.Value)
                return "Versione dello stato estratto assente o non valida: eseguire una nuova estrazione.";
            return null;
        }

        private static bool IsDigest(string value) => value.Length == 64 && value.All(Uri.IsHexDigit);

        internal static SqlCommand CreateInsertCommand(SqlConnection connection, SqlTransaction transaction, DrosoDocument document, string filesDatabase)
        {
            string? reason = DocumentUnavailableReason(document);
            if (reason is not null) throw new ArgumentException(reason, nameof(document));
            var command = connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandTimeout = 90;
            string corrections = document.ProposedStatus == "05" ? PrepareCorrections(command, document) : "";
            command.CommandText = @"
SET NOCOUNT ON;
DECLARE @currentId int, @currentStatus varchar(2), @currentDate datetime;
DECLARE @applied bit=0, @statusDate datetime=NULL, @attachmentMatches bit=0;
SELECT @attachmentMatches=1
FROM dbo.ALLEGATI WITH (UPDLOCK,HOLDLOCK)
WHERE id_allegato=@id AND cod_fiscale=@cf AND data_fine_validita IS NULL
  AND ((@category='01' AND Cod_tipo_allegato='42') OR (@category IN ('02','03') AND Cod_tipo_allegato IN ('02','39')));
SELECT TOP (1) @currentId=Id_STATUS_ALLEGATI, @currentStatus=cod_status, @currentDate=data_validita
FROM dbo.STATUS_ALLEGATI WITH (UPDLOCK,HOLDLOCK)
WHERE id_allegato=@id AND data_fine_validita IS NULL
ORDER BY data_validita DESC,Id_STATUS_ALLEGATI DESC;
IF @attachmentMatches=1 AND @currentStatus='01'
    AND @currentId=@expectedId AND @currentDate=@expectedDate
    AND NOT EXISTS (SELECT 1 FROM dbo.STATUS_ALLEGATI WHERE id_allegato=@id AND Id_STATUS_ALLEGATI<>@currentId AND data_validita>=@currentDate)
    AND NOT EXISTS (SELECT 1 FROM dbo.Specifiche_permesso_soggiorno p JOIN dbo.ALLEGATI a ON a.id_allegato=p.id_allegato
        WHERE p.Cod_fiscale=@cf AND p.Tipo_documento=@category AND p.id_allegato>@id AND a.data_fine_validita IS NULL
          AND ISNULL(p.Tipo_permesso,'') IN (ISNULL(@permitType,''),ISNULL(@effectivePermitType,'')))
    AND EXISTS (SELECT 1 FROM (SELECT @id Id_allegato,@cf cf) s
        WHERE HASHBYTES('SHA2_256', (" + DrosoDocumentRepository.DeclarationSql + @"))=@declaration)
    AND (SELECT COUNT_BIG(*) FROM " + DrosoDocumentRepository.ArchiveTableName(filesDatabase) + @" WHERE Id_Allegato_Adisu=@id)=1
    AND EXISTS (SELECT 1 FROM " + DrosoDocumentRepository.ArchiveTableName(filesDatabase) + @"
        WHERE Id_Allegato_Adisu=@id AND id_allegato=@file AND cod_fiscale=@cf
        AND HASHBYTES('SHA2_256',CONVERT(varbinary(max),[file]))=@pdf)
BEGIN
    SET @statusDate=GETDATE();
    IF @statusDate<DATEADD(millisecond,4,@currentDate) SET @statusDate=DATEADD(millisecond,4,@currentDate);
    IF @status='04' OR @category<>'01' OR @passportExpiry>=CONVERT(date,@statusDate)
    BEGIN
        " + corrections + @"
        UPDATE dbo.STATUS_ALLEGATI SET data_fine_validita=@statusDate WHERE Id_STATUS_ALLEGATI=@currentId;
        INSERT INTO dbo.STATUS_ALLEGATI
            (id_allegato,cod_status,data_validita,utente,data_fine_validita,Motivazione_Esclusione,Messaggio_inviato)
        VALUES (@id,@status,@statusDate,SUSER_SNAME(),NULL,@rejectionReason,NULL);
        IF @status='04'
            UPDATE dbo.ALLEGATI SET data_fine_validita=@statusDate WHERE id_allegato=@id AND data_fine_validita IS NULL;
        SET @currentId=CONVERT(int,SCOPE_IDENTITY());
        SET @currentStatus=@status;
        SET @applied=1;
    END;
END;
SELECT @applied AS Applied,@statusDate AS StatusDate,@currentId AS CurrentStatusId,@currentStatus AS CurrentStatus;";
            var id = command.Parameters.Add("@id", SqlDbType.Decimal);
            id.Precision = 18;
            id.Scale = 0;
            id.Value = (decimal)document.IdAllegato;
            command.Parameters.Add("@cf", SqlDbType.Char, 16).Value = document.CodiceFiscale.Trim();
            command.Parameters.Add("@expectedId", SqlDbType.Int).Value = checked((int)document.SelectedStatusId!.Value);
            command.Parameters.Add("@expectedDate", SqlDbType.DateTime).Value = document.SubmittedAt!.Value;
            command.Parameters.Add("@passportExpiry", SqlDbType.Date).Value = (object?)document.PassportExpiry ?? DBNull.Value;
            command.Parameters.Add("@status", SqlDbType.Char, 2).Value = document.ProposedStatus;
            command.Parameters.Add("@rejectionReason", SqlDbType.VarChar, 50).Value = document.ProposedStatus == "04"
                ? "Documenti diversi nello stesso file" : DBNull.Value;
            command.Parameters.Add("@category", SqlDbType.VarChar, 2).Value = document.Declaration!.CategoryCode!.Trim();
            command.Parameters.Add("@permitType", SqlDbType.VarChar, 2).Value = (object?)document.Declaration.PermitType ?? DBNull.Value;
            command.Parameters.Add("@effectivePermitType", SqlDbType.VarChar, 2).Value = (object?)
                (document.Fields.FirstOrDefault(f => f.Campo == Permit)?.ValoreArchivio ?? document.Declaration.PermitType) ?? DBNull.Value;
            command.Parameters.Add("@versionId", SqlDbType.Int).Value = document.Declaration.VersionId;
            command.Parameters.Add("@file", SqlDbType.Decimal).Value = document.FileId!.Value;
            command.Parameters.Add("@declaration", SqlDbType.Binary, 32).Value = Convert.FromHexString(document.DeclarationHash);
            command.Parameters.Add("@pdf", SqlDbType.Binary, 32).Value = Convert.FromHexString(document.Sha256);
            return command;
        }

        private static string PrepareCorrections(SqlCommand command, DrosoDocument document)
        {
            var assignments = new List<string>();
            string reasonGuard = "";
            foreach (var field in document.Fields.Where(f => f.Esito == DrosoFieldOutcome.DaRettificare))
            {
                string value = field.ValoreArchivio ?? throw new InvalidDataException("Valore della rettifica assente.");
                string column = (document.DeclaredLabel, field.Campo) switch
                {
                    ("RICEVUTA", Request) => "Data_richiesta_rilascio_rinnovo",
                    ("RICEVUTA", Appointment) => "Data_appuntamento",
                    ("RICEVUTA", Passport) => "Num_Passaporto_Riferimento",
                    ("RICEVUTA", Postal) => "Numero_Assicurata",
                    ("RICEVUTA", Code) => "Codice_Username",
                    ("PASSAPORTO" or "PERMESSO_SOGGIORNO", Number) => "Num_documento",
                    ("PASSAPORTO" or "PERMESSO_SOGGIORNO", Expiry) => "Data_scadenza",
                    ("PASSAPORTO", Issued) => "DataRilascioPassaporto",
                    ("PASSAPORTO", Issuer) => "EnteRilascio",
                    ("PERMESSO_SOGGIORNO", Reason) => "Motivazione_permesso",
                    ("PERMESSO_SOGGIORNO", Permit) => "Tipo_permesso",
                    _ => throw new InvalidDataException("Campo non rettificabile per questa categoria.")
                };
                var parameter = "@new" + column;
                string expression = parameter;
                if (field.Campo is Expiry or Issued or Request or Appointment)
                    command.Parameters.Add(parameter, SqlDbType.Date).Value = ReadDate(value) ?? throw new InvalidDataException("Data non interpretabile.");
                else
                    command.Parameters.Add(parameter, SqlDbType.NVarChar, -1).Value = value;
                if (field.Campo == Reason)
                {
                    string from = " FROM dbo.Tipologie_Motivi_Richiesta_PS WHERE Descrizione=" + parameter;
                    reasonGuard = "IF (SELECT COUNT_BIG(*)" + from + ")<>1 BEGIN SELECT @applied,NULL,@currentId,@currentStatus; RETURN; END;";
                    expression = "(SELECT Cod_Motivo" + from + ")";
                }
                assignments.Add(column + "=" + expression);
                if (field.Campo == Permit && value is "02" or "03") assignments.Add("Data_scadenza=NULL");
            }
            if (assignments.Count == 0) return "";
            return reasonGuard + "\nUPDATE dbo.Specifiche_permesso_soggiorno SET " + string.Join(", ", assignments) +
                ",utente=SUSER_SNAME() WHERE Id_Specifiche_permesso_soggiorno=@versionId AND id_allegato=@id AND Cod_fiscale=@cf AND Tipo_documento=@category;" +
                "\nIF @@ROWCOUNT<>1 THROW 51000, 'Versione delle specifiche cambiata.', 1;";
        }
    }
}

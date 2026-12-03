-- Riallinea il flag dei domicili correnti che hanno almeno un contratto corrente.
-- Include tutti gli anni accademici e tutti gli operatori, anche AUTO_DOMICILIO.
-- Contratto corrente: DATA_FINE_VALIDITA IS NULL e IS_DELETED = 0;
-- la scadenza del contratto non determina la validita della sua registrazione.
-- Modifica soltanto INSERIMENTO_DATI_CONTRATTO; le righe storiche restano invariate.
USE ADISU;
SET NOCOUNT ON;
SET XACT_ABORT ON;
DECLARE @Applica bit = 0; -- 0 = anteprima; 1 = aggiorna e COMMIT

IF @@TRANCOUNT <> 0
    THROW 50000, 'Eseguire senza altre transazioni aperte.', 1;

BEGIN TRY
    BEGIN TRANSACTION;

    SELECT d.ID AS ID_DOMICILIO, d.COD_FISCALE, d.ANNO_ACCADEMICO, d.NUM_DOMANDA,
           d.INSERIMENTO_DATI_CONTRATTO AS FLAG_ORIGINALE
    INTO #BonificaInserimentoDatiContratto
    FROM dbo.Domicili d WITH (UPDLOCK, HOLDLOCK)
    WHERE d.TIPO_LUOGO = 'DOM'
      AND d.DATA_FINE_VALIDITA IS NULL
      AND d.IS_DELETED = 0
      AND (d.INSERIMENTO_DATI_CONTRATTO = 0 OR d.INSERIMENTO_DATI_CONTRATTO IS NULL)
      AND EXISTS (
          SELECT 1
          FROM dbo.Contratti c WITH (HOLDLOCK)
          WHERE c.ID_DOMICILIO = d.ID
            AND c.DATA_FINE_VALIDITA IS NULL
            AND c.IS_DELETED = 0);

    DECLARE @Attesi int = (SELECT COUNT(*) FROM #BonificaInserimentoDatiContratto);
    SELECT @Attesi AS DOMICILI_DA_CORREGGERE;
    SELECT ID_DOMICILIO, COD_FISCALE, ANNO_ACCADEMICO, NUM_DOMANDA,
           FLAG_ORIGINALE, CAST(1 AS bit) AS FLAG_PROPOSTO
    FROM #BonificaInserimentoDatiContratto
    ORDER BY ANNO_ACCADEMICO, NUM_DOMANDA, ID_DOMICILIO;

    IF @Applica = 1
    BEGIN
        UPDATE d
        SET INSERIMENTO_DATI_CONTRATTO = 1
        FROM dbo.Domicili d
        JOIN #BonificaInserimentoDatiContratto b ON b.ID_DOMICILIO = d.ID;

        DECLARE @Aggiornati int = @@ROWCOUNT;
        IF @Aggiornati <> @Attesi
            THROW 50001, 'Numero domicili aggiornati diverso dall''anteprima: bonifica annullata.', 1;

        DROP TABLE #BonificaInserimentoDatiContratto;
        COMMIT;
        SELECT @Aggiornati AS DOMICILI_CORRETTI;
    END
    ELSE
    BEGIN
        ROLLBACK;
        PRINT 'Sola anteprima: nessun dato modificato. Per applicare impostare @Applica = 1.';
    END;
END TRY
BEGIN CATCH
    IF XACT_STATE() <> 0 ROLLBACK;
    THROW;
END CATCH;

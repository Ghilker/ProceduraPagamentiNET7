# Prelavorazione documenti con Droso

Menu **Varie - PrelavorazioneDocumentiDroso**, nelle configurazioni VARIE e Debug, profilo Funzionario o superiore.

## Uso

1. Collegare ProcedureNet7 al database come per le altre procedure.
2. Impostare facoltativamente **Data presentazione: dal / al**, spuntando gli estremi desiderati. Il filtro usa la data dello stato pendente 01 dell'allegato e comprende tutta la giornata finale. Con entrambi gli estremi disattivati non c'è un filtro di date. Il limite iniziale è 100 allegati: **0 indica tutti gli allegati selezionabili**, senza un limite sostitutivo; un numero positivo limita il totale estratto.
3. Premere **Avvia**: la procedura estrae gli allegati pendenti, scarica fino a quattro PDF contemporaneamente su connessioni dedicate e avvia automaticamente l'analisi con il modello integrato. I trasferimenti sono in streaming, con controlli di dimensione, intestazione PDF e hash; gli errori di un allegato non fermano gli altri. **Annulla** interrompe l'elaborazione e conserva i risultati già registrati.
4. Aprire **Documenti e dettagli…** per filtrare i risultati, aprire i PDF, registrare correzioni con **Salva revisione locale** e consultare modello, sessione e avanzamento. La finestra può restare aperta durante la lavorazione. Le azioni locali, l'esportazione e la pulizia sono raccolte nella stessa finestra.

Non occorre selezionare un eseguibile o una cartella modello. Nei dettagli, **Altre azioni → Impostazioni…** contiene soltanto cartella delle sessioni e database allegati (`ADISU_ALLEGATI`, sullo stesso server della connessione principale). Le vecchie impostazioni dell'eseguibile e del modello vengono ignorate; cartella sessioni e database vengono conservati.

Per prove senza DB: nei dettagli, **Altre azioni → Carica PDF locali…**, poi **Analizza sessione**. La stessa azione rianalizza una sessione riaperta. Con **Apri sessione…** si riprende `session.json`; **Esporta CSV…** salva il riepilogo. Le correzioni locali sono conservate anche dopo una nuova analisi dello stesso lotto.

Per diagnosticare una simulazione, selezionare **Salva debug OCR completo (simulazione)** prima di avviarla o di usare **Analizza sessione**. Il file `debug-droso-*.txt` viene creato nella cartella della sessione e si può aprire con **Altre azioni → Apri ultimo debug OCR**. Contiene dati personali, testo PDF, testo OCR, risposte originali del modello anche troncate, errori, log di classificazione, dichiarazioni, confronti e motivi degli esiti. La lettura OCR viene ripetuta senza usare la cache per registrare la risposta effettiva. Anche in caso di annullamento resta disponibile la parte già scritta. La funzione è disponibile in simulazione.

La preparazione esegue il rendering di fino a quattro PDF contemporaneamente, mantenendo tutte le pagine e la risoluzione precedente. Poppler produce immagini RGB temporanee in PPM; Pillow le salva in PNG senza perdita con compressione 3, evitando il costo del salvataggio PNG di Poppler. I PPM vengono eliminati anche in caso di errore o annullamento. Le immagini decodificate restano identiche e i PNG già preparati rimangono riutilizzabili. I duplicati vengono preparati una sola volta. Le immagini sono conservate nella cartella `prepared` della sessione e riutilizzate nelle analisi successive soltanto se PDF, manifest e hash delle pagine corrispondono; una preparazione incompleta o alterata viene rigenerata. Il Logger distingue i tempi di selezione SQL, download e preparazione e indica i PDF riutilizzati.

Durante la classificazione, un worker CPU prepara fino a due pagine in anticipo mentre il modello elabora quelle disponibili. Rimangono invariati immagini, ordine delle pagine, aggregazione dell'intero PDF, pesi e soglie; la memoria aggiuntiva è limitata alla coda di pagine. Annullamento ed errori chiudono anche il worker. Il Logger riporta il tempo della classificazione. I modelli con risposte congelate mantengono il percorso della cache senza letture anticipate delle immagini.

**Elimina download** cancella, dopo conferma, le copie dei PDF e le immagini preparate della sola sessione aperta, inclusi i file temporanei e le immagini delle analisi precedenti. Conserva `session.json`, risultati, CSV e log; non segue i percorsi originali presenti nelle righe né collegamenti a cartelle esterne. Il comando è disabilitato durante una lavorazione. Dopo la pulizia, per aprire o rianalizzare i PDF è necessario riscaricarli o importarli. Per pulire un'altra sessione, aprirla con **Apri sessione**.

Le sessioni sono salvate per impostazione predefinita in `%LOCALAPPDATA%\ProcedureNet7\DrosoSessioni`. Includono PDF, identificativi, hash del modello e revisioni. I PDF hanno percorsi assoluti: non spostare soltanto `session.json`. Le impostazioni non contengono credenziali SQL.

## Modello nella solution

`DrosoAssets` contiene:

- `model/best.pt` e `model/model.json`: Droso V4 `V1-20261013-085314-3355`, checkpoint migliore dell'epoca 9, con encoder ResNet18 dell'epoca 7 congelato e incorporato nei pesi;
- `model/decision-visual-only.json`: soglie scelte sulla validazione e associate allo stesso checkpoint;
- `brain/visual-graph.pt`: grafo utilizzato dal modello;
- `scripts`: motore Python e ingresso di inferenza `infer_procedure.py`;
- `manifest.json`: identità e SHA256 dei pesi, dei metadati, del grafo e della politica delle soglie.

Il progetto copia automaticamente queste risorse negli output di build e publish, preservandone la struttura. Prima dell'analisi ne verifica l'integrità. Nessuna scrittura avviene accanto al modello: PDF preparati, verifica e diagnostica sono nella sessione.

Il checkpoint è `F8DD5D50E95024899256960A543DA93109093BC7F8A1C1C684F6BCFD822FB4A1`. Non occorre la cartella della ResNet18 sorgente né scaricare i suoi pesi: l'encoder è già nel modello. Per il caricamento serve torchvision 0.23.0, compatibile con il PyTorch 2.8.0 installato. I moduli Python del pacchetto includono il nuovo ingresso RGB e il suo adattatore. Questo percorso ricalcola le risposte e non usa la cache del vecchio modello.

ProcedureNet7 avvia direttamente Python/PyTorch, senza `DrosoDocLab.exe` e senza interfaccia WPF. Usa automaticamente Python e Poppler già installati per l'utente del PC GPU, tramite le posizioni gestite in `%LOCALAPPDATA%\DrosoDocLab`. Sono riconosciuti anche runtime distribuiti in `DrosoAssets/runtime/python/Scripts/python.exe` e `DrosoAssets/runtime/poppler/Library/bin`. Python/PyTorch e Poppler non sono duplicati nel repository: su un altro PC devono essere installati. La cache di risposte esistente `D:\DrosoDocLab\responses-v2` rimane disponibile soltanto per i modelli precedenti.

## Log ed errori

Avvio, avanzamento, completamento, annullamento ed eccezioni vengono registrati nel **Logger integrato di ProcedureNet7**. Gli errori includono stack trace e cause interne, copiabili dal log principale; non sono più confinati a una finestra di avviso. Il Logger mantiene il proprio salvataggio dei log nella cartella Documenti dell'utente, `procedure/logs`.

Ogni analisi conserva anche `request.json`, `events.jsonl`, `result.json` e, se presenti, `error.txt` e `engine-stderr.log`. Le richieste contengono percorsi dei PDF e delle risorse, non credenziali SQL.

Il precedente accesso negato era emerso durante la sostituzione di `progress.json` nel collegamento a Droso. L'avanzamento ora viaggia sullo standard output del processo: non viene letto o sostituito quel file. La cartella di lavorazione viene verificata in scrittura prima di avviare il motore; un eventuale diniego riporta nel Logger il percorso e l'eccezione completa.

## Perimetro e decisioni

Le coorti sono quelle dell'estrazione mail: OLD 20232024–20252026, NEW 20262027. Sono selezionati gli ultimi allegati attivi per studente/tipo documento/tipo permesso con ultimo stato non ambiguo 01. Il limite è per allegato, non per studente. Ogni estrazione crea una sessione distinta; i collegamenti ai file ambigui e gli errori di download restano nel riepilogo.

Droso classifica il PDF completo (fino a 30 MB e 20 pagine). La verifica automatica richiede una categoria coerente, una confidenza superiore al 90% e un esito del modello senza richiesta di revisione. Il confronto usa il testo estratto con iText o la trascrizione delle pagine renderizzate con Unlimited-OCR-2. Una pagina OCR troncata o senza testo viene ritentata in due sezioni sovrapposte: entrambe devono restituire testo senza errori di troncamento. Droso non usa la cache condivisa con il domicilio per queste trascrizioni. Se una pagina resta non leggibile, il confronto prosegue sulle altre: l'allegato rimane da riprovare, salvo che sia già accertata la presenza di due tipi di documento. Il riconoscimento di passaporto, ricevuta e permesso nello stesso PDF usa i caratteri e le etichette leggibili nelle singole pagine; un riferimento a un passaporto sulla ricevuta non dimostra la presenza del passaporto. Il visto accompagna il passaporto.

- Sul passaporto verifica nome, cognome e validità alla data odierna. Il giorno di scadenza è incluso.
- Sulla ricevuta verifica la data della richiesta e il passaporto di riferimento. Se presenti, legge anche appuntamento e dati dell’assicurata.
- Sul permesso verifica titolare, collegamento tra pagine, numero, motivo, tipo e scadenza per i titoli a scadenza.

Il valore leggibile e univoco sul documento prevale su un campo documentale mancante o diverso. Il confronto riporta il valore dichiarato, quello letto e la pagina. L’anagrafica dello studente identifica il titolare. Letture incompatibili o campi obbligatori illeggibili portano a **Da verificare**. Un servizio OCR indisponibile consente di riprovare.

In simulazione le proposte sono conservate nella sessione; l'anteprima della comunicazione è visibile nei dettagli e nel CSV. Con **Salva esiti e invia comunicazioni** una nuova estrazione può registrare le rettifiche nelle specifiche del documento insieme allo stato **05 — Validato**; allo studente viene inviata una comunicazione con i dati modificati. Non si invia una comunicazione di rettifica quando non ci sono dati modificati. Se sono riconosciute almeno due tipologie diverse, viene proposto lo stato **04 — Respinto** senza rettifiche, seguito da una comunicazione allo studente che chiede di ricaricare i documenti separatamente. Una comunicazione non confermata può essere riprovata da **Altre azioni → Riprova comunicazioni**. Un allegato ancora **Da verificare** conserva tutti i suoi dati in archivio. Prima del salvataggio vengono ricontrollati la versione delle specifiche, il PDF e lo stato pendente.

## Verifiche

Compilare `Tests\DrosoSoggiorno\DrosoSoggiorno.Tests.csproj` con MSBuild di Visual Studio e la configurazione VARIE. Eseguire `DrosoSoggiorno.Tests.exe` per i casi sintetici. L’opzione `--sql` verifica estrazione, rettifiche, stato, concorrenza e rollback in un database temporaneo LocalDB.

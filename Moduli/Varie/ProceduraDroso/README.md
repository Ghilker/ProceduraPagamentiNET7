# Prelavorazione documenti con Droso

Menu **Varie - PrelavorazioneDocumentiDroso**, nelle configurazioni VARIE e Debug, profilo Funzionario o superiore.

## Uso

1. Collegare ProcedureNet7 al database come per le altre procedure.
2. Impostare facoltativamente **Data presentazione: dal / al**, spuntando gli estremi desiderati. Il filtro usa la data dello stato pendente 01 dell'allegato e comprende tutta la giornata finale. Con entrambi gli estremi disattivati non c'è un filtro di date. Il limite iniziale è 100 allegati: **0 indica tutti gli allegati selezionabili**, senza un limite sostitutivo; un numero positivo limita il totale estratto.
3. Premere **Avvia**: la procedura estrae gli allegati pendenti, scarica fino a quattro PDF contemporaneamente su connessioni dedicate e avvia automaticamente l'analisi con il modello integrato. I trasferimenti sono in streaming, con controlli di dimensione, intestazione PDF e hash; gli errori di un allegato non fermano gli altri. **Annulla** interrompe l'elaborazione e conserva i risultati già registrati.
4. Aprire **Documenti e dettagli…** per filtrare i risultati, aprire i PDF, registrare correzioni con **Salva revisione locale** e consultare modello, sessione e avanzamento. La finestra può restare aperta durante la lavorazione. Le azioni locali, l'esportazione e la pulizia sono raccolte nella stessa finestra.

Non occorre selezionare un eseguibile o una cartella modello. Nei dettagli, **Altre azioni → Impostazioni…** contiene soltanto cartella delle sessioni e database allegati (`ADISU_ALLEGATI`, sullo stesso server della connessione principale). Le vecchie impostazioni dell'eseguibile e del modello vengono ignorate; cartella sessioni e database vengono conservati.

Per prove senza DB: nei dettagli, **Altre azioni → Carica PDF locali…**, poi **Analizza sessione**. La stessa azione rianalizza una sessione riaperta. Con **Apri sessione…** si riprende `session.json`; **Esporta CSV…** salva il riepilogo. Le correzioni locali sono conservate anche dopo una nuova analisi dello stesso lotto.

Per diagnosticare una simulazione, selezionare **Salva debug OCR completo (simulazione)** prima di avviarla o di usare **Analizza sessione**. Il file `debug-droso-*.txt` viene creato nella cartella della sessione e si può aprire con **Altre azioni → Apri ultimo debug OCR**. Contiene dati personali, testo PDF, testo OCR, risposte originali del modello anche troncate, errori, log di classificazione, dichiarazioni, confronti e motivi degli esiti. Il debug registra il testo estratto, le aree rilevate da Paddle e la risposta effettiva di ogni richiesta. Anche in caso di annullamento resta disponibile la parte già scritta. La funzione è disponibile in simulazione.

Se Poppler produce tutte le pagine ma segnala soltanto l'errore di compressione `Bad block header in flate stream`, Droso confronta ogni pagina renderizzata anche con PDFium. Il recupero richiede lo stesso numero di pagine e immagini sufficientemente coerenti sia globalmente sia in riquadri locali; un'incoerenza mantiene il documento da verificare. Il PDF originale e la sua impronta non vengono modificati. Il confronto visivo riduce il rischio di pagine mancanti, ma non dimostra l'integrità di ogni singolo carattere.

Droso usa il processore antiripetizione ufficiale di SGLang (`ngram_size=35`, finestra 128 su una pagina) e prima dell'analisi verifica che il server lo abbia abilitato. Il servizio locale deve rimanere associato a `127.0.0.1`: l'opzione di SGLang che abilita i processori personalizzati accetta oggetti serializzati e non va esposta a client non attendibili. Il filtro non garantisce da solo la correttezza o la completezza dell'OCR; restano attivi i controlli sulle risposte.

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

Droso classifica il PDF completo (fino a 30 MB e 20 pagine). La verifica automatica richiede una categoria coerente, una confidenza superiore al 90% e un esito del modello senza richiesta di revisione. Per le pagine di testo digitale sicuro usa iText. Per ogni altra pagina acquisisce l'immagine completa e, se il modello locale di orientamento è sufficientemente sicuro, la ruota prima delle due letture. Unlimited-OCR suddivide internamente l'immagine in riquadri con una sola richiesta. PaddleOCR legge la pagina in parallelo quando la zona ottica viene trattata insieme al resto del testo. Droso attende entrambe le letture prima di passare alla pagina successiva e conserva le trascrizioni separate. La classificazione delle pagine distingue le tipologie riconosciute, gli allegati accessori collegabili e le pagine non attribuite.

Una risposta troncata, ripetitiva o senza testo non costituisce una trascrizione completa. Una pagina non attribuita oppure un conflitto su un dato obbligatorio mantiene la pratica da verificare. Nei PDF con immagini il programma non può garantire il riconoscimento di ogni carattere visibile.

La risposta di Unlimited arriva in streaming. Droso interrompe la generazione se rileva una sequenza impossibile di riempitivi o molti blocchi consecutivi identici nello stesso riquadro. Il debug conserva il testo ricevuto fino all'interruzione. Una risposta utilizzabile deve arrivare all'evento di fine con una terminazione valida.

Per preparare PaddleOCR su un PC di elaborazione, dopo il runtime Python di Droso eseguire `DrosoAssets\scripts\setup-paddle.ps1`. Lo script crea un ambiente Python separato nel profilo dell'utente, installa le versioni previste e scarica i modelli ufficiali, incluso il modello di orientamento. L'elaborazione dei documenti avviene localmente. Il debug registra la stima di orientamento, le rotazioni applicate e gli errori del runtime.

- Sul passaporto verifica nome, cognome e data di scadenza leggibile, confrontandola con quella dichiarata.
- Le sezioni multilingue sono verificate con la TD3 della stessa pagina. Un nome proprio aggiuntivo è compatibile con il titolare soltanto se nome iniziale, cognome, numero di passaporto e data di nascita coincidono con l'archivio, con numero e nascita confermati nel testo stampato e nella TD3. L'anagrafica resta quella associata alla pratica.
- Se la scadenza del passaporto non è attribuibile dal testo completo, Droso può rileggere una sola area mirata per allegato. L'area è individuata dalle coordinate Paddle e da una data stampata univoca compatibile con la zona ottica verificata. La conferma richiede la stessa data accanto a una dicitura esplicita di scadenza. La trascrizione integrale e i controlli sulla composizione del PDF restano disponibili.
- Sulla ricevuta verifica la data della richiesta e il passaporto di riferimento. Un appuntamento o un dato dell’assicurata incerto non blocca la validazione e non viene rettificato. La motivazione di aggiornamento dichiarata non blocca da sola la validazione. Data e passaporto devono riferirsi alla stessa pagina oppure a pagine collegate da un numero assicurata valido e univoco. Se il passaporto va rettificato, il titolare deve essere confermato da nome e cognome concordanti sulla pagina del numero; una discordanza chiara del titolare mantiene la verifica manuale.
- Sul modulo di accettazione assicurata, Droso associa i dati del mittente alle righe sopra le etichette quando riconosce la struttura del modulo. Se il cognome coincide nelle due letture e il nome rimane dubbio, Paddle può leggere una volta il solo riquadro del mittente. Entrambe le celle devono concordare con il testo di Unlimited-OCR.
- Sul permesso verifica titolare, collegamento tra pagine, numero, motivo e tipo. Il motivo documentale «STUDENTE», «STUDIO» o «MOTIVI DI STUDIO» determina il tipo «con scadenza»; una dicitura incompatibile sul tipo mantiene la verifica manuale. La data di scadenza è obbligatoria per i titoli a scadenza e, se presente e leggibile, viene confrontata e salvata anche per i titoli illimitati.

Le date vengono confrontate e, se necessario, rettificate secondo il documento. Droso non decide se una data sia già trascorsa: questa verifica è svolta da altre procedure.

Il valore leggibile e univoco sul documento prevale su un campo documentale mancante o diverso. Una rettifica da immagini richiede riscontri indipendenti sulla stessa pagina. Il confronto riporta il valore dichiarato, quello letto e la pagina. L’anagrafica dello studente identifica il titolare. Un servizio OCR indisponibile consente di riprovare.

Le etichette bilingui e il timbro postale sono riconosciuti anche con diversi ordini di lettura. Nella zona ottica del permesso si possono recuperare spazi e caratteri di riempimento, mai cifre o lettere dei dati, e solo se tutte le cifre di controllo risultano valide. Il secolo delle date si ricava da un dato stampato coerente; tra pagine diverse occorrono anche il codice fiscale del titolare e il numero documento verificato.

Su un permesso fronte-retro, se Unlimited-OCR non restituisce il testo del retro, una lettura Paddle affidabile può confermare il numero attraverso la zona ottica TD1. Il numero deve coincidere con quello stampato sul fronte. Se il valore in archivio è mancante o diverso, entrambi i modelli devono leggere lo stesso numero sul fronte per rettificarlo. I dati obbligatori del fronte restano soggetti ai normali controlli e il debug conserva l'avviso OCR.

Su due pagine fisiche, quando entrambi i modelli concordano sul numero stampato, Droso può usare quel numero per verificare il collegamento al retro in presenza di ambiguità ottiche I/1 oppure O/0. Devono coincidere le otto cifre del numero e tornare tutte e quattro le cifre di controllo originali. Il testo OCR integrale resta nel debug.

Su un permesso acquisito in una sola pagina verticale, Paddle legge la pagina intera. Quando la fascia finale contiene soltanto le tre righe TD1 riconosciute, tutte le cifre di controllo risultano valide e il numero coincide con quello stampato, Unlimited legge tutta l'area stampata sopra la fascia. Il debug conserva entrambi i risultati e il punto di separazione.

Per questo riscontro sul retro, Droso distingue riquadri minuti da intere righe rimaste senza lettura. Usa il riscontro solo con una zona ottica valida e un fronte collegato. Il debug conserva l'elenco completo delle aree rilevate.

In simulazione le proposte sono conservate nella sessione; l'anteprima della comunicazione è visibile nei dettagli e nel CSV. Con **Salva esiti e invia comunicazioni** una nuova estrazione può registrare le rettifiche nelle specifiche del documento insieme allo stato **05 — Validato**; allo studente viene inviata una comunicazione con i dati modificati. Non si invia una comunicazione di rettifica quando non ci sono dati modificati. Se sono riconosciute almeno due tipologie diverse, viene proposto lo stato **04 — Respinto** senza rettifiche, seguito da una comunicazione allo studente che chiede di ricaricare i documenti separatamente. Una comunicazione non confermata può essere riprovata da **Altre azioni → Riprova comunicazioni**. Un allegato ancora **Da verificare** conserva tutti i suoi dati in archivio. Prima del salvataggio vengono ricontrollati la versione delle specifiche, il PDF e lo stato pendente.

Droso propone il rifiuto per categoria diversa quando il testo e la classificazione visiva concordano. Per un permesso, il retro è attribuito se Paddle lo collega al fronte tramite il numero e la TD1 verificata. Se restano pagine non attribuite, la presenza di una ricevuta incompatibile deve essere dimostrata da una lettura affidabile del modulo postale con tutte le ancore previste. La comunicazione indica il documento trovato e chiede un nuovo caricamento per tipologia. Due tipologie distinte dimostrate nello stesso PDF portano a un rifiuto per file misto. In assenza di prove sufficienti resta la verifica manuale.

Per un file di una pagina caricato come permesso, Droso riconosce anche il tagliando non sostitutivo della Questura. Entrambi gli OCR devono leggere le avvertenze del tagliando e lo stesso numero di pratica. La comunicazione chiede di caricare la copia del permesso in un file dedicato.

## Verifiche

Per il parser OCR eseguire `dotnet run --project Tests\DrosoOcr\DrosoOcrTests.csproj`. Per la lettura delle pagine e la verifica delle pratiche, compilare `Tests\DrosoOcrIntegration\DrosoIntegrationTests.csproj` con MSBuild di Visual Studio e la configurazione VARIE, quindi eseguire il relativo `DrosoSoggiorno.Tests.exe`. L'opzione `--inspect-debug <percorso>` esamina le risposte di un debug esistente e stampa soltanto i conteggi delle ripetizioni, senza inviare i documenti al modello.

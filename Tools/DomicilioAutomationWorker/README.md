# Worker domicilio: ricompilazione del pacchetto esistente

Il progetto compila i sorgenti del worker contro le DLL già presenti in `Runtime/DomicilioAutomation`, senza ricompilare i progetti backend e senza aggiungere dipendenze. I sorgenti backend in `Backend` sono la versione incorporata nel PDB del worker distribuito; i tre sorgenti comuni rimangono collegati alla cartella `Shared` del repository.

`source-baseline.json` conserva provenienza e SHA256 dei 14 documenti prima delle correzioni: sei sorgenti backend e tre file generati recuperati dal PDB; `Program.cs` e `BackendServices.cs` dal commit `7c15327`, con checksum identici al PDB; tre collegamenti `Shared` verificati sul repository. I checksum della baseline documentano il recupero e non rappresentano le modifiche successive.

Dalla radice del repository:

```powershell
.\Tools\DomicilioAutomationWorker\Build.ps1
```

Per aggiornare un altro pacchetto completo, usare `-RuntimePath` per le DLL di riferimento e `-OutputPath` per la destinazione. Lo script copia esclusivamente `DomicilioAutomationWorker.dll` e `.pdb`: conserva l'eseguibile, le dipendenze, `.deps.json` e `.runtimeconfig.json` esistenti. Non usare l'output diretto di `dotnet build` come pacchetto di distribuzione autonomo.

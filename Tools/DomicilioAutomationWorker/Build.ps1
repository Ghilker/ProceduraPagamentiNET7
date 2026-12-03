param(
    [string]$RuntimePath = (Join-Path $PSScriptRoot '..\..\Runtime\DomicilioAutomation'),
    [string]$OutputPath = $RuntimePath
)

$ErrorActionPreference = 'Stop'
$runtimeFolder = (Resolve-Path -LiteralPath $RuntimePath).Path
$outputFolder = (Resolve-Path -LiteralPath $OutputPath).Path
foreach ($file in @('DomicilioAutomationWorker.deps.json', 'DomicilioAutomationWorker.runtimeconfig.json')) {
    if (-not (Test-Path -LiteralPath (Join-Path $outputFolder $file) -PathType Leaf)) {
        throw "La cartella di destinazione deve contenere il pacchetto completo del worker: manca $file."
    }
}

$artifactsFolder = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..\work\DomicilioAutomationBuild\worker-overlay'))
$buildFolder = Join-Path $artifactsFolder 'output'
& dotnet build (Join-Path $PSScriptRoot 'DomicilioAutomationWorker.csproj') `
    --configuration Release --artifacts-path $artifactsFolder --output $buildFolder `
    "-p:RuntimeAssemblies=$runtimeFolder" -p:NuGetAudit=false
if ($LASTEXITCODE -ne 0) {
    throw 'Compilazione del worker non completata. Il pacchetto non è stato aggiornato.'
}

foreach ($file in @('DomicilioAutomationWorker.dll', 'DomicilioAutomationWorker.pdb')) {
    Copy-Item -LiteralPath (Join-Path $buildFolder $file) -Destination (Join-Path $outputFolder $file) -Force
}

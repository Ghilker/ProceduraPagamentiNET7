#Requires -Version 5.1
$ErrorActionPreference = 'Stop'
$root = Join-Path $env:LOCALAPPDATA 'DrosoDocLab'
$basePython = Join-Path $root 'python\Scripts\python.exe'
$target = Join-Path $root 'paddle'
$worker = Join-Path $PSScriptRoot 'paddle_ocr_worker.py'
$pointer = Join-Path $root 'paddle-runtime.txt'
$expected = Join-Path $target 'Scripts\python.exe'
if (Test-Path -LiteralPath $pointer -PathType Leaf) {
    $current = ([IO.File]::ReadAllText($pointer)).Trim().TrimStart([char]0xfeff)
    if ($current -and -not [String]::Equals($current, $expected, [StringComparison]::OrdinalIgnoreCase) -and
        (Test-Path -LiteralPath $current -PathType Leaf)) {
        throw 'Esiste gia una configurazione PaddleOCR per un altro ambiente: non verra sovrascritta.'
    }
}
if (-not (Test-Path -LiteralPath $basePython -PathType Leaf)) {
    throw 'Installare prima il runtime Python di DrosoDocLab per questo utente.'
}
if (-not (Test-Path -LiteralPath (Join-Path $target 'Scripts\python.exe') -PathType Leaf)) {
    & $basePython -m venv $target
    if ($LASTEXITCODE -ne 0) { throw 'Creazione ambiente PaddleOCR non riuscita.' }
}
$python = Join-Path $target 'Scripts\python.exe'
& $python -m pip install --disable-pip-version-check 'paddlepaddle==3.2.2' 'paddleocr==3.3.2'
if ($LASTEXITCODE -ne 0) { throw 'Installazione di PaddleOCR non riuscita.' }
& $python $worker --prepare
if ($LASTEXITCODE -ne 0) { throw 'Preparazione dei modelli PaddleOCR non riuscita.' }
[IO.File]::WriteAllText($pointer, $python, [Text.Encoding]::UTF8)
Write-Output 'PaddleOCR locale pronto.'

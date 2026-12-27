$ErrorActionPreference = 'Stop'
Push-Location $PSScriptRoot
try {
    $csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
    $sources = Get-ChildItem (Join-Path $PSScriptRoot 'src\*.cs') | ForEach-Object { $_.FullName }
    $refs = @(
        '/r:System.dll',
        '/r:System.Core.dll',
        '/r:System.IO.Compression.dll',
        '/r:System.Drawing.dll',
        '/r:System.Windows.Forms.dll',
        '/r:System.Net.Http.dll',
        '/r:System.Web.Extensions.dll',
        '/r:System.Management.dll',
        '/r:System.Security.dll'
    )
    $out = Join-Path $PSScriptRoot 'dist\EchoTrail.exe'
    New-Item -ItemType Directory -Force (Split-Path $out) | Out-Null
    & $csc /nologo /codepage:65001 /target:winexe /platform:x64 /resource:src/pinyin.txt,pinyin.txt /resource:src/术语库.txt,terms.txt /resource:src/preview.py,preview.py /optimize+ /warn:2 `
        "/win32icon:$(Join-Path $PSScriptRoot 'app.ico')" `
        "/win32manifest:$(Join-Path $PSScriptRoot 'app.manifest')" `
        $refs "/out:$out" $sources
    if ($LASTEXITCODE -ne 0) { throw "Build failed with exit code $LASTEXITCODE" }
    $speech = Join-Path (Split-Path $out) 'local-speech'
    if (Test-Path -LiteralPath $speech -PathType Container) {
        foreach ($script in @('transcribe_worker.py', 'recognition_guard.py', 'speaker_labels.py', 'transcript_punctuation.py', 'speech_activity.py', 'silero_vad.onnx', 'silero_vad.LICENSE.txt')) {
            Copy-Item -LiteralPath (Join-Path $PSScriptRoot "src\$script") -Destination $speech
        }
    }
    Write-Host "built: $out"
} finally {
    Pop-Location
}

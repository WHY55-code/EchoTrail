# Requires PowerShell 7. Run after build.ps1 on the release machine.
param([string]$KeyFile = "$PSScriptRoot\.signing\release.key")
$ErrorActionPreference = 'Stop'
$exe = Get-Item -LiteralPath "$PSScriptRoot\dist\EchoTrail.exe"
$version = ([version]$exe.VersionInfo.FileVersion).ToString(3)
$folder = New-Item -ItemType Directory -Force "$PSScriptRoot\发布\v$version"
$zip = Join-Path $folder.FullName "EchoTrail-$version-update.zip"
$rsa = [Security.Cryptography.RSA]::Create()
try {
    $key = [Security.Cryptography.ProtectedData]::Unprotect([IO.File]::ReadAllBytes($KeyFile),$null,'CurrentUser')
    $read = 0
    $rsa.ImportPkcs8PrivateKey($key,[ref]$read)
    if (!(Get-Content -Raw "$PSScriptRoot\src\ReleaseKey.cs").Contains($rsa.ToXmlString($false))) { throw 'Wrong signing key' }
    Compress-Archive -LiteralPath $exe.FullName -DestinationPath $zip -Force
    $signature = $rsa.SignData([IO.File]::ReadAllBytes($zip),'SHA256',[Security.Cryptography.RSASignaturePadding]::Pkcs1)
    [IO.File]::WriteAllBytes("$zip.sig",$signature)
    Get-FileHash -LiteralPath $zip
} finally {
    if ($key) { [Array]::Clear($key,0,$key.Length) }
    $rsa.Dispose()
}

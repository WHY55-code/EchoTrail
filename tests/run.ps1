$ErrorActionPreference='Stop'
$version=([version](Get-Item dist/EchoTrail.exe).VersionInfo.FileVersion).ToString(3)
& "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /codepage:65001 /resource:src/pinyin.txt,pinyin.txt /resource:src/术语库.txt,terms.txt /target:exe /main:UpdateTests /platform:x64 /out:tests\UpdateTests.exe /r:System.IO.Compression.dll /r:System.Net.Http.dll /r:System.Web.Extensions.dll /r:System.Security.dll /r:System.Management.dll src\*.cs tests\UpdateTests.cs
if ($LASTEXITCODE) { throw 'Compile failed' }
& .\tests\UpdateTests.exe "发布/v$version/EchoTrail-$version-update.zip"
if ($LASTEXITCODE) { throw 'Test failed' }

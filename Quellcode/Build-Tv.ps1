param([string] $RuntimeFolder = (Join-Path $PSScriptRoot '..\Plugin\TV'))
$ErrorActionPreference = 'Stop'
$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$core = Join-Path $RuntimeFolder 'Microsoft.Web.WebView2.Core.dll'
$forms = Join-Path $RuntimeFolder 'Microsoft.Web.WebView2.WinForms.dll'
& $compiler /nologo /target:winexe /platform:x64 "/out:$(Join-Path $RuntimeFolder 'ClubDjTv.exe')" `
    /r:System.Windows.Forms.dll /r:System.Drawing.dll /r:System.Web.Extensions.dll "/r:$core" "/r:$forms" `
    (Join-Path $PSScriptRoot 'TvBrowser.cs') (Join-Path $PSScriptRoot 'WebPageAddress.cs')
if ($LASTEXITCODE -ne 0) { throw "TV-Browser: Kompilierung fehlgeschlagen (Exitcode $LASTEXITCODE)." }


param(
    [string] $GamePath = 'C:\Program Files (x86)\Steam\steamapps\common\Night Club Simulator',
    [Parameter(Mandatory = $true)] [string] $BepInExDll,
    [string] $OutputPath = (Join-Path $PSScriptRoot 'ClubDj.dll')
)

$ErrorActionPreference = 'Stop'
$managed = Join-Path $GamePath 'Night Club Simulator_Data\Managed'
$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$assemblies = @(
    'mscorlib', 'System', 'System.Core', 'UnityEngine', 'UnityEngine.CoreModule', 'UnityEngine.IMGUIModule',
    'UnityEngine.UIModule', 'UnityEngine.UI', 'UnityEngine.AudioModule',
    'UnityEngine.JSONSerializeModule',
    'UnityEngine.InputModule', 'UnityEngine.PhysicsModule', 'UnityEngine.ImageConversionModule',
    'UnityEngine.TextRenderingModule',
    'Unity.InputSystem', 'Unity.Collections',
    'Unity.Netcode.Runtime', '_Game.SaveSystem', 'netstandard'
)
$references = $assemblies | ForEach-Object { "/reference:$(Join-Path $managed "$_.dll")" }
$harmony = Join-Path (Split-Path -Parent $BepInExDll) '0Harmony.dll'
& $compiler /nologo /noconfig /nostdlib+ /target:library /optimize+ "/out:$OutputPath" "/reference:$BepInExDll" "/reference:$harmony" @references `
    (Join-Path $PSScriptRoot 'ClubDj.cs') `
    (Join-Path $PSScriptRoot 'ClubTelevisions.cs') (Join-Path $PSScriptRoot 'TelevisionLayoutSave.cs') (Join-Path $PSScriptRoot 'AudienceMusic.cs') `
    (Join-Path $PSScriptRoot 'DjTransport.cs') `
    (Join-Path $PSScriptRoot 'DjWebTab.cs') (Join-Path $PSScriptRoot 'WebPageAddress.cs')
if ($LASTEXITCODE -ne 0) { throw "Kompilierung fehlgeschlagen (Exitcode $LASTEXITCODE)." }


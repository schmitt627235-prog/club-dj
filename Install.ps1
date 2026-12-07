param(
    [string] $GamePath = 'C:\Program Files (x86)\Steam\steamapps\common\Night Club Simulator',
    [string] $BepInExZip,
    [string] $AdBlockZip,
    [switch] $SkipAdBlock,
    [ValidateSet('en', 'de')] [string] $Language = 'en'
)
$ErrorActionPreference = 'Stop'
function Get-Localized([string] $english, [string] $german) {
    if ($Language -eq 'de') { return $german }
    return $english
}
$root = (Get-Item -LiteralPath $GamePath).FullName
if (-not (Test-Path -LiteralPath (Join-Path $root 'Night Club Simulator.exe') -PathType Leaf)) {
    throw (Get-Localized 'Night Club Simulator.exe was not found in the target directory.' 'Night Club Simulator.exe wurde im Zielordner nicht gefunden.')
}
if (Get-Process -Name 'Night Club Simulator' -ErrorAction SilentlyContinue) {
    throw (Get-Localized 'Close the game before installing the mod.' 'Bitte schließe das Spiel vor der Installation.')
}
$pluginDir = Join-Path $root 'BepInEx\plugins\ClubDJ'
$upgradeHashes = @{
    (Join-Path $pluginDir 'ClubDj.dll') = @(
        'A368016F377E760444071A7D7686DEF2A382D42B1691879FD39CD394D5228F4C',
        'B6F3CA8E97A1255C5822511D7276AD71DCC8F773E8D4EA7E9D64213B4CF63871',
        'BFCDFACF4FAC45612C6533272A72512F811AFC90CDBEEBCE8262B77B9F9E539A',
        'A1FA6EAF04854DD9CA138CB6CED436491B8295B7C524FA6C3D7AFBF317BEC2BE',
        '1DA48F15B0E8D51F335F91AE35C4CE77440C8D4620E9E8E9B93FD805AC797292',
        'E2D52F53DDD432500564DACF2F3755278C4E4F1C42607931C66A16E7ACF1E3DB',
        '27B95930736A903E49F6DAB7D91A68C08D9542ACB976CFC31DBEB8F89CC012C2',
        '1BB61C447349967D266AF53F2DC42178F9FDB2200EE710F7C20432818DD0E6C7',
        '21E53EF9C14764CC08B9AE571649D296E1E761DAE160EE372097DEFBC6518AB4',
        'C2AF7BA4C2FE427D02CF5868E78901F3BFD4E06BDEDD7564AC80710E9332A88F',
        'BA3BDF8C4B72BC6FDB9F3A5B5641A9272A20D4A152C8E0934D2DD9B3D6FE90DA',
        '76D45EA30A7F21E11593E88E4EAF5E4E882F42855D0384F547AE75AFCF40F3F6',
        'E7ACE63E16556A83BEF251715B86570CA9D85C5F0CAFDB3BAB27C59BDA4D4BE6',
        '0ED9C7B31D5EC6E490691C64C8BD4313D165B2ACF2E483CCC4FEB35B884C85F2',
        'AAAD25D60290F0697954D23541325BC8580D3008A1FA4A0F3DC97CD3E57C48F0',
        '87ED44A6A9890611BF8FC6C8BA2108ECD166CB8D2B69FA3E35D4AB57FD808DB1',
        '0216AA41182A9B7F7A67BB013AB60F4113638645D983F28C731A211FCE4C4E52',
        '7E9BB7AEB940B70631247BB843E14C1AB65097A6D8A1E193911C27B3003C100F',
        '9DDF175B3462876AB0F78D0EE44453E4B735802C459B71B69FDAE7E8C5107205',
        '0D1693BF93E66A97E5E493E0F26B6A6B08651F963E08844CD66C896E7DF22C4C',
        '0FB1DCC856D8AB117E8DCE598622948747BF25BCFD721897D4880B6AE24B5584',
        '5B9F08262A00BF4DB4151669F7B6C575CA9D766162E55E43BA6F94C03CD27CBF'
    )
    (Join-Path $pluginDir 'TV\ClubDjTv.exe') = @(
        '12FAB13DF07BF1112162FD2AC5A44C3A1C737C7B92D70D9679DEE49D2B60CEBA',
        '7DC69CE421B7740067D9199BD6A7DA3AD7A605E72729C213989366B98E819988',
        'AD8CB87B226D97C8B62FB6EAED61B5A6F3D164AA3D9FE0388729968DFC0B196D',
        '6337F500E7CD09DE2420811AD592C43D682203EE96744F2425FF4270BAED0FBA',
        'F0F56EEBE93F74C27FE9AC6D24726BF264717183CB097D42114F305DBE80B3F1',
        'A7B3E588440114F94D9509C8E4CD9C1559D6AE61B323CB74FD9DE896FED403D8',
        '13100D5DEA274ABBC2D105C41C80064C5EDEA09B0F275F2D32B6D49CE98D753F',
        '0614A1A31E3DDD453BC6BE66B3C3B18D453A862EA54E59234CD124AD1B4FC6A7',
        '38B59AFAFFA360BEFF3F46328697A202CD6840A6D61420474F0BBFEB9B0BBF2F',
        '0361B65DD8E7B4D154E763D5B9C8AC7959ADFECD962690D442AD6E4DAFB41A3A',
        '26C45CF5D32A68C07CFCFE5D60B91A258FF41DB7D9EF26B82FC221A5480E3A14',
        '94F6E84E9D6281F5A23910A0F540FF3EDDCAC71605A3F2992D2DBAAF16F2A0AF',
        '4C9654EC11F89198F5174B9C0AF66B56186087A105ED5EE2A0FA07E020ACFEDD',
        'CA636274DBA40C3B8DE5A497A533D5C08A31CFD14A695D1AF3CC67CF8B463D00',
        '5E9B8F8F071937C7F684BF2DC340CF73207A345A886239EF61B674AA618C3234',
        'D01FBB146E4852E0033B5ECE5484D807EA92BD7A12CB2411D93B7F068F3BD98D',
        '8EE9D649170A464E74352F30B755B631B51DF94518A8A1FE59456F2E89FC461E',
        '90C1137218F257142F7862D379DE8E01C87FDF9F3AB02136E113BEE4AF227C27',
        '5814B514E64583A42CD1BB92B80BE6E89D57815BFD9CAC59645281524FF63B9C'
    )
}
$loaderCore = Join-Path $root 'BepInEx\core\BepInEx.dll'
$stage = Join-Path ([IO.Path]::GetTempPath()) ('ClubDj-' + [Guid]::NewGuid().ToString('N'))
$files = [ordered]@{}
$installed = [System.Collections.Generic.List[string]]::new()
$upgrades = [ordered]@{}
$backups = [ordered]@{}
try {
    if (-not (Test-Path -LiteralPath $loaderCore -PathType Leaf)) {
        New-Item -ItemType Directory -Path $stage | Out-Null
        if (-not $BepInExZip) {
            $BepInExZip = Join-Path $stage 'BepInEx.zip'
            $url = 'https://github.com/BepInEx/BepInEx/releases/download/v5.4.23.6/BepInEx_win_x64_5.4.23.6.zip'
            Invoke-WebRequest -Uri $url -OutFile $BepInExZip
        }
        $expanded = Join-Path $stage 'loader'
        Expand-Archive -LiteralPath $BepInExZip -DestinationPath $expanded
        if (-not (Test-Path -LiteralPath (Join-Path $expanded 'BepInEx\core\BepInEx.dll') -PathType Leaf)) {
            throw (Get-Localized 'The ZIP does not contain the expected BepInEx files.' 'Die ZIP enthält die erwarteten BepInEx-Dateien nicht.')
        }
        foreach ($file in (Get-ChildItem -LiteralPath $expanded -File -Recurse -Force)) {
            $relative = $file.FullName.Substring($expanded.Length + 1)
            $files[(Join-Path $root $relative)] = $file.FullName
        }
    }

    $distribution = Join-Path $PSScriptRoot 'Plugin'
    foreach ($required in 'ClubDj.dll', 'TV\ClubDjTv.exe') {
        if (-not (Test-Path -LiteralPath (Join-Path $distribution $required) -PathType Leaf)) {
            throw ((Get-Localized "Missing package file: " "Paketdatei fehlt: ") + "$required")
        }
    }
    foreach ($file in (Get-ChildItem -LiteralPath $distribution -File -Recurse)) {
        $relative = $file.FullName.Substring($distribution.Length + 1)
        $files[(Join-Path $pluginDir $relative)] = $file.FullName
    }
    $adBlockTarget = Join-Path $pluginDir 'TV\Extensions\uBlockOriginLite'
    if (-not $SkipAdBlock -and -not (Test-Path -LiteralPath (Join-Path $adBlockTarget 'manifest.json') -PathType Leaf)) {
        New-Item -ItemType Directory -Path $stage -Force | Out-Null
        if (-not $AdBlockZip) {
            $AdBlockZip = Join-Path $stage 'uBlockOriginLite.zip'
            try {
                $url = 'https://github.com/uBlockOrigin/uBOL-home/releases/download/2026.1204.2038/uBOLite_2026.1204.2038.chromium.zip'
                Invoke-WebRequest -Uri $url -OutFile $AdBlockZip -TimeoutSec 60
            }
            catch {
                Write-Warning (Get-Localized 'Could not download uBlock Origin Lite. Installation will continue without the ad blocker.' 'uBlock Origin Lite konnte nicht heruntergeladen werden. Die Installation läuft ohne Werbeblocker weiter.')
                $AdBlockZip = $null
            }
        }
        if ($AdBlockZip) {
            $expected = 'D50802F5EBBCD4B3A7D346F1E062E000DB2BCF0557D9A314594383419D6038D4'
            if ((Get-FileHash -LiteralPath $AdBlockZip).Hash -ne $expected) {
                throw (Get-Localized 'The uBlock Origin Lite ZIP checksum does not match.' 'Die Prüfsumme der uBlock-Origin-Lite-ZIP stimmt nicht.')
            }
            $expandedAdBlock = Join-Path $stage 'adblock'
            Expand-Archive -LiteralPath $AdBlockZip -DestinationPath $expandedAdBlock
            if (-not (Test-Path -LiteralPath (Join-Path $expandedAdBlock 'manifest.json') -PathType Leaf)) {
                throw (Get-Localized 'The archive does not contain a Chromium manifest.' 'Das Archiv enthält kein Chromium-Manifest.')
            }
            foreach ($file in (Get-ChildItem -LiteralPath $expandedAdBlock -File -Recurse -Force)) {
                $relative = $file.FullName.Substring($expandedAdBlock.Length + 1)
                $files[(Join-Path $adBlockTarget $relative)] = $file.FullName
            }
        }
    }
    foreach ($target in $files.Keys) {
        if (-not (Test-Path -LiteralPath $files[$target] -PathType Leaf)) {
            throw ((Get-Localized "Missing package file: " "Paketdatei fehlt: ") + "$($files[$target])")
        }
        if (Test-Path -LiteralPath $target) {
            $currentHash = (Get-FileHash -LiteralPath $target).Hash
            if ($currentHash -ne (Get-FileHash -LiteralPath $files[$target]).Hash) {
                if (-not $upgradeHashes.ContainsKey($target) -or $currentHash -notin $upgradeHashes[$target]) {
                    throw ((Get-Localized "Installation stopped because a different file already exists: " "Abbruch, eine andere Datei existiert bereits: ") + "$target")
                }
                $upgrades[$target] = $files[$target]
            }
        }
    }

    foreach ($target in $files.Keys) {
        if (Test-Path -LiteralPath $target) { continue }
        New-Item -ItemType Directory -Path (Split-Path -Parent $target) -Force | Out-Null
        $inputStream = [IO.File]::OpenRead($files[$target])
        try {
            $stream = [IO.File]::Open($target, [IO.FileMode]::CreateNew)
            $installed.Add($target)
            try { $inputStream.CopyTo($stream) }
            finally { $stream.Dispose() }
        }
        finally { $inputStream.Dispose() }
    }

    foreach ($target in $upgrades.Keys) {
        $pending = Join-Path (Split-Path -Parent $target) ('ClubDj-' + [Guid]::NewGuid().ToString('N') + '.tmp')
        $backup = $pending + '.bak'
        try {
            [IO.File]::Copy($upgrades[$target], $pending)
            [IO.File]::Replace($pending, $target, $backup)
            $backups[$target] = $backup
        }
        finally {
            if (Test-Path -LiteralPath $pending) { Remove-Item -LiteralPath $pending -Force }
        }
    }
    Write-Output ((Get-Localized "Co-op DJ installed in " "Koop-DJ installiert unter ") + "$pluginDir")
}
catch {
    foreach ($target in $backups.Keys) {
        [IO.File]::Replace($backups[$target], $target, [NullString]::Value)
    }
    foreach ($target in $installed) { Remove-Item -LiteralPath $target -Force -ErrorAction SilentlyContinue }
    throw
}
finally {
    foreach ($backup in $backups.Values) {
        if (Test-Path -LiteralPath $backup) { Remove-Item -LiteralPath $backup -Force }
    }
    if (Test-Path -LiteralPath $stage -PathType Container) {
        $resolvedStage = (Get-Item -LiteralPath $stage).FullName
        if ($resolvedStage -eq $stage) { Remove-Item -LiteralPath $resolvedStage -Recurse -Force }
    }
}


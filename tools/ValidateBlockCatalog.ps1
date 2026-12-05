param([Parameter(Mandatory = $true)][string]$ExecutablePath)

$ErrorActionPreference = 'Stop'
$projectRoot = Split-Path $PSScriptRoot -Parent
$siteRoot = Join-Path (Split-Path $projectRoot -Parent) 'site\docs'
$temporaryRoot = Join-Path $projectRoot ('obj\catalog-validation-' + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $temporaryRoot | Out-Null

function Export-Catalog([string]$Language, [string]$OutputPath) {
    $start = [Diagnostics.ProcessStartInfo]::new()
    $start.FileName = (Resolve-Path -LiteralPath $ExecutablePath).Path
    $start.UseShellExecute = $false
    $start.CreateNoWindow = $true
    $start.WindowStyle = [Diagnostics.ProcessWindowStyle]::Hidden
    $start.Arguments = '--export-site-catalog ' + $Language + ' "' + $OutputPath.Replace('"', '\"') + '"'
    $process = [Diagnostics.Process]::Start($start)
    $process.WaitForExit()
    if ($process.ExitCode -ne 0 -or -not (Test-Path -LiteralPath $OutputPath)) {
        throw "Application failed to export the $Language block catalog (exit $($process.ExitCode))."
    }
}

try {
    $ruExport = Join-Path $temporaryRoot 'blocks-ru.json'
    $enExport = Join-Path $temporaryRoot 'blocks-en.json'
    Export-Catalog 'ru' $ruExport
    Export-Catalog 'en' $enExport
    $ru = @(Get-Content -LiteralPath $ruExport -Raw -Encoding utf8 | ConvertFrom-Json | ForEach-Object { $_ })
    $en = @(Get-Content -LiteralPath $enExport -Raw -Encoding utf8 | ConvertFrom-Json | ForEach-Object { $_ })
    $siteRu = @(Get-Content -LiteralPath (Join-Path $siteRoot 'data\blocks-ru.json') -Raw -Encoding utf8 | ConvertFrom-Json | ForEach-Object { $_ })
    $siteEn = @(Get-Content -LiteralPath (Join-Path $siteRoot 'data\blocks-en.json') -Raw -Encoding utf8 | ConvertFrom-Json | ForEach-Object { $_ })
    function Assert-Catalog([object[]]$Catalog, [string]$Label) {
        if ($Catalog.Count -eq 0) { throw "The $Label block catalog is empty." }
        $duplicates = @($Catalog | Group-Object kind | Where-Object Count -gt 1)
        if ($duplicates.Count) { throw "Duplicate block kinds in ${Label} catalog: $($duplicates.Name -join ', ')" }
    }
    Assert-Catalog $ru 'runtime RU'
    Assert-Catalog $en 'runtime EN'
    Assert-Catalog $siteRu 'site RU'
    Assert-Catalog $siteEn 'site EN'
    $runtimeKindsRu = @($ru | ForEach-Object kind)
    $runtimeKindsEn = @($en | ForEach-Object kind)
    $siteKindsRu = @($siteRu | ForEach-Object kind)
    $siteKindsEn = @($siteEn | ForEach-Object kind)
    function Assert-SameCatalog([string[]]$Left, [string[]]$Right, [string]$Label) {
        if (($Left -join "`n") -cne ($Right -join "`n")) {
            throw "Block catalog mismatch: $Label. Refresh the website catalogs from this executable."
        }
    }
    Assert-SameCatalog $runtimeKindsRu $runtimeKindsEn 'runtime RU/EN'
    Assert-SameCatalog $runtimeKindsRu $siteKindsRu 'runtime/site RU'
    Assert-SameCatalog $runtimeKindsRu $siteKindsEn 'runtime/site EN'
    $index = Get-Content -LiteralPath (Join-Path $siteRoot 'index.html') -Raw -Encoding utf8
    $renderer = Get-Content -LiteralPath (Join-Path $siteRoot 'app.js') -Raw -Encoding utf8
    if ($renderer.Contains('found.slice(0,88)') -or $renderer.Contains('found.slice(0, 88)')) {
        throw 'Website renderer truncates the catalog to 88 cards.'
    }
    $stat = [regex]::Match($index, '<div class="hero-bottom">.*?<span>(\d+)\s*<small data-i18n="statBlocks">',
        [Text.RegularExpressions.RegexOptions]::Singleline)
    if (-not $stat.Success -or [int]$stat.Groups[1].Value -ne $ru.Count) {
        throw "Website block counter is stale. App exports $($ru.Count) catalog entries."
    }
    $inventory = Get-Content -LiteralPath (Join-Path $projectRoot 'FEATURES.md') -Raw -Encoding utf8
    $countLabel = -join ([char[]]@(0x0412,0x0441,0x0435,0x0433,0x043e,0x0020,0x0431,0x043b,0x043e,0x043a,0x043e,0x0432,0x003a))
    if (-not $inventory.Contains("$countLabel **$($ru.Count)**.")) {
        throw "FEATURES.md block count is stale. App exports $($ru.Count) catalog entries."
    }
    if (@($ru | Where-Object { [string]::IsNullOrWhiteSpace($_.title) -or [string]::IsNullOrWhiteSpace($_.help) }).Count) {
        throw 'A block is missing its localized title or help text.'
    }
    Write-Output "Block catalog synchronized: $($ru.Count) RU/EN entries, runtime/site/FEATURES.md match."
}
finally {
    Remove-Item -LiteralPath $temporaryRoot -Recurse -Force -ErrorAction SilentlyContinue
}

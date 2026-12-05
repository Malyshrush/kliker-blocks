param([string]$Version = '1.2.3', [string]$CandidateSuffix = '', [string]$Commit = 'main')
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Net.Http
$project = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '..')).Path
$releaseDir = Join-Path $project ('publish-v' + ($Version -replace '\.', '') + $CandidateSuffix)
& (Join-Path $PSScriptRoot 'ValidateReleasePayload.ps1') -Version $Version -CandidateSuffix $CandidateSuffix
$envFile = Join-Path (Split-Path $project -Parent) '.env'
$line = Get-Content -LiteralPath $envFile | Where-Object { $_ -match '^GITHUB_TOKEN=' } | Select-Object -First 1
if (-not $line) { throw 'GITHUB_TOKEN is missing from project .env' }
$token = $line.Substring('GITHUB_TOKEN='.Length).Trim().Trim('"', "'")
if (-not $token) { throw 'GITHUB_TOKEN is empty' }
$headers = @{ Authorization = "Bearer $token"; Accept = 'application/vnd.github+json';
    'X-GitHub-Api-Version' = '2022-11-28'; 'User-Agent' = 'KlikerBlocks-release-publisher' }
$base = 'https://api.github.com/repos/Malyshrush/kliker-blocks'
$tag = "v$Version"
$names = @(
    "KlikerBlocks-Setup-$Version-x64.exe", "KlikerBlocks-Setup-$Version-x86.exe",
    "KlikerBlocks-Portable-$Version-x64.zip", "KlikerBlocks-Portable-$Version-x86.zip",
    "RELEASE_NOTES_$Version.md", "editor-ru.png", "automation-ru.png", "help-ru.png", "support-ru.png"
)
if ([version]$Version -ge [version]'1.2.6') {
    $names += "KlikerBlocks-Graphs-$Version-ru.zip", "KlikerBlocks-Graphs-$Version-en.zip"
}
if ([version]$Version -ge [version]'1.3.1') {
    $names += 'screenshot-editor-ru.png'
}
foreach ($name in $names) {
    $path = Join-Path $releaseDir $name
    if (-not (Test-Path -LiteralPath $path -PathType Leaf)) { throw "Missing release asset: $path" }
}
$notes = [IO.File]::ReadAllText((Join-Path $releaseDir "RELEASE_NOTES_$Version.md"))
try { $release = Invoke-RestMethod -Uri "$base/releases/tags/$tag" -Headers $headers -Method Get -TimeoutSec 30 }
catch {
    if ([int]$_.Exception.Response.StatusCode -ne 404) { throw }
    $release = Invoke-RestMethod -Uri "$base/releases?per_page=100" -Headers $headers -TimeoutSec 30 |
        Where-Object { $_.draft -and $_.tag_name -eq $tag } | Select-Object -First 1
    if (-not $release) {
        $body = @{ tag_name = $tag; target_commitish = $Commit; name = "Kliker Blocks $Version";
            body = $notes; draft = $true; prerelease = $true } | ConvertTo-Json -Depth 4
        $release = Invoke-RestMethod -Uri "$base/releases" -Headers $headers -Method Post -Body $body `
            -ContentType 'application/json; charset=utf-8' -TimeoutSec 30
        Write-Output "Created draft for $tag"
    }
}
$uploadBase = $release.upload_url.Split('{')[0]
foreach ($name in $names) {
    $existing = $release.assets | Where-Object { $_.name -eq $name } | Select-Object -First 1
    if ($existing -and $existing.state -eq 'uploaded') {
        $expectedSize = (Get-Item -LiteralPath (Join-Path $releaseDir $name)).Length
        $isScreenshot = $name -match '\.png$'
        if ($existing.size -eq $expectedSize -and -not $isScreenshot) {
            Write-Output "Already published: $name"
            continue
        }
        $null = Invoke-RestMethod -Uri "$base/releases/assets/$($existing.id)" -Headers $headers -Method Delete -TimeoutSec 30
        Write-Output "Replacing outdated asset: $name"
        $existing = $null
    }
    if ($existing) { throw "GitHub has an incomplete asset named $name ($($existing.state)); remove it before retrying." }
    $path = Join-Path $releaseDir $name
    $uri = "$uploadBase`?name=$([Uri]::EscapeDataString($name))"
    $client = [System.Net.Http.HttpClient]::new()
    $client.Timeout = [TimeSpan]::FromMinutes(15)
    $client.DefaultRequestHeaders.Authorization = [System.Net.Http.Headers.AuthenticationHeaderValue]::new('Bearer', $token)
    $null = $client.DefaultRequestHeaders.Accept.Add([System.Net.Http.Headers.MediaTypeWithQualityHeaderValue]::new('application/vnd.github+json'))
    $null = $client.DefaultRequestHeaders.UserAgent.ParseAdd('KlikerBlocks-release-publisher')
    $stream = [IO.File]::OpenRead($path)
    $content = [System.Net.Http.StreamContent]::new($stream)
    $content.Headers.ContentType = [System.Net.Http.Headers.MediaTypeHeaderValue]::new('application/octet-stream')
    try {
        $response = $client.PostAsync($uri, $content).GetAwaiter().GetResult()
        $responseBody = $response.Content.ReadAsStringAsync().GetAwaiter().GetResult()
        if (-not $response.IsSuccessStatusCode) {
            throw "GitHub upload failed for $name (HTTP $([int]$response.StatusCode))."
        }
        $asset = $responseBody | ConvertFrom-Json
    }
    finally {
        $content.Dispose()
        $stream.Dispose()
        $client.Dispose()
    }
    if ($asset.state -ne 'uploaded') { throw "Upload not complete: $name ($($asset.state))" }
    Write-Output "Uploaded $name ($($asset.size) bytes)"
}
$verified = Invoke-RestMethod -Uri "$base/releases/$($release.id)" -Headers $headers -Method Get
foreach ($name in $names) {
    $asset = $verified.assets | Where-Object { $_.name -eq $name -and $_.state -eq 'uploaded' } | Select-Object -First 1
    $localSize = (Get-Item -LiteralPath (Join-Path $releaseDir $name)).Length
    if (-not $asset -or $asset.size -ne $localSize) { throw "Release asset missing or size mismatch: $name" }
    $hash = (Get-FileHash -LiteralPath (Join-Path $releaseDir $name) -Algorithm SHA256).Hash.ToLowerInvariant()
    if ($asset.digest -and $asset.digest -ne "sha256:$hash") { throw "Release asset hash mismatch: $name" }
}
$body = @{ prerelease = $false; draft = $false; body = $notes } | ConvertTo-Json
$verified = Invoke-RestMethod -Uri "$base/releases/$($release.id)" -Headers $headers -Method Patch -Body $body -ContentType 'application/json; charset=utf-8'
Write-Output "Release published: $($verified.html_url)"

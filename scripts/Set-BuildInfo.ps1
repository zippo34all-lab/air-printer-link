<#
.SYNOPSIS
  Stamps the build info consumed by the UI (webui/version.json).
  Build string scheme: yyyy.MM.dd for the first build of the day, then yyyy.MM.dd-2, -3, …
  Product version is read from Directory.Build.props (bump it there, starting from 0.1.0).
#>
param(
    [string]$WebUi = "$PSScriptRoot\..\src\AirPrintLink.App\webui"
)
$ErrorActionPreference = 'Stop'

# Product version comes from Directory.Build.props — single source of truth.
$props = Get-Content "$PSScriptRoot\..\Directory.Build.props" -Raw
$version = if ($props -match '<Version>([^<]+)</Version>') { $Matches[1] } else { '0.1.0' }

$today = Get-Date -Format 'yyyy.MM.dd'
$path = Join-Path $WebUi 'version.json'

$build = $today
if (Test-Path $path) {
    try {
        $prev = (Get-Content $path -Raw | ConvertFrom-Json).build
        if ($prev -match "^$([regex]::Escape($today))(?:-(\d+))?$") {
            $n = if ($Matches[1]) { [int]$Matches[1] + 1 } else { 2 }
            $build = "$today-$n"
        }
    } catch { }
}

@{ version = $version; build = $build } | ConvertTo-Json -Compress | Set-Content $path -Encoding utf8
Write-Host "Build info: version $version, build $build -> $path" -ForegroundColor Green

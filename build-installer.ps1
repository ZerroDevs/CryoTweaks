#Requires -Version 5.1
[CmdletBinding()]
param(
    [ValidateSet('All', 'Full', 'Lite')]
    [string]$Variant = 'All'
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

$repoRoot = $PSScriptRoot
$Version = (Get-Content -LiteralPath (Join-Path $repoRoot 'VERSION') -Raw).Trim()
$projectFile = Join-Path $repoRoot 'CryoTweaks.csproj'
$issPath = Join-Path $repoRoot 'Installer\CryoTweaks.iss'

function Find-Iscc {
    $candidates = @(
        (Join-Path ${env:ProgramFiles(x86)} 'Inno Setup 6\ISCC.exe'),
        (Join-Path $env:ProgramFiles 'Inno Setup 6\ISCC.exe')
    )
    foreach ($c in $candidates) {
        if (-not [string]::IsNullOrWhiteSpace($c) -and (Test-Path -LiteralPath $c -PathType Leaf)) { return $c }
    }
    $cmd = Get-Command 'ISCC.exe' -ErrorAction SilentlyContinue
    if ($cmd) { return $cmd.Source }
    return $null
}

$releaseDir = Join-Path $repoRoot 'release'
New-Item -ItemType Directory -Force -Path $releaseDir | Out-Null

$variants = if ($Variant -eq 'All') { @('Full', 'Lite') } else { @($Variant) }
$iscc = Find-Iscc

foreach ($v in $variants) {
    $selfContained = if ($v -eq 'Full') { 'true' } else { 'false' }
    $pubDir = if ($v -eq 'Full') { Join-Path $repoRoot 'publish\win-x64' } else { Join-Path $repoRoot 'publish\win-x64-lite' }
    if (Test-Path $pubDir) { Remove-Item -Recurse -Force $pubDir }

    Write-Host "Publishing CryoTweaks ($v)..." -ForegroundColor Cyan
    dotnet publish $projectFile -c Release -r win-x64 --self-contained $selfContained -o $pubDir
    if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed for $v" }

    Copy-Item (Join-Path $repoRoot 'LICENSE'), (Join-Path $repoRoot 'NOTICE'), (Join-Path $repoRoot 'VERSION') -Destination $pubDir -Force

    if ($v -eq 'Full') {
        $zipPath = Join-Path $releaseDir "CryoTweaks-Update-$Version.zip"
        if (Test-Path $zipPath) { Remove-Item -Force $zipPath }
        Compress-Archive -Path "$pubDir\*" -DestinationPath $zipPath -CompressionLevel Optimal
        $hash = (Get-FileHash -Algorithm SHA256 -LiteralPath $zipPath).Hash.ToLowerInvariant()
        "$hash *$([IO.Path]::GetFileName($zipPath))" | Set-Content -Encoding ASCII "$zipPath.sha256"
    }

    if ($iscc) {
        Write-Host "Compiling Inno Setup ($v)..." -ForegroundColor Cyan
        & $iscc "/DAppVersion=$Version" "/DVariant=$v" $issPath
        if ($LASTEXITCODE -ne 0) { throw "ISCC failed for $v" }
        $exeName = if ($v -eq 'Full') { "CryoTweaks-Setup-$Version.exe" } else { "CryoTweaks-Lite-Setup-$Version.exe" }
        $srcExe = Join-Path $repoRoot "Installer\Output\$exeName"
        $dstExe = Join-Path $releaseDir $exeName
        Copy-Item $srcExe $dstExe -Force
        $hash = (Get-FileHash -Algorithm SHA256 -LiteralPath $dstExe).Hash.ToLowerInvariant()
        "$hash *$exeName" | Set-Content -Encoding ASCII "$dstExe.sha256"
    }
}

Write-Host "Build packaging complete in $releaseDir" -ForegroundColor Green

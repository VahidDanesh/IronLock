[CmdletBinding()]
param(
    [string]$Version = "latest",
    [switch]$SkipHashCheck
)
$ErrorActionPreference = "Stop"
$repo = "VahidDanesh/IronLock"
$folder = Join-Path $env:TEMP "IronLockSetup"
New-Item -ItemType Directory -Force -Path $folder | Out-Null
$installer = Join-Path $folder "IronLock-Setup-x64.exe"
$sumsFile = Join-Path $folder "SHA256SUMS.txt"

if (Get-Command gh -ErrorAction SilentlyContinue) {
    $tag = if ($Version -eq "latest") { @() } else { @($Version) }
    gh release download @tag --repo $repo --pattern "IronLock-Setup-x64.exe" --pattern "SHA256SUMS.txt" --dir $folder --clobber
} else {
    throw "Install GitHub CLI and run 'gh auth login', or download IronLock-Setup-x64.exe from the private release page."
}

if (-not (Test-Path -LiteralPath $installer)) { throw "The release does not include IronLock-Setup-x64.exe." }
if (-not $SkipHashCheck) {
    if (-not (Test-Path -LiteralPath $sumsFile)) { throw "The release does not include SHA256SUMS.txt." }
    $expected = (Get-Content -LiteralPath $sumsFile |
        Where-Object { $_ -match "IronLock-Setup-x64.exe" } | Select-Object -First 1).Split(" ")[0].Trim()
    $actual = (Get-FileHash -Algorithm SHA256 -LiteralPath $installer).Hash
    if (-not $expected -or $actual -ne $expected) {
        throw "SHA-256 mismatch. Expected $expected but got $actual."
    }
    Write-Host "SHA-256 matches $actual"
}
Write-Host "Starting the installer. Approve the administrator prompt if Windows asks."
Start-Process -FilePath $installer -ArgumentList '/TASKS="tray,desktopicon"' -Wait

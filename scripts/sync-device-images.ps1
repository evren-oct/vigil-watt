<#
Sync the local device-image tree to the 123pan WebDAV mirror and Cloudflare R2.
The maintainer runs this manually; credentials stay in rclone config or env.

Example:
  powershell -ExecutionPolicy Bypass -File scripts\sync-device-images.ps1 `
    -PanRemote pan123:vigilwatt/device-images `
    -R2Remote r2:vigilwatt-assets/device-images `
    -PanBase https://REPLACE-ME.123pan.com/vigilwatt/device-images `
    -R2Base https://pub-REPLACE-ME.r2.dev/device-images -Verify
#>
param(
    [string]$Root = "",
    [string]$PanRemote = "",
    [string]$R2Remote = "",
    [string]$PanBase = "",
    [string]$R2Base = "",
    [switch]$DryRun,
    [switch]$Verify
)

$ErrorActionPreference = "Stop"
$scriptRoot = if ([string]::IsNullOrWhiteSpace($PSScriptRoot)) {
    Split-Path -Parent $MyInvocation.MyCommand.Path
} else {
    $PSScriptRoot
}
if ([string]::IsNullOrWhiteSpace($Root)) {
    $Root = Join-Path $scriptRoot "..\src\VigilWatt.App\Assets\device-images"
}
$Root = if ([IO.Path]::IsPathRooted($Root)) { $Root } else { Join-Path $scriptRoot $Root }
$Root = [IO.Path]::GetFullPath($Root)
if (-not (Test-Path -LiteralPath $Root)) {
    throw "Device image root not found: $Root"
}
$imageCount = @(Get-ChildItem -LiteralPath $Root -Recurse -File |
    Where-Object { $_.Extension -in ".png", ".jpg", ".jpeg", ".webp" }).Count
if ($imageCount -eq 0) {
    throw "No local images found under $Root. Run scripts\pull-device-images.ps1 first; refusing to sync an empty tree."
}
if (-not (Get-Command rclone -ErrorAction SilentlyContinue)) {
    throw "rclone not found. Install it and configure the 123pan WebDAV / R2 S3 remotes first."
}
if ([string]::IsNullOrWhiteSpace($PanRemote) -and [string]::IsNullOrWhiteSpace($R2Remote)) {
    throw "Specify -PanRemote and/or -R2Remote (rclone remote:path)."
}

$rcloneArgs = @("sync", $Root)
if ($DryRun) { $rcloneArgs += "--dry-run" }
$rcloneArgs += "--progress"

if (-not [string]::IsNullOrWhiteSpace($PanRemote)) {
    Write-Host "==> 123pan: $PanRemote"
    & rclone @rcloneArgs $PanRemote
    if ($LASTEXITCODE -ne 0) { throw "rclone sync to 123pan failed: $LASTEXITCODE" }
}

if (-not [string]::IsNullOrWhiteSpace($R2Remote)) {
    Write-Host "==> R2: $R2Remote"
    & rclone @rcloneArgs $R2Remote
    if ($LASTEXITCODE -ne 0) { throw "rclone sync to R2 failed: $LASTEXITCODE" }
}

if ($Verify) {
    if (-not [string]::IsNullOrWhiteSpace($PanBase)) {
        & (Join-Path $scriptRoot "verify-device-images-remote.ps1") -Base $PanBase -Root $Root
        if ($LASTEXITCODE -ne 0) { throw "123pan verification failed." }
    }
    if (-not [string]::IsNullOrWhiteSpace($R2Base)) {
        & (Join-Path $scriptRoot "verify-device-images-remote.ps1") -Base $R2Base -Root $Root
        if ($LASTEXITCODE -ne 0) { throw "R2 verification failed." }
    }
}

Write-Host "Device image sync complete."

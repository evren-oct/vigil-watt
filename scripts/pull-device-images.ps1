<#
Copy the remote device-image tree into the local development tree.
Useful for a fresh clone because PNGs are gitignored.

Example:
  powershell -ExecutionPolicy Bypass -File scripts\pull-device-images.ps1 `
    -Remote r2:vigilwatt-assets/device-images
#>
param(
    [string]$Remote = "r2:vigilwatt-assets/device-images",
    [string]$Destination = "",
    [switch]$DryRun
)

$ErrorActionPreference = "Stop"
$scriptRoot = if ([string]::IsNullOrWhiteSpace($PSScriptRoot)) {
    Split-Path -Parent $MyInvocation.MyCommand.Path
} else {
    $PSScriptRoot
}
if ([string]::IsNullOrWhiteSpace($Destination)) {
    $Destination = Join-Path $scriptRoot "..\src\VigilWatt.App\Assets\device-images"
}
$Destination = if ([IO.Path]::IsPathRooted($Destination)) {
    $Destination
} else {
    Join-Path $scriptRoot $Destination
}
$Destination = [IO.Path]::GetFullPath($Destination)
if (-not (Get-Command rclone -ErrorAction SilentlyContinue)) {
    throw "rclone not found. Install it and configure the R2 (or 123pan WebDAV) remote first."
}

New-Item -ItemType Directory -Path $Destination -Force | Out-Null
$rcloneArgs = @("copy", $Remote, $Destination, "--progress")
if ($DryRun) { $rcloneArgs += "--dry-run" }
& rclone @rcloneArgs
if ($LASTEXITCODE -ne 0) { throw "rclone copy failed: $LASTEXITCODE" }

Write-Host "Device images copied to $Destination"

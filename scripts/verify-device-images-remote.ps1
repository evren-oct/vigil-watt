<#
Verify that remote device images are reachable and are real image files.
By default it samples a deterministic subset; use -All for every image.

Example:
  powershell -ExecutionPolicy Bypass -File scripts\verify-device-images-remote.ps1 `
    -Base https://pub-REPLACE-ME.r2.dev/device-images -Sample 30
#>
param(
    [Parameter(Mandatory = $true)][string]$Base,
    [string]$Root = "",
    [int]$Sample = 20,
    [switch]$All,
    [int]$TimeoutSec = 8
)

$ErrorActionPreference = "Stop"
$ProgressPreference = "SilentlyContinue"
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
$Base = $Base.TrimEnd("/")
if (-not (Test-Path -LiteralPath $Root)) { throw "Device image root not found: $Root" }

function Get-RelativePath([string]$BasePath, [string]$TargetPath) {
    $base = [IO.Path]::GetFullPath($BasePath).TrimEnd([char[]]@('\', '/'))
    $target = [IO.Path]::GetFullPath($TargetPath)
    if (-not $target.StartsWith($base, [StringComparison]::OrdinalIgnoreCase)) {
        throw "Path is outside root: $TargetPath"
    }
    return $target.Substring($base.Length).TrimStart([char[]]@('\', '/'))
}

$paths = New-Object System.Collections.Generic.List[string]
foreach ($manifest in Get-ChildItem -LiteralPath $Root -Recurse -Filter manifest.json -File) {
    $json = Get-Content -LiteralPath $manifest.FullName -Raw -Encoding UTF8 | ConvertFrom-Json
    $relativeDir = (Get-RelativePath $Root $manifest.DirectoryName).Replace("\", "/")
    foreach ($color in @($json.colors)) {
        foreach ($key in @("thumbnail", "image")) {
            $file = $color.$key
            if ([string]::IsNullOrWhiteSpace($file)) { continue }
            $local = Join-Path $manifest.DirectoryName $file
            if (-not (Test-Path -LiteralPath $local)) { continue }
            $paths.Add("$relativeDir/$file")
        }
    }
}

$paths = @($paths | Sort-Object -Unique)
if ($paths.Count -eq 0) { throw "No image paths found under $Root" }

if (-not $All -and $Sample -gt 0 -and $paths.Count -gt $Sample) {
    $step = [Math]::Max(1, [Math]::Floor($paths.Count / $Sample))
    $sampled = New-Object System.Collections.Generic.List[string]
    for ($i = 0; $i -lt $paths.Count -and $sampled.Count -lt $Sample; $i += $step) {
        $sampled.Add($paths[$i])
    }
    $paths = @($sampled)
}

function Test-ImageMagic([byte[]]$bytes) {
    if ($bytes.Length -ge 8 -and
        $bytes[0] -eq 0x89 -and $bytes[1] -eq 0x50 -and $bytes[2] -eq 0x4E -and $bytes[3] -eq 0x47) {
        return $true
    }
    if ($bytes.Length -ge 3 -and $bytes[0] -eq 0xFF -and $bytes[1] -eq 0xD8 -and $bytes[2] -eq 0xFF) {
        return $true
    }
    if ($bytes.Length -ge 12 -and
        $bytes[0] -eq 0x52 -and $bytes[1] -eq 0x49 -and $bytes[2] -eq 0x46 -and $bytes[3] -eq 0x46 -and
        $bytes[8] -eq 0x57 -and $bytes[9] -eq 0x45 -and $bytes[10] -eq 0x42 -and $bytes[11] -eq 0x50) {
        return $true
    }
    return $false
}

$failed = New-Object System.Collections.Generic.List[string]
$tmp = Join-Path ([IO.Path]::GetTempPath()) ("vigilwatt-verify-" + [Guid]::NewGuid().ToString("N") + ".img")
try {
    foreach ($relative in $paths) {
        $encoded = (($relative -split "/") | ForEach-Object { [Uri]::EscapeDataString($_) }) -join "/"
        $url = "$Base/$encoded"
        try {
            Invoke-WebRequest -Uri $url -OutFile $tmp -TimeoutSec $TimeoutSec -UseBasicParsing
            $bytes = [IO.File]::ReadAllBytes($tmp)
            if (-not (Test-ImageMagic $bytes)) { throw "not an image" }
            Write-Host "[OK] $relative"
        }
        catch {
            Write-Host "[FAIL] $relative : $($_.Exception.Message)"
            $failed.Add($relative)
        }
        finally {
            if (Test-Path -LiteralPath $tmp) { Remove-Item -LiteralPath $tmp -Force -ErrorAction SilentlyContinue }
        }
    }
}
finally {
    if (Test-Path -LiteralPath $tmp) { Remove-Item -LiteralPath $tmp -Force -ErrorAction SilentlyContinue }
}

Write-Host "checked=$($paths.Count) failed=$($failed.Count)"
if ($failed.Count -gt 0) { exit 1 }

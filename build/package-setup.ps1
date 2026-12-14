# Builds the Cascade setup package.
# The published stub (dist\setup\CascadeSetup.exe) gets the app payload appended as a
# tar.xz stream, followed by a trailer: "CSCDPAY2" + int64 payload length.
# Usage: powershell -ExecutionPolicy Bypass -File build\package-setup.ps1 [-Version 1.0.0]
param(
    [string]$Version = "1.0.0"
)

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
$dist = Join-Path $root "dist"
$app = Join-Path $dist "Cascade"
$stub = Join-Path $dist "setup\CascadeSetup.exe"
$tar = Join-Path $dist "payload.tar"
$xz = Join-Path $dist "payload.tar.xz"
$output = Join-Path $dist "CascadeSetup-$Version.exe"

foreach ($path in @($app, $stub)) {
    if (-not (Test-Path $path)) { throw "Missing build output: $path (run dotnet publish first)" }
}

# xz compression comes from 7-Zip; it is a build-time tool, not part of the product.
$sevenZip = @(
    "$env:ProgramFiles\7-Zip\7z.exe",
    "${env:ProgramFiles(x86)}\7-Zip\7z.exe",
    "C:\dev\7zmsi\Files\7-Zip\7z.exe"
) | Where-Object { Test-Path $_ } | Select-Object -First 1

if (-not $sevenZip) { throw "7z.exe not found; install 7-Zip or pass a path in this script." }

foreach ($path in @($tar, $xz, $output)) {
    if (Test-Path $path) { Remove-Item $path -Force }
}

# Entries must sit at the archive root, so the archive is built from inside the app folder.
Push-Location $app
try {
    & $sevenZip a -ttar -bso0 -bsp0 $tar "*" | Out-Null
    if ($LASTEXITCODE -ne 0) { throw "tar archive failed" }
}
finally {
    Pop-Location
}

& $sevenZip a -txz -mx=9 -bso0 -bsp0 $xz $tar | Out-Null
if ($LASTEXITCODE -ne 0) { throw "xz compression failed" }
Remove-Item $tar -Force

Copy-Item $stub $output
$length = (Get-Item $xz).Length

$stream = [System.IO.File]::Open($output, [System.IO.FileMode]::Append)
try {
    $buffer = New-Object byte[] (1MB)
    $input = [System.IO.File]::OpenRead($xz)
    try {
        while (($read = $input.Read($buffer, 0, $buffer.Length)) -gt 0) {
            $stream.Write($buffer, 0, $read)
        }
    }
    finally { $input.Dispose() }

    $magic = [System.Text.Encoding]::ASCII.GetBytes("CSCDPAY2")
    $stream.Write($magic, 0, 8)
    $stream.Write([System.BitConverter]::GetBytes([int64]$length), 0, 8)
}
finally { $stream.Dispose() }

Remove-Item $xz -Force
$sizeMb = [math]::Round((Get-Item $output).Length / 1MB, 1)
Write-Output "Setup written: $output ($sizeMb MB)"

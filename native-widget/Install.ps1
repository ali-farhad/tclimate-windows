param(
    [string]$Dotnet = 'dotnet',
    [string]$OutputDirectory = (Join-Path $PSScriptRoot 'layout'),
    [switch]$BuildOnly,
    [switch]$RegisterOnly
)

$ErrorActionPreference = 'Stop'
$layout = [IO.Path]::GetFullPath($OutputDirectory)
$project = Join-Path $PSScriptRoot 'TCLimateBoard.csproj'
$manifest = Join-Path $layout 'AppxManifest.xml'
$art = Join-Path $PSScriptRoot 'Assets'
if ($BuildOnly -and $RegisterOnly) { throw 'Choose BuildOnly or RegisterOnly.' }

if (!$RegisterOnly) {
    $executable = Join-Path $layout 'TCLimateBoard.exe'
    if (Test-Path -LiteralPath $executable) {
        Get-Process TCLimateBoard -ErrorAction SilentlyContinue | Where-Object Path -eq $executable | Stop-Process
    }
    & $Dotnet publish $project -c Release -o $layout -p:RestoreLockedMode=true
    if ($LASTEXITCODE -ne 0) { throw 'Could not build the native Windows widget.' }

    Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'AppxManifest.xml') -Destination $manifest
    $assets = Join-Path $layout 'Assets'
    New-Item -ItemType Directory -Force -Path $assets,(Join-Path $layout 'Public') | Out-Null
    Copy-Item -LiteralPath (Join-Path $art 'preview-native.png') -Destination (Join-Path $assets 'Preview.png')
    Copy-Item -LiteralPath (Join-Path $art 'preview-light.png') -Destination (Join-Path $assets 'PreviewLight.png')
    Copy-Item -LiteralPath (Join-Path $art 'Alpine.jpg') -Destination (Join-Path $assets 'Alpine.jpg')

    Add-Type -AssemblyName System.Drawing
    $image = [Drawing.Image]::FromFile((Join-Path $art 'icon-192.png'))
    try {
        $sizes = @{ 'Store.png' = 50; 'Icon.png' = 44; 'Tile.png' = 150 }
        foreach ($entry in $sizes.GetEnumerator()) {
            $bitmap = [Drawing.Bitmap]::new($image, $entry.Value, $entry.Value)
            try { $bitmap.Save((Join-Path $assets $entry.Key), [Drawing.Imaging.ImageFormat]::Png) }
            finally { $bitmap.Dispose() }
        }
    } finally { $image.Dispose() }
}

if ($BuildOnly) { Write-Output $manifest; return }
if (!(Test-Path -LiteralPath (Join-Path $layout 'TCLimateBoard.exe'))) { throw 'Build the native widget first.' }

Add-AppxPackage -Register $manifest -ForceApplicationShutdown
Get-AppxPackage -Name 'TCLimate.Board' | Select-Object Name,PackageFullName

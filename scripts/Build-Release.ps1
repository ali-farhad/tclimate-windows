param(
    [Parameter(Mandatory)] [ValidatePattern('^v(0|[1-9]\d*)\.(0|[1-9]\d*)\.(0|[1-9]\d*)$')] [string]$Tag,
    [string]$Dotnet = 'dotnet',
    [string]$OutputDirectory = (Join-Path $PSScriptRoot '../artifacts'),
    [ValidatePattern('^[A-Fa-f0-9]{40}$')] [string]$SigningThumbprint,
    [ValidateRange(0, 65535)] [int]$PreviewNumber = 0
)

$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$output = [IO.Path]::GetFullPath($OutputDirectory)
$parts = $Tag.Substring(1).Split('.')
if ($parts.Where({ [long]$_ -gt 65535 }).Count -or $parts[0] -eq '0') {
    throw 'MSIX version components must be 0–65535, and the major version must be greater than zero.'
}
if ($PreviewNumber -and $SigningThumbprint) { throw 'Build a developer preview or a signed MSIX in separate runs.' }
$packageVersion = $Tag.Substring(1) + '.' + $PreviewNumber

function Find-SdkTool([string]$Name) {
    $installed = Get-Command $Name -ErrorAction SilentlyContinue
    if ($installed) { return $installed.Source }

    $sdkRoot = Join-Path ${env:ProgramFiles(x86)} 'Windows Kits/10/bin'
    if (Test-Path -LiteralPath $sdkRoot) {
        $tool = Get-ChildItem -LiteralPath $sdkRoot -Directory |
            Sort-Object Name -Descending |
            ForEach-Object { Join-Path $_.FullName "x64/$Name" } |
            Where-Object { Test-Path -LiteralPath $_ } | Select-Object -First 1
        if ($tool) { return $tool }
    }

    $packages = if ($env:NUGET_PACKAGES) { $env:NUGET_PACKAGES } else { Join-Path $env:USERPROFILE '.nuget/packages' }
    $sdkPackage = Join-Path $packages 'microsoft.windows.sdk.buildtools'
    if (Test-Path -LiteralPath $sdkPackage) {
        $tool = Get-ChildItem -LiteralPath $sdkPackage -Recurse -Filter $Name |
            Where-Object DirectoryName -like '*\x64' | Select-Object -First 1
        if ($tool) { return $tool.FullName }
    }
    throw "$Name was not found. Install the Windows SDK or restore the widget project."
}

New-Item -ItemType Directory -Force -Path $output | Out-Null
$stage = Join-Path $output ('stage-' + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $stage | Out-Null
try {
    $payload = Join-Path $stage 'payload'
    & (Join-Path $root 'native-widget/Install.ps1') -Dotnet $Dotnet -BuildOnly -OutputDirectory $payload | Out-Null
    $manifestPath = Join-Path $payload 'AppxManifest.xml'
    [xml]$manifest = Get-Content -LiteralPath $manifestPath -Raw
    $manifest.Package.Identity.Version = $packageVersion

    $suffix = '-unsigned'
    if ($SigningThumbprint) {
        $certificate = Get-Item -LiteralPath "Cert:/CurrentUser/My/$SigningThumbprint"
        if (!$certificate.HasPrivateKey) { throw 'The signing certificate needs its private key.' }
        $manifest.Package.Identity.Publisher = $certificate.Subject
        $suffix = ''
    }
    $manifest.Save($manifestPath)
    foreach ($relative in @('LICENSE', 'THIRD_PARTY_NOTICES.md', 'native-widget/LICENSE-Microsoft.txt')) {
        Copy-Item -LiteralPath (Join-Path $root $relative) -Destination $payload
    }
    # Empty directories are skipped by MakeAppx, so include a marker for the extension's public folder.
    [IO.File]::WriteAllText((Join-Path $payload 'Public/README.txt'), 'TCLimate Windows Widgets extension.')

    Get-ChildItem -LiteralPath $payload -File -Filter '*.pdb' | Remove-Item
    $filename = if ($PreviewNumber) { "TCLimate-AC-$Tag-preview.$PreviewNumber-x64.zip" } else { "TCLimate-AC-$Tag-x64$suffix.msix" }
    $package = Join-Path $stage $filename
    if ($PreviewNumber) {
        Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'preview/Install.cmd'),(Join-Path $PSScriptRoot 'preview/INSTALL.md') -Destination $payload
        Add-Type -AssemblyName System.IO.Compression.FileSystem
        [IO.Compression.ZipFile]::CreateFromDirectory($payload, $package)
    } else {
        $makeAppx = Find-SdkTool 'makeappx.exe'
        & $makeAppx pack /d $payload /p $package
        if ($LASTEXITCODE -ne 0) { throw 'MakeAppx could not package TCLimate.' }
    }

    if ($SigningThumbprint) {
        $signTool = Find-SdkTool 'signtool.exe'
        & $signTool sign /fd SHA256 /sha1 $SigningThumbprint /tr 'http://timestamp.digicert.com' /td SHA256 $package
        if ($LASTEXITCODE -ne 0) { throw 'SignTool could not sign TCLimate.' }
        & $signTool verify /pa $package
        if ($LASTEXITCODE -ne 0) { throw 'Windows could not verify the package signature on this machine.' }
    }

    $digest = (Get-FileHash -LiteralPath $package -Algorithm SHA256).Hash.ToLowerInvariant()
    Move-Item -LiteralPath $package -Destination (Join-Path $output $filename) -Force
    [IO.File]::WriteAllText((Join-Path $output "$filename.sha256"), "$digest  $filename`n")
    Write-Output (Join-Path $output $filename)
} finally {
    $resolvedStage = (Resolve-Path -LiteralPath $stage).Path
    if ((Split-Path $resolvedStage -Parent) -eq (Resolve-Path -LiteralPath $output).Path -and (Split-Path $resolvedStage -Leaf) -match '^stage-[0-9a-f]{32}$') {
        Remove-Item -LiteralPath $resolvedStage -Recurse -Force
    }
}

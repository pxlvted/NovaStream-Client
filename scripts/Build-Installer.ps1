[CmdletBinding()]
param(
    [ValidateSet('x64', 'arm64')]
    [string]$Architecture = 'x64',
    [ValidatePattern('^\d+\.\d+\.\d+$')]
    [string]$Version = '1.0.0',
    [string]$RuntimeCab,
    [string]$DotNet = 'dotnet',
    [string]$Wix = 'wix',
    [switch]$Bootstrap
)

$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
$versionParts = [version]$Version
if ($versionParts.Major -gt 255 -or $versionParts.Minor -gt 255 -or $versionParts.Build -gt 65535) {
    throw 'MSI versions support up to 255.255.65535.'
}
$Version = $versionParts.ToString(3)

if ($Bootstrap -and !$PSBoundParameters.ContainsKey('Architecture')) {
    $Architecture = [Runtime.InteropServices.RuntimeInformation]::OSArchitecture.ToString().ToLowerInvariant()
    if ($Architecture -notin 'x64', 'arm64') {
        throw 'NovaStream Desktop installers are available for x64 and ARM64.'
    }
}

$repo = Split-Path $PSScriptRoot -Parent
$project = Join-Path $repo 'src\NovaStream.Desktop'
$buildRoot = [IO.Path]::GetFullPath((Join-Path $repo '.build'))
$work = Join-Path $buildRoot ("installer-$Architecture-" + [Guid]::NewGuid().ToString('N'))
$outputDir = Join-Path $repo 'artifacts'
New-Item -ItemType Directory -Force $work, $outputDir | Out-Null

$runtimeVersion = '158.0.4370.61'
$downloadIds = @{
    x64 = 'fb04cb1e-4719-4b6d-adbd-c0733f160944'
    arm64 = '5e31a020-6f0a-4ceb-90aa-6683dcde6615'
}

function Assert-MicrosoftSignature([string]$Path) {
    $signature = Get-AuthenticodeSignature -FilePath $Path
    if ($signature.Status -ne 'Valid' -or $signature.SignerCertificate.Subject -notmatch 'CN=Microsoft Corporation(?:,|$)') {
        throw "Microsoft signature verification failed for $(Split-Path $Path -Leaf): $($signature.Status)."
    }
}

try {
    if ($Bootstrap) {
        $systemDotNet = Get-Command $DotNet -CommandType Application -ErrorAction SilentlyContinue
        if ($systemDotNet -and ((& $systemDotNet.Source --list-sdks) -match '^10\.')) {
            $DotNet = $systemDotNet.Source
        }
        else {
            $sdkDir = Join-Path $buildRoot 'dotnet'
            $DotNet = Join-Path $sdkDir 'dotnet.exe'
            if (!(Test-Path -LiteralPath $DotNet) -or !((& $DotNet --list-sdks) -match '^10\.')) {
                Write-Host 'Downloading the .NET 10 SDK...'
                $sdkInstaller = Join-Path $work 'dotnet-install.ps1'
                Invoke-WebRequest -UseBasicParsing 'https://dot.net/v1/dotnet-install.ps1' -OutFile $sdkInstaller
                Assert-MicrosoftSignature $sdkInstaller
                & $sdkInstaller -Channel '10.0' -InstallDir $sdkDir -NoPath
                if (!(Test-Path -LiteralPath $DotNet) -or !((& $DotNet --list-sdks) -match '^10\.')) {
                    throw 'The .NET 10 SDK could not be installed.'
                }
            }
        }

        $wixVersion = '6.0.2'
        $wixDir = Join-Path $buildRoot "wix-$wixVersion"
        $localWix = Join-Path $wixDir 'wix.exe'
        $systemWix = Get-Command $Wix -CommandType Application -ErrorAction SilentlyContinue
        $wixVersionPattern = '^' + [regex]::Escape($wixVersion) + '(?:\+|$)'
        if ($systemWix -and ((& $systemWix.Source --version) -match $wixVersionPattern)) {
            $Wix = $systemWix.Source
        }
        else {
            if (!(Test-Path -LiteralPath $localWix)) {
                Write-Host "Downloading WiX $wixVersion..."
                & $DotNet tool install wix --version $wixVersion --tool-path $wixDir --allow-roll-forward
                if ($LASTEXITCODE -ne 0) { throw "WiX installation failed ($LASTEXITCODE)." }
            }
            $env:DOTNET_ROOT = Split-Path $DotNet -Parent
            $Wix = $localWix
        }

        $extension = 'WixToolset.UI.wixext'
        $extensionPattern = '^' + [regex]::Escape($extension) + '\s+' + [regex]::Escape($wixVersion) + '(?:\s|$)'
        if (!((& $Wix extension list -g) -match $extensionPattern) -and
            !((& $Wix extension list) -match $extensionPattern)) {
            Write-Host 'Downloading the WiX installer UI extension...'
            & $Wix extension add "$extension/$wixVersion"
            if ($LASTEXITCODE -ne 0) { throw "WiX UI extension installation failed ($LASTEXITCODE)." }
        }
    }

    if (!$RuntimeCab) {
        $cabName = "Microsoft.WebView2.FixedVersionRuntime.$runtimeVersion.$Architecture.cab"
        $cachedCab = Join-Path $buildRoot $cabName
        if ($Bootstrap -and (Test-Path -LiteralPath $cachedCab)) {
            $RuntimeCab = $cachedCab
        }
        else {
            Write-Host "Downloading WebView2 for $Architecture..."
            $RuntimeCab = Join-Path $work $cabName
            $downloadId = $downloadIds[$Architecture]
            Invoke-WebRequest -UseBasicParsing "https://msedge.sf.dl.delivery.mp.microsoft.com/filestreamingservice/files/$downloadId/$cabName" -OutFile $RuntimeCab
            if ($Bootstrap) {
                Assert-MicrosoftSignature $RuntimeCab
                Move-Item -LiteralPath $RuntimeCab -Destination $cachedCab -Force
                $RuntimeCab = $cachedCab
            }
        }
    }

    $RuntimeCab = (Resolve-Path -LiteralPath $RuntimeCab).Path
    Assert-MicrosoftSignature $RuntimeCab
    $expanded = Join-Path $work 'expanded'
    New-Item -ItemType Directory $expanded | Out-Null
    & expand.exe $RuntimeCab '-F:*' $expanded | Out-Null
    if ($LASTEXITCODE -ne 0) { throw "WebView2 extraction failed ($LASTEXITCODE)." }

    $runtimeExe = @(Get-ChildItem -LiteralPath $expanded -Recurse -File -Filter 'msedgewebview2.exe')
    if ($runtimeExe.Count -ne 1) { throw 'The WebView2 archive must contain one runtime executable.' }
    Assert-MicrosoftSignature $runtimeExe[0].FullName
    if ($runtimeExe[0].VersionInfo.FileVersion -ne $runtimeVersion) {
        throw "Expected WebView2 runtime $runtimeVersion. Got $($runtimeExe[0].VersionInfo.FileVersion)."
    }
    $reader = New-Object IO.BinaryReader ($runtimeExe[0].OpenRead())
    try {
        $reader.BaseStream.Position = 0x3c
        $reader.BaseStream.Position = $reader.ReadInt32() + 4
        $runtimeMachine = $reader.ReadUInt16()
    }
    finally { $reader.Dispose() }
    $expectedMachine = @{ x64 = 0x8664; arm64 = 0xAA64 }
    if ($runtimeMachine -ne $expectedMachine[$Architecture]) {
        throw "The WebView2 archive does not match $Architecture."
    }

    $publish = Join-Path $work 'publish'
    $publishArgs = @(
        'publish', $project, '-c', 'Release', '-r', "win-$Architecture", '--self-contained',
        '--output', $publish, "-p:Version=$Version", '-p:DebugType=None', '-p:DebugSymbols=false'
    )
    & $DotNet @publishArgs
    if ($LASTEXITCODE -ne 0) { throw "Application publish failed ($LASTEXITCODE)." }

    $licenseRtf = Join-Path $work 'license.rtf'
    $license = (Get-Content -LiteralPath (Join-Path $repo 'LICENSE') -Raw).Replace('\', '\\').Replace('{', '\{').Replace('}', '\}')
    $license = $license -replace '\r?\n', '\par '
    [IO.File]::WriteAllText($licenseRtf, ('{\rtf1\ansi{\fonttbl{\f0 Segoe UI;}}\f0\fs19 ' + $license + '}'))

    $msi = Join-Path $outputDir "NovaStream-Desktop-$Version-$Architecture.msi"
    $wixArgs = @(
        'build', (Join-Path $repo 'installer\NovaStream.wxs'), '-arch', $Architecture,
        '-ext', 'WixToolset.UI.wixext', '-pdbtype', 'none', '-out', $msi,
        '-d', "Version=$Version", '-d', "PublishDir=$publish", '-d', "RuntimeDir=$($runtimeExe[0].DirectoryName)",
        '-d', "LicenseRtf=$licenseRtf", '-d', "IconPath=$(Join-Path $project 'Assets\NovaStream.ico')"
    )
    Write-Host "Packaging the $Architecture MSI..."
    & $Wix @wixArgs
    if ($LASTEXITCODE -ne 0) { throw "MSI build failed ($LASTEXITCODE)." }

    $hash = (Get-FileHash -LiteralPath $msi -Algorithm SHA256).Hash.ToLowerInvariant()
    Set-Content -LiteralPath "$msi.sha256" -Encoding ascii -Value "$hash  $(Split-Path $msi -Leaf)"
    Write-Output $msi
}
finally {
    $resolvedWork = (Resolve-Path -LiteralPath $work).Path
    $resolvedRoot = (Resolve-Path -LiteralPath $buildRoot).Path
    if ($resolvedWork.StartsWith($resolvedRoot + '\', [StringComparison]::OrdinalIgnoreCase)) {
        Remove-Item -LiteralPath $resolvedWork -Recurse -Force
    }
}

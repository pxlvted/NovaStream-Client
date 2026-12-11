[CmdletBinding()]
param(
    [ValidateSet('x64', 'arm64')]
    [string]$Architecture = 'x64',
    [ValidatePattern('^\d+\.\d+\.\d+$')]
    [string]$Version = '2.2.4',
    [string]$DotNet = 'dotnet',
    [string]$Wix = 'wix',
    [switch]$Bootstrap,
    [switch]$NoRestore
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

        foreach ($extension in 'WixToolset.UI.wixext', 'WixToolset.Util.wixext') {
            $extensionPattern = '^' + [regex]::Escape($extension) + '\s+' + [regex]::Escape($wixVersion) + '(?:\s|$)'
            if (!((& $Wix extension list -g) -match $extensionPattern) -and
                !((& $Wix extension list) -match $extensionPattern)) {
                Write-Host "Downloading the $extension extension..."
                & $Wix extension add "$extension/$wixVersion"
                if ($LASTEXITCODE -ne 0) { throw "WiX extension $extension installation failed ($LASTEXITCODE)." }
            }
        }
    }

    $publish = Join-Path $work 'publish'
    $publishArgs = @(
        'publish', $project, '-c', 'Release', '-r', "win-$Architecture", '--self-contained',
        '--output', $publish, "-p:Version=$Version", '-p:DebugType=None', '-p:DebugSymbols=false'
    )
    if ($NoRestore) { $publishArgs += '--no-restore' }
    & $DotNet @publishArgs
    if ($LASTEXITCODE -ne 0) { throw "Application publish failed ($LASTEXITCODE)." }

    $licenseRtf = Join-Path $work 'license.rtf'
    $license = (Get-Content -LiteralPath (Join-Path $repo 'LICENSE') -Raw).Replace('\', '\\').Replace('{', '\{').Replace('}', '\}')
    $license = $license -replace '\r?\n', '\par '
    [IO.File]::WriteAllText($licenseRtf, ('{\rtf1\ansi{\fonttbl{\f0 Segoe UI;}}\f0\fs19 ' + $license + '}'))

    $msi = Join-Path $outputDir "NovaStream-Desktop-$Version-$Architecture.msi"
    $wixArgs = @(
        'build', (Join-Path $repo 'installer\NovaStream.wxs'), '-arch', $Architecture,
        '-ext', 'WixToolset.UI.wixext', '-ext', 'WixToolset.Util.wixext',
        '-pdbtype', 'none', '-out', $msi,
        '-d', "Version=$Version", '-d', "PublishDir=$publish",
        '-d', "LicenseRtf=$licenseRtf"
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

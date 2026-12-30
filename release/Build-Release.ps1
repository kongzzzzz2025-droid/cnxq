param(
    [Parameter(Mandatory = $true)]
    [ValidatePattern('^[0-9]+\.[0-9]+\.[0-9]+$')]
    [string]$Version,

    [Parameter(Mandatory = $true)]
    [ValidateNotNullOrEmpty()]
    [string]$ReleaseNotes,

    [string]$InnoSetupCompiler,

    [string]$DesktopRuntimeInstallerPath,

    [switch]$BuildBootstrapInstaller
)

$ErrorActionPreference = 'Stop'
$projectRoot = Split-Path -Parent $PSScriptRoot
$projectFile = Join-Path $projectRoot 'ChinaChessAssistant.csproj'
$publishDirectory = Join-Path $projectRoot 'artifacts\publish'
$updaterPublishDirectory = Join-Path $projectRoot 'artifacts\publish-updater'
$thirdPartyDirectory = Join-Path $projectRoot 'ThirdParty'
$artifactDirectory = Join-Path $projectRoot 'artifacts\downloads\cnxq'
$releaseManifestPath = Join-Path $artifactDirectory 'release-manifest.json'
$previousManifestPath = Join-Path $artifactDirectory 'release-manifest.previous.json'
$incrementalManifestPath = Join-Path $artifactDirectory 'updates\latest.json'
$installedManifestPath = Join-Path $publishDirectory 'release-manifest.json'
$installerName = "ChinaChessAssistant-$Version-Setup.exe"
$installerPath = Join-Path $artifactDirectory $installerName
$manifestPath = Join-Path $artifactDirectory 'latest.json'
$runtimeInstallerName = 'windowsdesktop-runtime-8.0.34-win-x64.exe'
if ([string]::IsNullOrWhiteSpace($DesktopRuntimeInstallerPath)) {
    $DesktopRuntimeInstallerPath = Join-Path $projectRoot "net8\$runtimeInstallerName"
}
$runtimeInstallerPath = [IO.Path]::GetFullPath($DesktopRuntimeInstallerPath)
$requiredPublishFiles = @(
    'ChinaChessAssistant.exe',
    'ChinaChessAssistant.dll',
    'ChinaChessAssistant.deps.json',
    'ChinaChessAssistant.runtimeconfig.json',
    'ChinaChessUpdater.exe',
    'ChinaChessUpdater.dll',
    'ChinaChessUpdater.deps.json',
    'ChinaChessUpdater.runtimeconfig.json',
    'pikafish.exe',
    'pikafish.nnue'
)
$requiredPikafishLegalFiles = @(
    'Pikafish\Copying.txt',
    'Pikafish\Pikafish-2026-09-06-source.zip',
    'Pikafish\THIRD-PARTY-NOTICES.txt'
)
$innoSetupRegistryKeys = @(
    'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\*',
    'HKLM:\Software\Microsoft\Windows\CurrentVersion\Uninstall\*',
    'HKLM:\Software\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall\*'
)
$innoSetupAppPathKeys = @(
    'HKCU:\Software\Microsoft\Windows\CurrentVersion\App Paths\ISCC.exe',
    'HKLM:\Software\Microsoft\Windows\CurrentVersion\App Paths\ISCC.exe',
    'HKLM:\Software\WOW6432Node\Microsoft\Windows\CurrentVersion\App Paths\ISCC.exe'
)
$registeredInnoCompilers = @(
    Get-ItemProperty -Path $innoSetupRegistryKeys -ErrorAction SilentlyContinue |
        Where-Object {
            $_.DisplayName -match '^Inno Setup(?: version)? [67](?:\.|$)' -and
            -not [string]::IsNullOrWhiteSpace($_.InstallLocation)
        } |
        ForEach-Object { Join-Path $_.InstallLocation 'ISCC.exe' }
)
$appPathInnoCompilers = @(
    foreach ($key in $innoSetupAppPathKeys) {
        if (Test-Path -LiteralPath $key) {
            $registeredPath = (Get-Item -LiteralPath $key).GetValue('')
            if (-not [string]::IsNullOrWhiteSpace($registeredPath)) {
                $registeredPath
            }
        }
    }
)
$pathInnoCompilers = @(
    Get-Command ISCC.exe -CommandType Application -ErrorAction SilentlyContinue |
        ForEach-Object { $_.Source }
)
$commonInnoCompilers = @(
    foreach ($root in @(
        $env:ProgramFiles,
        ${env:ProgramFiles(x86)},
        (Join-Path $env:LOCALAPPDATA 'Programs')
    ) | Where-Object { -not [string]::IsNullOrWhiteSpace($_) }) {
        if (Test-Path -LiteralPath $root -PathType Container) {
            Get-ChildItem -LiteralPath $root -Directory -Filter 'Inno Setup *' `
                -ErrorAction SilentlyContinue |
                ForEach-Object { Join-Path $_.FullName 'ISCC.exe' }
        }
    }
)
$compilerCandidates = @(
    $InnoSetupCompiler,
    $env:INNO_SETUP_COMPILER,
    $pathInnoCompilers,
    $appPathInnoCompilers,
    $registeredInnoCompilers,
    $commonInnoCompilers
) |
    Where-Object { -not [string]::IsNullOrWhiteSpace($_) } |
    ForEach-Object { [IO.Path]::GetFullPath($_) } |
    Select-Object -Unique
$compiler = $compilerCandidates |
    Where-Object { Test-Path -LiteralPath $_ -PathType Leaf } |
    Select-Object -First 1
if ($compiler) {
    $compilerFileInfo = [Diagnostics.FileVersionInfo]::GetVersionInfo($compiler)
    if ($compilerFileInfo.FileDescription -notmatch 'Inno Setup.*Compiler' -and
        $compilerFileInfo.ProductName -notmatch 'Inno Setup') {
        throw "The selected compiler is not an Inno Setup compiler: $compiler"
    }
}

if ($BuildBootstrapInstaller -and -not $compiler) {
    throw 'Inno Setup 6/7 compiler (ISCC.exe) was not found on PATH, in registry entries, or in standard system/per-user install folders. Pass -InnoSetupCompiler to specify its full path.'
}
if ($BuildBootstrapInstaller) {
    if (-not (Test-Path -LiteralPath $runtimeInstallerPath -PathType Leaf)) {
        throw "The .NET 8 Desktop Runtime installer was not found: $runtimeInstallerPath"
    }
    $runtimeSignature = Get-AuthenticodeSignature -FilePath $runtimeInstallerPath
    if ($runtimeSignature.Status -ne [System.Management.Automation.SignatureStatus]::Valid -or
        $runtimeSignature.SignerCertificate.Subject -notmatch 'O=Microsoft Corporation') {
        throw "The .NET Desktop Runtime installer does not have a valid Microsoft signature: $runtimeInstallerPath"
    }
}

New-Item -ItemType Directory -Force -Path $artifactDirectory | Out-Null
$latestLocalBaselineVersion = $null
if (Test-Path -LiteralPath $previousManifestPath -PathType Leaf) {
    $latestLocalBaseline = [IO.File]::ReadAllText(
        $previousManifestPath, [Text.Encoding]::UTF8) | ConvertFrom-Json
    if ($latestLocalBaseline.version -match '^[0-9]+\.[0-9]+\.[0-9]+$') {
        $latestLocalBaselineVersion = [Version]::Parse($latestLocalBaseline.version)
    }
}
$bestBaselinePath = $null
$bestBaselineVersion = $null
foreach ($candidatePath in @($releaseManifestPath, $incrementalManifestPath)) {
    if (-not (Test-Path -LiteralPath $candidatePath -PathType Leaf)) {
        continue
    }
    $candidateManifest = [IO.File]::ReadAllText(
        $candidatePath, [Text.Encoding]::UTF8) | ConvertFrom-Json
    if ($candidateManifest.version -notmatch '^[0-9]+\.[0-9]+\.[0-9]+$' -or
        $null -ne $candidateManifest.baseVersion -or
        $candidateManifest.files -isnot [System.Array]) {
        continue
    }
    $candidateVersion = [Version]::Parse($candidateManifest.version)
    if ($candidateVersion -lt [Version]::Parse($Version) -and
        ($null -eq $bestBaselineVersion -or $candidateVersion -gt $bestBaselineVersion)) {
        $bestBaselinePath = $candidatePath
        $bestBaselineVersion = $candidateVersion
    }
}
if ($bestBaselinePath -and
    ($null -eq $latestLocalBaselineVersion -or
        $bestBaselineVersion -gt $latestLocalBaselineVersion)) {
    Copy-Item -LiteralPath $bestBaselinePath -Destination $previousManifestPath -Force
}
if (Test-Path -LiteralPath $publishDirectory) {
    Remove-Item -LiteralPath $publishDirectory -Recurse -Force
}
if (Test-Path -LiteralPath $updaterPublishDirectory) {
    Remove-Item -LiteralPath $updaterPublishDirectory -Recurse -Force
}

dotnet publish $projectFile -c Release -r win-x64 --self-contained false `
    -p:Version=$Version -p:PublishSingleFile=false -o $publishDirectory
if ($LASTEXITCODE -ne 0) {
    throw "dotnet publish failed with exit code $LASTEXITCODE."
}

$updaterProject = Join-Path $PSScriptRoot 'Updater\ChinaChessUpdater.csproj'
dotnet publish $updaterProject -c Release -r win-x64 --self-contained false `
    -p:PublishSingleFile=false -o $updaterPublishDirectory
if ($LASTEXITCODE -ne 0) {
    throw "Publishing the update helper failed with exit code $LASTEXITCODE."
}
$updaterExecutable = Join-Path $updaterPublishDirectory 'ChinaChessUpdater.exe'
if (-not (Test-Path -LiteralPath $updaterExecutable)) {
    throw "The update helper was not published: $updaterExecutable"
}
$updaterFiles = @(
    Get-ChildItem -LiteralPath $updaterPublishDirectory -File |
        Where-Object { $_.Name -like 'ChinaChessUpdater*' }
)
Copy-Item -LiteralPath $updaterFiles.FullName -Destination $publishDirectory -Force
Get-ChildItem -LiteralPath $publishDirectory -File -Recurse -Filter '*.pdb' |
    Remove-Item -Force

$missingLegalFiles = @(
    $requiredPikafishLegalFiles |
        Where-Object { -not (Test-Path -LiteralPath (Join-Path $thirdPartyDirectory $_)) }
)
if ($missingLegalFiles.Count -gt 0) {
    throw "Required Pikafish license/source files are missing: $($missingLegalFiles -join ', ')."
}

foreach ($legalFile in $requiredPikafishLegalFiles) {
    $destination = Join-Path $publishDirectory (
        'THIRD-PARTY-NOTICES\' + $legalFile)
    New-Item -ItemType Directory -Force -Path (Split-Path -Parent $destination) | Out-Null
    Copy-Item -LiteralPath (Join-Path $thirdPartyDirectory $legalFile) -Destination $destination -Force
}

$managedFiles = @(
    Get-ChildItem -LiteralPath $publishDirectory -File -Recurse |
        Where-Object {
            $_.Name -notlike 'ChinaChessUpdater*' -and
            $_.Name -cne 'release-manifest.json' -and
            $_.Extension -ine '.pdb'
        } |
        Sort-Object { $_.FullName.Substring($publishDirectory.Length + 1) }
)
$missingPublishFiles = @(
    $requiredPublishFiles | Where-Object { -not (Test-Path -LiteralPath (Join-Path $publishDirectory $_)) }
)
if ($missingPublishFiles.Count -gt 0) {
    throw "Required multi-file publish contents are missing: [$($missingPublishFiles -join ', ')]."
}

$releaseFiles = @(
    foreach ($file in $managedFiles) {
        $relativePath = $file.FullName.Substring($publishDirectory.Length + 1).Replace('\', '/')
        $sha256 = (Get-FileHash -LiteralPath $file.FullName -Algorithm SHA256).Hash.ToLowerInvariant()
        [ordered]@{
            path = $relativePath
            sha256 = $sha256
            size = $file.Length
            url = "https://github.com/kongzzzzz2025-droid/cnxq/releases/download/v$Version/update-$sha256.blob"
        }
    }
)
$updaterManifestFiles = @(
    Get-ChildItem -LiteralPath $publishDirectory -File |
        Where-Object { $_.Name -like 'ChinaChessUpdater*' } |
        Sort-Object Name |
        ForEach-Object {
            [ordered]@{
                path = $_.Name
                sha256 = (Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash.ToLowerInvariant()
                size = $_.Length
            }
        }
)
$releaseManifest = [ordered]@{
    version = $Version
    releaseNotes = $ReleaseNotes
    files = $releaseFiles
    updaterFiles = $updaterManifestFiles
}
$manifestJson = $releaseManifest | ConvertTo-Json -Depth 5
$utf8WithoutBom = New-Object System.Text.UTF8Encoding($false)
[System.IO.File]::WriteAllText($releaseManifestPath, $manifestJson, $utf8WithoutBom)
[System.IO.File]::WriteAllText($installedManifestPath, $manifestJson, $utf8WithoutBom)

if ($BuildBootstrapInstaller) {
    Write-Output "Using Inno Setup compiler: $compiler"
    & $compiler `
        "/DAppVersion=$Version" `
        "/DPublishDir=$publishDirectory" `
        "/DArtifactDir=$artifactDirectory" `
        "/DRuntimeInstallerPath=$runtimeInstallerPath" `
        "/DRuntimeInstallerName=$runtimeInstallerName" `
        (Join-Path $PSScriptRoot 'ChinaChessAssistant.iss')
    if ($LASTEXITCODE -ne 0) {
        throw "Inno Setup failed with exit code $LASTEXITCODE."
    }
    if (-not (Test-Path -LiteralPath $installerPath)) {
        throw "The installer was not created: $installerPath"
    }

    $installerSha256 = (Get-FileHash -LiteralPath $installerPath -Algorithm SHA256).Hash.ToLowerInvariant()
    $legacyManifest = [ordered]@{
        version = $Version
        installerUrl = "https://github.com/kongzzzzz2025-droid/cnxq/releases/download/v$Version/$installerName"
        sha256 = $installerSha256
        releaseNotes = $ReleaseNotes
    }
    [System.IO.File]::WriteAllText(
        $manifestPath,
        ($legacyManifest | ConvertTo-Json -Depth 3),
        $utf8WithoutBom)
    Write-Output "Bootstrap installer: $installerPath"
    Write-Output "Legacy manifest:     $manifestPath"
}

Write-Output "Full release manifest: $releaseManifestPath"
Write-Output "Managed files:        $($releaseFiles.Count)"
Write-Output "Publish folder:       $publishDirectory"
Write-Output "Generate and publish the delta: .\release\Publish-Release.ps1"

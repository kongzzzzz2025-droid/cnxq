param(
    [Parameter(Mandatory = $true)]
    [ValidatePattern('^[0-9]+\.[0-9]+\.[0-9]+$')]
    [string]$Version,

    [Parameter(Mandatory = $true)]
    [ValidateNotNullOrEmpty()]
    [string]$ReleaseNotes,

    [string]$InnoSetupCompiler,

    [switch]$BuildBootstrapInstaller
)

$ErrorActionPreference = 'Stop'
$projectRoot = Split-Path -Parent $PSScriptRoot
$projectFile = Join-Path $projectRoot 'ChinaChessAssistant.csproj'
$publishDirectory = Join-Path $projectRoot 'artifacts\publish'
$updaterPublishDirectory = Join-Path $projectRoot 'artifacts\publish-updater'
$thirdPartyDirectory = Join-Path $projectRoot 'ThirdParty'
$artifactDirectory = Join-Path $projectRoot 'artifacts\downloads\cnxq'
$incrementalManifestPath = Join-Path $artifactDirectory 'updates\latest.json'
$installedManifestPath = Join-Path $publishDirectory 'release-manifest.json'
$installerName = "ChinaChessAssistant-$Version-Setup.exe"
$installerPath = Join-Path $artifactDirectory $installerName
$manifestPath = Join-Path $artifactDirectory 'latest.json'
$requiredPublishFiles = @(
    'ChinaChessAssistant.exe',
    'ChinaChessAssistant.dll',
    'ChinaChessAssistant.deps.json',
    'ChinaChessAssistant.runtimeconfig.json',
    'ChinaChessUpdater.exe',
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

New-Item -ItemType Directory -Force -Path $artifactDirectory | Out-Null
New-Item -ItemType Directory -Force -Path (Split-Path -Parent $incrementalManifestPath) | Out-Null
if (Test-Path -LiteralPath $publishDirectory) {
    Remove-Item -LiteralPath $publishDirectory -Recurse -Force
}
if (Test-Path -LiteralPath $updaterPublishDirectory) {
    Remove-Item -LiteralPath $updaterPublishDirectory -Recurse -Force
}

dotnet publish $projectFile -c Release -r win-x64 --self-contained true `
    -p:Version=$Version -p:PublishSingleFile=false -o $publishDirectory
if ($LASTEXITCODE -ne 0) {
    throw "dotnet publish failed with exit code $LASTEXITCODE."
}

$updaterProject = Join-Path $PSScriptRoot 'Updater\ChinaChessUpdater.csproj'
dotnet publish $updaterProject -c Release -r win-x64 --self-contained true `
    -p:PublishSingleFile=true -o $updaterPublishDirectory
if ($LASTEXITCODE -ne 0) {
    throw "Publishing the update helper failed with exit code $LASTEXITCODE."
}
$updaterExecutable = Join-Path $updaterPublishDirectory 'ChinaChessUpdater.exe'
if (-not (Test-Path -LiteralPath $updaterExecutable)) {
    throw "The update helper was not published: $updaterExecutable"
}
Copy-Item -LiteralPath $updaterExecutable -Destination $publishDirectory -Force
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
            $_.Name -notin @('ChinaChessUpdater.exe', 'release-manifest.json') -and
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
$incrementalManifest = [ordered]@{
    version = $Version
    releaseNotes = $ReleaseNotes
    files = $releaseFiles
}
$manifestJson = $incrementalManifest | ConvertTo-Json -Depth 5
$utf8WithoutBom = New-Object System.Text.UTF8Encoding($false)
[System.IO.File]::WriteAllText($incrementalManifestPath, $manifestJson, $utf8WithoutBom)
[System.IO.File]::WriteAllText($installedManifestPath, $manifestJson, $utf8WithoutBom)

if ($BuildBootstrapInstaller) {
    Write-Output "Using Inno Setup compiler: $compiler"
    & $compiler `
        "/DAppVersion=$Version" `
        "/DPublishDir=$publishDirectory" `
        "/DArtifactDir=$artifactDirectory" `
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

Write-Output "Incremental manifest: $incrementalManifestPath"
Write-Output "Managed files:        $($releaseFiles.Count)"
Write-Output "Publish folder:       $publishDirectory"
Write-Output "Publish incremental blobs: .\release\Publish-Release.ps1"

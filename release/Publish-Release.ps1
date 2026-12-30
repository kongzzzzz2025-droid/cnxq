param(
    [string]$ArtifactDirectory = (Join-Path $PSScriptRoot '..\artifacts\downloads\cnxq'),
    [switch]$PublishBootstrapInstaller,
    [string]$TargetBranch = 'main'
)

$ErrorActionPreference = 'Stop'
$repository = 'kongzzzzz2025-droid/cnxq'
$artifactDirectory = [IO.Path]::GetFullPath($ArtifactDirectory)
$manifestPath = Join-Path $artifactDirectory 'updates\latest.json'
$publishDirectory = Join-Path (Split-Path -Parent (Split-Path -Parent $artifactDirectory)) 'publish'
$installerManifestPath = Join-Path $artifactDirectory 'latest.json'
$temporaryDirectory = Join-Path (Split-Path -Parent (Split-Path -Parent $artifactDirectory)) (
    'temp\github-release-' + [Guid]::NewGuid().ToString('N'))
$gitHubCli = Get-Command gh -CommandType Application -ErrorAction SilentlyContinue

if (-not $gitHubCli) {
    throw 'GitHub CLI (gh) is required. Install it and authenticate with: gh auth login'
}
if (-not (Test-Path -LiteralPath $manifestPath -PathType Leaf)) {
    throw "Incremental release manifest was not found: $manifestPath"
}
if (-not (Test-Path -LiteralPath $publishDirectory -PathType Container)) {
    throw "The local multi-file publish directory was not found: $publishDirectory"
}

function Invoke-GitHubCli {
    param([string[]]$Arguments)

    $previousErrorActionPreference = $ErrorActionPreference
    try {
        $ErrorActionPreference = 'Continue'
        $output = & $gitHubCli.Source @Arguments 2>&1
        $exitCode = $LASTEXITCODE
    }
    finally {
        $ErrorActionPreference = $previousErrorActionPreference
    }
    if ($exitCode -ne 0) {
        throw "GitHub CLI failed with exit code $exitCode. $($output | Out-String)"
    }
    return @($output)
}

$null = Invoke-GitHubCli -Arguments @('auth', 'status', '--hostname', 'github.com')
$manifest = [IO.File]::ReadAllText($manifestPath, [Text.Encoding]::UTF8) | ConvertFrom-Json
if ($manifest.version -notmatch '^[0-9]+\.[0-9]+\.[0-9]+$' -or
    [string]::IsNullOrWhiteSpace($manifest.releaseNotes) -or
    $manifest.releaseNotes.Length -gt 4000 -or
    $manifest.files -isnot [System.Array] -or
    $manifest.files.Count -lt 1 -or $manifest.files.Count -gt 512) {
    throw 'The incremental release manifest has invalid version, notes, or file entries.'
}

$tag = "v$($manifest.version)"
$tagPrefix = "https://github.com/$repository/releases/download/"
$expectedAssetPrefix = "$tagPrefix$tag/"
$managedRoot = [IO.Path]::GetFullPath($publishDirectory).TrimEnd('\') + '\'
$seenPaths = [Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
$currentFiles = @()
foreach ($entry in $manifest.files) {
    $relativePath = [string]$entry.path
    $sha256 = ([string]$entry.sha256).ToLowerInvariant()
    $unsafeSegment = $relativePath.Split('/') |
        Where-Object { $_ -in @('', '.', '..') } |
        Select-Object -First 1
    if ([string]::IsNullOrWhiteSpace($relativePath) -or $relativePath.Length -gt 240 -or
        $relativePath.Contains('\') -or $relativePath.Contains(':') -or
        $relativePath.StartsWith('/') -or $null -ne $unsafeSegment -or
        $relativePath.Split('/')[0] -ieq 'Data' -or
        $relativePath -ieq 'latest.json' -or
        $relativePath -ieq 'updates/latest.json' -or
        $relativePath -ieq 'ChinaChessUpdater.exe' -or
        $relativePath -ieq 'release-manifest.json' -or
        -not $seenPaths.Add($relativePath)) {
        throw "The incremental manifest contains an unsafe or duplicate path: $relativePath"
    }
    if ($sha256 -notmatch '^[0-9a-f]{64}$' -or
        (($entry.size -isnot [long]) -and ($entry.size -isnot [int])) -or
        $entry.size -lt 0 -or $entry.size -gt 1GB) {
        throw "The incremental manifest contains an invalid hash or size: $relativePath"
    }
    $currentUrl = "$expectedAssetPrefix" + "update-$sha256.blob"
    if ([string]$entry.url -cne $currentUrl) {
        throw "The incremental manifest contains an unexpected GitHub asset URL: $relativePath"
    }

    $localPath = [IO.Path]::GetFullPath((Join-Path $publishDirectory (
        $relativePath.Replace('/', [IO.Path]::DirectorySeparatorChar))))
    if (-not $localPath.StartsWith($managedRoot, [StringComparison]::OrdinalIgnoreCase) -or
        -not (Test-Path -LiteralPath $localPath -PathType Leaf)) {
        throw "A release file is missing or outside the publish directory: $relativePath"
    }
    $localFile = Get-Item -LiteralPath $localPath
    $localHash = (Get-FileHash -LiteralPath $localPath -Algorithm SHA256).Hash.ToLowerInvariant()
    if ($localFile.Length -ne $entry.size -or $localHash -cne $sha256) {
        throw "The release file does not match the manifest: $relativePath"
    }
    $entry.sha256 = $sha256
    $currentFiles += [pscustomobject]@{
        Entry = $entry
        Path = $relativePath
        Sha256 = $sha256
        Size = [long]$entry.size
        LocalPath = $localPath
        Url = $currentUrl
    }
}

$installerName = "ChinaChessAssistant-$($manifest.version)-Setup.exe"
$installerPath = Join-Path $artifactDirectory $installerName
$legacyManifest = $null
if ($PublishBootstrapInstaller) {
    if (-not (Test-Path -LiteralPath $installerManifestPath -PathType Leaf) -or
        -not (Test-Path -LiteralPath $installerPath -PathType Leaf)) {
        throw 'The bootstrap installer and its latest.json manifest must be built before publishing.'
    }
    $legacyManifest = [IO.File]::ReadAllText(
        $installerManifestPath, [Text.Encoding]::UTF8) | ConvertFrom-Json
    $installerHash = (Get-FileHash -LiteralPath $installerPath -Algorithm SHA256).Hash.ToLowerInvariant()
    $expectedInstallerUrl = "$expectedAssetPrefix$installerName"
    if ($legacyManifest.version -cne $manifest.version -or
        $legacyManifest.installerUrl -cne $expectedInstallerUrl -or
        $legacyManifest.sha256 -cne $installerHash -or
        [string]::IsNullOrWhiteSpace($legacyManifest.releaseNotes)) {
        throw 'The bootstrap installer manifest does not match the versioned installer.'
    }
}

New-Item -ItemType Directory -Force -Path $temporaryDirectory | Out-Null
try {
    $previousTagOutput = Invoke-GitHubCli -Arguments @(
        'release', 'list', '--repo', $repository, '--limit', '1',
        '--exclude-drafts', '--exclude-pre-releases',
        '--json', 'tagName', '--jq', '.[0].tagName // empty')
    $previousTag = ''
    if ($null -ne $previousTagOutput) {
        $firstPreviousTag = $previousTagOutput | Select-Object -First 1
        if ($null -ne $firstPreviousTag) {
            $previousTag = ([string]$firstPreviousTag).Trim()
        }
    }
    $existingAssetUrls = @{}
    if (-not [string]::IsNullOrWhiteSpace($previousTag) -and $previousTag -ne 'null') {
        if ($previousTag -notmatch '^v(?<version>[0-9]+\.[0-9]+\.[0-9]+)$' -or
            [Version]::Parse($manifest.version) -le [Version]::Parse($Matches.version)) {
            throw "Refusing to publish $tag over the latest release $previousTag."
        }
        $previousManifestPath = Join-Path $temporaryDirectory 'previous-updates-latest.json'
        $null = Invoke-GitHubCli -Arguments @(
            'release', 'download', $previousTag, '--repo', $repository,
            '--pattern', 'updates-latest.json', '--dir', $temporaryDirectory)
        $downloadedManifestPath = Join-Path $temporaryDirectory 'updates-latest.json'
        if (-not (Test-Path -LiteralPath $downloadedManifestPath -PathType Leaf)) {
            throw "The previous release has no incremental manifest: $previousTag"
        }
        Move-Item -LiteralPath $downloadedManifestPath -Destination $previousManifestPath
        $previousManifest = [IO.File]::ReadAllText(
            $previousManifestPath, [Text.Encoding]::UTF8) | ConvertFrom-Json
        if ($previousManifest.files -isnot [System.Array] -or
            $previousManifest.files.Count -lt 1 -or $previousManifest.files.Count -gt 512) {
            throw "The previous release has an invalid incremental manifest: $previousTag"
        }
        foreach ($previousFile in $previousManifest.files) {
            $previousHash = ([string]$previousFile.sha256).ToLowerInvariant()
            $previousUrl = [string]$previousFile.url
            if ($previousHash -notmatch '^[0-9a-f]{64}$' -or
                $previousUrl -cnotmatch (
                    '^https://github\.com/' + [Regex]::Escape($repository) +
                    '/releases/download/v[0-9]+\.[0-9]+\.[0-9]+/update-' +
                    $previousHash + '\.blob$')) {
                throw "The previous manifest contains an invalid asset URL for: $($previousFile.path)"
            }
            if (-not $existingAssetUrls.ContainsKey($previousHash)) {
                $existingAssetUrls[$previousHash] = $previousUrl
            }
        }
    }

    $assetsToUpload = @{}
    foreach ($file in $currentFiles) {
        $chosenUrl = $file.Url
        if ($existingAssetUrls.ContainsKey($file.Sha256)) {
            $chosenUrl = $existingAssetUrls[$file.Sha256]
        }
        $file.Entry.url = $chosenUrl
        if (-not $existingAssetUrls.ContainsKey($file.Sha256) -and
            -not $assetsToUpload.ContainsKey($file.Sha256)) {
            $assetPath = Join-Path $temporaryDirectory "update-$($file.Sha256).blob"
            Copy-Item -LiteralPath $file.LocalPath -Destination $assetPath
            $assetsToUpload[$file.Sha256] = $assetPath
        }
    }

    $manifestJson = $manifest | ConvertTo-Json -Depth 5
    $utf8WithoutBom = New-Object System.Text.UTF8Encoding($false)
    $releaseManifestPath = Join-Path $temporaryDirectory 'updates-latest.json'
    [IO.File]::WriteAllText($releaseManifestPath, $manifestJson, $utf8WithoutBom)
    [IO.File]::WriteAllText($manifestPath, $manifestJson, $utf8WithoutBom)
    $installedManifestPath = Join-Path $publishDirectory 'release-manifest.json'
    if (Test-Path -LiteralPath $installedManifestPath -PathType Leaf) {
        [IO.File]::WriteAllText($installedManifestPath, $manifestJson, $utf8WithoutBom)
    }

    $existingReleaseOutput = $null
    $previousErrorActionPreference = $ErrorActionPreference
    try {
        $ErrorActionPreference = 'Continue'
        $existingReleaseOutput = & $gitHubCli.Source release view $tag --repo $repository 2>&1
        $existingReleaseExitCode = $LASTEXITCODE
    }
    finally {
        $ErrorActionPreference = $previousErrorActionPreference
    }
    if ($existingReleaseExitCode -eq 0) {
        throw "Release $tag already exists. Create a new version instead of replacing a published release."
    }

    $null = Invoke-GitHubCli -Arguments @(
        'release', 'create', $tag, '--repo', $repository, '--target', $TargetBranch,
        '--title', "ChinaChessAssistant $($manifest.version)",
        '--notes', [string]$manifest.releaseNotes, '--draft')

    $assetPaths = @($assetsToUpload.Values | Sort-Object)
    for ($offset = 0; $offset -lt $assetPaths.Count; $offset += 20) {
        $count = [Math]::Min(20, $assetPaths.Count - $offset)
        $batch = @($assetPaths[$offset..($offset + $count - 1)])
        $null = Invoke-GitHubCli -Arguments (@(
            'release', 'upload', $tag, '--repo', $repository) + $batch)
    }

    if ($PublishBootstrapInstaller) {
        $null = Invoke-GitHubCli -Arguments @(
            'release', 'upload', $tag, '--repo', $repository,
            $installerPath, $installerManifestPath)
    }
    $null = Invoke-GitHubCli -Arguments @(
        'release', 'upload', $tag, '--repo', $repository, $releaseManifestPath)
    $null = Invoke-GitHubCli -Arguments @(
        'release', 'edit', $tag, '--repo', $repository, '--draft=false')

    Write-Output "Published GitHub release $tag with $($currentFiles.Count) managed files."
    Write-Output "Uploaded changed content assets: $($assetsToUpload.Count)"
    if ($PublishBootstrapInstaller) {
        Write-Output "Published bootstrap installer: $installerName"
    }
}
finally {
    if (Test-Path -LiteralPath $temporaryDirectory) {
        Remove-Item -LiteralPath $temporaryDirectory -Recurse -Force
    }
}

param(
    [string]$ArtifactDirectory = (Join-Path $PSScriptRoot '..\artifacts\downloads\cnxq'),
    [switch]$PublishInstaller,
    [string]$TargetBranch = 'main'
)

$ErrorActionPreference = 'Stop'
$repository = 'kongzzzzz2025-droid/cnxq'
$artifactDirectory = [IO.Path]::GetFullPath($ArtifactDirectory)
$publishDirectory = Join-Path (Split-Path -Parent (Split-Path -Parent $artifactDirectory)) 'publish'
$releaseManifestPath = Join-Path $artifactDirectory 'release-manifest.json'
$baselineManifestPath = Join-Path $artifactDirectory 'release-manifest.previous.json'
$deltaManifestPath = Join-Path $artifactDirectory 'updates\latest.json'
$legacyUpdateManifestPath = Join-Path $artifactDirectory 'updates\legacy-full.json'
$installerManifestPath = Join-Path $artifactDirectory 'latest.json'
$temporaryDirectory = Join-Path (Split-Path -Parent (Split-Path -Parent $artifactDirectory)) (
    'temp\github-release-' + [Guid]::NewGuid().ToString('N'))
$gitHubCli = Get-Command gh -CommandType Application -ErrorAction SilentlyContinue

if (-not $gitHubCli) {
    throw 'GitHub CLI (gh) is required. Install it and authenticate with: gh auth login'
}
if (-not (Test-Path -LiteralPath $releaseManifestPath -PathType Leaf)) {
    throw "Full release manifest was not found: $releaseManifestPath"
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

function Test-ManagedPath {
    param([string]$Path)

    if ([string]::IsNullOrWhiteSpace($Path)) {
        return $false
    }
    $segments = $Path.Split('/')
    $unsafeSegment = $segments | Where-Object { $_ -in @('', '.', '..') } |
        Select-Object -First 1
    return -not [string]::IsNullOrWhiteSpace($Path) -and
        $Path.Length -le 240 -and
        -not $Path.Contains('\') -and
        -not $Path.Contains(':') -and
        -not $Path.StartsWith('/') -and
        $null -eq $unsafeSegment -and
        $segments[0] -ine 'Data' -and
        [IO.Path]::GetFileName($Path) -inotmatch '^ChinaChessUpdater\.' -and
        $Path -ine 'release-manifest.json'
}

$null = Invoke-GitHubCli -Arguments @('auth', 'status', '--hostname', 'github.com')
$manifest = [IO.File]::ReadAllText($releaseManifestPath, [Text.Encoding]::UTF8) |
    ConvertFrom-Json
if ($manifest.version -notmatch '^[0-9]+\.[0-9]+\.[0-9]+$' -or
    [string]::IsNullOrWhiteSpace($manifest.releaseNotes) -or
    $manifest.releaseNotes.Length -gt 4000 -or
    $manifest.files -isnot [System.Array] -or
    $manifest.files.Count -lt 1 -or $manifest.files.Count -gt 512 -or
    $manifest.updaterFiles -isnot [System.Array] -or
    $manifest.updaterFiles.Count -lt 1 -or $manifest.updaterFiles.Count -gt 8) {
    throw 'The full release manifest has invalid version, notes, or file entries.'
}

$tag = "v$($manifest.version)"
$tagPrefix = "https://github.com/$repository/releases/download/"
$expectedAssetPrefix = "$tagPrefix$tag/"
$managedRoot = [IO.Path]::GetFullPath($publishDirectory).TrimEnd('\') + '\'
$seenPaths = [Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
$currentFiles = [Collections.Generic.List[object]]::new()
$totalCurrentSize = 0L
foreach ($entry in $manifest.files) {
    $relativePath = [string]$entry.path
    $sha256 = ([string]$entry.sha256).ToLowerInvariant()
    if (-not (Test-ManagedPath $relativePath) -or -not $seenPaths.Add($relativePath)) {
        throw "The full manifest contains an unsafe or duplicate path: $relativePath"
    }
    if ($sha256 -notmatch '^[0-9a-f]{64}$' -or
        (($entry.size -isnot [long]) -and ($entry.size -isnot [int])) -or
        $entry.size -lt 0 -or $entry.size -gt 1GB -or
        $entry.size -gt 2GB - $totalCurrentSize) {
        throw "The full manifest contains an invalid hash or size: $relativePath"
    }
    $currentUrl = "$expectedAssetPrefix" + "update-$sha256.blob"
    if ([string]$entry.url -cne $currentUrl) {
        throw "The full manifest contains an unexpected GitHub asset URL: $relativePath"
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
    $totalCurrentSize += [long]$entry.size
    $currentFiles.Add([pscustomobject]@{
        Entry = $entry
        Path = $relativePath
        Sha256 = $sha256
        Size = [long]$entry.size
        LocalPath = $localPath
        Url = $currentUrl
    })
}
$seenUpdaterFiles = [Collections.Generic.HashSet[string]]::new(
    [StringComparer]::OrdinalIgnoreCase)
$currentUpdaterFiles = @{}
foreach ($entry in $manifest.updaterFiles) {
    $name = [string]$entry.path
    $sha256 = ([string]$entry.sha256).ToLowerInvariant()
    if ($name -notmatch '^ChinaChessUpdater\.(exe|dll|deps\.json|runtimeconfig\.json)$' -or
        -not $seenUpdaterFiles.Add($name) -or
        $sha256 -notmatch '^[0-9a-f]{64}$' -or
        (($entry.size -isnot [long]) -and ($entry.size -isnot [int])) -or
        $entry.size -lt 0 -or $entry.size -gt 1GB) {
        throw "The full manifest contains an invalid updater file: $name"
    }
    $localPath = Join-Path $publishDirectory $name
    if (-not (Test-Path -LiteralPath $localPath -PathType Leaf)) {
        throw "An updater file is missing from the publish directory: $name"
    }
    $localFile = Get-Item -LiteralPath $localPath
    $localHash = (Get-FileHash -LiteralPath $localPath -Algorithm SHA256).Hash.ToLowerInvariant()
    if ($localFile.Length -ne $entry.size -or $localHash -cne $sha256) {
        throw "The updater file does not match the full manifest: $name"
    }
    $currentUpdaterFiles[$name] = $sha256
}

$installerName = "ChinaChessAssistant-$($manifest.version)-Setup.exe"
$installerPath = Join-Path $artifactDirectory $installerName
$legacyInstallerManifest = $null
if ($PublishInstaller) {
    if (-not (Test-Path -LiteralPath $installerManifestPath -PathType Leaf) -or
        -not (Test-Path -LiteralPath $installerPath -PathType Leaf)) {
        throw 'The full installer and its latest.json manifest must be built before publishing.'
    }
    $legacyInstallerManifest = [IO.File]::ReadAllText(
        $installerManifestPath, [Text.Encoding]::UTF8) | ConvertFrom-Json
    $installerHash = (Get-FileHash -LiteralPath $installerPath -Algorithm SHA256).Hash.ToLowerInvariant()
    $expectedInstallerUrl = "$expectedAssetPrefix$installerName"
    if ($legacyInstallerManifest.version -cne $manifest.version -or
        $legacyInstallerManifest.installerUrl -cne $expectedInstallerUrl -or
        $legacyInstallerManifest.sha256 -cne $installerHash -or
        [string]::IsNullOrWhiteSpace($legacyInstallerManifest.releaseNotes)) {
        throw 'The bootstrap installer manifest does not match the versioned installer.'
    }
}

New-Item -ItemType Directory -Force -Path $temporaryDirectory | Out-Null
try {
    $previousTagOutput = @(Invoke-GitHubCli -Arguments @(
        'release', 'list', '--repo', $repository, '--limit', '1',
        '--exclude-drafts', '--exclude-pre-releases',
        '--json', 'tagName', '--jq', '.[0].tagName // empty'))
    $previousTag = ''
    if ($previousTagOutput.Count -gt 0) {
        $previousTag = ([string]$previousTagOutput[0]).Trim()
    }

    if ([string]::IsNullOrWhiteSpace($previousTag) -or $previousTag -eq 'null') {
        if (-not (Test-Path -LiteralPath $baselineManifestPath -PathType Leaf)) {
            throw "No published baseline or local previous full manifest was found for $tag."
        }
        $localBaseline = [IO.File]::ReadAllText(
            $baselineManifestPath, [Text.Encoding]::UTF8) | ConvertFrom-Json
        if ($localBaseline.version -notmatch '^[0-9]+\.[0-9]+\.[0-9]+$' -or
            [Version]::Parse($manifest.version) -le [Version]::Parse($localBaseline.version)) {
            throw "Refusing to publish $tag without a newer local baseline."
        }
        $previousTagVersion = $localBaseline.version
        $previousTag = "local baseline v$previousTagVersion"
    }
    elseif ($previousTag -notmatch '^v(?<version>[0-9]+\.[0-9]+\.[0-9]+)$' -or
        [Version]::Parse($manifest.version) -le [Version]::Parse($Matches.version)) {
        throw "Refusing to publish $tag without a newer published baseline."
    }
    else {
        $previousTagVersion = $Matches.version
    }
    if (-not (Test-Path -LiteralPath $baselineManifestPath -PathType Leaf) -and
        (Test-Path -LiteralPath $deltaManifestPath -PathType Leaf)) {
        $candidateManifest = [IO.File]::ReadAllText(
            $deltaManifestPath, [Text.Encoding]::UTF8) | ConvertFrom-Json
        if ($null -eq $candidateManifest.baseVersion -and
            $candidateManifest.version -ceq $previousTagVersion -and
            $candidateManifest.files -is [System.Array]) {
            Copy-Item -LiteralPath $deltaManifestPath -Destination $baselineManifestPath
        }
    }
    if (-not (Test-Path -LiteralPath $baselineManifestPath -PathType Leaf)) {
        throw "The local previous full manifest is missing: $baselineManifestPath. Build the new release from the workstation holding the prior manifest."
    }

    $previousManifest = [IO.File]::ReadAllText(
        $baselineManifestPath, [Text.Encoding]::UTF8) | ConvertFrom-Json
    if ($previousManifest.version -cne $previousTagVersion -or
        $previousManifest.files -isnot [System.Array] -or
        $previousManifest.files.Count -lt 1 -or $previousManifest.files.Count -gt 512) {
        throw "The local baseline manifest does not match the latest release $previousTag."
    }
    $previousUpdaterFiles = @{}
    if ($null -ne $previousManifest.updaterFiles) {
        foreach ($entry in $previousManifest.updaterFiles) {
            $name = [string]$entry.path
            $sha256 = ([string]$entry.sha256).ToLowerInvariant()
            if ($name -notmatch '^ChinaChessUpdater\.(exe|dll|deps\.json|runtimeconfig\.json)$' -or
                $sha256 -notmatch '^[0-9a-f]{64}$' -or
                $previousUpdaterFiles.ContainsKey($name)) {
                throw "The local baseline contains an invalid updater file: $name"
            }
            $previousUpdaterFiles[$name] = $sha256
        }
    }
    $updaterChanged = $currentUpdaterFiles.Count -ne $previousUpdaterFiles.Count
    foreach ($name in $currentUpdaterFiles.Keys) {
        if (-not $previousUpdaterFiles.ContainsKey($name) -or
            $currentUpdaterFiles[$name] -cne $previousUpdaterFiles[$name]) {
            $updaterChanged = $true
        }
    }
    $updaterSourceUnchanged = $false
    if ($updaterChanged -and -not $PublishInstaller -and
        $previousTag -match '^v[0-9]+\.[0-9]+\.[0-9]+$') {
        $repositoryRoot = Split-Path -Parent $PSScriptRoot
        & git -C $repositoryRoot diff --quiet $previousTag HEAD -- 'release/Updater/'
        $sourceDiffExitCode = $LASTEXITCODE
        if ($sourceDiffExitCode -gt 1) {
            throw "Could not compare update-helper source against $previousTag."
        }
        if ($sourceDiffExitCode -eq 0) {
            $updaterWorktree = @(
                & git -C $repositoryRoot status --porcelain --untracked-files=all -- 'release/Updater/'
            )
            if ($LASTEXITCODE -ne 0) {
                throw 'Could not verify the update-helper worktree state.'
            }
            $updaterSourceUnchanged = $updaterWorktree.Count -eq 0
        }
    }
    if ($updaterChanged -and -not $PublishInstaller -and -not $updaterSourceUnchanged) {
        throw 'The update helper source changed. Build and publish a full installer for this release.'
    }
    if ($updaterChanged -and $updaterSourceUnchanged) {
        Write-Output 'Update-helper sources are unchanged; leaving the installed helper untouched in this delta.'
    }
    if (-not (Test-Path -LiteralPath $legacyUpdateManifestPath -PathType Leaf)) {
        if (-not (Test-Path -LiteralPath $deltaManifestPath -PathType Leaf)) {
            throw "The frozen legacy full manifest is missing: $legacyUpdateManifestPath"
        }
        $legacyCandidate = [IO.File]::ReadAllText(
            $deltaManifestPath, [Text.Encoding]::UTF8) | ConvertFrom-Json
        if ($null -ne $legacyCandidate.baseVersion -or
            $legacyCandidate.version -cne $previousTagVersion -or
            $legacyCandidate.files -isnot [System.Array]) {
            throw "The frozen legacy full manifest is missing: $legacyUpdateManifestPath"
        }
        Copy-Item -LiteralPath $deltaManifestPath -Destination $legacyUpdateManifestPath
    }
    $legacyCandidate = [IO.File]::ReadAllText(
        $legacyUpdateManifestPath, [Text.Encoding]::UTF8) | ConvertFrom-Json
    if ($legacyCandidate.version -notmatch '^[0-9]+\.[0-9]+\.[0-9]+$' -or
        [string]::IsNullOrWhiteSpace($legacyCandidate.releaseNotes) -or
        $legacyCandidate.releaseNotes.Length -gt 4000 -or
        $null -ne $legacyCandidate.baseVersion -or
        $legacyCandidate.files -isnot [System.Array] -or
        $legacyCandidate.files.Count -lt 1 -or $legacyCandidate.files.Count -gt 512) {
        throw 'The frozen legacy manifest is not a full file inventory.'
    }

    $previousFilesByPath = @{}
    foreach ($previousFile in $previousManifest.files) {
        $previousPath = [string]$previousFile.path
        $previousHash = ([string]$previousFile.sha256).ToLowerInvariant()
        if (-not (Test-ManagedPath $previousPath) -or
            $previousHash -notmatch '^[0-9a-f]{64}$' -or
            $previousFilesByPath.ContainsKey($previousPath)) {
            throw "The local baseline contains an invalid file entry: $previousPath"
        }
        $previousFilesByPath[$previousPath] = $previousFile
    }

    $currentFilesByPath = @{}
    $changedFiles = [Collections.Generic.List[object]]::new()
    $changedPaths = [Collections.Generic.HashSet[string]]::new(
        [StringComparer]::OrdinalIgnoreCase)
    foreach ($file in $currentFiles) {
        $currentFilesByPath[$file.Path] = $file
        if (-not $previousFilesByPath.ContainsKey($file.Path) -or
            ([string]$previousFilesByPath[$file.Path].sha256).ToLowerInvariant() -cne $file.Sha256) {
            $changedFiles.Add($file)
            $null = $changedPaths.Add($file.Path)
        }
    }
    $deletedFiles = @(
        foreach ($previousPath in $previousFilesByPath.Keys) {
            if (-not $currentFilesByPath.ContainsKey($previousPath)) {
                $previousPath
            }
        }
    ) | Sort-Object
    if ($changedFiles.Count + $deletedFiles.Count -gt 512) {
        throw 'The generated incremental update exceeds the 512-file limit.'
    }

    $assetsToUpload = @{}
    foreach ($file in $currentFiles) {
        $file.Entry.url = $file.Url
        if ($changedPaths.Contains($file.Path) -and
            -not $assetsToUpload.ContainsKey($file.Sha256)) {
            $assetPath = Join-Path $temporaryDirectory "update-$($file.Sha256).blob"
            Copy-Item -LiteralPath $file.LocalPath -Destination $assetPath
            $assetsToUpload[$file.Sha256] = $assetPath
        }
    }

    $deltaManifest = [ordered]@{
        baseVersion = $previousTagVersion
        version = $manifest.version
        releaseNotes = $manifest.releaseNotes
        files = @($changedFiles | ForEach-Object { $_.Entry })
        deletedFiles = @($deletedFiles)
    }
    $deltaManifestJson = $deltaManifest | ConvertTo-Json -Depth 5
    $fullManifestJson = $manifest | ConvertTo-Json -Depth 5
    $utf8WithoutBom = New-Object System.Text.UTF8Encoding($false)
    $deltaAssetPath = Join-Path $temporaryDirectory 'updates-latest-delta.json'
    $fullManifestAssetPath = Join-Path $temporaryDirectory 'release-manifest.json'
    New-Item -ItemType Directory -Force -Path (Split-Path -Parent $deltaManifestPath) | Out-Null
    [IO.File]::WriteAllText($deltaAssetPath, $deltaManifestJson, $utf8WithoutBom)
    [IO.File]::WriteAllText($fullManifestAssetPath, $fullManifestJson, $utf8WithoutBom)
    [IO.File]::WriteAllText($deltaManifestPath, $deltaManifestJson, $utf8WithoutBom)
    [IO.File]::WriteAllText($releaseManifestPath, $fullManifestJson, $utf8WithoutBom)
    $installedManifestPath = Join-Path $publishDirectory 'release-manifest.json'
    if (Test-Path -LiteralPath $installedManifestPath -PathType Leaf) {
        [IO.File]::WriteAllText($installedManifestPath, $fullManifestJson, $utf8WithoutBom)
    }
    Write-Output "Changed files in delta: $($changedFiles.Count)"
    Write-Output "Deleted files in delta: $($deletedFiles.Count)"
    Write-Output "New content assets to upload: $($assetsToUpload.Count)"

    $legacyManifestAssetPath = $null
    if ($legacyUpdateManifestPath) {
        $legacyManifestAssetPath = Join-Path $temporaryDirectory 'updates-latest.json'
        Copy-Item -LiteralPath $legacyUpdateManifestPath -Destination $legacyManifestAssetPath -Force
    }

    $existingReleaseOutput = $null
    $previousErrorActionPreference = $ErrorActionPreference
    try {
        $ErrorActionPreference = 'Continue'
        $existingReleaseOutput = & $gitHubCli.Source release view $tag --repo $repository `
            --json isDraft,assets 2>&1
        $existingReleaseExitCode = $LASTEXITCODE
    }
    finally {
        $ErrorActionPreference = $previousErrorActionPreference
    }
    if ($existingReleaseExitCode -eq 0) {
        $existingRelease = ($existingReleaseOutput -join "`n") | ConvertFrom-Json
        if (-not $existingRelease.isDraft) {
            throw "Refusing to modify $tag because it is not a draft."
        }
        if ($existingRelease.assets.Count -gt 0) {
            throw "Draft $tag already has assets. Remove them manually before running this script; the script never deletes GitHub assets."
        }
    }
    else {
        $null = Invoke-GitHubCli -Arguments @(
            'release', 'create', $tag, '--repo', $repository, '--target', $TargetBranch,
            '--title', "ChinaChessAssistant $($manifest.version)",
            '--notes', [string]$manifest.releaseNotes, '--draft')
    }

    $assetPaths = @($assetsToUpload.Values | Sort-Object)
    for ($offset = 0; $offset -lt $assetPaths.Count; $offset += 20) {
        $count = [Math]::Min(20, $assetPaths.Count - $offset)
        $batch = @($assetPaths[$offset..($offset + $count - 1)])
        $null = Invoke-GitHubCli -Arguments (@(
            'release', 'upload', $tag, '--repo', $repository) + $batch)
    }

    if ($PublishInstaller) {
        $null = Invoke-GitHubCli -Arguments @(
            'release', 'upload', $tag, '--repo', $repository,
            $installerPath, $installerManifestPath)
    }
    $manifestAssets = @($deltaAssetPath, $fullManifestAssetPath)
    if ($legacyManifestAssetPath) {
        $manifestAssets += $legacyManifestAssetPath
    }
    $null = Invoke-GitHubCli -Arguments (@(
        'release', 'upload', $tag, '--repo', $repository) + $manifestAssets)
    $null = Invoke-GitHubCli -Arguments @(
        'release', 'edit', $tag, '--repo', $repository, '--draft=false')

    Write-Output "Published GitHub release $tag with $($changedFiles.Count) changed files."
    if ($PublishInstaller) {
        Write-Output "Published full installer: $installerName"
    }
}
finally {
    if (Test-Path -LiteralPath $temporaryDirectory) {
        Remove-Item -LiteralPath $temporaryDirectory -Recurse -Force
    }
}

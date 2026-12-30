# Local release publishing

GitHub Actions is kept as a manually triggered, read-only package validation workflow. Release packages are built and uploaded from the developer workstation.

1. Install and authenticate the GitHub CLI with permission to publish releases:

   ```powershell
   gh auth login
   ```

2. Run the regression tests:

   ```powershell
   dotnet run --project .\Tests\ChinaChessAssistant.Tests.csproj --configuration Release
   ```

3. For the one-time framework-dependent migration release, ensure the Microsoft-signed .NET 8 Desktop Runtime installer is available at `net8\windowsdesktop-runtime-8.0.34-win-x64.exe`, then build the full installer and release baseline:

   ```powershell
   .\release\Build-Release.ps1 -Version 1.0.55 -ReleaseNotes "Release notes" -BuildBootstrapInstaller
   ```

   The installer checks for the system-wide .NET 8 Desktop Runtime before installing the application. If it is absent, the installer prompts and runs the bundled Microsoft installer first. The runtime installer is not part of the application file manifest or future deltas.

   The updater helper is installed with the full package but intentionally omitted from deltas because it is executing while applying an update; helper changes require another full installer.

4. Generate the delta locally from `release-manifest.previous.json` (rotated from the prior local build), upload only its changed content blobs, and publish:

   ```powershell
   .\release\Publish-Release.ps1 -PublishBootstrapInstaller -TargetBranch main
   ```

   The publisher does not download or compare old GitHub files. It uses the local previous manifest to calculate changes, writes the current full inventory to `release-manifest.json` for the next release, and writes the client delta to `updates\latest.json` (published as `updates-latest-delta.json`). It also carries forward a locally preserved legacy full manifest as `updates-latest.json` so old clients do not mistake a delta for a full inventory. Keep the prior local release artifacts when building the next version. The publisher never deletes GitHub assets; if a draft already has assets, remove them manually before rerunning.

   For the first GitHub Release, when no published baseline exists yet, the publisher uses `release-manifest.previous.json` as its local delta baseline. Later releases require that local manifest to match the latest published version.

Existing self-contained installations must run the full 1.0.55 installer once to switch to the shared runtime. Later releases use the same build/publish steps without `-BuildBootstrapInstaller` or `-PublishBootstrapInstaller`; the client downloads only files explicitly listed in the delta, plus applies its explicit `deletedFiles` list. A delta whose `baseVersion` does not match the installed version is rejected rather than scanning the installation or guessing.

The 1.0.55 full installer requires Inno Setup 6/7. The GitHub Actions workflow is validation-only and downloads the runtime installer from Microsoft's versioned `aka.ms` link when validating a bootstrap package.

Security lifecycle note: .NET 8 reached end of support on 2026-11-10. This release follows the requested .NET 8 design; plan a migration to a supported runtime.

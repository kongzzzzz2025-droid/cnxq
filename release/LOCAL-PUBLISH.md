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

3. Build the release assets locally:

   ```powershell
   .\release\Build-Release.ps1 -Version 1.0.54 -ReleaseNotes "Release notes"
   ```

4. Upload the incremental assets and publish the GitHub Release:

   ```powershell
   .\release\Publish-Release.ps1 -TargetBranch main
   ```

For the initial migration or a recovery release that needs a full installer, pass `-BuildBootstrapInstaller` when building and `-PublishBootstrapInstaller` when publishing. Those options require Inno Setup to be installed locally.

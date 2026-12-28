# Releasing Week Calendar Tray

This project publishes a self-contained `win-x64` setup wizard. Version 1.5.0 has GitHub-signed build provenance and lacks a Windows publisher signature. The standard workflow for subsequent tagged releases requires all shipped executables to be Authenticode-signed with RSA and RFC 3161 timestamped using Azure Artifact Signing. The repository workflow creates a GitHub release from a semantic version tag, but maintainers remain responsible for reviewing and creating the tag.

## 0. Configure Production Signing Once

Smart App Control may block unknown or unsigned executables, DLLs, installers, and scripts. A GitHub account alone cannot establish publisher trust: set up a publicly trusted code-signing identity first. The workflow uses Azure Artifact Signing so no code-signing private key is stored in GitHub.

1. Create and identity-validate an Azure Artifact Signing account and an RSA public-trust certificate profile. The account endpoint must match the account's Azure region.
2. Create a Microsoft Entra application/service principal, grant it the `Artifact Signing Certificate Profile Signer` role for that certificate profile, and add a federated credential restricted to this repository's `release-signing` GitHub environment.
3. In GitHub, create an environment named `release-signing`. Require an approval reviewer if appropriate. Add these environment secrets:
   * `AZURE_CLIENT_ID`
   * `AZURE_TENANT_ID`
   * `AZURE_SUBSCRIPTION_ID`
   * `AZURE_ARTIFACT_SIGNING_ENDPOINT` (for example, `https://<region>.codesigning.azure.net/`)
   * `AZURE_ARTIFACT_SIGNING_ACCOUNT_NAME`
   * `AZURE_ARTIFACT_SIGNING_CERTIFICATE_PROFILE_NAME`
4. Tag releases only after this configuration succeeds. The workflow fails closed if it cannot sign or validate the app, uninstaller and setup wizard. Only the verified installer is published.

For a manual release using a certificate from a CA in the Microsoft Trusted Root Program, use the local publishing option below. Do not commit a `.pfx`, certificate password, or Azure credential.

## 1. Prepare The Version

1. Decide the release version. The current source version is `1.5.0`.
2. Set `Version` and `FileVersion` in `src\WeekCalendarTray\WeekCalendarTray.csproj`.
3. Move the relevant `CHANGELOG.md` section from release-candidate wording to a dated release only after final verification.
4. Confirm the README and project context match the integrated behavior. Keep the stable release asset name `WeekCalendarTray-Setup-win-x64.exe` for in-app updates. Mark prereleases as prereleases on GitHub so the stable update check only receives final versions.

The tag, project metadata, and changelog must agree. The publish script does not override version metadata.

## 2. Verify Locally

Use PowerShell 7 in a local Windows checkout.

```powershell
dotnet restore .\WeekCalendarTray.sln
dotnet build .\WeekCalendarTray.sln -c Release --no-restore
dotnet run --project .\tests\WeekCalendarTray.SmokeTests\WeekCalendarTray.SmokeTests.csproj -c Release --no-build
dotnet run --project .\tests\WeekCalendarTray.UiTests\WeekCalendarTray.UiTests.csproj -c Release --no-build -- --artifacts=artifacts/ui
$compiler = .\scripts\Get-SetupCompiler.ps1
.\scripts\Publish-Release.ps1 -CompilerPath $compiler
.\scripts\Test-Installer.ps1 -CompilerPath $compiler -AppSource .\dist\WeekCalendarTray\WeekCalendarTray.exe
dotnet run --project tests\WeekCalendarTray.SmokeTests -c Release --no-build -- --installer=dist\WeekCalendarTray-Setup-win-x64.exe
```

Record the actual results. Do not carry forward success claims from an older build.

For manual signing, put [Windows SDK SignTool](https://learn.microsoft.com/en-us/windows/win32/seccrypto/signtool) on `PATH` and install an RSA code-signing certificate with its private key in the current-user or local-machine `My` certificate store. Run the following command using its thumbprint.

    .\scripts\Publish-Release.ps1 -Runtime win-x64 -SigningCertificateThumbprint <40-hex-character-thumbprint>

The build uses [Inno Setup](https://jrsoftware.org/inno-setup/downloads) 6.7.4 in portable mode. You can supply an installed compiler with `-CompilerPath`. Review the compiler licensing terms for your use. To update the compiler, verify the release checksum and change the pinned URL and digest together. Never commit the compiler binaries.

[External uninstaller signing](https://jrsoftware.org/inno-setup/documentation/topic_setup_signeduninstaller.htm) takes two passes. The first stops after writing a uniquely named uninstaller. The build gives the file an `.exe` extension for signing, verifies both signatures and timestamps, restores the original filename, and runs the compiler again. Sign and verify the resulting setup executable before publishing. The default timestamp server is Microsoft Artifact Signing.

## 3. Install And Exercise

The isolated test builds a separate wizard identity. It checks a custom folder with spaces, installation, upgrades with Windows startup on and off, shortcut and registry cleanup, and preservation of unrelated files. The smoke test above also sends the real installer through a simulated GitHub download. No live release is required.

For interactive verification, exit the tray app, open `dist\WeekCalendarTray-Setup-win-x64.exe`, choose a local destination, review startup and finish Setup. Confirm the app runs from the selected directory, by default `%LOCALAPPDATA%\WeekCalendarTray\App\WeekCalendarTray.exe`, only one tray instance remains, the existing startup preference is preserved, and existing user data is unchanged. Exercise popup navigation, the clean Settings layout, default `System` plus explicit `Light`/`Dark` modes, live appearance preview, `Save` persistence, unsaved `Close` reversion, local event add/delete, an iCal sync failure and success, prayer panel behavior, first-show/reopen glass, surface opacity, Windows accent in every theme mode, tooltip dismissal, singleton details, long detail content, fallback behavior, and unchanged source-colored day segments.

Record untested criteria explicitly. In particular, do not mark display sleep/resume or Remote Desktop behavior as passed unless those transitions were actually exercised.

Review `%LOCALAPPDATA%\WeekCalendarTray\Logs` for sanitized diagnostic entries and Windows Event Viewer for native failures. Never attach private calendar URLs or event payloads to a public release issue. Historical native crash events do not prove the new build is fixed.

## 4. Create The Release Tag

Tagged CI checks the project version, runs the Windows tests, and passes the tested app to the protected signing job. The signing job compiles setup from that same tag. It signs and validates all three executables and uploads the finished installer. The release job uses the repository token to publish it. The workflow marks new prerelease tags as prereleases. Branch and pull request builds provide an unsigned test artifact only.

Tag creation and pushing are deliberate maintainer actions and are not performed by the release script.

## 5. After Release

- Download the release asset from GitHub and verify its name and contents.
- Check that the release title and generated notes do not expose private information.
- Install the downloaded asset on a clean or representative Windows user profile.
- Open a new `Unreleased` changelog section for subsequent work.

Never add or commit private signing material. If publisher identity or signing configuration changes, expect SmartScreen reputation to rebuild; keep the same verified publisher identity whenever possible.

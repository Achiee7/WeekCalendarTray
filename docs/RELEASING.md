# Releasing Week Calendar Tray

For 1.6.0 and later, first complete [provider registration and the live release checks](CALENDAR-SYNC.md). The tag job requires the repository secret `CALENDAR_OAUTH_CONFIG` and variable `CALENDAR_CLIENTS_VERIFIED=true`. These are one-time provider settings. Clear the variable whenever registrations change. Ordinary branch builds and pull requests receive no client configuration.

Push a matching version tag to build, test, attest and publish the Windows installer. GitHub Actions uses its built-in token and an OpenID Connect identity. Build attestation runs automatically without an Azure signing service. The [signed build attestation](https://docs.github.com/en/actions/concepts/security/artifact-attestations) identifies the workflow and source commit that produced the installer.

The installer lacks a Windows publisher signature. Each release includes the verification link, SHA-256 digest and a notice about Windows security warnings.

## 1. Prepare The Version

1. Choose a release version. Use three numeric components and an optional prerelease suffix such as `-rc.1`.
2. Set `Version` to the release version without the `v` prefix and `FileVersion` to the three numeric components followed by `.0` in `src\WeekCalendarTray\WeekCalendarTray.csproj`.
3. Move the relevant `CHANGELOG.md` section from release-candidate wording to a dated release only after final verification.
4. Confirm the README and project context match the integrated behavior. Keep the stable release asset name `WeekCalendarTray-Setup-win-x64.exe` for in-app updates. The workflow marks prereleases automatically.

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

For optional Windows Authenticode signing of a separate local build, put [Windows SDK SignTool](https://learn.microsoft.com/en-us/windows/win32/seccrypto/signtool) on `PATH` and install an RSA code-signing certificate with its private key in the current-user or local-machine `My` certificate store. Run the following command using its thumbprint.

    .\scripts\Publish-Release.ps1 -Runtime win-x64 -SigningCertificateThumbprint <40-hex-character-thumbprint>

The build uses [Inno Setup](https://jrsoftware.org/inno-setup/downloads) 6.7.4 in portable mode. You can supply an installed compiler with `-CompilerPath`. Review the compiler licensing terms for your use. To update the compiler, verify the release checksum and change the pinned URL and digest together. Never commit the compiler binaries.

[External uninstaller signing](https://jrsoftware.org/inno-setup/documentation/topic_setup_signeduninstaller.htm) takes two passes. The first stops after writing a uniquely named uninstaller. The build gives the file an `.exe` extension for signing, verifies both signatures and timestamps, restores the original filename, and runs the compiler again. Sign and verify the resulting setup executable before publishing. The default timestamp server is Microsoft Artifact Signing.

## 3. Install And Exercise

The isolated test builds a separate wizard identity. It checks a custom folder with spaces, installation, upgrades with Windows startup on and off, shortcut and registry cleanup, and preservation of unrelated files. The smoke test above also sends the real installer through a simulated GitHub download. No live release is required.

For interactive verification, exit the tray app, open `dist\WeekCalendarTray-Setup-win-x64.exe`, choose a local destination, review startup and finish Setup. Confirm the app runs from the selected directory, by default `%LOCALAPPDATA%\WeekCalendarTray\App\WeekCalendarTray.exe`, only one tray instance remains, the existing startup preference is preserved, and existing user data is unchanged. Exercise popup navigation, the clean Settings layout, default `System` plus explicit `Light`/`Dark` modes, live appearance preview, `Save` persistence, unsaved `Close` reversion, local event add/delete, an iCal sync failure and success, prayer panel behavior, first-show/reopen glass, surface opacity, Windows accent in every theme mode, tooltip dismissal, singleton details, long detail content, fallback behavior, and unchanged source-colored day segments.

Record untested criteria explicitly. In particular, do not mark display sleep/resume or Remote Desktop behavior as passed unless those transitions were actually exercised.

Review `%LOCALAPPDATA%\WeekCalendarTray\Logs` for sanitized diagnostic entries and Windows Event Viewer for native failures. Never attach private calendar URLs or event payloads to a public release issue. Historical native crash events do not prove the new build is fixed.

## 4. Create The Release Tag

Push the reviewed commit and then its tag. For example, for version `1.6.0` run the following from the intended commit.

```powershell
git tag -a v1.6.0 -m "Week Calendar Tray 1.6.0"
git push origin refs/tags/v1.6.0
```

The [workflow](https://github.com/Achiee7/WeekCalendarTray/actions/workflows/build-release.yml) checks the project and installer versions, tests the wizard, and attests the exact setup EXE from that run. Before publication it verifies the digest, signing workflow, source commit and tag. Newer stable versions become Latest. Older maintenance releases and prereleases do not replace the current stable release. Branch pushes, pull requests and manual workflow runs only build and test.

If the workflow fails, inspect the failed job and check Releases for an incomplete draft. Confirm the draft and assets belong to that failed run before removing the draft and retrying. Do not replace a published installer or move a published tag. Use a new version for corrections.

## 5. After Release

- Download the installer and run `gh attestation verify WeekCalendarTray-Setup-win-x64.exe --repo Achiee7/WeekCalendarTray`.
- Check that the latest stable release is the one intended for the in-app updater.
- Check that the release title and generated notes do not expose private information.
- Install the downloaded asset on a clean or representative Windows user profile.
- Open a new `Unreleased` changelog section for subsequent work.

Never add or commit private signing material. If publisher identity or signing configuration changes, expect SmartScreen reputation to rebuild; keep the same verified publisher identity whenever possible.

# Week Calendar Tray

Week Calendar Tray is a lightweight Windows tray calendar with ISO week numbers, local events, read-only iCal/ICS subscriptions, and optional locally calculated prayer times. It runs beside the Windows clock and opens its own popup; it does not replace the built-in Windows calendar flyout.

This development branch targets **1.6.0**. Both providers passed personal-account testing. Public Google OAuth access is still pending. The published 1.5.0 installer supports local and iCal events. Published Windows packages are on [GitHub Releases](https://github.com/Achiee7/WeekCalendarTray/releases). Install locally so Windows can load the application even if a network share disconnects.

The [Microsoft Store edition](docs/MICROSOFT-STORE.md) is in development from this same source. It has a separate local profile, uses Store updates and keeps the tray button. It has not been submitted for certification.

## Connected calendars in 1.6.0

A configured build offers **Connect Google Calendar** and **Connect Microsoft Outlook** under Settings → Calendars. Choose an account in your browser and check the calendars you want to synchronize. Color and default calendar choices save immediately. Until you choose a default, new events stay on this PC. An unconfigured development build disables the affected connection buttons.

Open an event and select **Manage** to edit it or respond to an invitation. Select **Entire series** before editing to fetch a recurring master. Review pending changes in Settings. If delivery is uncertain, check the provider before discarding the local change. Discarding cannot reverse a request the provider already accepted.

See [calendar behavior and release checks](docs/CALENDAR-SYNC.md) and [privacy](docs/PRIVACY.md).

## Features

- Shows the current day and ISO week number in the tray, with date, week, and time in the tooltip.
- Opens a Monday-first calendar with month, year, and decade navigation.
- Switches between a Month grid and a Monday-first Week timeline using the main header controls. Timelines show all 24 hours, source-colored event blocks, a separate all-day row, overlapping appointments in separate columns, and a live current-time line on today.
- Expands a shared side pane for the selected day. Settings offers a List or Timeline day layout; selecting an event opens its details in that same pane, with a back action to return to the day.
- Adds a Prayer tab to the side pane only when prayer times are enabled. The expand arrow remains available when prayer times are off.
- Resizes by dragging the popup top or left edge and remembers the size across restarts.
- Creates and deletes events stored only on this PC.
- Reads one or more Google Calendar, Outlook, Microsoft 365, or other calendars through private iCal/ICS links. Synced events remain read-only.
- Displays event details when supplied by a feed, including description, organizer, location, and source link.
- Uses source-colored agenda accents and segmented day indicators so days containing multiple calendars remain distinguishable.
- Follows the Windows light/dark app theme and offers an optional Windows-native glass/acrylic backdrop with a solid-color fallback.
- Optionally displays locally calculated prayer times, a next-prayer countdown, and tray notifications.
- Starts as a single tray instance and records rotating metadata-only diagnostic logs.

## Appearance and performance

Settings offers System, Light and Dark themes. Windows supplies the accent color. The glass tint slider adjusts the surface from 20% to 95% while text, icons and calendar colors stay fully visible. Changes preview immediately. Save keeps them and Close restores the previous appearance.

On supported Windows 11 desktops, the popup restores the native acrylic backdrop when it opens and after Windows changes display or composition state. With Transparency effects off, high contrast on or acrylic unavailable, the window uses a solid surface.

The calendar indexes the six visible weeks in one pass. Selecting a different day in the same month reuses the index. The hidden popup stops its clock and defers event updates until reopened. A one-second countdown runs only in the open Prayer pane.

## Requirements

- Windows 10 or Windows 11 on x64 hardware.
- No .NET installation is needed for the packaged self-contained build.
- The .NET 8 SDK is required only when building from source.
- Internet access is required for iCal synchronization, typed-location geocoding and manual update checks.

## Install

Each release since 1.5.0 includes a [GitHub-signed build attestation](https://github.com/Achiee7/WeekCalendarTray/attestations) for the installer. To verify a download with GitHub CLI, run `gh attestation verify WeekCalendarTray-Setup-win-x64.exe --repo Achiee7/WeekCalendarTray` in its folder.

The automated installer has no Windows Authenticode signature. Windows may show **Unknown publisher**, SmartScreen may warn about the download, and Smart App Control may block installation. Keep your security settings enabled.

1. Download **WeekCalendarTray-Setup-win-x64.exe** from [GitHub Releases](https://github.com/Achiee7/WeekCalendarTray/releases). If the calendar is running, choose **Exit** from its tray menu.
2. Open the installer and choose a writable local folder. The default is `%LOCALAPPDATA%\WeekCalendarTray\App`. Setup installs for the current Windows user without an administrator prompt.
3. Review **Start when I sign in**, select **Install** and leave **Open Week Calendar Tray** checked to start the app. You can reopen it from the Start menu.

Windows may place the tray icon in the overflow area. You can keep it visible in Windows taskbar settings. To move an existing wizard installation, uninstall it first, then choose the new folder in Setup. Your calendar data stays in your Windows profile.

## Check for updates

In Settings, select **Check for updates**. This sends the app version and no calendar data to [GitHub's latest release endpoint](https://docs.github.com/en/rest/releases/releases#get-the-latest-release). There is no background update polling. The source build can be newer than the latest published release.

When an update is available, choose a new file name on a local NTFS drive. The app verifies the installer's size and SHA-256 digest against GitHub and preserves the Windows internet zone mark. Closing Settings cancels the download. Exit the calendar from its tray menu and open the saved installer to finish the update. Setup remembers the previous installation folder and reads your current startup preference.

## Use Calendars

Open `Settings...`, add a friendly calendar name, and paste a private iCal/ICS URL. Google calls this the `Secret address in iCal format`. For an Outlook-published calendar, use the `ICS` link rather than the `HTML` link.

Private calendar URLs act like access keys. Do not include them in screenshots, logs, bug reports, source control, or public issues.

iCal subscriptions are read-only. Edit them at their source. Week Calendar Tray can separately create, edit and delete local events stored in `%APPDATA%\WeekCalendarTray\local-events.json`.

## Prayer Times

Enable prayer times in `Settings...` and type a city or address. Expand the side pane and select its Prayer tab to see the timetable and countdown; Day returns to the selected date's agenda. Geocoding occurs only when you click `Find`, or when you click `Save` after changing the typed location. The app sends the typed query to OpenStreetMap Nominatim and stores the returned coordinates. It does not use GPS.

Prayer times are then calculated locally from the saved coordinates by a custom astronomical/seasonal approximation intended to stay near the published Koran.nl-style timetable behavior in the Netherlands. The app does **not** extract live times from Koran.nl. Results can differ from a mosque timetable, and the calculation currently uses the local timezone configured on the PC rather than deriving a timezone from the saved coordinates.

## Data And Diagnostics

The app stores per-user data in these locations:

- `%APPDATA%\WeekCalendarTray`: settings, private iCal links, synced-event cache, and local events.
- `%LOCALAPPDATA%\WeekCalendarTray\App` is the default location for installed application files.
- `%LOCALAPPDATA%\WeekCalendarTray\Logs`: rotating metadata-only diagnostic logs.

Settings and local data are written through backup-aware persistence. Invalid data is retained as `.corrupt-*` evidence where possible instead of being silently overwritten. Diagnostics omit calendar URLs, event contents, coordinates, and other private payloads by design. Native process failures may appear only in Windows Event Viewer.

Normal updates replace installed application files while preserving settings, read-only iCal subscriptions, local events, caches, logs, and the existing startup preference. Synced iCal/ICS calendars remain read-only by default; local events remain a separate on-device feature.

See [Troubleshooting](docs/TROUBLESHOOTING.md) for crash and support guidance.

## Build From Source

From the repository root on Windows:

```powershell
dotnet restore .\WeekCalendarTray.sln
dotnet build .\WeekCalendarTray.sln -c Release --no-restore
dotnet run --project .\tests\WeekCalendarTray.SmokeTests\WeekCalendarTray.SmokeTests.csproj -c Release --no-build
dotnet run --project .\tests\WeekCalendarTray.UiTests\WeekCalendarTray.UiTests.csproj -c Release --no-build -- --artifacts=artifacts/ui
dotnet run --project .\src\WeekCalendarTray\WeekCalendarTray.csproj -c Release --no-build
```

The tests are console executables. To check GitHub and test any newer installer in a temporary directory, append `-- --check-github` to the core smoke command. To test composited pixels on an interactive desktop, append `--native-first-open --native-visual` after the UI artifacts argument. If Windows denies foreground access to the first-open test, add `--interactive-focus` and click the test popup when prompted. These checks are optional.

Create a staged self-contained release package with:

```powershell
.\scripts\Publish-Release.ps1
```

The script builds `dist\WeekCalendarTray-Setup-win-x64.exe`. It obtains a checksum-pinned [portable Inno Setup compiler](https://jrsoftware.org/inno-setup/downloads) in its temporary staging directory. To use your own compiler, pass `-CompilerPath` with the path to `ISCC.exe`. See [Contributing](CONTRIBUTING.md) and [Releasing](docs/RELEASING.md) for test and signing instructions.

## Uninstall

Exit the calendar from its tray menu. In **Windows Settings → Apps**, find **Week Calendar Tray** and choose **Uninstall**. Settings, local events, caches and logs stay in your profile.

## Limitations

- The app does not replace the Windows clock or calendar flyout.
- iCal/ICS synchronization is read-only and refreshes a rolling window rather than using incremental sync tokens.
- Calendar providers may revoke links or disable calendar publishing.
- Prayer times are a local approximation, not a live timetable service.
- Prayer calculations use the PC timezone, so coordinates in another timezone can produce incorrect local times.
- Windows-native glass is platform-specific and does not reproduce Apple Liquid Glass refraction exactly.
- Physical sleep/resume, Remote Desktop and mixed-DPI transitions require testing on the target system.
- Release packages target `win-x64`. The app checks the GitHub download URL, size and SHA-256 digest. The release workflow verifies the signed build attestation before publishing. Local builds and test artifacts do not have this verification.
- Native crash reports observed while running from a network share cannot be declared fixed without longer local-install observation.

## License

This repository currently has no license file or license grant.

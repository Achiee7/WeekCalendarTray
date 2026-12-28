# Changelog

All notable changes to Week Calendar Tray are documented here. The format follows Keep a Changelog, and releases use semantic versioning.

## [Unreleased]

### Added in the 1.6.0 development branch

- Google and Microsoft desktop sign-in, opt-in calendars, default destination, calendar colors and a duplicate iCal warning.
- Calendar editing, date ranges, numbered recurring events, guest confirmation, responses and online meeting requests on supported calendars.
- Windows-encrypted event cache, incremental reads, durable queued changes and conflict review.
- Synthetic provider tests and a previous-version installer test option. The GitHub installer release awaits production Google consent.
- The first Microsoft Store package offers Outlook sync, local events and read-only iCal subscriptions. Google sign-in is reserved for a later Store update.

### Changed

- Version tags now automatically generate and verify GitHub build attestations for the Windows installer before publication. Prereleases remain outside the stable update feed.

## [1.5.0] - 2026-12-28

This installer has a [GitHub-signed build attestation](https://github.com/Achiee7/WeekCalendarTray/attestations/87730364). It has no Windows Authenticode signature. Windows may show **Unknown publisher**, SmartScreen may warn about the download, and Smart App Control may block installation. Keep your security settings enabled.

### Added

- Settings shows the installed version and offers an on-demand GitHub update check with a verified Windows installer download.
- Added a per-user Windows wizard with a local folder picker, startup choice, Start menu shortcut, upgrades and removal from Windows Settings.

### Fixed

- Restore acrylic after composition, session, DPI and display changes. Respect Windows Transparency effects and clean up native hooks on close.
- Keep diagnostics independent of stack-trace loading and avoid finalizer-thread file access. Cancel active sync safely on exit.
- Preserve local events and popup size when saves overlap. Hide disabled calendars immediately and retain cached entries when a feed fails.
- Handle daylight-saving changes, date-only events, timed midnight appointments and navigation near the supported year limits.
- Correct the native visual tests for secondary displays and the unified side pane.

### Changed

- Reuse the month grid, index appointments once per visible month, limit recurrence expansion, and avoid cache rewrites for unchanged data.
- Keep feed parsing off the UI thread, skip hidden popup refreshes and limit theme updates during glass tint changes.

## [1.4.1] - 2026-09-15

### Fixed

- Reset the tooltip layout test to a collapsed, compact calendar so its side-space assertion is valid on smaller CI desktops. The initial 1.4.0 tag did not produce a release package because this check failed.

## [1.4.0] - 2026-09-15

### Added

- Shared expandable side pane with a selected-day list or 24-hour timeline, optional Prayer tab, and inline event details with navigation and local-event deletion.
- Main Month/Week selector, Monday-first week timeline, all-day row, overlap columns, midnight clipping, and a current-time indicator updated while the popup is visible.
- Saved Day view layout preference in Settings. Narrow week views scroll horizontally; wider views distribute available space across seven days.

### Changed

- Avoid unchanged/hidden timeline renders, release hidden visuals, reuse marker elements and templates, cache tray icons and prayer calculations, and stop polling for disabled prayer notifications.
- Clarify the slider as Glass tint and remove opaque minimum tint floors from grouped surfaces and controls. The native Windows acrylic material remains beneath the app's tint.
- Restore the Today button to date navigation, preserving Month or Week instead of entering the merged fork's separate Day mode.
- Keep the side-pane expand arrow available independently of the prayer setting and preserve the merged popup-resizing behavior.

### Verification

- Release solution build and core smoke tests pass. UI checks cover Today navigation, pane transitions, occurrence-day selection, settings persistence, timeline overlaps/overnight clipping, scrolling, resizing, inline detail layout, and native presentation-hook cleanup.
- Reviewed synthetic screenshots for the week and day layouts and long inline details, with the shipped control resources loaded. This update does not newly verify desktop blur, sleep/resume, or other monitor configurations.

## [1.3.0] - 2026-09-12

### Added

- Compact `Month`/`Day` toggle in the popup header. `Day` hides the month grid and shows the selected date's full scrollable agenda, including each event's location.
- Day-aware navigation: in Day view the `<` and `>` buttons step one day at a time, and their tooltips describe the active step size.

### Changed

- Moved `<`, `>`, and `+` into a bottom action strip beside the sync status, freeing the header in both views.
- Dropped the "Agenda for ..." heading. The header already names the selected day, so the heading repeated it on every view; the agenda now follows the divider directly and gains that space.
- The `Day` button becomes `Today` once Day view is active, so a second press jumps to today. This replaces the separate `Today` button.
- Day view drops its separate title row, which only repeated the date already shown in the header. Month view keeps both rows, since its title names the browsed month and is also the zoom-out to Year/Decade.
- The month title acts as a zoom-out from Day view to the month grid, matching the existing month/year/decade behavior.
- The popup is resizable by dragging its top or left edge, or the top-left corner, and the chosen size persists in `sync-settings.json` as `PopupWidth`/`PopupHeight`. It grows up and to the left, away from the taskbar corner it is anchored to. Resizing is handled in WPF rather than by the OS sizing frame, which would add a non-client border around the borderless chrome. Width is stored as the calendar body width, so the prayer toggle and panel still widen the window on top of it. The restored size is clamped to the current display's work area, since settings roam between machines.
- The agenda no longer has a fixed `MaxHeight`; it fills whatever vertical space the window has. Without this, dragging the popup taller only added empty surface below a capped list.

### Fixed

- Guard the popup placement clamp against a window larger than the work area. The bounds inverted, and `Math.Min(Math.Max(...))` then returned the far edge, placing the popup off-screen. Unreachable while the size was fixed; reachable once it is user-controlled.
- Base the prayer-panel reposition on the change in panel chrome rather than the change in total window width, so a user-chosen width no longer slides the popup sideways when the panel toggles. The reposition also clamps against the display the popup is on instead of the primary monitor.
- Run startup UI operations on the dispatcher. The window is built before the dispatcher loop starts, so there was no `DispatcherSynchronizationContext` to capture; continuations after the first `await` resumed on a thread-pool thread and threw `InvalidOperationException` on any UI access. This logged a "Calendar operation" failure on every launch through `LoadPrayerSettingsAsync` and left the same latent race in the cache refresh started from `RefreshCalendar`.

## [1.2.2] - 2026-09-11

### Fixed

- Initialize glass before the tray popup creates its native window and re-create the backdrop once after each opening. The calendar no longer needs prayer-panel or event interaction to refresh its initial solid fallback.
- Extend the opacity slider and persisted/native validation range down to 20%; retain the 95% maximum and 75% default.
- Add a desktop-composited first-open regression test through the real tray-controller path, without resizing or opening child panels. Verified three openings each at 20% and 75%.

The first-open visual regression passed on the accessible Windows desktop. Sleep/resume, other display configurations, and long-term stability still require observation.

## [1.2.1] - 2026-09-10

### Fixed

- Keep the calendar's glass presentation consistent when event details receives focus, without intercepting input activation or stealing focus.
- Remove the native presentation hook when glass is disabled or a window closes.
- Exclude remote conversation attachments from source control.

Build, core smoke tests, and UI tests passed locally, including independently executed presentation-message policy and hook cleanup checks. Native visual coverage now includes the inactive calendar alongside an active owned details window.

Native desktop pixels still require verification on an accessible interactive desktop. Inaccessible captures are reported as skipped, not as successful blur tests.

## [1.2.0] - 2026-09-10

### Added

- Added `System`, `Light`, and `Dark` theme choices, defaulting to `System`; every mode uses the Windows accent color.
- Added adjustable glass surface opacity from 35% through 95%, defaulting to 75%, without fading text or content.
- Added UI regression coverage for repeated native-handle popup recreation, detail-window lifecycle, tooltip behavior, long-content layout, theme forcing and persistence, invalid-theme fallback, and accent contrast.

### Changed

- Redesigned Settings with clearer grouped controls, explicit `Save`/`Close` actions, and custom theme-aware scrollbars.
- Applied the selected theme and Windows accent consistently across application chrome while preserving per-calendar/source event colors.
- Retained live theme/glass/surface-opacity preview: `Save` persists it, while closing without saving restores the previous appearance.
- Coordinated tint/theme treatment across the calendar, prayer panel, Settings, and event details while retaining readable opaque controls and popups where appropriate.

### Fixed

- Applied native backdrop configuration during first show and later popup recreation.
- Reused one modeless event-details window and kept hide/navigation/ownership behavior coherent.
- Constrained, wrapped, repositioned, and promptly dismissed event-preview tooltips.
- Improved event-details layout for long titles, metadata, links, and footer actions.

### Verification

- Release solution build completed with zero warnings and zero errors.
- Core smoke tests passed.
- UI tests passed, including 20 native-handle reopens, singleton details and hide/navigation lifecycle, tooltip geometry/dismissal, long detail/footer layout, `System`/`Light`/`Dark` forcing, settings-store persistence, invalid-value fallback, and accent contrast.
- Dark and light Settings screenshots were reviewed; scrollbars use custom theme styling.

Live appearance preview and Close rollback tests passed, with dropdown and scrolled prayer settings renders reviewed. The native desktop pixel check was skipped because screen capture could not see the synthetic backdrop, so visible blur remains unverified. Sleep/resume, Remote Desktop, scaling/display changes, Windows 10 fallback, and historical native crash resolution remain open.

The material is Windows-native backdrop/tint with fallback behavior; it is not an exact implementation of Apple’s refractive Liquid Glass. Existing read-only iCal behavior, user data, and stable event-source colors remain unchanged by default.

## [1.1.1] - 2026-09-09

### Fixed

- Removed the opaque-looking window tint and duplicated WPF shadow that obscured the native acrylic backdrop.
- Applied rounded corners to the native window surface and suppressed its extra rectangular border.
- Scoped translucency to the window surface so overflow menus remain opaque.
- Added desktop-composited visual regression checks for acrylic rather than relying only on native attribute values.

## [1.1.0] - 2026-09-09

Build, smoke, package, and initial local-install verification completed. Historical intermittent native crashes still require longer observation.

### Added

- Single-instance coordination for the current interactive session.
- Rotating metadata-only application diagnostics under `%LOCALAPPDATA%\WeekCalendarTray\Logs`.
- Local timed and all-day event creation and deletion.
- Optional Windows acrylic backdrop with a themed solid fallback.
- Segmented, source-colored day indicators for dates containing events.
- Windows GitHub Actions build, smoke-test, package-artifact, and version-tag release automation.
- Contributor, release, privacy, and troubleshooting guidance.

### Changed

- Hardened JSON persistence with staged writes, `.bak` recovery, and preservation of invalid data as `.corrupt-*` evidence where possible.
- Guarded user-facing and background operations so expected failures are reported and logged rather than escaping routine async paths.
- Reworked publish and install scripts to stage packages before replacement and validate recursive operation targets.
- Added installer support for preserving the existing Start with Windows preference during upgrades.
- Clarified that synced iCal calendars are read-only while local events can be created and deleted.
- Clarified that prayer times are calculated locally, are not extracted live from Koran.nl, and use the PC's configured timezone.
- Prefer the installed `%LOCALAPPDATA%` copy over executing the application from a network share.

### Fixed

- Persistence failure paths no longer silently overwrite unreadable primary data when recovery evidence can be retained.
- Multiple app launches no longer intentionally create concurrent tray instances in the same session.
- Reopening the popup after closing it with `Alt+F4` now creates a fresh window instead of asking WPF to show the already-closed instance.

## [1.0.0] - 2026-05-26

### Added

- Initial .NET 8 WPF tray calendar with ISO week numbers and month navigation.
- Read-only iCal/ICS synchronization for multiple subscriptions.
- Timed, all-day, and recurring event parsing with details and local caching.
- Windows light/dark theme following, event markers, and hover previews.
- Optional local prayer-time calculation, countdown, and notifications.
- Per-user installer, startup option, and uninstaller.

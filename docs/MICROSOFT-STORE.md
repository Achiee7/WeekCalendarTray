# Week Calendar Tray for Microsoft Store

This is a draft x64 desktop package for Windows 10 build 19041 or newer. Keep the GitHub setup wizard for direct distribution. Only Microsoft Store signs and delivers the Store package after certification. The two editions share calendar code and use separate local profiles.

## Build and validate

Use PowerShell on x64 Windows with the .NET 8 or newer SDK and the Windows SDK with MakeAppx. From the repository root run `./scripts/Build-Store.ps1 -ValidationOnly`. This builds, packs, unpacks and checks a temporary MSIX with a disposable identity and no OAuth configuration. Branch CI also runs the UI tests compiled for the Store.

For a real draft, obtain the three identity values from **Product identity** in Partner Center. Set the environment variable `CalendarOAuthConfig` to an absolute path outside the repository containing the installed application client JSON described in [Calendar sync](CALENDAR-SYNC.md). Desktop client metadata is extractable from a distributed app. Do not include user credentials, server secrets or tokens.

```powershell
$env:CalendarOAuthConfig = Read-Host 'Full path to CalendarOAuth.json'
$params = @{
    IdentityName = Read-Host 'Package/Identity/Name'
    Publisher = Read-Host 'Package/Identity/Publisher including CN='
    PublisherDisplayName = Read-Host 'Package/Properties/PublisherDisplayName'
    OutputDirectory = Read-Host 'New output directory outside this checkout'
}
./scripts/Build-Store.ps1 @params
```

For the first Store release, run `./scripts/Build-Store.ps1 @params -OutlookOnly -StoreVersion 1.6.1` in place of the final command above. The original 1.6.0.0 draft used both providers. Partner Center requires a new version for the replacement. This accepts the usual desktop configuration or a JSON object with just `MicrosoftId`. Only the Microsoft application ID is embedded. Settings offers Outlook sign-in, local events and read-only iCal subscriptions. The GitHub installer release gate is unchanged.

The version defaults to the project version with a zero revision. The optional `-StoreVersion` sets the application and MSIX patch number together. Use a fresh directory for each build. The unsigned MSIX is for Partner Center. Keep it out of GitHub releases. Do not install a test certificate on a user's machine.

## Testing the Google Calendar update

After Google approves branding and calendar scopes, retest public consent. Keep the same Store identity and publisher. Build with both desktop clients using `./scripts/Build-Store.ps1 @params -StoreVersion 1.6.2` or a newer version than the last submission. Update the listing and certification notes to match the package.

On an isolated Windows profile, install the first Store release, create a local event, select an Outlook calendar, save appearance preferences and queue a test edit offline. Install the higher version through the Store without uninstalling. Check the existing data and preferences, resolve the queued change once, then connect a dedicated Google test calendar. Verify opt-in calendar selection, sync and disconnect with both providers.

## Switching editions

Finish pending changes online, disable startup in the old edition, then exit it through its tray menu. Only one edition runs at a time. The Store edition starts with a private Windows package profile. Reconnect providers, re-add subscription links and check calendar selections. Existing GitHub data stays in place. Local-only events and pending writes do not transfer. Keep the old profile until all data is accounted for. Removing the Store package can erase its local data.

## Draft listing and certification notes

**Short description**

Check ISO week numbers, plan your day and manage calendars from the Windows system tray.

**Category** Productivity. **Privacy policy** [Week Calendar Tray privacy](https://achiee7.github.io/WeekCalendarTray/privacy.html).

**Why full trust is needed**

Week Calendar Tray is a WPF desktop application. It runs in the signed-in user's session, uses a Windows notification area icon, opens a desktop popup and supports optional startup at sign-in. It requires no elevation. Users can exit through the tray menu. Calendar accounts and startup are optional.

**Test instructions**

Launch the app from Start. On first run, the calendar opens. After closing the popup, find the calendar icon near the clock or in the hidden icons menu. Left-click to reopen and right-click for Settings and Exit. Create, edit and delete a local event without signing in. Check Store updates from Settings. For optional provider tests use a dedicated test calendar.

## Before submitting

- Confirm public OAuth readiness for each enabled provider, policy links, provider consent and Microsoft account sign-in. Do not supply personal credentials to reviewers.
- Test the signed package on a clean Windows profile, including startup, login, offline changes, restart, sign-out, Store updates and removal. Verify that the GitHub edition's files remain untouched. Run Windows App Certification Kit checks.
- Complete Partner Center pricing, markets, age ratings, declarations, real screenshots and certification notes. Keep the draft unpublished until review is complete.

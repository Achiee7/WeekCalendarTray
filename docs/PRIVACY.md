# Week Calendar Tray privacy notice

This notice describes the 1.6 series of the Windows client and was updated on 28 December 2026. Connected calendars are optional. The first Microsoft Store edition offers Microsoft sign-in only. Google Calendar data access described below applies to builds that offer Google sign-in. Local appointments, iCal subscriptions and prayer times can be used without connecting an account.

## What the app accesses

When you choose a provider, its sign-in page opens in your browser. The app receives an account identifier, account label and authorization tokens. Your password stays with the provider. The app reads your calendar list to let you choose calendars. For selected calendars it accesses appointment details including titles, times, locations, notes, meeting links, organizers, attendees, reminders and responses. Calendar permissions also allow edits. The provider may notify other people when you confirm a meeting change or response.

The desktop app communicates directly with Google Calendar and Microsoft Graph. It uses this information to display calendars, synchronize events and perform the actions you request. There is no calendar relay service, advertising, sale of calendar data or use of calendar data to train models. The app's use and transfer of information received from Google APIs will adhere to the [Google API Services User Data Policy](https://developers.google.com/terms/api-services-user-data-policy), including the Limited Use requirements.

## Data on this PC

Connected-account tokens, calendar metadata, selected events and pending changes are protected with Windows Data Protection for the current Windows user. Software running as that user may be able to access them. Local events, preferences and legacy iCal URLs and caches use separate profile files. Treat private subscription links like passwords. Diagnostics omit event text, URLs, credentials and response bodies.

The calendar contacts the iCal hosts you configure. The direct-download edition checks GitHub for updates. The Store edition opens Microsoft Store for updates. Opening a meeting or web link sends the URL to your browser and the linked service. Choosing Navigate sends the event location to Google Maps. Looking up a prayer location sends the city or address you enter to OpenStreetMap Nominatim. Saving preferences stores the resulting name and coordinates on this PC. Prayer times are calculated locally. These services apply their own privacy policies.

## Control and deletion

Uncheck a calendar to clear its cached events. Resolve pending changes before hiding a calendar or disconnecting. Disconnect removes that account's local credentials and cache without deleting provider events. For full revocation, also remove access in [Google account connections](https://myaccount.google.com/connections) or [Microsoft account permissions](https://account.live.com/consent/Manage). Work accounts may require help from an administrator.

Each edition has a separate profile on this PC. Finish syncing pending changes and save any local events you want to keep before uninstalling. Windows can delete the Store edition’s local events, cached account data and unsent changes when you uninstall it. The direct-download uninstaller preserves its profile. After exiting and uninstalling that edition, you can delete its local and roaming WeekCalendarTray profile folders. Check for other files you want to keep first. Deleting these folders permanently removes that edition’s local events and unsent changes. Provider copies and backups are subject to their own retention policies.

For support, use the contact on the provider consent screen or the [project support page](https://github.com/Achiee7/WeekCalendarTray/issues). Never post email addresses, calendar data, screenshots of appointments, tokens or private URLs in public issues.

# Week Calendar Tray privacy notice

This notice describes the 1.6.0 Windows client and was updated on 28 December 2026. Connected calendars are optional. Local appointments, iCal subscriptions and prayer times can be used without connecting a Google or Microsoft account.

## What the app accesses

When you choose a provider, its sign-in page opens in your browser. The app receives an account identifier, account label and authorization tokens. Your password stays with the provider. The app reads your calendar list to let you choose calendars. For selected calendars it accesses appointment details including titles, times, locations, notes, meeting links, organizers, attendees, reminders and responses. Calendar permissions also allow edits. The provider may notify other people when you confirm a meeting change or response.

The desktop app communicates directly with Google Calendar and Microsoft Graph. It uses this information to display calendars, synchronize events and perform the actions you request. There is no calendar relay service, advertising, sale of calendar data or use of calendar data to train models. The app's use and transfer of information received from Google APIs will adhere to the [Google API Services User Data Policy](https://developers.google.com/terms/api-services-user-data-policy), including the Limited Use requirements.

## Data on this PC

Connected-account tokens, calendar metadata, selected events and pending changes are protected with Windows Data Protection for the current Windows user. Software running as that user may be able to access them. Local events, preferences and legacy iCal URLs and caches use separate profile files. Treat private subscription links like passwords. Diagnostics omit event text, URLs, credentials and response bodies.

The calendar contacts the iCal hosts you configure. Checking for updates contacts GitHub. Opening a meeting or web link sends the URL to your browser and the linked service. Choosing Navigate sends the event location to Google Maps. Looking up a prayer location sends the city or address you enter to OpenStreetMap Nominatim. Saving preferences stores the resulting name and coordinates on this PC. Prayer times are calculated locally. These services apply their own privacy policies.

## Control and deletion

Uncheck a calendar to clear its cached events. Resolve pending changes before hiding a calendar or disconnecting. Disconnect removes that account's local credentials and cache without deleting provider events. For full revocation, also remove access in [Google account connections](https://myaccount.google.com/connections) or [Microsoft account permissions](https://account.live.com/consent/Manage). Work accounts may require help from an administrator.

Uninstalling preserves the profile. To delete remaining data, exit the app and uninstall it first. You can then remove the local and roaming WeekCalendarTray profile folders after checking for any other files you want to keep. This permanently deletes unsent changes and local events. Provider copies and backups are subject to their own retention policies.

For support, use the contact on the provider consent screen or the [project support page](https://github.com/Achiee7/WeekCalendarTray/issues). Never post email addresses, calendar data, screenshots of appointments, tokens or private URLs in public issues.

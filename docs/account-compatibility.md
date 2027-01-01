# Account compatibility with CookieIAS

This comparison uses [Account Switcher with Cookies at 4dd90b5](https://github.com/naczo5/Account-Switcher-with-Cookies/tree/4dd90b5243d020d0613564cb4dd71029647c612d).
Storage compatibility refers to the modern Fabric build. The separate 1.8.9
mod implementations use different storage.

## Identity and migration

The desktop [account store](../LunarCookies/Core/AccountStore.cs) matches
profiles by offline or online status and normalized Minecraft UUID. Two players
can share a display name. Reimporting a renamed online profile with its original
UUID updates the existing entry. A login that returns a different UUID cannot
refresh the selected entry. Profiles overwritten by earlier versions cannot
be reconstructed automatically.

The [profile reader](../LunarCookies/Core/ProfileImport.cs) imports names and
UUIDs from the [modern mod's saved account file](https://github.com/naczo5/Account-Switcher-with-Cookies/blob/4dd90b5243d020d0613564cb4dd71029647c612d/src/_legacy/_shared/ru/vidtu/ias/config/IASStorage.java#L183-L220).
It supports offline records v1, v2 and v4 and Microsoft records v1 and v4.
The reader skips login data and optional skin metadata. Microsoft entries
require interactive sign-in. Builds without a Microsoft application ID keep
these profiles visible and disable switching to them. Existing desktop
accounts take precedence.
Imports are one-way and leave the mod file intact. See the
[profile list formats](../README.md#import-profiles).

The desktop store remains plaintext JSON. Keep both stores private.

## Feature comparison

| Area | Lunar Cookies | CookieIAS |
| --- | --- | --- |
| Sign-in | System browser when the build includes a Microsoft application ID | Microsoft login with optional credential protection |
| Individual inputs | Localts (`M.C`, `M.`, `0.` refresh tokens and wrappers), Netscape cookies including HttpOnly rows, cookie headers, Minecraft access tokens and `mcToken` JSON | Same broad categories with different wrapper support |
| Multiple accounts | Profile lists, multiple files, folder import and paste with review | Multi-file and folder import, including additional credential formats |
| Offline profiles | Standard offline UUID, 3–16 letters, digits or underscores | Same UUID convention with a manual override for nonstandard names |
| Account list | Search, multi-selection and confirmed bulk deletion | Search, multi-selection and bulk deletion |
| Profile settings | Skins, renaming and selected-account name-change eligibility | Skins, renaming and bulk name-change checks |
| Game navigation | Saved servers, status pings, direct connect and launch-account restore | In-game singleplayer and multiplayer shortcuts and a configurable key binding |
| Other integrations | Microsoft sign-in, CookieIAS profile import, optional Lunar account manager, Localts Store API and RaveAlts API | Localts Store and RaveAlts account providers, plus server-specific account checks |
| Localts Store | Balance, products with discounts, purchase with confirmation, paginated order sync, packaged-account import, order details and replacement requests with proof files | Balance, products, buying alts in-game, order sync and import |
| RaveAlts | Keyless live stock, key credits, purchases 1–10 with auto-refunds, validating-order polling, history, 24h cached account data with redaction, account import/copy | Same API features in-game |

## Verification

Synthetic tests cover matching, duplicate imports, offline UUIDs, selection
and a binary fixture written with Java's data streams. A live Microsoft login
requires a registered application, an account and browser access.

The [desktop helper](../JavaHelper/SessionSwitcher.java) replaces Minecraft's
session or user object. The [modern mod](https://github.com/naczo5/Account-Switcher-with-Cookies/blob/4dd90b5243d020d0613564cb4dd71029647c612d/src/main/java/ru/vidtu/ias/IASMinecraft.java#L523-L550)
also updates cached profile data and related game services. A skin, profile
display or signed chat could still reflect the previous account after a desktop
switch. This risk remains unverified in-game.


> [!NOTE]
> Since Lunar Client finally added support for custom mods on 1.8.9, this project might be getting less updates.
> If you used this app just for this client and version, you might want to consider switching to https://github.com/naczo5/Account-Switcher-with-Cookies.
> Feel free to fork this repo and update it for your client and usecase otherwise.


# Lunar Cookie Account Switcher

![Release](https://img.shields.io/github/v/release/naczo5/lunar-cookies?style=flat-square&label=release)
![Downloads](https://img.shields.io/github/downloads/naczo5/lunar-cookies/total?style=flat-square&label=downloads)
![License](https://img.shields.io/github/license/naczo5/lunar-cookies?style=flat-square&label=license)

English | [简体中文](README.zh-CN.md)

A portable WinUI 3 account switcher for Minecraft Java. Add offline
profiles, import profile lists or sign in with Microsoft when available. Existing single-account
imports support Localts, Netscape cookies, cookie headers and Minecraft access tokens.

## Showcase

[![Lunar Cookies account selection screen](docs/showcase.png)](https://youtu.be/t8smWCKkc6M)

Watch the [Lunar Cookies showcase video](https://youtu.be/t8smWCKkc6M).

## Client compatibility

The injected helper resolves the Minecraft singleton and session/user object by
validated runtime structure, with known names used only as fast paths.

- Minecraft 1.8.9 supports Forge, Lunar Client and OneClient (Ornithe with
  Calamus Gen 2 mappings).
- Minecraft 1.21.x uses Fabric/intermediary mappings, including OneClient and
  Lunar + Fabric.
- Minecraft 26.1 through 26.4.1 uses the official five-argument `User`
  constructor on vanilla and Fabric, including OneClient and Lunar + Fabric.

With [OneClient](https://github.com/Polyfrost/OneLauncher), launch the game
and wait for the main menu or PolyPlus lobby. Keep only one Minecraft instance
open. Switching and restoring affect the running game. The launcher account
stays unchanged. Cosmetics and account manager integration are Lunar-only.

See the [Account Switcher mod comparison](docs/account-compatibility.md) for
supported inputs, storage differences and known limitations.

The helper checks the session layout before writing. When PolyPlus renders a
temporary world in the lobby, the helper rechecks the player and world on the
game thread between frames. A real world or a failed check blocks switching.

## Interface

- **Accounts** searches saved profiles by name, UUID or source. Ctrl-click or
  Shift-click to select multiple cards. **Select all** selects only the current
  results. **Delete** asks for confirmation. Switching and profile editing
  require a single selection. Only one running game can be connected.
- **Account Settings** provides an in-app skin changer and nickname editor for
  the selected account. Uploads custom PNG skins (Classic or Slim model) or
  resets skins back to default, and updates in-game names via official Mojang
  APIs (or local rename with offline UUID recalculation for cracked accounts).
- **Servers** lists saved Minecraft servers and a direct-connect field. Join
  uses Minecraft's own connection screen. Saved servers can be pinged for
  latency, player counts, and MOTD.
- **Providers** is a unified account-provider hub for **Localts Store** and
  **RaveAlts** (with more providers reserved for later). It supports
  provider API keys, balance/credits, live stock, purchases, order sync,
  delivered-account import, copy-to-clipboard, history, account data lookup
  and Localts replacement requests.
- Account files can be dragged onto any part of the window. Multiple dropped
  files are authenticated sequentially with spacing between requests.
- Transient Microsoft/Xbox/Minecraft failures are retried with backoff and
  `Retry-After` support. Batch results identify each failed filename and safe
  HTTP status without logging cookies, tokens, or response bodies.
- **Injection** contains bridge connection controls, current Minecraft session
  details, process detection, and the diagnostic log.
- **Settings** controls minimize-to-tray behavior, an optional setting to
  auto-unlock cosmetics on injection or switch (off by default), whether the
  switcher exits automatically after the detected Minecraft process closes, and
  an optional attempt to populate Lunar Client's local account manager (off by default).
- Switching accounts automatically injects or reconnects the bridge when
  needed. Switching and restoration are blocked while Minecraft is in a world or
  connected to a server.
- The interface follows the Windows light or dark theme and keeps the selected
  account and bridge state synchronized between tabs.

## Build

Prerequisites:

- .NET 8 SDK
- Internet access for the first restore of Windows App SDK and MSAL.NET
- MinGW-w64 `g++` for `switcher.dll`
- JDK 8+ (`javac`) for the injected session helper

Build the native bridge and publish the unpackaged, self-contained x64 WinUI 3
application:

```bat
build_dll.bat
build_exe.bat
```

The portable output is written to `publish\`. Distribute
`LunarCookies.exe` and `switcher.dll` together. The WinUI and .NET runtime
dependencies are bundled into the executable and extracted automatically at
startup, so the Windows App SDK runtime does not need to be installed
separately.

For a Debug build:

```bat
build_dll.bat
dotnet run --project LunarCookies -c Debug
```

Run the parser smoke checks with:

```bat
LunarCookies\bin\Debug\net8.0-windows10.0.19041.0\win-x64\LunarCookies.exe --smoke-parser
```

Run the synthetic parser regression suite with:

```bat
dotnet run --project LunarCookies.Tests -c Release
```

## Usage

1. Launch a supported Minecraft client and remain on the main menu.
2. Run `LunarCookies.exe`.
3. On **Accounts**, add an offline account, import a profile or sign in with Microsoft if available.
4. Select an account and click **Use account**. The bridge connects
   automatically when needed.
5. Join a server from **Servers** or use the game’s multiplayer menu.
6. Disconnect to the main menu before switching or restoring an account.

**Restore launch account** restores the original Minecraft session. **Delete**
removes only the saved credentials and leaves the active session unchanged.

Netscape-format cookie exports, including files named after the account
username, are supported. Cookie filenames do not affect parsing. Cookie
authentication follows Microsoft/Xbox redirects while preserving domain-scoped
cookies and response cookie updates. Localts `M.C…`, `M.…` and `0.…` refresh
tokens, `username:token` / `email:pass:token` wrappers, `Bearer`/`MCToken`
prefixes, `{"mcToken":"…"}` JSON exports and Minecraft access-token JWTs are
accepted from files, pasted text and provider deliveries.

## Microsoft sign-in

When **Sign in with Microsoft** appears on **Accounts**, choose it and open
your browser. Select your account on Microsoft’s site and complete any
verification there. Return to Lunar Cookies and select **Use account**.
There is no application ID to enter. Builds without a registered application
ID hide browser sign-in.

For maintainers, set the public `LUNARCOOKIES_MICROSOFT_CLIENT_ID` environment
variable before building, or use the GitHub Actions repository variable of
the same name for releases. Use this app’s own desktop registration with
personal Microsoft account support, Xbox and Minecraft access and the
`http://localhost` redirect URI. See [Microsoft’s desktop app registration guide](https://learn.microsoft.com/en-us/entra/identity-platform/scenario-desktop-app-registration).
Never include a client secret. An empty or malformed ID leaves sign-in hidden.

MSAL keeps its token cache in memory. The app saves the Minecraft session in
plaintext with the other saved accounts. Sign in again when it expires.
Signing in replaces the previous login method for that Minecraft UUID.
**Account Settings** can check name-change eligibility for the selected profile.

## Import profiles

Under **Import**, choose **Profile lists or CookieIAS files**, **Folder of
profile lists** or **Paste profile list**. Review the counts and names before
saving. The import keeps existing profiles, skips duplicates and never copies
credentials. A Microsoft entry marked **Profile only** needs a session.
When browser sign-in is available, select that profile and choose **Sign in**.
Otherwise the profile remains visible with switching disabled. Offline profiles
are ready to use immediately.

- TXT accepts one offline username per line.
- CSV accepts `name,uuid` rows for Microsoft profiles. The header is optional.
- JSON accepts a single profile, an array or an object containing an `accounts`
  or `profiles` array. Use a string for an offline name or an object such as
  `{"name":"Example","uuid":"0123456789abcdef8011223344556677"}` for Microsoft.
- Modern CookieIAS account files are supported for one-way profile import.
  Select the original `accounts_v1.do_not_send_to_anyone` file or an `.ias`
  copy. Treat the original as sensitive. The desktop app leaves it unchanged.

Folder imports read the selected folder only. You can also drop a folder onto
the window. Use the profile-list picker for TXT or JSON lists so they are read
as profiles. A malformed file is skipped as a unit. The limits are 500 files,
8 MiB per file and 10,000 profiles per batch.

## Account providers (Localts and RaveAlts)

Open **Providers** (also available from **Accounts → Import → Account
providers…**) to connect the Localts Store or RaveAlts API. Requests are only
sent to `localts.store` or `ravealts.com` when you use provider features.

### Localts Store

- Save a Localts API key (with a **Get API Key** link to
  `localts.store/user/settings#api-keys`) and view your username, credit
  balance and packaged accounts across orders.
- Browse products with category, description, tags, stock, price and quantity
  discounts. Buy in a chosen quantity with a confirmation prompt showing the
  total credit cost and balance.
- Purchases are delivered from the packaged order and can be imported into the
  account list immediately or deferred and imported later with **Import
  Accounts (N)**.
- **Orders & Replacements** loads paginated order history, displays order and
  replacement status, imports packaged accounts from a selected order, and
  opens replacement requests with details, item count, optional issue label and
  up to 10 proof files (20 MB each) before opening the Localts replacement page.
- Product refresh, store link and delivery failure handling (with order ID) are
  included. Localts errors such as missing/invalid keys, out-of-stock responses
  and rate limits are shown in-place.

### RaveAlts

- Browse live stock per account type without an API key. With a key, view
  available credits and the masked key status.
- Buy 1–10 accounts of a selected type with real-time prechecking and automatic
  refunds. The confirmation prompt shows quantity, type, account type slug and
  balance. Delivered accounts are shown as safe labels (never passwords or
  tokens) with spent/refunded credits.
- Purchases that return `validating` are polled against `/alts/history` every
  3 seconds (up to 10 attempts) with a manual **Check Validation Status**
  action. Refunded, partially refunded and empty deliveries are handled with
  status messages and stock/balance refresh.
- **Purchase History** browses recent orders with importable account counts,
  email counts, status, credits and refunds. You can import all available
  cookie/token accounts, import a selected order, copy credential lines to the
  clipboard, or open account data for the order's emails.
- **Account Data** looks up 24-hour cached extended validation/profile data for
  a purchased account email. Results are flattened, paged (5 fields per page),
  sensitive keys/values are redacted (passwords, tokens, cookies, JWTs, API
  keys, XSTS, etc.) and the raw redacted JSON can be copied.
- Supports all documented account formats: `email:pass` (display/copy only),
  `email:pass:token`, cookie/file and raw payloads. Delivered cookies/tokens
  are imported directly into the account list with per-account results, and
  deferred deliveries remain available from **Import (N)**.

Localts and RaveAlts API keys are stored in `%AppData%\LunarCookies\settings.json`
encrypted for the current Windows user with DPAPI (`dpapi:v1:`); still treat that
file as sensitive. Provider errors scrub raw API keys and credentials, and
logs/status messages avoid posting cookies or tokens.

## Cracked accounts

**Add cracked** creates an offline-mode profile from a username alone — no
Microsoft account, cookies, or tokens required:

1. Click **Add cracked** on the Accounts tab and enter a Minecraft username
   (3–16 characters of letters, numbers, and underscores; invalid names are
   rejected).
2. Select the card and click **Use account** like any other account. The bridge
   swaps in the session without touching Microsoft authentication.
3. Offline profiles are tagged **Cracked** on their cards.

Saved profiles are matched by account kind and UUID. An offline profile and
a Microsoft account can share a name without overwriting each other.

The UUID is derived with Minecraft's standard offline convention — a v3 (MD5)
UUID over `"OfflinePlayer:" + name` — so offline-mode servers and plugins that
compute UUIDs the same way recognize the account consistently. The access token
is the conventional `"0"` placeholder; offline servers never validate it.

Limitations:

- Cracked sessions only work on servers running in `online-mode=false`. Any
  online server or the Mojang session services will reject them.
- If **Populate Lunar account manager** is enabled, cracked entries are written
  to Lunar's `accounts.json`, but Lunar expects Microsoft credentials and may
  reject or overwrite them on relaunch.
- **Restore launch account** always restores the session Minecraft was launched
  with, never a cracked session.

By default, minimizing the window moves Lunar Cookies to the notification area;
double-click its tray icon to restore it. The app also exits after a previously
detected Minecraft process closes. Either behavior can be disabled from
**Settings**.

Accounts remain compatible with earlier releases and are stored at
`%AppData%\LunarCookies\accounts.json`. Tokens are currently stored in
plaintext, so treat this file as a secret.

Preferences are stored at `%AppData%\LunarCookies\settings.json`, with configured
Localts and RaveAlts API keys encrypted using Windows DPAPI (`CurrentUser`). Saved
servers are stored at `%AppData%\LunarCookies\servers.json`.

If **Populate Lunar account manager** is enabled, Lunar Cookies writes the
current Microsoft session into `%USERPROFILE%\.lunarclient\settings\game\accounts.json`
using Lunar's own account-file fields, including the MSA refresh token when one
is stored. Lunar reads that file at process start, so the client must be fully
closed and relaunched after a write. Cookie-only accounts that have no refresh
token may still be ignored. The setting is off by default.

- Bridge log: `%TEMP%\lunar_cookies_bridge.log`
- UI crash log: `%TEMP%\lunar_cookies_ui_crash.log`
- TCP control port: `127.0.0.1:25591`

The TCP handshake includes protocol version and target PID. This prevents an
already-running bridge in another Minecraft instance from receiving commands.
Only one bridge can own the fixed port at a time; close other injected
instances before switching accounts.

The local security model and private vulnerability reporting instructions are
documented in [SECURITY.md](SECURITY.md).

## Cosmetics unlocker

Lunar Cookies includes an in-memory cosmetic unlocker for Lunar Client:

- **Wardrobe access**: Unlocks all cloaks, wings, emotes, badges, and cosmetic
  accessories directly inside Lunar Client's native wardrobe screen.
- **In-memory patching**: Dynamically redefines Lunar Client's gRPC stubs
  (`CosmeticService`, `BadgeService`, `EmoteService`, `SprayService`) in JVM
  memory via the native JVMTI bridge without modifying game files on disk.
- **Local persistence**: Outfits, equipped emotes, sprays, and badges are saved
  locally to `%APPDATA%\.minecraft\prometheus\saved\` and restored on subsequent
  game launches.

The **Cosmetics** tab is hidden. **Settings** still contains the separate
auto-unlock option, which is off by default.

## Account settings (Skin Changer & Nickname)

Lunar Cookies includes account management features directly in the **Account Settings** tab:

- **Skin changer**: Select and upload custom `.png` skins directly to Mojang with model variant selection (**Classic** 4px arms or **Slim** 3px arms), or reset the skin back to default.
- **Nickname changing**: Update your Minecraft in-game name. For Microsoft accounts, changes your Mojang IGN (subject to Mojang's 30-day cooldown). For cracked/offline accounts, renames the profile locally and recalculates the offline UUID instantly. If the modified account is currently active in Minecraft, the bridge updates the live session immediately.

## Compatibility design

- The UI selects only a positively identified Minecraft game JVM; it
  never falls back to an arbitrary Java application.
- The loader uses `LoadLibraryW`, verifies JVM/injector architecture, checks
  complete remote writes, and never frees remote path memory while a timed-out
  loader thread may still be using it.
- DLLs are staged under a content-hashed filename, avoiding stale or locked
  binaries when upgrading.
- The helper validates the current session value and constructor before every
  write, schedules mutations on the Minecraft thread when a scheduler is
  available, re-checks the in-world guard there, and verifies the write.
- Commands are size-limited and diagnostic logs record operation names only;
  access tokens are not written to the bridge log.

Run the Java compatibility checks with synthetic game classes and offline profiles.
Create the `JavaHelper/out` directory first if it does not exist.

```sh
javac -source 1.8 -target 1.8 -d JavaHelper/out JavaHelper/SessionSwitcher.java JavaHelper/SessionSwitcherCompatibilityTest.java JavaHelper/test/PolyPlusLobbyScreen.java
java -cp JavaHelper/out com.lunarcookies.SessionSwitcherCompatibilityTest
```

## Credits and acknowledgments

- Foundational cookie parsing and authentication flows originated from [In-Game Account Switcher](https://github.com/VidTu/In-Game-Account-Switcher) by The_Fireplace and VidTu.
- Cosmetics unlocking logic, RPC protobuf response schemas, and local outfit persistence architecture are adapted from the [Prometheus](https://github.com/prometheusreengineering/minecraft-lunar) patch by [prometheusreengineering](https://github.com/prometheusreengineering).

## License

Lunar Cookies is licensed under the GNU General Public License version 3 or
later. See `LICENSE` and `NOTICE.md`.

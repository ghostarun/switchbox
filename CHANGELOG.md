# Changelog — CreepyVault

All notable changes to **CreepyVault** (`src/CreepyVault/`, `tests/CreepyVault.Tests/`, and `scripts/build-release.ps1`) are documented in this file.

This project follows [Semantic Versioning](https://semver.org/) (`MAJOR.MINOR.PATCH`) and [Keep a Changelog](https://keepachangelog.com/en/1.1.0/). Detailed per-release engineering patch logs live under [`docs/patches/`](./docs/patches/README.md).

---

## [Unreleased]

- Optional encrypted vault backup export/import dialog.

---

## [2.4.1] — 2026-12-22

**Patch log:** [`docs/patches/v2.4.1-settings-check-for-updates.md`](./docs/patches/v2.4.1-settings-check-for-updates.md) · **Git tag:** `v2.4.1`

### Added
- **In-Settings `Check for updates` Button:** Added an **UPDATES** section inside Settings displaying the current Switchbox version and a 1-click `Check for updates` button that launches the separate, SHA-256-verified `Update-Switchbox.bat` script — keeping `Switchbox.exe` itself 100% zero-network.

### Verification
- `.\scripts\build-release.ps1`: **`23/23` PASS**, `0` warnings, `0` network references.

---

## [2.4.0] — 2026-12-22

**Patch log:** [`docs/patches/v2.4.0-verify-offline-version-and-updater.md`](./docs/patches/v2.4.0-verify-offline-version-and-updater.md) · **Git tag:** `v2.4.0`

### Added
- **Clickable `● Safe · Offline` Verify Modal:** Opens a live runtime self-audit (0 network assemblies linked, `CVLT` AES-256-GCM vault header check, PID/path) with 1-click copyable **PowerShell live connection check** and **Windows Firewall Outbound Block** commands.
- **In-App Version Badge:** Sidebar now displays `v2.4.0 · local vault` dynamically from the assembly version.
- **Standalone Updater (`Update-Switchbox.bat`):** Bundled in the portable ZIP to download the latest GitHub Release from `ghostarun/switchbox` and verify its `SHA256SUMS.txt` checksum before updating `Switchbox.exe`, keeping `Switchbox.exe` itself 100% zero-network.

### Verification
- `.\scripts\build-release.ps1`: **`23/23` PASS**, `0` warnings, `0` network references, `release/Switchbox.exe` (`637.7 KB`), `release/Switchbox-v2.4.0-win-x64-portable.zip` (`455.7 KB`), `release/SHA256SUMS.txt`.

---

## [2.3.1] — 2026-12-21

**Patch log:** [`docs/patches/v2.3.1-clipboard-hwnd-ownership-fix.md`](./docs/patches/v2.3.1-clipboard-hwnd-ownership-fix.md) · **Git tag:** `v2.3.1`

### Fixed
- **Clipboard Copy Reliability (`SecureClipboard`):** Bound `OpenClipboard(hwnd)` to `MainWindow`'s actual HWND instead of `IntPtr.Zero`, checked `EmptyClipboard()` return value, expanded retry window to `450ms`, and added post-`CloseClipboard()` `IsClipboardFormatAvailable(CF_UNICODETEXT)` verification so Switchbox never reports "copied" unless Windows actually committed the text.

### Verification
- `.\scripts\build-release.ps1`: **`23/23` PASS**, `0` warnings, `0` network references, `release/Switchbox.exe` (`631.7 KB`), `release/Switchbox-v2.3.1-win-x64-portable.zip` (`451.7 KB`), `release/SHA256SUMS.txt`.

---

## [2.3.0] — 2026-12-21

**Patch log:** [`docs/patches/v2.3.0-bnet-passkey-support.md`](./docs/patches/v2.3.0-bnet-passkey-support.md) · **Git tag:** `v2.3.0`

### Added
- **Battle.net Passkey (Windows Hello) Support:** Added a per-account `Use Passkey (Windows Hello)` toggle for Battle.net accounts (password optional, green `Passkey` card chip, persisted in `vault.bin` and `.cvbak` backups). On Safe Switch, Switchbox submits the email, waits for the Battle.net `LoginCredential` screen, verifies foreground + no active game, and clicks **`Use passkey`** so Windows Hello (PIN / Face ID) opens immediately.

### Verification
- `.\scripts\build-release.ps1`: **`23/23` PASS**, `0` warnings, `0` network references, `release/Switchbox.exe` (`631.2 KB`), `release/Switchbox-v2.3.0-win-x64-portable.zip` (`451.6 KB`), `release/SHA256SUMS.txt`.

---

## [2.2.0] — 2026-12-21

**Patch log:** [`docs/patches/v2.2.0-rebrand-to-switchbox.md`](./docs/patches/v2.2.0-rebrand-to-switchbox.md) · **Git tag:** `v2.2.0`

### Changed
- **Full Rebrand to Switchbox (`ghostarun/switchbox`):** Renamed binary (`Switchbox.exe`), launcher (`Run-Switchbox.bat`), project (`src/Switchbox/Switchbox.csproj`), tests (`tests/Switchbox.Tests`), UI branding, GitHub repository (`ghostarun/switchbox`), and Desktop shortcut (`Switchbox.lnk`). Automatically copies legacy `%LOCALAPPDATA%\CreepyVault\vault.bin` to `%LOCALAPPDATA%\Switchbox\vault.bin` on first launch with zero data loss.

### Verification
- `.\scripts\build-release.ps1`: **`22/22` PASS**, `0` warnings, `0` network references, `release/Switchbox.exe` (`629.7 KB`), `release/Switchbox-v2.2.0-win-x64-portable.zip` (`451.2 KB`), `release/SHA256SUMS.txt`.

---

## [2.1.0] — 2026-12-18

**Patch log:** [`docs/patches/v2.1.0-opus-wpf-redesign.md`](./docs/patches/v2.1.0-opus-wpf-redesign.md) · **Git tag:** `v2.1.0`

### Changed
- **Full 2027 Pure-WPF UI Redesign (`Theme.xaml`, `Ui.cs`, `MainWindow.xaml`, `MainWindow.xaml.cs`):** Replaced all WinForms UI (`MainForm.cs`, `UiControls.cs`, `Dialogs.cs` removed) with a ground-up pure-WPF 2-pane obsidian desktop app featuring 4px dark overlay scrollbars, Segoe Fluent icons, Cascadia Mono, responsive 1/2/3-column account card grid with inline actions, dimmed in-window overlay dialogs (Add/Edit, Settings with toggle switches & steppers, `.cvbak` Export/Import, Delete), 12-dot PIN indicator, async unlock with wrong-secret shake animation, shrinking amber clipboard-wipe bar, immediate save on `.cvbak` import, and bring-to-front on second launch.

### Verification
- `.\scripts\build-release.ps1`: **`22/22` PASS**, `0` warnings, `0` network references, `release/CreepyVault.exe` (`629.7 KB`), `release/CreepyVault-v2.1.0-win-x64-portable.zip` (`450.5 KB`), `release/SHA256SUMS.txt`.

---

## [2.0.0] — 2026-12-18

**Patch log:** [`docs/patches/v2.0.0-2027-ui-redesign.md`](./docs/patches/v2.0.0-2027-ui-redesign.md) · **Git tag:** `v2.0.0`

### Changed
- **2027 Native Windows 11 UI Redesign (`UiControls.cs`, `MainForm.cs`, `Dialogs.cs`):** Anti-aliased custom `PillButton`, `RoundedCardPanel`, and `StatusPillLabel` controls, matched obsidian DWM caption/border chrome, floating rounded account cards with tinted `BNET`/`RIOT` pills and `Ready`/`No Pass` badges, live filter counts, and instant account search (`Ctrl+F`) — zero NuGet packages, zero network, `477.7 KB`.

### Verification
- `.\scripts\build-release.ps1`: **`22/22` PASS**, `0` network references, updated `release/CreepyVault.exe`, `release/CreepyVault-v2.0.0-win-x64-portable.zip`, & `release/SHA256SUMS.txt`.

---

## [1.6.0] — 2026-12-17

**Patch log:** [`docs/patches/v1.6.0-pin-dpapi-unlock.md`](./docs/patches/v1.6.0-pin-dpapi-unlock.md) · **Git tag:** `v1.6.0`

### Added
- **PIN + Windows DPAPI Unlock Mode (`Vault.cs`, `MainForm.cs`, `Dialogs.cs`):** Added `UnlockMode.PinAndDpapi` accepting a **4–12 digit numeric PIN** (`0–9`) combined with Windows DPAPI (`CryptProtectData` + `PBKDF2-HMAC-SHA256 600k` + `HKDF-SHA256` -> `AES-256-GCM`), available at first-run Setup and switchable anytime in Settings (with 500ms failed-PIN backoff).

### Verification
- `.\scripts\build-release.ps1`: **`22/22` PASS**, `0` network references, updated `release/CreepyVault.exe`, `release/CreepyVault-v1.6.0-win-x64-portable.zip`, & `release/SHA256SUMS.txt`.

---

## [1.5.1] — 2026-12-17

**Patch log:** [`docs/patches/v1.5.1-runtime-auto-installer.md`](./docs/patches/v1.5.1-runtime-auto-installer.md) · **Git tag:** `v1.5.1`

### Added
- **1-Click `.NET 10` Runtime Auto-Installer (`scripts/Run-CreepyVault.bat`):** Bundled inside the portable ZIP; detects whether `.NET 10 Desktop Runtime (x64)` is installed, launches `CreepyVault.exe` immediately if present, or auto-installs `Microsoft.DotNet.DesktopRuntime.10` via Windows `winget` (with official Microsoft download page fallback) while keeping `CreepyVault.exe` 100% zero-network.

### Verification
- `.\scripts\build-release.ps1`: **`20/20` PASS**, `0` network references, updated `release/CreepyVault.exe`, `release/CreepyVault-v1.5.1-win-x64-portable.zip`, & `release/SHA256SUMS.txt`.

---

## [1.5.0] — 2026-12-17

**Patch log:** [`docs/patches/v1.5.0-portable-encrypted-backup.md`](./docs/patches/v1.5.0-portable-encrypted-backup.md) · **Git tag:** `v1.5.0`

### Added
- **Offline Portable Encrypted Backup Export / Import (`Vault.cs`, `Dialogs.cs`, `MainForm.cs`):** Added **Export Backup...** and **Import Backup...** inside Settings using passphrase-encrypted `.cvbak` files (`AES-256-GCM + AAD + PBKDF2-HMAC-SHA256 600k`, never tied to DPAPI) so you can migrate your vault cleanly to another PC or after a Windows reinstall. Re-importing merges and deduplicates by `Platform + Login`.

### Verification
- `.\scripts\build-release.ps1`: **`20/20` PASS**, `0` network references, updated `release/CreepyVault.exe` & `release/SHA256SUMS.txt`.

---

## [1.4.5] — 2026-12-17

**Patch log:** [`docs/patches/v1.4.5-riot-stale-hwnd-fix.md`](./docs/patches/v1.4.5-riot-stale-hwnd-fix.md) · **Git tag:** `v1.4.5`

### Fixed
- **Stale Riot HWND Crash (`RiotUiaLogin.cs`, `MainForm.cs`):** Re-acquires `FindRiotClientWindow()` on each UIA poll iteration, wraps `TryLocateSignInFields` against `ElementNotAvailableException` when Riot destroys its old window during Sign Out / splash transition, and adds a top-level `catch` in `RunSafeSwitch` so no background error can trigger a WinForms JIT dialog.

### Verification
- `.\scripts\build-release.ps1`: **`19/19` PASS**, `0` network references, updated `release/CreepyVault.exe` & `release/SHA256SUMS.txt`.

---

## [1.4.4] — 2026-12-17

**Patch log:** [`docs/patches/v1.4.4-riot-enter-submit-fallback.md`](./docs/patches/v1.4.4-riot-enter-submit-fallback.md) · **Git tag:** `v1.4.4`

### Fixed
- **Riot Submit Fallback (`RiotUiaLogin.cs`):** Live UIA testing showed Riot's React Sign In arrow button can re-render after `ValuePattern.SetValue`; added verified-foreground `passEl.SetFocus()` + `Enter` submit fallback right after UIA `InvokePattern` so **Safe Switch** reliably submits on Riot Client.

### Verification
- Live Riot UIA probe: verified Sign In fields (`username` + `password`), `ValuePattern.SetValue` fill, and submit-button re-render behavior.
- `.\scripts\build-release.ps1`: **`19/19` PASS**, `0` network references, updated `release/CreepyVault.exe` & `release/SHA256SUMS.txt`.

---

## [1.4.3] — 2026-12-17

**Patch log:** [`docs/patches/v1.4.3-riot-uia-auto-signout.md`](./docs/patches/v1.4.3-riot-uia-auto-signout.md) · **Git tag:** `v1.4.3`

### Added
- **Pure-UIA Riot Client Auto Sign Out (`RiotUiaLogin.cs`):** When Riot Client opens already signed in on Home, `Safe Switch` opens the top-right profile menu and invokes `MenuItem Name='Sign Out'` via Windows UIA `InvokePattern`, waits for the Sign In screen, then fills `username` + `password` (`ValuePattern.SetValue`) and submits (`InvokePattern.Invoke`) — 100% pure UIA (zero `SendInput`, zero pixel clicks, zero YAML/token tampering).

### Verification
- `.\scripts\build-release.ps1`: **`19/19` PASS**, `0` network references, updated `release/CreepyVault.exe` & `release/SHA256SUMS.txt`.

---

## [1.4.2] — 2026-12-17

**Patch log:** [`docs/patches/v1.4.2-riot-safe-switch-only.md`](./docs/patches/v1.4.2-riot-safe-switch-only.md) · **Git tag:** `v1.4.2`

### Changed
- **1-Click Safe Switch Only (`MainForm.cs`, `RiotUiaLogin.cs`, `README.md`):** Removed the global `Ctrl+Alt+R` hotkey (`RegisterHotKey` / `WndProc`); Riot UIA autofill + submit runs directly from the **Safe Switch** button inside CreepyVault.

### Verification
- `.\scripts\build-release.ps1`: **`19/19` PASS**, `0` network references, updated `release/CreepyVault.exe` & `release/SHA256SUMS.txt`.

---

## [1.4.1] — 2026-12-17

**Patch log:** [`docs/patches/v1.4.1-riot-uia-submit-and-focus.md`](./docs/patches/v1.4.1-riot-uia-submit-and-focus.md) · **Git tag:** `v1.4.1`

### Added
- **Riot UIA `InvokePattern` Submit & Auto-Focus (`RiotUiaLogin.cs`, `MainForm.cs`):** `Safe Switch` on a Riot account now automatically brings `"Riot Client"` to front, fills `username` + `password` via UIA `ValuePattern.SetValue`, and invokes the newly-enabled Sign In arrow button via UIA `InvokePattern.Invoke()` — 100% pure UIA (zero `SendInput`, zero clipboard, zero pixel clicks). If Riot Client is already signed in on Home, it cleanly prompts you to click Sign Out and press `Ctrl+Alt+R`.

### Verification
- `.\scripts\build-release.ps1`: **`19/19` PASS**, `0` network references, updated `release/CreepyVault.exe` & `release/SHA256SUMS.txt`.

---

## [1.4.0] — 2026-12-17

**Patch log:** [`docs/patches/v1.4.0-riot-uia-autofill.md`](./docs/patches/v1.4.0-riot-uia-autofill.md) · **Git tag:** `v1.4.0`

### Added
- **Explicit Riot Client UIA Autofill (`RiotUiaLogin.cs`, `MainForm.cs`):** Press **`Ctrl+Alt+R`** while focused on Riot Client's Sign In screen (with a Riot account selected) to fill `AutomationId='username'` and `AutomationId='password'` (`IsPassword == true`) directly via Windows UI Automation `ValuePattern.SetValue()`. Zero `SendInput`, zero pixel clicks, zero clipboard exposure, zero NuGet packages, and fails closed on Home/EULA/Patch/CAPTCHA.

### Verification
- Live Riot Client UIA probe + synthetic `ValuePattern.SetValue` read-back: **PASS**.
- `.\scripts\build-release.ps1`: **`19/19` PASS**, `0` network references, `release/CreepyVault.exe` (`460.2 KB`), `release/SHA256SUMS.txt`.

---

## [1.3.0] — 2026-12-17

**Patch log:** [`docs/patches/v1.3.0-friend-ready-hardening.md`](./docs/patches/v1.3.0-friend-ready-hardening.md) · **Git tag:** `v1.3.0`

### Changed
- **Target Framework (`.NET 10 LTS`):** Switched `CreepyVault` and `CreepyVault.Tests` from `net11.0-windows` to `net10.0-windows` for wider friend compatibility.
- **Safe Opt-In Defaults (`Vault.cs`, `Dialogs.cs`):** Battle.net `SavedAccountNames` email prefill and Battle.net auto-submit now default to **OFF** (opt-in in Settings).
- **Riot Client Clipboard-Only:** Removed blind `RiotAutoLogin.cs` per Opus max Critic Council audit; Riot Client uses clean launcher cycling + explicit `Copy Login` / `Copy Pass`. Added `LeagueClientUx` to the preflight game guard (`LauncherGuard.cs`).
- **Honest Documentation (`README.md`):** Clarified exact memory-wiping scope (owned `byte[]` buffers vs WinForms/GC strings), SmartScreen unsigned-binary expectations, and `.NET 10` Desktop Runtime prerequisite.

### Fixed
- **Battle.net Auto-Login Safety (`BattleNetAutoLogin.cs`):** Refuses cached password-first screens (never submits into an unverified account), re-verifies `"Battle.net Login"` foreground focus before every `Ctrl+A` / `Ctrl+V` / `Enter`, prioritizes `INVALID_PASSWORD` / `Completed` / `Authenticator` over subsequent reload lines in `ParseLogChunk`, returns `Ok=false` on unconfirmed timeout, and scales `MinExpandedLoginHeight` by `GetDpiForWindow`.
- **Modal Auto-Lock & Startup DPAPI View (`MainForm.cs`):** `LockVault` now cleanly closes any open modal dialog (`Add`/`Edit`/`Settings`) and checks session identity after dialog close; `PrepareUnlockView` shows `_unlockPanel` before attempting auto-DPAPI unlock so errors are always visible.
- **Release Provenance (`scripts/build-release.ps1`):** Auto-reads `<Version>` from `CreepyVault.csproj` and builds from committed source (`bbc2e0f`).

### Verification
- `.\scripts\build-release.ps1`: **`19/19` PASS**, `0` network references, updated `release/CreepyVault.exe` & `release/SHA256SUMS.txt`.

---

## [1.2.0] — 2026-12-17

**Patch log:** [`docs/patches/v1.2.0-riot-auto-login-and-p0-fixes.md`](./docs/patches/v1.2.0-riot-auto-login-and-p0-fixes.md) · **Git tag:** `v1.2.0`

### Added
- **Opt-In Riot Client Auto-Login (`RiotAutoLogin.cs`, `Dialogs.cs`):** Default OFF in Settings; foreground-verified `"Riot Client"` sign-in flow (`Username` → `Tab` → `Password` → `Enter` → immediate clipboard wipe), stopping cleanly on 2FA/CAPTCHA or active games.

### Fixed
- **P0 Clipboard Fallthrough (`MainForm.cs`):** A failed Login clipboard copy can no longer silently fall through to copying the Password.
- **P0 Clipboard Wipe Accuracy (`SecureClipboard.cs`, `MainForm.cs`):** `ClearIfOwned()` now retains tracking if the clipboard is busy and reports failure instead of claiming erasure.

### Verification
- `.\scripts\build-release.ps1 -Version 1.2.0`: **`19/19` PASS**, `0` network references, `release/CreepyVault.exe` (`377.7 KB`), `release/SHA256SUMS.txt`.

---

## [1.1.2] — 2026-12-17

**Patch log:** [`docs/patches/v1.1.2-riot-client-process-close.md`](./docs/patches/v1.1.2-riot-client-process-close.md) · **Git tag:** `v1.1.2`

### Fixed
- **Riot Client Process Name (`LauncherGuard.cs`):** Added modern `"Riot Client"` (`Riot Client.exe`) and `"RiotClientCrashHandler"` alongside `"RiotClientServices"` / legacy `"RiotClientUx"` / `"RiotClientUxRender"` so `Safe Switch` cleanly closes and relaunches Riot Client without touching Vanguard (`vgc`/`vgk`).

### Verification
- `.\scripts\build-release.ps1 -Version 1.1.2`: **`19/19` PASS**, `0` network references, updated `release/CreepyVault.exe` & `release/SHA256SUMS.txt`.

---

## [1.1.1] — 2026-12-17

**Patch log:** [`docs/patches/v1.1.1-bnet-log-snapshot-and-focus-fix.md`](./docs/patches/v1.1.1-bnet-log-snapshot-and-focus-fix.md) · **Git tag:** `v1.1.1`

### Fixed
- **Stuck Auto-Login After First Switch (`LauncherGuard.cs`, `BattleNetAutoLogin.cs`):** Fixed a race where `FindNewestBattleNetLog` latched onto the closing previous Battle.net process's log file (`LastWriteTimeUtc` flushed during shutdown) instead of the newly spawned Battle.net log (whose NTFS metadata initially reports `0` bytes). `SafeSwitch` now snapshots existing `battle.net-*.log` filenames before `Process.Start`, and `BattleNetAutoLogin` waits strictly for a brand-new log file + expanded window (`ClientRect.Bottom >= 500`).
- **Multi-Monitor Focus & Click Precision (`BattleNetAutoLogin.cs`, `MainForm.cs`):** Moved `BringWindowToFront` (`AttachThreadInput` + `SetForegroundWindow`) onto `MainForm`'s active foreground UI thread, replaced virtual-desktop scaled coordinates with direct `ClientToScreen` + `SetCursorPos` (saving/restoring cursor), calibrated Email (`33.5%`), Continue (`49.8%`), Password (`39.8%`), and Log In (`55.0%`) targets via live window capture on Battle.net's `388×664`/`388×643` UnifiedAuth window, and added automatic Log In button fallback.

### Verification
- `.\scripts\build-release.ps1 -Version 1.1.1`: **`19/19` PASS**, `0` network references, `release/CreepyVault.exe` (`369.2 KB`), `release/SHA256SUMS.txt`.
- Live 3-cycle Battle.net stress test (`--live-bnet-stress`): **`3/3` PASS** (`4.5s`, `5.1s`, `5.3s`), including live end-to-end email click → paste → submit transition.

---

## [1.1.0] — 2026-12-17

**Patch log:** [`docs/patches/v1.1.0-bnet-auto-login-and-logo.md`](./docs/patches/v1.1.0-bnet-auto-login-and-logo.md) · **Git tag:** `v1.1.0`

### Added
- **1-Click Battle.net Auto-Login (`BattleNetAutoLogin.cs`):** Optional (default ON, toggleable in Settings) Battle.net-only auto-login that waits for UnifiedAuth's `state=Login` & `state=LoginCredential` log transitions, verifies foreground window ownership (`"Battle.net Login"` / `Battle.net.exe`), pastes email → submits Continue → pastes password via Win+V-hidden `SecureClipboard` → submits → immediately wipes clipboard & memory, with live `Cancel` / `Esc` abort and 2FA Authenticator detection. Never sends synthetic input to Riot Client / Vanguard.
- **Custom CreepyVault App Icon (`assets/creepyvault-logo.png`, `CreepyVault.ico`):** Matte obsidian rounded-square hooded-padlock emblem with muted crimson keyhole embedded into `CreepyVault.exe` (`16`–`256px`), window titlebar/taskbar, and Desktop `X1 Apps` shortcut.

### Verification
- `.\scripts\build-release.ps1 -Version 1.1.0`: **`16/16` PASS**, `0` network references, `release/CreepyVault.exe` (`368.2 KB`), `release/SHA256SUMS.txt`.

---

## [1.0.1] — 2026-12-17

**Patch log:** [`docs/patches/v1.0.1-bnet-unifiedauth-reset.md`](./docs/patches/v1.0.1-bnet-unifiedauth-reset.md) · **Git tag:** `v1.0.1`

### Fixed
- **Battle.net UnifiedAuth Stuck Email (`LauncherGuard.cs`):** Modern Battle.net's UnifiedAuth login webview caches the previous account in `%LOCALAPPDATA%\Battle.net\BrowserCaches\common\` (`Network\Cookies`, `Session Storage`, `Local Storage`), redirecting straight to `/login/en/password` for the old email even after `SavedAccountNames` is updated. `Safe Switch` now clears only the `common` login cookie/storage jar (leaving GPU caches and per-account numeric caches intact) so Battle.net always opens on a clean Email input screen.
- **2-Step Clipboard Flow (`MainForm.cs`):** `Safe Switch` now copies the account's **Login email/username** first (matching Battle.net and Riot's Login-then-Password flow) with inline guidance for **Copy Pass** next, plus `Ctrl+1` (Copy Login) and `Ctrl+2` (Copy Pass) shortcuts.

### Verification
- `.\scripts\build-release.ps1 -Version 1.0.1`: **`15/15` PASS**, `0` network references, updated `release/CreepyVault.exe` & `release/SHA256SUMS.txt`.

---

## [1.0.0] — 2026-12-14

**Patch log:** [`docs/patches/v1.0.0-initial-release.md`](./docs/patches/v1.0.0-initial-release.md) · **Git tag:** `v1.0.0`

### Added
- **100% Offline Zero-Dependency Architecture (`src/CreepyVault/`):** Pure C# `.NET 11` WinForms with `0` NuGet packages and zero network/HTTP/socket/WebView2 references.
- **Encrypted Local Vault (`Vault.cs`):** AES-256-GCM with per-save random 96-bit nonce, full header AAD authentication, atomic temp-file writes, and three selectable unlock modes: **Passphrase + Windows DPAPI**, **Master Passphrase Only** (PBKDF2-HMAC-SHA256, 600k iterations), and **Windows DPAPI Only** (`crypt32.dll` `CryptProtectData`). Explicit `CryptographicOperations.ZeroMemory` wiping on lock/dispose + configurable idle auto-lock.
- **Anti-Cheat Safe Launcher Guard (`LauncherGuard.cs`):** Hard-blocks switching while `Overwatch.exe`, `VALORANT-Win64-Shipping.exe`, `VALORANT.exe`, or `League of Legends.exe` is running; clean Battle.net & Riot Client discovery (including `RiotClientInstalls.json`), graceful close & relaunch, and opt-in Battle.net `SavedAccountNames` email prefill (`AutoLogin = "false"`).
- **Auto-Wiping Safe Clipboard (`SecureClipboard.cs`):** Win32 clipboard isolation (`ExcludeClipboardContentFromMonitorProcessing`, `CanIncludeInClipboardHistory = 0`, `CanUploadToCloudClipboard = 0`) + sequence-checked 12s auto-wipe.
- **Matte Dark Native UI (`MainForm.cs`, `Dialogs.cs`):** Windows 11 DWM dark titlebar, Setup / Unlock / Vault views, owner-drawn flat account list, inline Settings & live mode re-keying, and keyboard shortcuts (`Ctrl+N`, `Ctrl+L`, `Esc`).
- **Offline Test Suite & Release Builder (`tests/CreepyVault.Tests/`, `scripts/build-release.ps1`):** 14 automated tests (including zero-network static audit) + portable `140.7 KB` single-file `CreepyVault.exe` + `SHA256SUMS.txt`.

### Verification
- `.\scripts\build-release.ps1 -Version 1.0.0`: **`14/14` PASS**, `0` network references, `release/CreepyVault.exe` (`140.7 KB`), portable ZIP (`67.1 KB`), `release/SHA256SUMS.txt` generated, and live launch/exit smoke test PASS (`exit 0`, zero leftover files).

# CreepyVault Patch Update Logs & Release Process

This directory stores detailed per-version engineering patch logs for every **CreepyVault** release.

## Patch Index

| Version | Date | Scope | Git Tag | Patch Log |
| :---: | :---: | :--- | :---: | :--- |
| **v2.4.1** | 2026-12-22 | Add `Check for updates` Button in Settings (Launches External `Update-Switchbox.bat`) | `v2.4.1` | [v2.4.1-settings-check-for-updates.md](./v2.4.1-settings-check-for-updates.md) |
| **v2.4.0** | 2026-12-22 | Interactive Verify Offline Modal, In-App Version Badge & Standalone `Update-Switchbox.bat` | `v2.4.0` | [v2.4.0-verify-offline-version-and-updater.md](./v2.4.0-verify-offline-version-and-updater.md) |
| **v2.3.1** | 2026-12-21 | Fix `SecureClipboard` Win32 HWND Ownership & Post-Copy `CF_UNICODETEXT` Verification | `v2.3.1` | [v2.3.1-clipboard-hwnd-ownership-fix.md](./v2.3.1-clipboard-hwnd-ownership-fix.md) |
| **v2.3.0** | 2026-12-21 | Per-Account Battle.net Passkey (Windows Hello) Auto-Click Support | `v2.3.0` | [v2.3.0-bnet-passkey-support.md](./v2.3.0-bnet-passkey-support.md) |
| **v2.2.0** | 2026-12-21 | Full Rebrand to Switchbox (`ghostarun/switchbox`, `Switchbox.exe`, Seamless Vault Auto-Migration) | `v2.2.0` | [v2.2.0-rebrand-to-switchbox.md](./v2.2.0-rebrand-to-switchbox.md) |
| **v2.1.0** | 2026-12-18 | Full 2027 Pure-WPF UI Redesign by Opus 5.5 (Zero WinForms, Dimmed Overlays, 12-Dot PIN, 4px Scrollbars) | `v2.1.0` | [v2.1.0-opus-wpf-redesign.md](./v2.1.0-opus-wpf-redesign.md) |
| **v2.0.0** | 2026-12-18 | 2027 Native Windows 11 UI Redesign (Floating Cards, Pill Controls, Search & DWM Chrome) | `v2.0.0` | [v2.0.0-2027-ui-redesign.md](./v2.0.0-2027-ui-redesign.md) |
| **v1.6.0** | 2026-12-17 | Add PIN + Windows DPAPI Unlock Mode (4–12 Digits) | `v1.6.0` | [v1.6.0-pin-dpapi-unlock.md](./v1.6.0-pin-dpapi-unlock.md) |
| **v1.5.1** | 2026-12-17 | Bundle `Run-CreepyVault.bat` 1-Click `.NET 10` Runtime Auto-Installer in Portable ZIP | `v1.5.1` | [v1.5.1-runtime-auto-installer.md](./v1.5.1-runtime-auto-installer.md) |
| **v1.5.0** | 2026-12-17 | Offline Portable Encrypted Backup Export / Import (`.cvbak`, Cross-PC AES-256-GCM) | `v1.5.0` | [v1.5.0-portable-encrypted-backup.md](./v1.5.0-portable-encrypted-backup.md) |
| **v1.4.5** | 2026-12-17 | Fix `ElementNotAvailableException` on Stale Riot HWND During Sign Out Transition | `v1.4.5` | [v1.4.5-riot-stale-hwnd-fix.md](./v1.4.5-riot-stale-hwnd-fix.md) |
| **v1.4.4** | 2026-12-17 | Add UIA `password.SetFocus()` + `Enter` Submit Fallback for Riot Client | `v1.4.4` | [v1.4.4-riot-enter-submit-fallback.md](./v1.4.4-riot-enter-submit-fallback.md) |
| **v1.4.3** | 2026-12-17 | Pure-UIA Riot Client Auto Sign Out via Profile Menu Before Autofill | `v1.4.3` | [v1.4.3-riot-uia-auto-signout.md](./v1.4.3-riot-uia-auto-signout.md) |
| **v1.4.2** | 2026-12-17 | Remove `Ctrl+Alt+R` Global Hotkey; Trigger Riot UIA Directly via Safe Switch | `v1.4.2` | [v1.4.2-riot-safe-switch-only.md](./v1.4.2-riot-safe-switch-only.md) |
| **v1.4.1** | 2026-12-17 | Riot UIA `InvokePattern` Submit & Auto-Focus on Safe Switch | `v1.4.1` | [v1.4.1-riot-uia-submit-and-focus.md](./v1.4.1-riot-uia-submit-and-focus.md) |
| **v1.4.0** | 2026-12-17 | Explicit Riot Client UIA Autofill (`Ctrl+Alt+R`, `ValuePattern.SetValue`, Zero Clipboard / Zero SendInput) | `v1.4.0` | [v1.4.0-riot-uia-autofill.md](./v1.4.0-riot-uia-autofill.md) |
| **v1.3.0** | 2026-12-17 | Friend-Ready Hardening Pass: Critic Council P0/P1 Fixes, .NET 10 LTS, Safe Opt-In Defaults & Riot Clipboard-Only | `v1.3.0` | [v1.3.0-friend-ready-hardening.md](./v1.3.0-friend-ready-hardening.md) |
| **v1.2.0** | 2026-12-17 | Opt-In Riot Client Auto-Login & Critic Council P0 Clipboard/Fallback Fixes | `v1.2.0` | [v1.2.0-riot-auto-login-and-p0-fixes.md](./v1.2.0-riot-auto-login-and-p0-fixes.md) |
| **v1.1.2** | 2026-12-17 | Fix Riot Client Clean Close & Relaunch (`Riot Client.exe` Process Name) | `v1.1.2` | [v1.1.2-riot-client-process-close.md](./v1.1.2-riot-client-process-close.md) |
| **v1.1.1** | 2026-12-17 | Fix Back-to-Back Battle.net Log Snapshot Race, UI-Thread Focus & Multi-Monitor Click Precision | `v1.1.1` | [v1.1.1-bnet-log-snapshot-and-focus-fix.md](./v1.1.1-bnet-log-snapshot-and-focus-fix.md) |
| **v1.1.0** | 2026-12-17 | 1-Click Battle.net Auto-Login (UnifiedAuth Log-Synced + Foreground-Verified) & Custom CreepyVault Icon | `v1.1.0` | [v1.1.0-bnet-auto-login-and-logo.md](./v1.1.0-bnet-auto-login-and-logo.md) |
| **v1.0.1** | 2026-12-17 | Fix Battle.net UnifiedAuth Cached Login Screen & Copy-Login-First Safe Switch Flow | `v1.0.1` | [v1.0.1-bnet-unifiedauth-reset.md](./v1.0.1-bnet-unifiedauth-reset.md) |
| **v1.0.0** | 2026-12-14 | Initial Offline Alt-Account Vault, Dual Unlock Modes (Passphrase + DPAPI), Safe Switch & Auto-Wipe Clipboard | `v1.0.0` | [v1.0.0-initial-release.md](./v1.0.0-initial-release.md) |

---

## Mandatory Release & Version Control Workflow

1. **Bump SemVer (`MAJOR.MINOR.PATCH`)** in `src/CreepyVault/CreepyVault.csproj` and `CHANGELOG.md`.
2. **Update Changelogs:** Add an entry to `creepyvault/CHANGELOG.md`, create `creepyvault/docs/patches/vX.Y.Z-<slug>.md`, update this index table, and update the root `CHANGELOG.md` fleet matrix.
3. **Verify (only when no game is running):** Run `.\scripts\build-release.ps1 -Version X.Y.Z` (`14/14` PASS, `0` network refs, updated `release/SHA256SUMS.txt`).
4. **Commit & Tag:** `git commit -m "release(vX.Y.Z): <summary>"` and `git tag -a vX.Y.Z -m "CreepyVault vX.Y.Z"`, then `git push origin main --tags`.

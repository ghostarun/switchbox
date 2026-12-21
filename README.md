# Switchbox

**100% offline, zero-network, auditable personal alt-account vault & safe launcher switcher** for Battle.net (Overwatch) and Riot Client (Valorant / League of Legends) on Windows 11 — for personal Battle.net & Riot alt accounts.

---

## Security, Privacy & Anti-Cheat Design

1. **Zero-Network, Zero-NuGet Architecture:**
   - Pure C# `.NET 10 LTS` WinForms (`0` NuGet packages).
   - Zero references to `System.Net`, `HttpClient`, `WebClient`, sockets, HTTP servers, Node, or WebView2.
   - Verify yourself in 5 seconds (PowerShell 5.1):
     ```powershell
     Select-String -Path .\src\Switchbox\*.cs, .\src\Switchbox\*.csproj -Pattern 'System\.Net|HttpClient|WebClient|WebRequest|TcpClient|UdpClient|Socket|WebView2|PackageReference|https?://'
     ```
     *(Returns zero matches.)*

2. **Encryption at Rest & Memory Hygiene (`src/Switchbox/Vault.cs`):**
   - Local encrypted binary vault at `%LOCALAPPDATA%\Switchbox\vault.bin` using atomic temp-file writes (`vault.bin.tmp` -> replace).
   - **AES-256-GCM** with fresh random 96-bit nonce per save and full header **AAD** authentication (prevents mode/KDF downgrade tampering).
   - **Three selectable unlock modes** (switchable anytime in Settings):
     - **Passphrase + Windows DPAPI** *(Double-Locked)*: `PBKDF2-HMAC-SHA256` (600,000 iterations) + `CryptProtectData` (`CurrentUser`) combined via `HKDF-SHA256`.
     - **Master Passphrase Only**: `PBKDF2-HMAC-SHA256` (600,000 iterations) -> AES-256-GCM.
     - **Windows DPAPI Only** *(Zero-Password)*: Instant unlock bound to your Windows user account via `crypt32.dll` `CryptProtectData`.
   - **Memory Hygiene Scope:** Owned `byte[]` buffers (derived keys, DPAPI unwrapped secrets, plaintext JSON buffers, and per-account UTF-8 password arrays) are zeroed via `CryptographicOperations.ZeroMemory` on lock/dispose. Because WinForms `TextBox` inputs and .NET GC create short-lived immutable `string` copies, treat auto-lock (`2 min` default) and closing the app as best-effort hygiene rather than a guarantee against privileged full-memory dumps.

3. **Launcher & Game Precautions (`src/Switchbox/LauncherGuard.cs`, `BattleNetAutoLogin.cs`):**
   - **Preflight Game Guard:** Blocks switching whenever `Overwatch.exe`, `VALORANT-Win64-Shipping.exe`, `VALORANT.exe`, `League of Legends.exe`, or `LeagueClientUx.exe` is running. Opens zero handles on game processes and never touches `vgc`/`vgk`.
   - **Safe Manual Defaults:** Both Battle.net `SavedAccountNames` email prefill and Battle.net auto-submit are **OFF by default** (opt-in in Settings). By default, `Safe Switch` cycles the idle launcher and copies your Login email/username to the clipboard (`Ctrl+V` → then click **Copy Pass** or `Ctrl+2`).
   - **Riot Client UIA Autofill (`Safe Switch`):** Zero `SendInput`, zero pixel clicks, zero clipboard exposure. Clicking **Safe Switch** on a Riot account relaunches and focuses Riot Client, verifies the `username` & `password` (`IsPassword == true`) UIA elements, fills both via `ValuePattern.SetValue()`, and invokes the newly-enabled Sign In button via `InvokePattern.Invoke()` (fails closed on Home/EULA/Patch/CAPTCHA). Manual `Copy Login` / `Copy Pass` remain available anytime.
   - **Personal Scope Only:** Built strictly for managing your **own** personal alt accounts locally. Do not share accounts or vaults.

4. **Auto-Wiping Clipboard (`src/Switchbox/SecureClipboard.cs`):**
   - Requests Win32 `ExcludeClipboardContentFromMonitorProcessing`, `CanIncludeInClipboardHistory = 0`, and `CanUploadToCloudClipboard = 0` so secrets are excluded from Windows `Win+V` Clipboard History and Cloud Sync.
   - Sequence-checked auto-wipe clears the clipboard after `12s` (configurable `5–60s`), on `Esc` / `Clear Now`, or on lock/exit — without overwriting anything else you copied afterwards.

---

## Friend Audit, SmartScreen & Runtime Notes

- **Runtime:** Requires **.NET 10 Desktop Runtime (x64)** (`https://dotnet.microsoft.com/en-us/download/dotnet/10.0`).
- **Unsigned Binary:** `Switchbox.exe` is unsigned, so Windows SmartScreen may show an "Unknown publisher" prompt on first run. Verify the SHA-256 hash against `release/SHA256SUMS.txt` or build directly from source:
  ```powershell
  Get-FileHash .\release\Switchbox.exe -Algorithm SHA256
  Get-Content .\release\SHA256SUMS.txt
  ```

## Build & Run (PowerShell 5.1)

```powershell
# Run security, crypto, and launcher tests (works 100% offline)
dotnet run --project .\tests\Switchbox.Tests\Switchbox.Tests.csproj -c Release

# Build portable single-file release\Switchbox.exe + SHA256SUMS.txt
.\scripts\build-release.ps1
```

## Shortcuts
- `Ctrl + 1` — Copy selected account Login (auto-wiping clipboard)
- `Ctrl + 2` — Copy selected account Password (auto-wiping clipboard)
- `Ctrl + N` — Add account
- `Ctrl + L` — Lock vault immediately
- `Esc` — Clear active secret from clipboard / cancel Battle.net auto-login

---

## Downloads & License

- **Latest Portable Windows Release (`v1.6.0` + `SHA256SUMS.txt`):** [**GitHub Releases**](https://github.com/ghostarun/Switchbox/releases/latest)
- **Release History & Patch Logs:** [**CHANGELOG.md**](./CHANGELOG.md) · [**docs/patches/**](./docs/patches/README.md)
- **License:** [MIT License](./LICENSE)

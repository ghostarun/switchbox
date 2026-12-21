using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using CreepyVault;

internal static class TestRunner
{
    private static int _passed;
    private static int _failed;

    [STAThread]
    private static int Main(string[] args)
    {
        if (args.Length > 0 && args[0] == "--live-bnet-stress")
            return RunLiveBattleNetStressTest();

        Console.WriteLine("Switchbox Security, Crypto & Launcher Test Suite");
        Console.WriteLine("--------------------------------------------------");

        Run("Zero-network static source & csproj audit", TestZeroNetworkAudit);
        Run("Vault round-trip: Master Passphrase (AES-256-GCM + PBKDF2)", () => TestVaultRoundTrip(UnlockMode.MasterPassphrase, "CreepyWatch-Pass!99"));
        Run("Vault round-trip: Windows DPAPI (Zero-Password)", () => TestVaultRoundTrip(UnlockMode.WindowsDpapi, null));
        Run("Vault round-trip: Passphrase + Windows DPAPI (Double-Locked)", () => TestVaultRoundTrip(UnlockMode.PassphraseAndDpapi, "DoubleLock#2026"));
        Run("Vault round-trip: PIN + Windows DPAPI (4–12 digits)", () => TestVaultRoundTrip(UnlockMode.PinAndDpapi, "482910"));
        Run("PIN validation enforces 4–12 ASCII digits only", TestPinValidation);
        Run("Vault rejects wrong passphrase", TestWrongPassphraseRejected);
        Run("Vault AAD rejects header mode tampering", TestHeaderTamperingRejected);
        Run("Vault GCM rejects ciphertext bit-flip", TestCiphertextTamperingRejected);
        Run("Vault re-keying across all unlock modes preserves accounts", TestModeMigrationAndRekey);
        Run("VaultSession.Dispose zeroes password & passphrase memory", TestMemoryWipeOnDispose);
        Run("Vault atomic save leaves no plaintext or .tmp file", TestNoPlaintextOnDisk);
        Run("Preflight game guard blocks Overwatch, Valorant, and LoL", TestPreflightGameGuard);
        Run("Battle.net SavedAccountNames prefill preserves config & disables AutoLogin", TestBattleNetConfigPrefill);
        Run("Battle.net UnifiedAuth login cache reset clears only common session state", TestBattleNetUnifiedAuthCacheReset);
        Run("Battle.net UnifiedAuth log parser detects all login stages", TestBattleNetAutoLoginLogParser);
        Run("Battle.net log snapshot ignores closing previous log and detects new log", TestBattleNetLogSnapshotIgnoresClosingPreviousLog);
        Run("Battle.net 4-account sequential swap log state machine", TestBattleNetFourCycleSequentialSwitches);
        Run("VaultSettings persists AutoSubmitBattleNetLogin toggle", TestVaultSettingsAutoSubmitPersistence);
        Run("AccountRecord UsePasskey persists across vault save and portable backup", TestAccountUsePasskeyPersistence);
        Run("Portable .cvbak backup exports DPAPI vault and merges cleanly on another PC", TestPortableBackupExportAndImportMerge);
        Run("RiotClientInstalls.json parser resolves custom drive install path", TestRiotInstallsParser);
        Run("SecureClipboard sets anti-history flags and sequence-checked wipe", TestSecureClipboard);

        Console.WriteLine("--------------------------------------------------");
        Console.WriteLine($"RESULT: {_passed}/{_passed + _failed} PASS");
        return _failed == 0 ? 0 : 1;
    }

    private static void Run(string name, Action test)
    {
        try
        {
            test();
            _passed++;
            Console.WriteLine($"[PASS] {name}");
        }
        catch (Exception ex)
        {
            _failed++;
            Console.WriteLine($"[FAIL] {name} -> {ex.Message}");
        }
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition) throw new Exception(message);
    }

    private static string MakeTempDir()
    {
        string dir = Path.Combine(Path.GetTempPath(), "CreepyVaultTests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        return dir;
    }

    private static void TestZeroNetworkAudit()
    {
        string repoRoot = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));
        string srcDir = Path.Combine(repoRoot, "src", "Switchbox");
        Assert(Directory.Exists(srcDir), $"Source dir not found: {srcDir}");

        string[] forbidden =
        [
            "System.Net",
            "HttpClient",
            "WebClient",
            "WebRequest",
            "TcpClient",
            "UdpClient",
            "Socket",
            "WebView2",
            "PackageReference",
            "http://",
            "https://"
        ];

        var files = Directory.GetFiles(srcDir, "*.cs").Concat(Directory.GetFiles(srcDir, "*.csproj")).ToArray();
        Assert(files.Length >= 5, "Expected at least 5 source/project files to audit.");

        foreach (string file in files)
        {
            string text = File.ReadAllText(file);
            foreach (string token in forbidden)
            {
                Assert(!text.Contains(token, StringComparison.OrdinalIgnoreCase),
                    $"Forbidden token '{token}' found in {Path.GetFileName(file)}");
            }
        }
    }

    private static void TestVaultRoundTrip(UnlockMode mode, string? passphrase)
    {
        string dir = MakeTempDir();
        try
        {
            string path = Path.Combine(dir, "vault.bin");
            byte[] passBytes = passphrase is null ? Array.Empty<byte>() : Encoding.UTF8.GetBytes(passphrase);

            using (var session = new VaultSession { Mode = mode })
            {
                if (passBytes.Length > 0) session.SetSessionPassphrase(passBytes);
                session.Settings.AutoLockMinutes = 5;
                session.Settings.ClipboardClearSeconds = 15;
                session.Settings.PrefillBattleNetEmail = true;

                var a1 = new AccountRecord
                {
                    Platform = AccountPlatform.BattleNet,
                    Label = "Main OW",
                    Handle = "ghostarun#1234",
                    Login = "main@creepywatch.local",
                    Notes = "Tank Main"
                };
                a1.SetPasswordChars("S3cret!OW#2026".AsSpan());

                var a2 = new AccountRecord
                {
                    Platform = AccountPlatform.Riot,
                    Label = "Valo Alt",
                    Handle = "ghost#CW",
                    Login = "ghost_alt_riot",
                    Notes = "Ascendant"
                };
                a2.SetPasswordChars("Riot$AltPass99".AsSpan());

                session.Accounts.Add(a1);
                session.Accounts.Add(a2);
                VaultStore.Save(path, session);
            }

            Assert(VaultStore.PeekUnlockMode(path) == mode, "PeekUnlockMode mismatch.");

            using var loaded = VaultStore.Load(path, passBytes);
            Assert(loaded.Mode == mode, "Loaded mode mismatch.");
            Assert(loaded.Settings.AutoLockMinutes == 5, "AutoLockMinutes mismatch.");
            Assert(loaded.Settings.ClipboardClearSeconds == 15, "ClipboardClearSeconds mismatch.");
            Assert(loaded.Accounts.Count == 2, "Account count mismatch.");
            Assert(loaded.Accounts[0].Label == "Main OW", "Account 0 label mismatch.");
            Assert(Encoding.UTF8.GetString(loaded.Accounts[0].PasswordUtf8) == "S3cret!OW#2026", "Account 0 password mismatch.");
            Assert(loaded.Accounts[1].Platform == AccountPlatform.Riot, "Account 1 platform mismatch.");
            Assert(Encoding.UTF8.GetString(loaded.Accounts[1].PasswordUtf8) == "Riot$AltPass99", "Account 1 password mismatch.");
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    private static void TestPinValidation()
    {
        Assert(!VaultStore.IsValidPin(""), "Empty PIN must be rejected.");
        Assert(!VaultStore.IsValidPin("123"), "3-digit PIN must be rejected.");
        Assert(VaultStore.IsValidPin("1234"), "4-digit PIN must be accepted.");
        Assert(VaultStore.IsValidPin("123456789012"), "12-digit PIN must be accepted.");
        Assert(!VaultStore.IsValidPin("1234567890123"), "13-digit PIN must be rejected.");
        Assert(!VaultStore.IsValidPin("12a4"), "Non-digit PIN must be rejected.");
    }

    private static void TestWrongPassphraseRejected()
    {
        string dir = MakeTempDir();
        try
        {
            string path = Path.Combine(dir, "vault.bin");
            using (var s = new VaultSession { Mode = UnlockMode.PassphraseAndDpapi })
            {
                s.SetSessionPassphrase("Correct-Horse-99"u8);
                VaultStore.Save(path, s);
            }

            bool threw = false;
            try
            {
                using var _ = VaultStore.Load(path, "Wrong-Horse-99"u8);
            }
            catch (CryptographicException)
            {
                threw = true;
            }
            Assert(threw, "Expected CryptographicException for wrong passphrase.");
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    private static void TestHeaderTamperingRejected()
    {
        string dir = MakeTempDir();
        try
        {
            string path = Path.Combine(dir, "vault.bin");
            using (var s = new VaultSession { Mode = UnlockMode.MasterPassphrase })
            {
                s.SetSessionPassphrase("Passphrase-AAD-Test"u8);
                VaultStore.Save(path, s);
            }

            byte[] bytes = File.ReadAllBytes(path);
            bytes[6] ^= 0x01; // Flip bit inside PBKDF2 iteration header field (covered by AAD)
            File.WriteAllBytes(path, bytes);

            bool threw = false;
            try
            {
                using var _ = VaultStore.Load(path, "Passphrase-AAD-Test"u8);
            }
            catch (CryptographicException)
            {
                threw = true;
            }
            Assert(threw, "Expected CryptographicException when header AAD is tampered.");
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    private static void TestCiphertextTamperingRejected()
    {
        string dir = MakeTempDir();
        try
        {
            string path = Path.Combine(dir, "vault.bin");
            using (var s = new VaultSession { Mode = UnlockMode.WindowsDpapi })
            {
                VaultStore.Save(path, s);
            }

            byte[] bytes = File.ReadAllBytes(path);
            bytes[^1] ^= 0xFF;
            File.WriteAllBytes(path, bytes);

            bool threw = false;
            try
            {
                using var _ = VaultStore.Load(path, ReadOnlySpan<byte>.Empty);
            }
            catch (CryptographicException)
            {
                threw = true;
            }
            Assert(threw, "Expected CryptographicException on tampered ciphertext.");
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    private static void TestModeMigrationAndRekey()
    {
        string dir = MakeTempDir();
        try
        {
            string path = Path.Combine(dir, "vault.bin");
            using (var s = new VaultSession { Mode = UnlockMode.WindowsDpapi })
            {
                var acc = new AccountRecord { Label = "Alt1", Login = "alt@example.com" };
                acc.SetPasswordChars("InitialPass!".AsSpan());
                s.Accounts.Add(acc);
                VaultStore.Save(path, s);
            }

            // Migrate DPAPI -> PassphraseAndDpapi
            using (var loaded = VaultStore.Load(path, ReadOnlySpan<byte>.Empty))
            {
                loaded.Mode = UnlockMode.PassphraseAndDpapi;
                loaded.SetSessionPassphrase("NewDoublePass!22"u8);
                VaultStore.Save(path, loaded);
            }

            // Migrate PassphraseAndDpapi -> MasterPassphrase
            using (var loaded2 = VaultStore.Load(path, "NewDoublePass!22"u8))
            {
                Assert(loaded2.Accounts.Count == 1, "Account lost after first migration.");
                loaded2.Mode = UnlockMode.MasterPassphrase;
                loaded2.SetSessionPassphrase("PurePassOnly!33"u8);
                VaultStore.Save(path, loaded2);
            }

            using var finalSession = VaultStore.Load(path, "PurePassOnly!33"u8);
            Assert(finalSession.Mode == UnlockMode.MasterPassphrase, "Final mode mismatch.");
            Assert(Encoding.UTF8.GetString(finalSession.Accounts[0].PasswordUtf8) == "InitialPass!", "Password corrupted during rekey.");
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    private static void TestMemoryWipeOnDispose()
    {
        var session = new VaultSession { Mode = UnlockMode.MasterPassphrase };
        session.SetSessionPassphrase("SuperSecretMaster!"u8);
        var acc = new AccountRecord { Label = "WipeCheck" };
        acc.SetPasswordChars("TopSecretPw#77".AsSpan());
        session.Accounts.Add(acc);

        Assert(acc.HasPassword, "Expected password before dispose.");
        session.Dispose();

        Assert(!acc.HasPassword, "Expected password cleared after dispose.");
        Assert(session.Accounts.Count == 0, "Expected accounts list cleared.");
        Assert(session.GetPassphraseUtf8().IsEmpty, "Expected session passphrase cleared.");
    }

    private static void TestNoPlaintextOnDisk()
    {
        string dir = MakeTempDir();
        try
        {
            string path = Path.Combine(dir, "vault.bin");
            const string uniqueSecret = "ULTRA_UNIQUE_PLAINTEXT_SENTINEL_991827";
            using (var s = new VaultSession { Mode = UnlockMode.MasterPassphrase })
            {
                s.SetSessionPassphrase("DiskCheckPass!1"u8);
                var acc = new AccountRecord { Label = "Sentinel", Login = "sentinel@test.local" };
                acc.SetPasswordChars(uniqueSecret.AsSpan());
                s.Accounts.Add(acc);
                VaultStore.Save(path, s);
            }

            Assert(!File.Exists(path + ".tmp"), "Leftover .tmp file found.");
            string rawAscii = Encoding.Latin1.GetString(File.ReadAllBytes(path));
            Assert(!rawAscii.Contains(uniqueSecret, StringComparison.Ordinal), "Plaintext password leaked to disk!");
            Assert(!rawAscii.Contains("sentinel@test.local", StringComparison.Ordinal), "Plaintext login leaked to disk!");
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    private static void TestPreflightGameGuard()
    {
        Assert(LauncherGuard.FindActiveGameProcess(() => ["explorer", "Discord"]) is null, "False positive when no game running.");
        Assert(LauncherGuard.FindActiveGameProcess(() => ["explorer", "Overwatch"]) == "Overwatch.exe", "Did not detect Overwatch.");
        Assert(LauncherGuard.FindActiveGameProcess(() => ["VALORANT-Win64-Shipping"]) == "VALORANT-Win64-Shipping.exe", "Did not detect Valorant.");
        Assert(LauncherGuard.FindActiveGameProcess(() => ["League of Legends"]) == "League of Legends.exe", "Did not detect League of Legends.");
        Assert(LauncherGuard.FindActiveGameProcess(() => ["LeagueClientUx"]) == "LeagueClientUx.exe", "Did not detect LeagueClientUx.");
    }

    private static void TestBattleNetConfigPrefill()
    {
        string dir = MakeTempDir();
        try
        {
            string cfgPath = Path.Combine(dir, "Battle.net.config");
            File.WriteAllText(cfgPath, """
            {
              "Client": {
                "AutoLogin": "true",
                "SavedAccountNames": "old1@test.com,alt@test.com,old2@test.com"
              },
              "Games": {
                "pro": { "CustomKey": 42 }
              }
            }
            """);

            bool ok = LauncherGuard.TryPrefillBattleNetConfig(cfgPath, "alt@test.com");
            Assert(ok, "TryPrefillBattleNetConfig returned false.");

            var root = JsonNode.Parse(File.ReadAllText(cfgPath))!.AsObject();
            Assert(root["Client"]!["SavedAccountNames"]!.GetValue<string>() == "alt@test.com,old1@test.com,old2@test.com",
                "SavedAccountNames order/dedup incorrect.");
            Assert(root["Client"]!["AutoLogin"]!.GetValue<string>() == "false", "AutoLogin not set to 'false'.");
            Assert(root["Games"]!["pro"]!["CustomKey"]!.GetValue<int>() == 42, "Unrelated config keys were not preserved.");
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    private static void TestBattleNetUnifiedAuthCacheReset()
    {
        string dir = MakeTempDir();
        try
        {
            string common = Path.Combine(dir, "common");
            string otherAcct = Path.Combine(dir, "1191019817");
            Directory.CreateDirectory(Path.Combine(common, "Network"));
            Directory.CreateDirectory(Path.Combine(common, "Session Storage"));
            Directory.CreateDirectory(Path.Combine(common, "Local Storage", "leveldb"));
            Directory.CreateDirectory(Path.Combine(common, "GPUCache"));
            Directory.CreateDirectory(Path.Combine(otherAcct, "Network"));

            string cookies = Path.Combine(common, "Network", "Cookies");
            string journal = Path.Combine(common, "Network", "Cookies-journal");
            string sessionLog = Path.Combine(common, "Session Storage", "000004.log");
            string localLog = Path.Combine(common, "Local Storage", "leveldb", "000003.log");
            string gpuData = Path.Combine(common, "GPUCache", "data_0");
            string otherCookies = Path.Combine(otherAcct, "Network", "Cookies");

            File.WriteAllText(cookies, "old-cookie");
            File.WriteAllText(journal, "old-journal");
            File.WriteAllText(sessionLog, "old-session");
            File.WriteAllText(localLog, "old-local");
            File.WriteAllText(gpuData, "keep-gpu");
            File.WriteAllText(otherCookies, "keep-other-account");

            bool cleared = LauncherGuard.TryResetBattleNetLoginCache(common);
            Assert(cleared, "Expected TryResetBattleNetLoginCache to report cleared.");
            Assert(!File.Exists(cookies), "common Cookies was not deleted.");
            Assert(!File.Exists(journal), "common Cookies-journal was not deleted.");
            Assert(!Directory.Exists(Path.Combine(common, "Session Storage")), "common Session Storage was not deleted.");
            Assert(!Directory.Exists(Path.Combine(common, "Local Storage")), "common Local Storage was not deleted.");
            Assert(File.Exists(gpuData), "GPUCache should be preserved.");
            Assert(File.Exists(otherCookies), "Per-account numeric cache should be preserved.");
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    private static void TestBattleNetAutoLoginLogParser()
    {
        Assert(BattleNetAutoLogin.ParseLogChunk("D [UnifiedAuth] UAuth: finished loading. statusCode=200 state=Login")
            == BattleNetAuthStage.EmailReady, "Expected EmailReady.");
        Assert(BattleNetAutoLogin.ParseLogChunk("D [UnifiedAuth] UAuth: login submitted")
            == BattleNetAuthStage.LoginSubmitted, "Expected LoginSubmitted.");
        Assert(BattleNetAutoLogin.ParseLogChunk("D [UnifiedAuth] UAuth: finished loading. statusCode=200 state=LoginCredential")
            == BattleNetAuthStage.PasswordReady, "Expected PasswordReady.");
        Assert(BattleNetAutoLogin.ParseLogChunk("D [UnifiedAuth] UAuth: finished loading. statusCode=200 state=Authenticator")
            == BattleNetAuthStage.Authenticator, "Expected Authenticator.");
        Assert(BattleNetAutoLogin.ParseLogChunk("E [UnifiedAuth] UAuth: login error: errorCode=INVALID_PASSWORD")
            == BattleNetAuthStage.InvalidPassword, "Expected InvalidPassword.");
        Assert(BattleNetAutoLogin.ParseLogChunk(
            "E [UnifiedAuth] UAuth: login error: errorCode=INVALID_PASSWORD\nD [UnifiedAuth] UAuth: finished loading. statusCode=200 state=LoginCredential")
            == BattleNetAuthStage.InvalidPassword, "INVALID_PASSWORD must not be overwritten by subsequent LoginCredential reload.");
        Assert(BattleNetAutoLogin.ParseLogChunk("D [UnifiedAuth] UAuth: web login complete, beginning connection.")
            == BattleNetAuthStage.Completed, "Expected Completed.");
    }

    private static void TestBattleNetLogSnapshotIgnoresClosingPreviousLog()
    {
        string dir = MakeTempDir();
        try
        {
            string oldLog = Path.Combine(dir, "battle.net-20261216T221710.517463.log");
            File.WriteAllText(oldLog, "old closing Battle.net session\n");

            // Snapshot right before relaunch
            var snapshot = LauncherGuard.SnapshotBattleNetLogs(dir);

            // Simulate old Battle.net flushing right before exit
            File.AppendAllText(oldLog, "final shutdown flush\n");
            Assert(BattleNetAutoLogin.FindNewBattleNetLog(dir, snapshot) is null,
                "FindNewBattleNetLog must NOT match a pre-existing closing log!");

            // Simulate new Battle.net creating its log (even with 0 bytes initially)
            string newLog = Path.Combine(dir, "battle.net-20261216T221735.137926.log");
            File.WriteAllText(newLog, string.Empty);

            string? detected = BattleNetAutoLogin.FindNewBattleNetLog(dir, snapshot);
            Assert(string.Equals(detected, newLog, StringComparison.OrdinalIgnoreCase),
                $"Expected new log {newLog}, got {detected}");
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    private static void TestBattleNetFourCycleSequentialSwitches()
    {
        string dir = MakeTempDir();
        try
        {
            string[] accounts = ["Main", "Kuhaku", "oppai", "hisnuts"];
            for (int cycle = 0; cycle < accounts.Length; cycle++)
            {
                var pre = LauncherGuard.SnapshotBattleNetLogs(dir);
                Assert(BattleNetAutoLogin.FindNewBattleNetLog(dir, pre) is null, $"Cycle {cycle}: unexpected pre-existing match.");

                string cycleLog = Path.Combine(dir, $"battle.net-20261217T03000{cycle}.000000.log");
                File.WriteAllText(cycleLog, "D [UnifiedAuth] UAuth: finished loading. statusCode=200 state=Login\n");

                string? picked = BattleNetAutoLogin.FindNewBattleNetLog(dir, pre);
                Assert(string.Equals(picked, cycleLog, StringComparison.OrdinalIgnoreCase), $"Cycle {cycle}: wrong log picked.");
                Assert(BattleNetAutoLogin.ParseLogChunk(File.ReadAllText(cycleLog)) == BattleNetAuthStage.EmailReady,
                    $"Cycle {cycle}: EmailReady not detected.");

                File.AppendAllText(cycleLog, "D [UnifiedAuth] UAuth: login submitted\n");
                File.AppendAllText(cycleLog, "D [UnifiedAuth] UAuth: finished loading. statusCode=200 state=LoginCredential\n");
                Assert(BattleNetAutoLogin.ParseLogChunk(File.ReadAllText(cycleLog)) == BattleNetAuthStage.PasswordReady,
                    $"Cycle {cycle}: PasswordReady not detected.");

                string finalLine = cycle switch
                {
                    1 => "D [UnifiedAuth] UAuth: finished loading. statusCode=200 state=Authenticator\n",
                    2 => "E [UnifiedAuth] UAuth: login error: errorCode=INVALID_PASSWORD\n",
                    _ => "D [UnifiedAuth] UAuth: web login complete, beginning connection.\n"
                };
                File.AppendAllText(cycleLog, finalLine);
                var expected = cycle switch
                {
                    1 => BattleNetAuthStage.Authenticator,
                    2 => BattleNetAuthStage.InvalidPassword,
                    _ => BattleNetAuthStage.Completed
                };
                Assert(BattleNetAutoLogin.ParseLogChunk(File.ReadAllText(cycleLog)) == expected,
                    $"Cycle {cycle}: expected {expected}.");
            }
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    private static void TestVaultSettingsAutoSubmitPersistence()
    {
        string dir = MakeTempDir();
        try
        {
            string path = Path.Combine(dir, "vault.bin");
            using (var s = new VaultSession { Mode = UnlockMode.WindowsDpapi })
            {
                Assert(!s.Settings.AutoSubmitBattleNetLogin, "Expected AutoSubmitBattleNetLogin default false (opt-in).");
                Assert(!s.Settings.PrefillBattleNetEmail, "Expected PrefillBattleNetEmail default false (opt-in).");
                s.Settings.AutoSubmitBattleNetLogin = true;
                s.Settings.PrefillBattleNetEmail = true;
                VaultStore.Save(path, s);
            }

            using var loaded = VaultStore.Load(path, ReadOnlySpan<byte>.Empty);
            Assert(loaded.Settings.AutoSubmitBattleNetLogin, "AutoSubmitBattleNetLogin = true was not persisted.");
            Assert(loaded.Settings.PrefillBattleNetEmail, "PrefillBattleNetEmail = true was not persisted.");
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    private static void TestPortableBackupExportAndImportMerge()
    {
        string dir = MakeTempDir();
        try
        {
            string backupPath = Path.Combine(dir, "portable.cvbak");
            using var source = new VaultSession { Mode = UnlockMode.WindowsDpapi };
            var a1 = new AccountRecord { Platform = AccountPlatform.BattleNet, Label = "Main", Login = "main@test.local" };
            a1.SetPasswordChars("BnetPass!1".AsSpan());
            var a2 = new AccountRecord { Platform = AccountPlatform.Riot, Label = "Valo", Login = "riot_user" };
            a2.SetPasswordChars("RiotPass!2".AsSpan());
            source.Accounts.Add(a1);
            source.Accounts.Add(a2);

            VaultStore.ExportPortableBackup(backupPath, source, "PortableBackup#2026"u8);
            Assert(VaultStore.PeekUnlockMode(backupPath) == UnlockMode.MasterPassphrase, "Backup must be MasterPassphrase (cross-PC portable).");

            // Simulate importing on another PC into a fresh vault
            using var target = new VaultSession { Mode = UnlockMode.WindowsDpapi };
            using (var imported = VaultStore.ImportPortableBackup(backupPath, "PortableBackup#2026"u8))
            {
                int merged = VaultStore.MergeAccounts(target, imported);
                Assert(merged == 2 && target.Accounts.Count == 2, "Expected 2 accounts merged.");
                Assert(Encoding.UTF8.GetString(target.Accounts[0].PasswordUtf8) == "BnetPass!1", "Bnet password mismatch.");
                Assert(Encoding.UTF8.GetString(target.Accounts[1].PasswordUtf8) == "RiotPass!2", "Riot password mismatch.");
            }

            // Re-importing the same backup must deduplicate (still 2 accounts)
            using (var imported2 = VaultStore.ImportPortableBackup(backupPath, "PortableBackup#2026"u8))
            {
                VaultStore.MergeAccounts(target, imported2);
                Assert(target.Accounts.Count == 2, "Duplicate accounts created on re-import.");
            }
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    private static void TestAccountUsePasskeyPersistence()
    {
        string dir = MakeTempDir();
        try
        {
            string vaultPath = Path.Combine(dir, "vault.bin");
            string backupPath = Path.Combine(dir, "passkey.cvbak");
            using (var session = new VaultSession { Mode = UnlockMode.WindowsDpapi })
            {
                session.Accounts.Add(new AccountRecord
                {
                    Platform = AccountPlatform.BattleNet,
                    Label = "MainPasskey",
                    Handle = "ghostarun#1234",
                    Login = "main@example.com",
                    UsePasskey = true
                });
                VaultStore.Save(vaultPath, session);
                VaultStore.ExportPortableBackup(backupPath, session, "PasskeyBackup!2026"u8);
            }

            using (var loaded = VaultStore.Load(vaultPath, ReadOnlySpan<byte>.Empty))
            {
                Assert(loaded.Accounts.Count == 1, "Expected 1 account after vault reload.");
                Assert(loaded.Accounts[0].UsePasskey, "UsePasskey did not persist in vault.bin.");
                Assert(!loaded.Accounts[0].HasPassword, "Passkey account should not require a password.");
            }

            using var target = new VaultSession { Mode = UnlockMode.WindowsDpapi };
            using (var imported = VaultStore.ImportPortableBackup(backupPath, "PasskeyBackup!2026"u8))
            {
                VaultStore.MergeAccounts(target, imported);
                Assert(target.Accounts.Count == 1 && target.Accounts[0].UsePasskey, "UsePasskey did not persist through portable .cvbak backup.");
            }
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    private static void TestRiotInstallsParser()
    {
        string dir = MakeTempDir();
        try
        {
            string jsonPath = Path.Combine(dir, "RiotClientInstalls.json");
            File.WriteAllText(jsonPath, """
            {
              "rc_default": "D:/Riot Games/Riot Client/RiotClientServices.exe",
              "rc_live": "D:/Riot Games/Riot Client/RiotClientServices.exe"
            }
            """);

            string? resolved = LauncherGuard.ParseRiotClientInstallPath(jsonPath);
            Assert(resolved == @"D:\Riot Games\Riot Client\RiotClientServices.exe", $"Unexpected Riot path: {resolved}");
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    private static void TestSecureClipboard()
    {
        var clip = new SecureClipboard();
        bool copied = clip.CopySecretText("CreepyVault_ClipTest_42");
        Assert(copied, "Failed to copy secret to Windows clipboard.");
        Assert(clip.HasActiveSecret, "Expected HasActiveSecret = true after copy.");
        Assert(Clipboard.GetText() == "CreepyVault_ClipTest_42", "Clipboard text mismatch.");

        // Verify anti-history clipboard formats are present
        uint fmtHist = RegisterClipboardFormat("CanIncludeInClipboardHistory");
        uint fmtCloud = RegisterClipboardFormat("CanUploadToCloudClipboard");
        uint fmtExcl = RegisterClipboardFormat("ExcludeClipboardContentFromMonitorProcessing");
        Assert(IsClipboardFormatAvailable(fmtHist), "CanIncludeInClipboardHistory format missing.");
        Assert(IsClipboardFormatAvailable(fmtCloud), "CanUploadToCloudClipboard format missing.");
        Assert(IsClipboardFormatAvailable(fmtExcl), "ExcludeClipboardContentFromMonitorProcessing format missing.");

        // Verify owned wipe clears it
        bool wiped = clip.ClearIfOwned();
        Assert(wiped, "Expected ClearIfOwned to clear our secret.");
        Assert(string.IsNullOrEmpty(Clipboard.GetText()), "Clipboard should be empty after ClearIfOwned.");

        // Verify ClearIfOwned does NOT clobber user's subsequent copy
        Assert(clip.CopySecretText("TempSecret"), "Second copy failed.");
        Clipboard.SetText("UserCopiedSomethingElse");
        Assert(!clip.HasActiveSecret, "Expected HasActiveSecret = false after external clipboard write.");
        Assert(!clip.ClearIfOwned(), "ClearIfOwned should return false when clipboard changed externally.");
        Assert(Clipboard.GetText() == "UserCopiedSomethingElse", "External clipboard content was clobbered!");
        Clipboard.Clear();
    }

    private static int RunLiveBattleNetStressTest()
    {
        if (LauncherGuard.FindActiveGameProcess() is { } activeGame)
        {
            Console.WriteLine($"ABORT: Active game running ({activeGame})");
            return 1;
        }

        Console.WriteLine("CreepyVault LIVE 3-Cycle Battle.net Stress Test (zero real credentials)");
        Console.WriteLine("-----------------------------------------------------------------------");
        string logsDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Battle.net", "Logs");
        string commonDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Battle.net", "BrowserCaches", "common");
        var settings = new VaultSettings { PrefillBattleNetEmail = false, AutoSubmitBattleNetLogin = true };
        var dummyAccount = new AccountRecord { Platform = AccountPlatform.BattleNet, Label = "SmokeProbe", Login = "" };
        var clip = new SecureClipboard();

        try
        {
            for (int cycle = 1; cycle <= 3; cycle++)
            {
                var sw = System.Diagnostics.Stopwatch.StartNew();
                // PrefillBattleNetEmail=true with empty Login resets common cache cleanly WITHOUT touching Battle.net.config
                var res = LauncherGuard.SafeSwitch(dummyAccount, new VaultSettings { PrefillBattleNetEmail = true });
                Assert(res.Ok && res.PreExistingBattleNetLogs is not null, $"Cycle {cycle}: SafeSwitch failed -> {res.Message}");

                string? newLog = null;
                long offset = 0;
                IntPtr hwnd = IntPtr.Zero;
                BattleNetAuthStage stage = BattleNetAuthStage.None;
                var dl = DateTime.UtcNow.AddSeconds(20);

                while (DateTime.UtcNow < dl)
                {
                    if (newLog is null) newLog = BattleNetAutoLogin.FindNewBattleNetLog(logsDir, res.PreExistingBattleNetLogs!);
                    if (newLog is not null)
                    {
                        using var fs = new FileStream(newLog, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                        if (fs.Length > offset)
                        {
                            fs.Seek(offset, SeekOrigin.Begin);
                            using var sr = new StreamReader(fs, Encoding.UTF8, leaveOpen: true);
                            var s = BattleNetAutoLogin.ParseLogChunk(sr.ReadToEnd());
                            offset = fs.Position;
                            if (s != BattleNetAuthStage.None) stage = s;
                        }
                        if (stage == BattleNetAuthStage.EmailReady)
                        {
                            hwnd = BattleNetAutoLogin.FindBattleNetLoginWindow();
                            if (hwnd != IntPtr.Zero && BattleNetAutoLogin.IsLoginWindowExpanded(hwnd)) break;
                        }
                    }
                    Thread.Sleep(140);
                }

                Assert(newLog is not null, $"Cycle {cycle}: New log not detected.");
                Assert(stage == BattleNetAuthStage.EmailReady, $"Cycle {cycle}: Expected EmailReady, got {stage}.");
                Assert(hwnd != IntPtr.Zero && BattleNetAutoLogin.IsLoginWindowExpanded(hwnd), $"Cycle {cycle}: Login window not expanded.");

                Thread.Sleep(500);
                bool focused = BattleNetAutoLogin.BringWindowToFront(hwnd);
                Console.WriteLine($"[PASS] Cycle {cycle}/3: NewLog={Path.GetFileName(newLog)} | Stage={stage} | Expanded=True | Focused={focused} | {sw.ElapsedMilliseconds}ms");
                Assert(focused, $"Cycle {cycle}: BringWindowToFront failed.");

                if (cycle == 3)
                {
                    // End-to-end BattleNetAutoLogin email submit test using harmless dummy email + empty password stop check
                    using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
                    var autoRes = BattleNetAutoLogin.CompleteLoginAsync(
                        "SmokeProbe",
                        "creepyvault.smoketest@example.com",
                        Encoding.UTF8.GetBytes("DummyInvalidPasswordCheck!1"),
                        clip,
                        res.PreExistingBattleNetLogs!,
                        BattleNetAutoLogin.BringWindowToFront,
                        msg => Console.WriteLine($"       [auto-login] {msg}"),
                        cts.Token).GetAwaiter().GetResult();

                    Console.WriteLine($"[LIVE] Cycle 3 Full Auto-Login Pipeline Result: Ok={autoRes.Ok} | {autoRes.Message}");
                    // Even for a non-existent email or invalid password, reaching Password screen OR getting Blizzard's response proves full Email->Continue->Password submission!
                    Assert(!autoRes.Message.Contains("Timed out", StringComparison.OrdinalIgnoreCase) &&
                           !autoRes.Message.Contains("Could not focus", StringComparison.OrdinalIgnoreCase),
                        $"Cycle 3 auto-login failed to drive Battle.net UI: {autoRes.Message}");
                }
            }

            Console.WriteLine("-----------------------------------------------------------------------");
            Console.WriteLine("LIVE 3-CYCLE STRESS TEST: 3/3 PASS");
            return 0;
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[FAIL] {ex.Message}");
            return 1;
        }
        finally
        {
            clip.ClearIfOwned();
            // Cleanly close Battle.net and wipe dummy smoke cookie
            foreach (var p in System.Diagnostics.Process.GetProcessesByName("Battle.net"))
            {
                try { p.CloseMainWindow(); if (!p.WaitForExit(2000)) p.Kill(); } catch { } finally { p.Dispose(); }
            }
            Thread.Sleep(300);
            LauncherGuard.TryResetBattleNetLoginCache(commonDir);
        }
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern uint RegisterClipboardFormat(string lpszFormat);

    [DllImport("user32.dll")]
    private static extern bool IsClipboardFormatAvailable(uint format);
}

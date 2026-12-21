using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Win32;

namespace CreepyVault;

internal sealed record SwitchResult(bool Ok, string Message, IReadOnlySet<string>? PreExistingBattleNetLogs = null);

internal static class LauncherGuard
{
    internal static readonly string[] ProtectedGameProcessNames =
    [
        "Overwatch",
        "VALORANT-Win64-Shipping",
        "VALORANT",
        "League of Legends",
        "LeagueClientUx"
    ];

    public static string? FindActiveGameProcess(Func<IEnumerable<string>>? processNameProvider = null)
    {
        IEnumerable<string> running = processNameProvider is not null
            ? processNameProvider()
            : EnumerateRunningProcessNames();

        foreach (string procName in running)
        {
            foreach (string guarded in ProtectedGameProcessNames)
            {
                if (string.Equals(procName, guarded, StringComparison.OrdinalIgnoreCase))
                    return $"{guarded}.exe";
            }
        }
        return null;
    }

    private static IEnumerable<string> EnumerateRunningProcessNames()
    {
        var names = new List<string>();
        foreach (var proc in Process.GetProcesses())
        {
            try { names.Add(proc.ProcessName); }
            catch { /* Access denied or exited */ }
            finally { proc.Dispose(); }
        }
        return names;
    }

    public static string? ResolveLauncherPath(AccountPlatform platform, VaultSettings settings)
    {
        return platform switch
        {
            AccountPlatform.BattleNet => ResolveBattleNetPath(settings.CustomBattleNetPath),
            AccountPlatform.Riot => ResolveRiotClientPath(settings.CustomRiotClientPath),
            _ => null
        };
    }

    private static string? ResolveBattleNetPath(string? customPath)
    {
        if (!string.IsNullOrWhiteSpace(customPath) && File.Exists(customPath))
            return customPath;

        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall\Battle.net");
            if (key?.GetValue("InstallLocation") is string installDir && !string.IsNullOrWhiteSpace(installDir))
            {
                string launcher = Path.Combine(installDir, "Battle.net Launcher.exe");
                if (File.Exists(launcher)) return launcher;
                string exe = Path.Combine(installDir, "Battle.net.exe");
                if (File.Exists(exe)) return exe;
            }
        }
        catch { /* Registry unavailable */ }

        string[] fallbacks =
        [
            @"C:\Program Files (x86)\Battle.net\Battle.net Launcher.exe",
            @"C:\Program Files (x86)\Battle.net\Battle.net.exe",
            @"D:\Battle.net\Battle.net Launcher.exe"
        ];
        return fallbacks.FirstOrDefault(File.Exists);
    }

    internal static string? ResolveRiotClientPath(string? customPath, string? installsJsonPath = null)
    {
        if (!string.IsNullOrWhiteSpace(customPath) && File.Exists(customPath))
            return customPath;

        string jsonPath = installsJsonPath ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
            "Riot Games",
            "RiotClientInstalls.json");

        string? fromJson = ParseRiotClientInstallPath(jsonPath);
        if (!string.IsNullOrWhiteSpace(fromJson) && File.Exists(fromJson))
            return fromJson;

        string[] fallbacks =
        [
            @"C:\Riot Games\Riot Client\RiotClientServices.exe",
            @"D:\Riot Games\Riot Client\RiotClientServices.exe",
            @"C:\Program Files\Riot Games\Riot Client\RiotClientServices.exe"
        ];
        return fallbacks.FirstOrDefault(File.Exists);
    }

    internal static string? ParseRiotClientInstallPath(string installsJsonPath)
    {
        if (!File.Exists(installsJsonPath)) return null;
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(installsJsonPath));
            var root = doc.RootElement;
            foreach (string key in new[] { "rc_live", "rc_default" })
            {
                if (root.TryGetProperty(key, out var val) && val.ValueKind == JsonValueKind.String)
                {
                    string? raw = val.GetString();
                    if (!string.IsNullOrWhiteSpace(raw))
                        return raw.Replace('/', Path.DirectorySeparatorChar);
                }
            }
        }
        catch { /* Ignore malformed install manifest */ }
        return null;
    }

    public static SwitchResult SafeSwitch(AccountRecord account, VaultSettings settings)
    {
        string? activeGame = FindActiveGameProcess();
        if (activeGame is not null)
        {
            return new SwitchResult(false, $"Blocked: {activeGame} is running. Close the game first.");
        }

        string? launcherPath = ResolveLauncherPath(account.Platform, settings);
        if (launcherPath is null)
        {
            string name = account.Platform == AccountPlatform.BattleNet ? "Battle.net" : "Riot Client";
            return new SwitchResult(false, $"{name} executable not found. Set its path in Settings.");
        }

        string[] launcherProcesses = account.Platform == AccountPlatform.BattleNet
            ? ["Battle.net"]
            : ["Riot Client", "RiotClientUx", "RiotClientUxRender", "RiotClientServices", "RiotClientCrashHandler"];

        CloseProcessesGracefully(launcherProcesses);

        // Re-check game guard right before relaunch in case a game started mid-cycle
        activeGame = FindActiveGameProcess();
        if (activeGame is not null)
        {
            return new SwitchResult(false, $"Aborted relaunch: {activeGame} started.");
        }

        string extraNote = string.Empty;
        if (account.Platform == AccountPlatform.BattleNet && settings.PrefillBattleNetEmail)
        {
            string bnetConfig = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                "Battle.net",
                "Battle.net.config");
            string bnetCommonCache = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "Battle.net",
                "BrowserCaches",
                "common");

            bool resetCache = TryResetBattleNetLoginCache(bnetCommonCache);
            bool prefilled = !string.IsNullOrWhiteSpace(account.Login) &&
                             TryPrefillBattleNetConfig(bnetConfig, account.Login);

            if (resetCache && prefilled) extraNote = " · login session reset";
            else if (resetCache) extraNote = " · login cookies cleared";
            else if (prefilled) extraNote = " · email prefilled";
        }

        IReadOnlySet<string>? preExistingBnetLogs = null;
        if (account.Platform == AccountPlatform.BattleNet)
        {
            preExistingBnetLogs = SnapshotBattleNetLogs();
        }

        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = launcherPath,
                WorkingDirectory = Path.GetDirectoryName(launcherPath) ?? string.Empty,
                UseShellExecute = true
            });
        }
        catch (Exception ex)
        {
            return new SwitchResult(false, $"Failed to launch client: {ex.Message}");
        }

        string clientName = account.Platform == AccountPlatform.BattleNet ? "Battle.net" : "Riot Client";
        string riotHint = account.Platform == AccountPlatform.Riot
            ? " (if auto-signed in, click Sign Out once)"
            : string.Empty;

        return new SwitchResult(true, $"Relaunched {clientName} for {account.Label}{extraNote}{riotHint}.", preExistingBnetLogs);
    }

    internal static HashSet<string> SnapshotBattleNetLogs(string? logsDirOverride = null)
    {
        string logsDir = logsDirOverride ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Battle.net",
            "Logs");
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (!Directory.Exists(logsDir)) return set;
        try
        {
            foreach (string file in Directory.GetFiles(logsDir, "battle.net-*.log"))
                set.Add(Path.GetFileName(file));
        }
        catch { /* Ignore transient IO */ }
        return set;
    }

    internal static bool TryResetBattleNetLoginCache(string commonCacheDir)
    {
        if (!Directory.Exists(commonCacheDir)) return false;
        bool clearedAny = false;

        string[] cookieFiles =
        [
            Path.Combine(commonCacheDir, "Network", "Cookies"),
            Path.Combine(commonCacheDir, "Network", "Cookies-journal")
        ];
        foreach (string file in cookieFiles)
        {
            if (TryDeleteFileWithRetry(file)) clearedAny = true;
        }

        string[] storageDirs =
        [
            Path.Combine(commonCacheDir, "Session Storage"),
            Path.Combine(commonCacheDir, "Local Storage")
        ];
        foreach (string dir in storageDirs)
        {
            if (TryDeleteDirectoryWithRetry(dir)) clearedAny = true;
        }

        return clearedAny;
    }

    private static bool TryDeleteFileWithRetry(string path)
    {
        if (!File.Exists(path)) return false;
        for (int i = 0; i < 6; i++)
        {
            try
            {
                File.Delete(path);
                return true;
            }
            catch
            {
                Thread.Sleep(100);
            }
        }
        return false;
    }

    private static bool TryDeleteDirectoryWithRetry(string path)
    {
        if (!Directory.Exists(path)) return false;
        for (int i = 0; i < 6; i++)
        {
            try
            {
                Directory.Delete(path, recursive: true);
                return true;
            }
            catch
            {
                Thread.Sleep(100);
            }
        }
        return false;
    }

    internal static bool TryPrefillBattleNetConfig(string configPath, string loginEmail)
    {
        if (string.IsNullOrWhiteSpace(loginEmail) || !File.Exists(configPath))
            return false;

        try
        {
            string raw = File.ReadAllText(configPath, Encoding.UTF8);
            JsonNode? rootNode = JsonNode.Parse(raw);
            if (rootNode is not JsonObject root || root["Client"] is not JsonObject client)
                return false;

            string existing = client["SavedAccountNames"]?.GetValue<string>() ?? string.Empty;
            var ordered = new List<string> { loginEmail.Trim() };
            foreach (string part in existing.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                if (!ordered.Any(x => string.Equals(x, part, StringComparison.OrdinalIgnoreCase)))
                    ordered.Add(part);
            }

            client["SavedAccountNames"] = string.Join(",", ordered);
            if (client["AutoLogin"] is not null)
            {
                client["AutoLogin"] = "false";
            }

            string updated = root.ToJsonString(new JsonSerializerOptions { WriteIndented = true });
            string tmp = configPath + ".cvtmp";
            File.WriteAllText(tmp, updated, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            File.Move(tmp, configPath, overwrite: true);
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static void CloseProcessesGracefully(string[] processNames)
    {
        foreach (string name in processNames)
        {
            foreach (var proc in Process.GetProcessesByName(name))
            {
                try
                {
                    if (!proc.HasExited)
                        proc.CloseMainWindow();
                }
                catch { /* Ignore already-exited or inaccessible */ }
                finally { proc.Dispose(); }
            }
        }

        var deadline = Environment.TickCount64 + 3500;
        while (Environment.TickCount64 < deadline)
        {
            if (!AnyProcessRunning(processNames)) return;
            Thread.Sleep(150);
        }

        foreach (string name in processNames)
        {
            foreach (var proc in Process.GetProcessesByName(name))
            {
                try
                {
                    if (!proc.HasExited)
                    {
                        proc.Kill(entireProcessTree: false);
                        proc.WaitForExit(1500);
                    }
                }
                catch { /* Ignore */ }
                finally { proc.Dispose(); }
            }
        }

        Thread.Sleep(250);
    }

    private static bool AnyProcessRunning(string[] processNames)
    {
        foreach (string name in processNames)
        {
            var procs = Process.GetProcessesByName(name);
            bool any = procs.Length > 0;
            foreach (var p in procs) p.Dispose();
            if (any) return true;
        }
        return false;
    }
}

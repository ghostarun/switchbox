using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

namespace CreepyVault;

internal enum BattleNetAuthStage
{
    None,
    EmailReady,
    LoginSubmitted,
    PasswordReady,
    Authenticator,
    InvalidPassword,
    Completed
}

internal static class BattleNetAutoLogin
{
    private const int MinExpandedLoginHeight = 500;

    public static async Task<SwitchResult> CompleteLoginAsync(
        string accountLabel,
        string loginEmail,
        byte[] passwordUtf8Owned,
        SecureClipboard clipboard,
        IReadOnlySet<string> preExistingLogs,
        Func<IntPtr, bool> bringToFrontOnUiThread,
        Action<string> reportStatus,
        CancellationToken ct,
        bool usePasskey = false)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(loginEmail))
                return new SwitchResult(false, "Account needs a login email saved for Battle.net auto-login.");
            if (!usePasskey && passwordUtf8Owned.Length == 0)
                return new SwitchResult(false, "Account needs a password saved (or enable Use Passkey) for Battle.net auto-login.");

            return await CompleteLoginCoreAsync(
                accountLabel,
                loginEmail,
                passwordUtf8Owned,
                clipboard,
                preExistingLogs,
                bringToFrontOnUiThread,
                reportStatus,
                ct,
                usePasskey);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(passwordUtf8Owned);
        }
    }

    private static async Task<SwitchResult> CompleteLoginCoreAsync(
        string accountLabel,
        string loginEmail,
        byte[] passwordUtf8,
        SecureClipboard clipboard,
        IReadOnlySet<string> preExistingLogs,
        Func<IntPtr, bool> bringToFrontOnUiThread,
        Action<string> reportStatus,
        CancellationToken ct,
        bool usePasskey)
    {
        string logsDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Battle.net",
            "Logs");

        string? logPath = null;
        long logOffset = 0;

        reportStatus("Waiting for Battle.net Login screen...");

        // Step 1: Wait strictly for a NEW battle.net-*.log (never a closing previous log)
        // AND for the expanded Battle.net Login window (client height >= 500)
        var step1Deadline = DateTime.UtcNow.AddSeconds(22);
        IntPtr loginHwnd = IntPtr.Zero;
        BattleNetAuthStage stage = BattleNetAuthStage.None;

        while (DateTime.UtcNow < step1Deadline)
        {
            ct.ThrowIfCancellationRequested();
            if (LauncherGuard.FindActiveGameProcess() is { } game)
                return new SwitchResult(false, $"Aborted: {game} started.");

            if (logPath is null)
                logPath = FindNewBattleNetLog(logsDir, preExistingLogs);

            if (logPath is not null)
            {
                var nextStage = ScanLogForStage(logPath, ref logOffset);
                if (nextStage != BattleNetAuthStage.None) stage = nextStage;

                if (stage == BattleNetAuthStage.EmailReady || stage == BattleNetAuthStage.PasswordReady)
                {
                    loginHwnd = FindBattleNetLoginWindow();
                    if (loginHwnd != IntPtr.Zero && IsLoginWindowExpanded(loginHwnd))
                        break;
                }
            }
            await Task.Delay(140, ct);
        }

        if (loginHwnd == IntPtr.Zero || !IsLoginWindowExpanded(loginHwnd))
            return new SwitchResult(false, "Timed out waiting for Battle.net Login window.");

        // Allow Chromium post-load layout settle
        await Task.Delay(500, ct);

        // Step 2: Refuse password-first screens (cached previous account) — never submit password into an unverified account
        if (stage == BattleNetAuthStage.PasswordReady)
            return new SwitchResult(false, "Battle.net opened a cached password screen — enable login reset or sign in manually.");

        // Email screen -> click Email input, Ctrl+A, Ctrl+V, Enter (+ Continue button fallback)
        if (stage == BattleNetAuthStage.EmailReady)
        {
            reportStatus($"Entering email for {accountLabel}...");
            if (!bringToFrontOnUiThread(loginHwnd) || !IsBattleNetLoginForeground(loginHwnd))
                return new SwitchResult(false, "Could not focus Battle.net Login — paste manually with Copy Login.");

            if (!clipboard.CopySecretText(loginEmail))
                return new SwitchResult(false, "Could not open clipboard for login email.");

            try
            {
                // Email input box center on 388x664 window (measured: y=203..242 -> 33.5%)
                ClickClientPoint(loginHwnd, 0.50, 0.335);
                await Task.Delay(120, ct);
                if (!IsBattleNetLoginForeground(loginHwnd))
                    return new SwitchResult(false, "Focus left Battle.net Login — aborted.");

                SendCtrlKey(VkA);
                await Task.Delay(60, ct);
                if (!IsBattleNetLoginForeground(loginHwnd))
                    return new SwitchResult(false, "Focus left Battle.net Login — aborted.");

                SendCtrlKey(VkV);
                await Task.Delay(140, ct);
                if (!IsBattleNetLoginForeground(loginHwnd))
                    return new SwitchResult(false, "Focus left Battle.net Login — aborted.");

                SendKey(VkReturn);
            }
            finally
            {
                await Task.Delay(200, ct);
                clipboard.ClearIfOwned();
            }

            // Wait for Password screen; fallback-click the blue Continue button if Enter didn't submit
            reportStatus("Waiting for Battle.net password screen...");
            var step2Deadline = DateTime.UtcNow.AddSeconds(14);
            bool clickedContinueFallback = false;
            bool sawEmailSubmitted = false;
            var fallbackAt = DateTime.UtcNow.AddSeconds(1.5);

            while (DateTime.UtcNow < step2Deadline)
            {
                ct.ThrowIfCancellationRequested();
                if (LauncherGuard.FindActiveGameProcess() is { } game)
                    return new SwitchResult(false, $"Aborted: {game} started.");

                var nextStage = ScanLogForStage(logPath!, ref logOffset);
                if (nextStage == BattleNetAuthStage.LoginSubmitted) sawEmailSubmitted = true;
                else if (nextStage == BattleNetAuthStage.PasswordReady)
                {
                    stage = BattleNetAuthStage.PasswordReady;
                    break;
                }
                else if (nextStage == BattleNetAuthStage.Authenticator)
                {
                    return new SwitchResult(true, "Battle.net Authenticator prompt open — approve on phone.");
                }

                if (!clickedContinueFallback && !sawEmailSubmitted && DateTime.UtcNow >= fallbackAt)
                {
                    clickedContinueFallback = true;
                    loginHwnd = FindBattleNetLoginWindow();
                    if (loginHwnd != IntPtr.Zero && bringToFrontOnUiThread(loginHwnd) && IsBattleNetLoginForeground(loginHwnd))
                    {
                        // Blue Continue button center on 388x664 window (measured: y=311..351 -> 49.8%)
                        ClickClientPoint(loginHwnd, 0.50, 0.498);
                    }
                }
                await Task.Delay(140, ct);
            }
        }

        if (stage != BattleNetAuthStage.PasswordReady)
            return new SwitchResult(false, "Battle.net password screen did not load in time (use Copy Pass).");

        // Wait for Password window layout settle
        var pwReadyDeadline = DateTime.UtcNow.AddSeconds(4);
        while (DateTime.UtcNow < pwReadyDeadline)
        {
            loginHwnd = FindBattleNetLoginWindow();
            if (loginHwnd != IntPtr.Zero && IsLoginWindowExpanded(loginHwnd)) break;
            await Task.Delay(100, ct);
        }
        await Task.Delay(500, ct);

        if (loginHwnd == IntPtr.Zero || !bringToFrontOnUiThread(loginHwnd) || !IsBattleNetLoginForeground(loginHwnd))
            return new SwitchResult(false, "Battle.net Login window not focused — paste password with Copy Pass.");

        if (LauncherGuard.FindActiveGameProcess() is { } activeGame)
            return new SwitchResult(false, $"Aborted: {activeGame} started.");

        // Step 3a: Passkey flow -> click "Use passkey" button (50% W, 83.8% H on 388x643 window) and hand off to Windows Hello
        if (usePasskey)
        {
            reportStatus($"Clicking 'Use passkey' for {accountLabel}...");
            if (!IsBattleNetLoginForeground(loginHwnd))
                return new SwitchResult(false, "Focus left Battle.net Login — aborted passkey click.");

            ClickClientPoint(loginHwnd, 0.50, 0.838);
            return new SwitchResult(true, $"Clicked 'Use passkey' for {accountLabel} — complete Windows Hello / Passkey prompt.");
        }

        // Step 3b: Password flow -> copy password to Win+V-hidden clipboard -> click Password box -> Ctrl+A -> Ctrl+V -> Enter -> wipe
        reportStatus($"Signing in to {accountLabel}...");
        if (!clipboard.CopySecretUtf8(passwordUtf8))
            return new SwitchResult(false, "Could not open clipboard for password.");

        try
        {
            // Password input box center on 388x643 window (measured: 39.8%)
            ClickClientPoint(loginHwnd, 0.50, 0.398);
            await Task.Delay(110, ct);
            if (!IsBattleNetLoginForeground(loginHwnd))
                return new SwitchResult(false, "Focus left Battle.net Login — password not pasted.");

            SendCtrlKey(VkA);
            await Task.Delay(60, ct);
            if (!IsBattleNetLoginForeground(loginHwnd))
                return new SwitchResult(false, "Focus left Battle.net Login — password not pasted.");

            SendCtrlKey(VkV);
            await Task.Delay(140, ct);
            if (!IsBattleNetLoginForeground(loginHwnd))
                return new SwitchResult(false, "Focus left Battle.net Login — aborted before Enter.");

            SendKey(VkReturn);
            await Task.Delay(300, ct);
        }
        finally
        {
            clipboard.ClearIfOwned();
        }

        // Step 4: Watch confirmation (+ 1x Log In button fallback if Enter didn't submit)
        var confirmDeadline = DateTime.UtcNow.AddSeconds(8);
        var loginBtnFallbackAt = DateTime.UtcNow.AddSeconds(1.4);
        bool clickedLoginFallback = false;
        bool sawPasswordSubmitted = false;

        while (DateTime.UtcNow < confirmDeadline)
        {
            ct.ThrowIfCancellationRequested();
            var outcome = ScanLogForStage(logPath!, ref logOffset);
            if (outcome == BattleNetAuthStage.LoginSubmitted) sawPasswordSubmitted = true;
            else if (outcome == BattleNetAuthStage.Authenticator)
                return new SwitchResult(true, $"Password submitted for {accountLabel} · approve Authenticator on phone.");
            else if (outcome == BattleNetAuthStage.InvalidPassword)
                return new SwitchResult(false, $"Battle.net rejected password for {accountLabel} — check saved credentials.");
            else if (outcome == BattleNetAuthStage.Completed)
                return new SwitchResult(true, $"Signed in to Battle.net as {accountLabel} (clipboard wiped).");

            if (!clickedLoginFallback && !sawPasswordSubmitted && DateTime.UtcNow >= loginBtnFallbackAt)
            {
                clickedLoginFallback = true;
                loginHwnd = FindBattleNetLoginWindow();
                if (loginHwnd != IntPtr.Zero && bringToFrontOnUiThread(loginHwnd) && IsBattleNetLoginForeground(loginHwnd))
                {
                    // Blue Log in button center on 388x643 window (measured: 55.0%)
                    ClickClientPoint(loginHwnd, 0.50, 0.550);
                }
            }
            await Task.Delay(180, ct);
        }

        return new SwitchResult(false, $"Submitted Battle.net login for {accountLabel}, not confirmed — check Battle.net window.");
    }

    internal static string? FindNewBattleNetLog(string logsDir, IReadOnlySet<string> preExistingLogs)
    {
        if (!Directory.Exists(logsDir)) return null;
        try
        {
            return Directory.GetFiles(logsDir, "battle.net-*.log")
                .Where(p => !preExistingLogs.Contains(Path.GetFileName(p)))
                .OrderByDescending(Path.GetFileName, StringComparer.OrdinalIgnoreCase)
                .FirstOrDefault();
        }
        catch
        {
            return null;
        }
    }

    internal static BattleNetAuthStage ParseLogChunk(string chunk)
    {
        BattleNetAuthStage latest = BattleNetAuthStage.None;
        foreach (string line in chunk.Split('\n'))
        {
            if (line.Contains("web login complete", StringComparison.OrdinalIgnoreCase) ||
                line.Contains("browser state changed: Done", StringComparison.OrdinalIgnoreCase))
            {
                return BattleNetAuthStage.Completed;
            }
            if (line.Contains("INVALID_PASSWORD", StringComparison.OrdinalIgnoreCase))
            {
                return BattleNetAuthStage.InvalidPassword;
            }
            if (line.Contains("finished loading. statusCode=200 state=Authenticator", StringComparison.OrdinalIgnoreCase))
            {
                latest = BattleNetAuthStage.Authenticator;
            }
            else if (line.Contains("finished loading. statusCode=200 state=LoginCredential", StringComparison.OrdinalIgnoreCase))
            {
                if (latest != BattleNetAuthStage.Authenticator) latest = BattleNetAuthStage.PasswordReady;
            }
            else if (line.Contains("finished loading. statusCode=200 state=Login", StringComparison.OrdinalIgnoreCase))
            {
                if (latest == BattleNetAuthStage.None || latest == BattleNetAuthStage.LoginSubmitted)
                    latest = BattleNetAuthStage.EmailReady;
            }
            else if (line.Contains("UAuth: login submitted", StringComparison.OrdinalIgnoreCase))
            {
                if (latest == BattleNetAuthStage.None) latest = BattleNetAuthStage.LoginSubmitted;
            }
        }
        return latest;
    }

    internal static bool BringWindowToFront(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero) return false;
        if (IsBattleNetLoginForeground(hwnd)) return true;

        uint currentTid = GetCurrentThreadId();
        uint targetTid = GetWindowThreadProcessId(hwnd, out _);
        IntPtr fg = GetForegroundWindow();
        uint fgTid = fg != IntPtr.Zero ? GetWindowThreadProcessId(fg, out _) : 0;

        bool attachedTarget = false;
        bool attachedFg = false;
        try
        {
            if (targetTid != 0 && targetTid != currentTid)
                attachedTarget = AttachThreadInput(currentTid, targetTid, true);
            if (fgTid != 0 && fgTid != currentTid && fgTid != targetTid)
                attachedFg = AttachThreadInput(currentTid, fgTid, true);

            ShowWindow(hwnd, SwRestore);
            BringWindowToTop(hwnd);
            SetForegroundWindow(hwnd);
        }
        finally
        {
            if (attachedFg) AttachThreadInput(currentTid, fgTid, false);
            if (attachedTarget) AttachThreadInput(currentTid, targetTid, false);
        }

        Thread.Sleep(120);
        return GetForegroundWindow() == hwnd;
    }

    internal static IntPtr FindBattleNetLoginWindow()
    {
        IntPtr found = IntPtr.Zero;
        EnumWindows((hwnd, _) =>
        {
            if (!IsWindowVisible(hwnd)) return true;
            string title = GetWindowTitle(hwnd);
            if (!string.Equals(title, "Battle.net Login", StringComparison.OrdinalIgnoreCase))
                return true;
            if (IsOwnedByBattleNet(hwnd))
            {
                found = hwnd;
                return false;
            }
            return true;
        }, IntPtr.Zero);
        return found;
    }

    internal static bool IsLoginWindowExpanded(IntPtr hwnd)
    {
        if (!GetClientRect(hwnd, out Rect rect)) return false;
        uint dpi = GetDpiForWindow(hwnd);
        double scale = dpi >= 96 ? dpi / 96.0 : 1.0;
        return rect.Bottom >= (int)(MinExpandedLoginHeight * scale) && rect.Right >= (int)(300 * scale);
    }

    private static BattleNetAuthStage ScanLogForStage(string logPath, ref long offset)
    {
        try
        {
            using var fs = new FileStream(logPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            if (fs.Length <= offset) return BattleNetAuthStage.None;
            fs.Seek(offset, SeekOrigin.Begin);
            using var reader = new StreamReader(fs, Encoding.UTF8, leaveOpen: true);
            string chunk = reader.ReadToEnd();
            offset = fs.Position;
            return ParseLogChunk(chunk);
        }
        catch
        {
            return BattleNetAuthStage.None;
        }
    }

    private static bool IsBattleNetLoginForeground(IntPtr expectedHwnd)
    {
        IntPtr fg = GetForegroundWindow();
        if (fg == IntPtr.Zero) return false;
        if (fg == expectedHwnd) return IsOwnedByBattleNet(fg);
        return string.Equals(GetWindowTitle(fg), "Battle.net Login", StringComparison.OrdinalIgnoreCase) &&
               IsOwnedByBattleNet(fg);
    }

    private static bool IsOwnedByBattleNet(IntPtr hwnd)
    {
        GetWindowThreadProcessId(hwnd, out uint pid);
        if (pid == 0) return false;
        try
        {
            using var proc = Process.GetProcessById((int)pid);
            return string.Equals(proc.ProcessName, "Battle.net", StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
    }

    private static string GetWindowTitle(IntPtr hwnd)
    {
        var sb = new StringBuilder(128);
        int len = GetWindowText(hwnd, sb, sb.Capacity);
        return len > 0 ? sb.ToString(0, len) : string.Empty;
    }

    private static void ClickClientPoint(IntPtr hwnd, double xFraction, double yFraction)
    {
        if (!GetClientRect(hwnd, out Rect rect)) return;
        var pt = new PointStruct
        {
            X = (int)Math.Round(rect.Right * xFraction),
            Y = (int)Math.Round(rect.Bottom * yFraction)
        };
        if (!ClientToScreen(hwnd, ref pt)) return;

        bool hadOrig = GetCursorPos(out PointStruct orig);
        if (!SetCursorPos(pt.X, pt.Y)) return;
        Thread.Sleep(35);

        var inputs = new Input[]
        {
            MakeMouseInput(MouseEventLeftDown),
            MakeMouseInput(MouseEventLeftUp)
        };
        SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<Input>());

        if (hadOrig)
        {
            Thread.Sleep(25);
            SetCursorPos(orig.X, orig.Y);
        }
    }

    private static void SendCtrlKey(ushort vk)
    {
        var inputs = new Input[]
        {
            MakeKeyInput(VkControl, keyUp: false),
            MakeKeyInput(vk, keyUp: false),
            MakeKeyInput(vk, keyUp: true),
            MakeKeyInput(VkControl, keyUp: true)
        };
        SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<Input>());
    }

    private static void SendKey(ushort vk)
    {
        var inputs = new Input[]
        {
            MakeKeyInput(vk, keyUp: false),
            MakeKeyInput(vk, keyUp: true)
        };
        SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<Input>());
    }

    private static Input MakeKeyInput(ushort vk, bool keyUp) => new()
    {
        type = InputKeyboard,
        u = new InputUnion
        {
            ki = new KeybdInput { wVk = vk, dwFlags = keyUp ? KeyEventKeyUp : 0 }
        }
    };

    private static Input MakeMouseInput(uint flags) => new()
    {
        type = InputMouse,
        u = new InputUnion
        {
            mi = new MouseInput { dwFlags = flags }
        }
    };

    private const int SwRestore = 9;
    private const uint InputMouse = 0;
    private const uint InputKeyboard = 1;
    private const uint KeyEventKeyUp = 0x0002;
    private const uint MouseEventLeftDown = 0x0002;
    private const uint MouseEventLeftUp = 0x0004;
    private const ushort VkReturn = 0x0D;
    private const ushort VkControl = 0x11;
    private const ushort VkA = 0x41;
    private const ushort VkV = 0x56;

    private delegate bool EnumWindowsProc(IntPtr hwnd, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential)]
    private struct Rect { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential)]
    private struct PointStruct { public int X, Y; }

    [StructLayout(LayoutKind.Sequential)]
    private struct Input { public uint type; public InputUnion u; }

    [StructLayout(LayoutKind.Explicit)]
    private struct InputUnion
    {
        [FieldOffset(0)] public MouseInput mi;
        [FieldOffset(0)] public KeybdInput ki;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MouseInput
    {
        public int dx, dy;
        public uint mouseData, dwFlags, time;
        public IntPtr dwExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct KeybdInput
    {
        public ushort wVk, wScan;
        public uint dwFlags, time;
        public IntPtr dwExtraInfo;
    }

    [DllImport("kernel32.dll")]
    private static extern uint GetCurrentThreadId();

    [DllImport("user32.dll")]
    private static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(IntPtr hWnd);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowText(IntPtr hWnd, StringBuilder lpString, int nMaxCount);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

    [DllImport("user32.dll")]
    private static extern bool AttachThreadInput(uint idAttach, uint idAttachTo, bool fAttach);

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool BringWindowToTop(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

    [DllImport("user32.dll")]
    private static extern bool GetClientRect(IntPtr hWnd, out Rect lpRect);

    [DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool ClientToScreen(IntPtr hWnd, ref PointStruct lpPoint);

    [DllImport("user32.dll")]
    private static extern bool GetCursorPos(out PointStruct lpPoint);

    [DllImport("user32.dll")]
    private static extern bool SetCursorPos(int x, int y);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint SendInput(uint nInputs, Input[] pInputs, int cbSize);
}

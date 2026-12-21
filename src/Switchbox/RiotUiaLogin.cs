using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Windows.Automation;

namespace CreepyVault;

internal static class RiotUiaLogin
{
    public static async Task<SwitchResult> WaitFocusAndFillAsync(
        string accountLabel,
        string username,
        byte[] passwordUtf8Owned,
        Func<IntPtr, bool> bringToFrontOnUiThread,
        Action<string> reportStatus,
        CancellationToken ct)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(username) || passwordUtf8Owned.Length == 0)
                return new SwitchResult(false, "Account needs both username and password saved for Riot UIA fill.");

            reportStatus("Waiting for Riot Client window...");
            IntPtr riotHwnd = IntPtr.Zero;
            var deadline = DateTime.UtcNow.AddSeconds(16);
            while (DateTime.UtcNow < deadline)
            {
                ct.ThrowIfCancellationRequested();
                if (LauncherGuard.FindActiveGameProcess() is { } activeGame)
                    return new SwitchResult(false, $"Aborted: {activeGame} started.");

                riotHwnd = FindRiotClientWindow();
                if (riotHwnd != IntPtr.Zero) break;
                await Task.Delay(200, ct);
            }

            if (riotHwnd == IntPtr.Zero)
                return new SwitchResult(false, "Timed out waiting for Riot Client window.");

            bringToFrontOnUiThread(riotHwnd);

            // Wait up to 6s for Sign In fields to appear; if already signed in on Home, auto-invoke Sign Out via UIA
            var formDeadline = DateTime.UtcNow.AddSeconds(6);
            bool foundSignIn = false;
            bool attemptedSignOut = false;

            while (DateTime.UtcNow < formDeadline)
            {
                ct.ThrowIfCancellationRequested();
                if (LauncherGuard.FindActiveGameProcess() is { } activeGame)
                    return new SwitchResult(false, $"Aborted: {activeGame} started.");

                IntPtr freshHwnd = FindRiotClientWindow();
                if (freshHwnd != IntPtr.Zero) riotHwnd = freshHwnd;
                if (riotHwnd == IntPtr.Zero)
                {
                    await Task.Delay(250, ct);
                    continue;
                }

                if (TryLocateSignInFields(riotHwnd, out _, out _, out _, out _))
                {
                    foundSignIn = true;
                    break;
                }

                if (!attemptedSignOut && DateTime.UtcNow >= formDeadline.AddSeconds(-3.5))
                {
                    attemptedSignOut = true;
                    reportStatus("Riot Client is signed in — signing out via UIA...");
                    if (TryAutoSignOutViaUia(riotHwnd))
                    {
                        formDeadline = DateTime.UtcNow.AddSeconds(12);
                    }
                }

                await Task.Delay(250, ct);
            }

            if (!foundSignIn)
                return new SwitchResult(true, "Riot Client focused · Click Sign Out, then click Safe Switch again.");

            bringToFrontOnUiThread(riotHwnd);
            reportStatus($"Filling Riot Sign In for {accountLabel} via UIA...");
            return FillTargetRiotWindow(riotHwnd, accountLabel, username, passwordUtf8Owned);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(passwordUtf8Owned);
        }
    }

    public static SwitchResult FillForegroundRiotSignIn(
        string accountLabel,
        string username,
        byte[] passwordUtf8Owned)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(username) || passwordUtf8Owned.Length == 0)
                return new SwitchResult(false, "Account needs both username and password saved for Riot UIA fill.");

            if (LauncherGuard.FindActiveGameProcess() is { } activeGame)
                return new SwitchResult(false, $"Blocked: {activeGame} is running.");

            IntPtr fg = GetForegroundWindow();
            if (fg == IntPtr.Zero || !IsRiotClientWindow(fg))
                return new SwitchResult(false, "Focus the Riot Client Sign In window first, then press Ctrl+Alt+R.");

            return FillTargetRiotWindow(fg, accountLabel, username, passwordUtf8Owned);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(passwordUtf8Owned);
        }
    }

    private static SwitchResult FillTargetRiotWindow(
        IntPtr hwnd,
        string accountLabel,
        string username,
        byte[] passwordUtf8)
    {
        try
        {
            if (LauncherGuard.FindActiveGameProcess() is { } activeGame)
                return new SwitchResult(false, $"Blocked: {activeGame} is running.");

            if (!TryLocateSignInFields(hwnd, out var userVal, out _, out _, out string reason))
                return new SwitchResult(false, reason);

            // Snapshot disabled buttons before fill so we can uniquely identify the Sign In arrow button once React enables it
            var disabledBefore = FindDisabledInvokeButtons(hwnd);

            // Step 1: Write username directly via UIA ValuePattern (zero clipboard, zero SendInput)
            userVal.SetValue(username);

            // Step 2: Re-verify game guard, foreground window, and password element before writing password
            if (LauncherGuard.FindActiveGameProcess() is { } activeGame2)
                return new SwitchResult(false, $"Aborted before password: {activeGame2} started.");

            if (GetForegroundWindow() != hwnd || !IsRiotClientWindow(hwnd))
                return new SwitchResult(false, "Focus left Riot Client — password not entered.");

            if (!TryLocateSignInFields(hwnd, out _, out var passEl2, out var passVal2, out string reason2))
                return new SwitchResult(false, $"Form changed before password: {reason2}");

            string pw = Encoding.UTF8.GetString(passwordUtf8);
            passVal2.SetValue(pw);

            // Step 3: Wait briefly for React to enable the Sign In arrow button; invoke via UIA or focus password + Enter
            Thread.Sleep(220);
            if (GetForegroundWindow() == hwnd && IsRiotClientWindow(hwnd))
            {
                if (TryInvokeNewlyEnabledSubmit(disabledBefore))
                    return new SwitchResult(true, $"Submitted Riot Sign In for {accountLabel} via UIA (zero clipboard).");

                try { passEl2.SetFocus(); } catch { }
                Thread.Sleep(80);
                if (GetForegroundWindow() == hwnd && IsRiotClientWindow(hwnd))
                {
                    SendEnterKey();
                    return new SwitchResult(true, $"Submitted Riot Sign In for {accountLabel} (UIA fill + Enter, zero clipboard).");
                }
            }

            return new SwitchResult(true, $"Filled Riot Sign In for {accountLabel} via UIA (zero clipboard) — press Enter.");
        }
        catch (ElementNotAvailableException)
        {
            return new SwitchResult(false, "Riot Sign In form closed or changed during fill.");
        }
        catch (Exception ex)
        {
            return new SwitchResult(false, $"Riot UIA fill failed: {ex.Message}");
        }
    }

    private static List<AutomationElement> FindDisabledInvokeButtons(IntPtr hwnd)
    {
        var list = new List<AutomationElement>();
        try
        {
            var root = AutomationElement.FromHandle(hwnd);
            var btnCond = new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Button);
            foreach (AutomationElement btn in root.FindAll(TreeScope.Descendants, btnCond))
            {
                var cur = btn.Current;
                if (!cur.IsEnabled && !cur.IsOffscreen && string.IsNullOrEmpty(cur.Name))
                    list.Add(btn);
            }
        }
        catch { /* Best-effort submit button discovery */ }
        return list;
    }

    private static bool TryInvokeNewlyEnabledSubmit(List<AutomationElement> candidates)
    {
        foreach (var btn in candidates)
        {
            try
            {
                if (btn.Current.IsEnabled &&
                    btn.TryGetCurrentPattern(InvokePattern.Pattern, out object? obj) &&
                    obj is InvokePattern inv)
                {
                    inv.Invoke();
                    return true;
                }
            }
            catch { /* Ignore stale element */ }
        }
        return false;
    }

    private static bool TryAutoSignOutViaUia(IntPtr hwnd)
    {
        try
        {
            var root = AutomationElement.FromHandle(hwnd);
            if (TryInvokeNamedControl(root, "Sign Out"))
                return true;

            // Open the top-right user avatar/profile menu via UIA InvokePattern, then invoke "Sign Out"
            var btnCond = new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Button);
            foreach (AutomationElement btn in root.FindAll(TreeScope.Descendants, btnCond))
            {
                var cur = btn.Current;
                if (!cur.IsEnabled || cur.IsOffscreen) continue;
                string name = cur.Name ?? string.Empty;
                if (name.Contains("Sign Out", StringComparison.OrdinalIgnoreCase) ||
                    name.Contains("Account Details", StringComparison.OrdinalIgnoreCase) ||
                    name.Contains("Profile", StringComparison.OrdinalIgnoreCase))
                {
                    if (btn.TryGetCurrentPattern(InvokePattern.Pattern, out object? obj) && obj is InvokePattern inv)
                    {
                        inv.Invoke();
                        Thread.Sleep(350);
                        if (TryInvokeNamedControl(root, "Sign Out"))
                            return true;
                    }
                }
            }
        }
        catch { /* Best-effort UIA sign-out */ }
        return false;
    }

    private static bool TryInvokeNamedControl(AutomationElement root, string exactName)
    {
        var nameCond = new PropertyCondition(AutomationElement.NameProperty, exactName);
        foreach (AutomationElement el in root.FindAll(TreeScope.Descendants, nameCond))
        {
            try
            {
                var cur = el.Current;
                if (!cur.IsEnabled || cur.IsOffscreen) continue;
                if (el.TryGetCurrentPattern(InvokePattern.Pattern, out object? obj) && obj is InvokePattern inv)
                {
                    inv.Invoke();
                    return true;
                }
            }
            catch { /* Ignore stale element */ }
        }
        return false;
    }

    private static IntPtr FindRiotClientWindow()
    {
        IntPtr found = IntPtr.Zero;
        EnumWindows((hwnd, _) =>
        {
            if (!IsWindowVisible(hwnd)) return true;
            if (IsRiotClientWindow(hwnd))
            {
                found = hwnd;
                return false;
            }
            return true;
        }, IntPtr.Zero);
        return found;
    }

    private static bool TryLocateSignInFields(
        IntPtr hwnd,
        out ValuePattern usernamePattern,
        out AutomationElement passwordElement,
        out ValuePattern passwordPattern,
        out string errorReason)
    {
        usernamePattern = null!;
        passwordElement = null!;
        passwordPattern = null!;
        errorReason = string.Empty;

        try
        {
            AutomationElement root = AutomationElement.FromHandle(hwnd);
            var editCond = new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Edit);
            AutomationElementCollection edits = root.FindAll(TreeScope.Descendants, editCond);

            AutomationElement? userEl = null;
            AutomationElement? passEl = null;

            foreach (AutomationElement el in edits)
            {
                var cur = el.Current;
                if (!cur.IsEnabled || cur.IsOffscreen) continue;

                if (string.Equals(cur.AutomationId, "username", StringComparison.OrdinalIgnoreCase) && !cur.IsPassword)
                {
                    if (userEl is not null)
                    {
                        errorReason = "Multiple username fields detected — refusing to fill.";
                        return false;
                    }
                    userEl = el;
                }
                else if (string.Equals(cur.AutomationId, "password", StringComparison.OrdinalIgnoreCase) && cur.IsPassword)
                {
                    if (passEl is not null)
                    {
                        errorReason = "Multiple password fields detected — refusing to fill.";
                        return false;
                    }
                    passEl = el;
                }
            }

            if (userEl is null || passEl is null)
            {
                errorReason = "Riot Sign In screen not detected (if already signed in, click Sign Out first).";
                return false;
            }

            if (!userEl.TryGetCurrentPattern(ValuePattern.Pattern, out object? uObj) || uObj is not ValuePattern uPat || uPat.Current.IsReadOnly)
            {
                errorReason = "Riot username field is not writable via UIA.";
                return false;
            }

            if (!passEl.TryGetCurrentPattern(ValuePattern.Pattern, out object? pObj) || pObj is not ValuePattern pPat || pPat.Current.IsReadOnly)
            {
                errorReason = "Riot password field is not writable via UIA.";
                return false;
            }

            usernamePattern = uPat;
            passwordElement = passEl;
            passwordPattern = pPat;
            return true;
        }
        catch
        {
            errorReason = "Riot Client window is transitioning.";
            return false;
        }
    }

    private static bool IsRiotClientWindow(IntPtr hwnd)
    {
        var sb = new StringBuilder(128);
        int len = GetWindowText(hwnd, sb, sb.Capacity);
        string title = len > 0 ? sb.ToString(0, len) : string.Empty;
        if (!string.Equals(title, "Riot Client", StringComparison.OrdinalIgnoreCase))
            return false;

        GetWindowThreadProcessId(hwnd, out uint pid);
        if (pid == 0) return false;
        try
        {
            using var proc = Process.GetProcessById((int)pid);
            return string.Equals(proc.ProcessName, "Riot Client", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(proc.ProcessName, "RiotClientUx", StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
    }

    private static void SendEnterKey()
    {
        var inputs = new Input[]
        {
            new() { type = 1, u = new InputUnion { ki = new KeybdInput { wVk = 0x0D, dwFlags = 0 } } },
            new() { type = 1, u = new InputUnion { ki = new KeybdInput { wVk = 0x0D, dwFlags = 2 } } }
        };
        SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<Input>());
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Input { public uint type; public InputUnion u; }

    [StructLayout(LayoutKind.Explicit)]
    private struct InputUnion
    {
        [FieldOffset(0)] public MouseInput mi;
        [FieldOffset(0)] public KeybdInput ki;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MouseInput { public int dx, dy; public uint mouseData, dwFlags, time; public IntPtr dwExtraInfo; }

    [StructLayout(LayoutKind.Sequential)]
    private struct KeybdInput { public ushort wVk, wScan; public uint dwFlags, time; public IntPtr dwExtraInfo; }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint SendInput(uint nInputs, Input[] pInputs, int cbSize);

    private delegate bool EnumWindowsProc(IntPtr hwnd, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowText(IntPtr hWnd, StringBuilder lpString, int nMaxCount);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);
}

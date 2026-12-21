using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

namespace CreepyVault;

internal sealed class SecureClipboard
{
    private const uint CfUnicodeText = 13;
    private const uint GmemMoveable = 0x0002;

    private static readonly uint FormatExcludeMonitor = RegisterClipboardFormat("ExcludeClipboardContentFromMonitorProcessing");
    private static readonly uint FormatCanIncludeHistory = RegisterClipboardFormat("CanIncludeInClipboardHistory");
    private static readonly uint FormatCanUploadCloud = RegisterClipboardFormat("CanUploadToCloudClipboard");

    private IntPtr _ownerHwnd;
    private uint? _ownedSequenceNumber;

    public void SetOwnerWindow(IntPtr hwnd) => _ownerHwnd = hwnd;

    public bool HasActiveSecret => _ownedSequenceNumber.HasValue && GetClipboardSequenceNumber() == _ownedSequenceNumber.Value;

    public bool CopySecretUtf8(ReadOnlySpan<byte> secretUtf8)
    {
        if (secretUtf8.IsEmpty) return false;
        int charCount = Encoding.UTF8.GetCharCount(secretUtf8);
        char[] chars = new char[charCount];
        try
        {
            Encoding.UTF8.GetChars(secretUtf8, chars);
            return CopySecretChars(chars);
        }
        finally
        {
            Array.Clear(chars);
        }
    }

    public bool CopySecretText(string text)
    {
        if (string.IsNullOrEmpty(text)) return false;
        return CopySecretChars(text.AsSpan());
    }

    public bool CopySecretChars(ReadOnlySpan<char> chars)
    {
        if (chars.IsEmpty) return false;

        int byteCount = (chars.Length + 1) * sizeof(char);
        byte[] utf16Bytes = new byte[byteCount];
        try
        {
            Encoding.Unicode.GetBytes(chars, utf16Bytes);
            // Trailing null terminator is already 0x00, 0x00

            if (!OpenClipboardWithRetry(_ownerHwnd))
                return false;

            try
            {
                if (!EmptyClipboard())
                    return false;
                if (!SetGlobalBytes(CfUnicodeText, utf16Bytes))
                    return false;
                if (FormatExcludeMonitor != 0) SetGlobalDword(FormatExcludeMonitor, 1);
                if (FormatCanIncludeHistory != 0) SetGlobalDword(FormatCanIncludeHistory, 0);
                if (FormatCanUploadCloud != 0) SetGlobalDword(FormatCanUploadCloud, 0);
            }
            finally
            {
                CloseClipboard();
            }

            if (!IsClipboardFormatAvailable(CfUnicodeText))
                return false;

            _ownedSequenceNumber = GetClipboardSequenceNumber();
            return true;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(utf16Bytes);
        }
    }

    public bool ClearIfOwned()
    {
        if (!_ownedSequenceNumber.HasValue) return false;
        uint expected = _ownedSequenceNumber.Value;

        if (GetClipboardSequenceNumber() != expected)
        {
            _ownedSequenceNumber = null;
            return false; // User copied something else; do not clobber it
        }

        if (!OpenClipboardWithRetry(_ownerHwnd))
            return false; // Keep _ownedSequenceNumber so a later retry can still wipe

        try
        {
            bool emptied = EmptyClipboard();
            if (emptied) _ownedSequenceNumber = null;
            return emptied;
        }
        finally
        {
            CloseClipboard();
        }
    }

    private static bool OpenClipboardWithRetry(IntPtr ownerHwnd)
    {
        for (int i = 0; i < 15; i++)
        {
            if (OpenClipboard(ownerHwnd)) return true;
            Thread.Sleep(30);
        }
        return false;
    }

    private static void SetGlobalDword(uint format, int value)
    {
        byte[] buf = BitConverter.GetBytes(value);
        SetGlobalBytes(format, buf);
    }

    private static bool SetGlobalBytes(uint format, byte[] data)
    {
        IntPtr hGlobal = GlobalAlloc(GmemMoveable, (nuint)data.Length);
        if (hGlobal == IntPtr.Zero) return false;

        IntPtr locked = GlobalLock(hGlobal);
        if (locked == IntPtr.Zero)
        {
            GlobalFree(hGlobal);
            return false;
        }

        try
        {
            Marshal.Copy(data, 0, locked, data.Length);
        }
        finally
        {
            GlobalUnlock(hGlobal);
        }

        if (SetClipboardData(format, hGlobal) == IntPtr.Zero)
        {
            GlobalFree(hGlobal);
            return false;
        }
        return true;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool OpenClipboard(IntPtr hWndNewOwner);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool CloseClipboard();

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool EmptyClipboard();

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr SetClipboardData(uint uFormat, IntPtr hMem);

    [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern uint RegisterClipboardFormat(string lpszFormat);

    [DllImport("user32.dll")]
    private static extern uint GetClipboardSequenceNumber();

    [DllImport("user32.dll")]
    private static extern bool IsClipboardFormatAvailable(uint format);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr GlobalAlloc(uint uFlags, nuint dwBytes);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr GlobalLock(IntPtr hMem);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GlobalUnlock(IntPtr hMem);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr GlobalFree(IntPtr hMem);
}

using System.Buffers.Binary;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace CreepyVault;

internal enum UnlockMode : byte
{
    MasterPassphrase = 1,
    WindowsDpapi = 2,
    PassphraseAndDpapi = 3,
    PinAndDpapi = 4
}

internal enum AccountPlatform
{
    BattleNet = 0,
    Riot = 1
}

internal sealed class VaultSettings
{
    public int AutoLockMinutes { get; set; } = 2;
    public int ClipboardClearSeconds { get; set; } = 12;
    public bool PrefillBattleNetEmail { get; set; } = false;
    public bool AutoSubmitBattleNetLogin { get; set; } = false;
    public bool LockOnMinimize { get; set; } = false;
    public string CustomBattleNetPath { get; set; } = string.Empty;
    public string CustomRiotClientPath { get; set; } = string.Empty;
}

internal sealed class AccountRecord : IDisposable
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public AccountPlatform Platform { get; set; } = AccountPlatform.BattleNet;
    public string Label { get; set; } = string.Empty;
    public string Handle { get; set; } = string.Empty;
    public string Login { get; set; } = string.Empty;
    public string Notes { get; set; } = string.Empty;
    public bool UsePasskey { get; set; }
    private byte[] _passwordUtf8 = Array.Empty<byte>();

    public ReadOnlySpan<byte> PasswordUtf8 => _passwordUtf8;
    public bool HasPassword => _passwordUtf8.Length > 0;

    public void SetPasswordUtf8(ReadOnlySpan<byte> utf8)
    {
        CryptographicOperations.ZeroMemory(_passwordUtf8);
        _passwordUtf8 = utf8.IsEmpty ? Array.Empty<byte>() : utf8.ToArray();
    }

    public void SetPasswordChars(ReadOnlySpan<char> chars)
    {
        CryptographicOperations.ZeroMemory(_passwordUtf8);
        if (chars.IsEmpty)
        {
            _passwordUtf8 = Array.Empty<byte>();
            return;
        }
        int len = Encoding.UTF8.GetByteCount(chars);
        _passwordUtf8 = new byte[len];
        Encoding.UTF8.GetBytes(chars, _passwordUtf8);
    }

    public string MaskedLogin()
    {
        if (string.IsNullOrWhiteSpace(Login)) return "(no login)";
        int at = Login.IndexOf('@');
        if (at > 1)
        {
            return $"{Login[0]}***{Login[at..]}";
        }
        if (Login.Length <= 2) return "**";
        return $"{Login[0]}***{Login[^1]}";
    }

    public void Dispose()
    {
        CryptographicOperations.ZeroMemory(_passwordUtf8);
        _passwordUtf8 = Array.Empty<byte>();
    }
}

internal sealed class VaultSession : IDisposable
{
    public UnlockMode Mode { get; set; }
    public VaultSettings Settings { get; set; } = new();
    public List<AccountRecord> Accounts { get; } = new();

    private byte[] _passphraseUtf8 = Array.Empty<byte>();
    private bool _disposed;

    public void SetSessionPassphrase(ReadOnlySpan<byte> passphraseUtf8)
    {
        CryptographicOperations.ZeroMemory(_passphraseUtf8);
        _passphraseUtf8 = passphraseUtf8.IsEmpty ? Array.Empty<byte>() : passphraseUtf8.ToArray();
    }

    internal ReadOnlySpan<byte> GetPassphraseUtf8() => _passphraseUtf8;

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        CryptographicOperations.ZeroMemory(_passphraseUtf8);
        _passphraseUtf8 = Array.Empty<byte>();
        foreach (var account in Accounts)
        {
            account.Dispose();
        }
        Accounts.Clear();
    }
}

internal static class VaultStore
{
    private static readonly byte[] Magic = "CVLT"u8.ToArray();
    private const byte FormatVersion = 1;
    private const int DefaultPbkdf2Iterations = 600_000;
    private const int SaltSize = 16;
    private const int KeySize = 32;
    private const int NonceSize = 12;
    private const int TagSize = 16;
    private static readonly byte[] DpapiEntropy = "CreepyVault.DPAPI.v1"u8.ToArray();
    private static readonly byte[] HkdfInfo = "CreepyVault.CombinedKey.v1"u8.ToArray();

    public static string DefaultVaultPath
    {
        get
        {
            string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            string currentPath = Path.Combine(localAppData, "Switchbox", "vault.bin");
            if (!File.Exists(currentPath))
            {
                string legacyPath = Path.Combine(localAppData, "CreepyVault", "vault.bin");
                if (File.Exists(legacyPath))
                {
                    try
                    {
                        Directory.CreateDirectory(Path.GetDirectoryName(currentPath)!);
                        File.Copy(legacyPath, currentPath, overwrite: false);
                    }
                    catch { /* Fallback gracefully if copy fails */ }
                }
            }
            return currentPath;
        }
    }

    public static bool Exists(string path) => File.Exists(path);

    public static UnlockMode PeekUnlockMode(string path)
    {
        byte[] header = new byte[6];
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (fs.Read(header, 0, header.Length) < header.Length)
            throw new CryptographicException("Vault file is truncated.");
        if (!header.AsSpan(0, 4).SequenceEqual(Magic))
            throw new CryptographicException("Invalid vault file header.");
        if (header[4] != FormatVersion)
            throw new CryptographicException($"Unsupported vault version {header[4]}.");
        var mode = (UnlockMode)header[5];
        if (!Enum.IsDefined(mode))
            throw new CryptographicException("Unknown vault unlock mode.");
        return mode;
    }

    public static bool IsValidPin(string? pin) =>
        !string.IsNullOrEmpty(pin) && pin.Length >= 4 && pin.Length <= 12 && pin.All(char.IsAsciiDigit);

    public static void Save(string path, VaultSession session)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);

        if ((session.Mode == UnlockMode.MasterPassphrase ||
             session.Mode == UnlockMode.PassphraseAndDpapi ||
             session.Mode == UnlockMode.PinAndDpapi) &&
            session.GetPassphraseUtf8().IsEmpty)
        {
            throw new InvalidOperationException(session.Mode == UnlockMode.PinAndDpapi
                ? "A 4–12 digit PIN is required for this unlock mode."
                : "A master passphrase is required for this unlock mode.");
        }

        byte[] salt = RandomNumberGenerator.GetBytes(SaltSize);
        byte[] nonce = RandomNumberGenerator.GetBytes(NonceSize);
        byte[] wrappedKey = Array.Empty<byte>();
        byte[] dpapiRawSecret = Array.Empty<byte>();
        byte[] pbkdf2Key = Array.Empty<byte>();
        byte[] aesKey = new byte[KeySize];
        byte[] plaintext = Array.Empty<byte>();
        int iterations = session.Mode == UnlockMode.WindowsDpapi ? 0 : DefaultPbkdf2Iterations;

        try
        {
            if (session.Mode == UnlockMode.MasterPassphrase)
            {
                Rfc2898DeriveBytes.Pbkdf2(session.GetPassphraseUtf8(), salt, aesKey, iterations, HashAlgorithmName.SHA256);
            }
            else if (session.Mode == UnlockMode.WindowsDpapi)
            {
                dpapiRawSecret = RandomNumberGenerator.GetBytes(KeySize);
                dpapiRawSecret.CopyTo(aesKey, 0);
                wrappedKey = Win32Dpapi.Protect(dpapiRawSecret, DpapiEntropy);
            }
            else // PassphraseAndDpapi
            {
                dpapiRawSecret = RandomNumberGenerator.GetBytes(KeySize);
                wrappedKey = Win32Dpapi.Protect(dpapiRawSecret, DpapiEntropy);
                pbkdf2Key = new byte[KeySize];
                Rfc2898DeriveBytes.Pbkdf2(session.GetPassphraseUtf8(), salt, pbkdf2Key, iterations, HashAlgorithmName.SHA256);
                CombineKeys(pbkdf2Key, dpapiRawSecret, salt, aesKey);
            }

            if (wrappedKey.Length > ushort.MaxValue)
                throw new CryptographicException("DPAPI blob exceeds supported size.");

            int headerLen = 4 + 1 + 1 + 4 + SaltSize + 2 + wrappedKey.Length;
            byte[] header = new byte[headerLen];
            Magic.CopyTo(header, 0);
            header[4] = FormatVersion;
            header[5] = (byte)session.Mode;
            BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(6, 4), iterations);
            salt.CopyTo(header, 10);
            BinaryPrimitives.WriteUInt16LittleEndian(header.AsSpan(10 + SaltSize, 2), (ushort)wrappedKey.Length);
            wrappedKey.CopyTo(header, 12 + SaltSize);

            plaintext = SerializePayload(session);
            byte[] ciphertext = new byte[plaintext.Length];
            byte[] tag = new byte[TagSize];

            using (var gcm = new AesGcm(aesKey, TagSize))
            {
                gcm.Encrypt(nonce, plaintext, ciphertext, tag, header);
            }

            string tmpPath = path + ".tmp";
            using (var fs = new FileStream(tmpPath, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                fs.Write(header);
                fs.Write(nonce);
                fs.Write(tag);
                fs.Write(ciphertext);
                fs.Flush(flushToDisk: true);
            }

            File.Move(tmpPath, path, overwrite: true);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(aesKey);
            CryptographicOperations.ZeroMemory(pbkdf2Key);
            CryptographicOperations.ZeroMemory(dpapiRawSecret);
            CryptographicOperations.ZeroMemory(plaintext);
        }
    }

    public static VaultSession Load(string path, ReadOnlySpan<byte> passphraseUtf8)
    {
        byte[] fileBytes = File.ReadAllBytes(path);
        const int minHeader = 4 + 1 + 1 + 4 + SaltSize + 2;
        if (fileBytes.Length < minHeader + NonceSize + TagSize)
            throw new CryptographicException("Vault file is corrupted or truncated.");
        if (!fileBytes.AsSpan(0, 4).SequenceEqual(Magic))
            throw new CryptographicException("Invalid vault file header.");
        if (fileBytes[4] != FormatVersion)
            throw new CryptographicException($"Unsupported vault version {fileBytes[4]}.");

        var mode = (UnlockMode)fileBytes[5];
        if (!Enum.IsDefined(mode))
            throw new CryptographicException("Unknown vault unlock mode.");

        int iterations = BinaryPrimitives.ReadInt32LittleEndian(fileBytes.AsSpan(6, 4));
        ReadOnlySpan<byte> salt = fileBytes.AsSpan(10, SaltSize);
        int wrappedKeyLen = BinaryPrimitives.ReadUInt16LittleEndian(fileBytes.AsSpan(10 + SaltSize, 2));
        int headerLen = minHeader + wrappedKeyLen;

        if (fileBytes.Length < headerLen + NonceSize + TagSize)
            throw new CryptographicException("Vault file is truncated.");

        ReadOnlySpan<byte> header = fileBytes.AsSpan(0, headerLen);
        ReadOnlySpan<byte> wrappedKey = fileBytes.AsSpan(minHeader, wrappedKeyLen);
        ReadOnlySpan<byte> nonce = fileBytes.AsSpan(headerLen, NonceSize);
        ReadOnlySpan<byte> tag = fileBytes.AsSpan(headerLen + NonceSize, TagSize);
        ReadOnlySpan<byte> ciphertext = fileBytes.AsSpan(headerLen + NonceSize + TagSize);

        byte[] aesKey = new byte[KeySize];
        byte[] pbkdf2Key = Array.Empty<byte>();
        byte[] dpapiRawSecret = Array.Empty<byte>();
        byte[] plaintext = new byte[ciphertext.Length];

        try
        {
            if (mode == UnlockMode.MasterPassphrase)
            {
                if (passphraseUtf8.IsEmpty || iterations < 100_000)
                    throw new CryptographicException("Invalid passphrase or KDF parameters.");
                Rfc2898DeriveBytes.Pbkdf2(passphraseUtf8, salt, aesKey, iterations, HashAlgorithmName.SHA256);
            }
            else if (mode == UnlockMode.WindowsDpapi)
            {
                if (wrappedKey.IsEmpty)
                    throw new CryptographicException("Missing DPAPI key blob.");
                dpapiRawSecret = Win32Dpapi.Unprotect(wrappedKey, DpapiEntropy);
                if (dpapiRawSecret.Length != KeySize)
                    throw new CryptographicException("Unexpected DPAPI key length.");
                dpapiRawSecret.CopyTo(aesKey, 0);
            }
            else // PassphraseAndDpapi or PinAndDpapi
            {
                if (passphraseUtf8.IsEmpty || wrappedKey.IsEmpty || iterations < 100_000)
                    throw new CryptographicException("PIN/passphrase and Windows DPAPI credentials are both required.");
                dpapiRawSecret = Win32Dpapi.Unprotect(wrappedKey, DpapiEntropy);
                if (dpapiRawSecret.Length != KeySize)
                    throw new CryptographicException("Unexpected DPAPI key length.");
                pbkdf2Key = new byte[KeySize];
                Rfc2898DeriveBytes.Pbkdf2(passphraseUtf8, salt, pbkdf2Key, iterations, HashAlgorithmName.SHA256);
                CombineKeys(pbkdf2Key, dpapiRawSecret, salt, aesKey);
            }

            using (var gcm = new AesGcm(aesKey, TagSize))
            {
                gcm.Decrypt(nonce, ciphertext, tag, plaintext, header);
            }

            var session = DeserializePayload(plaintext);
            session.Mode = mode;
            if (mode != UnlockMode.WindowsDpapi)
            {
                session.SetSessionPassphrase(passphraseUtf8);
            }
            return session;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(aesKey);
            CryptographicOperations.ZeroMemory(pbkdf2Key);
            CryptographicOperations.ZeroMemory(dpapiRawSecret);
            CryptographicOperations.ZeroMemory(plaintext);
        }
    }

    public static void ExportPortableBackup(string backupPath, VaultSession source, ReadOnlySpan<byte> backupPassphraseUtf8)
    {
        if (backupPassphraseUtf8.IsEmpty)
            throw new InvalidOperationException("A backup passphrase is required for portable export.");

        using var exportSession = new VaultSession { Mode = UnlockMode.MasterPassphrase };
        exportSession.SetSessionPassphrase(backupPassphraseUtf8);
        exportSession.Settings = new VaultSettings
        {
            AutoLockMinutes = source.Settings.AutoLockMinutes,
            ClipboardClearSeconds = source.Settings.ClipboardClearSeconds,
            PrefillBattleNetEmail = source.Settings.PrefillBattleNetEmail,
            AutoSubmitBattleNetLogin = source.Settings.AutoSubmitBattleNetLogin,
            LockOnMinimize = source.Settings.LockOnMinimize
        };

        foreach (var acc in source.Accounts)
        {
            var copy = new AccountRecord
            {
                Id = acc.Id,
                Platform = acc.Platform,
                Label = acc.Label,
                Handle = acc.Handle,
                Login = acc.Login,
                Notes = acc.Notes,
                UsePasskey = acc.UsePasskey
            };
            copy.SetPasswordUtf8(acc.PasswordUtf8);
            exportSession.Accounts.Add(copy);
        }

        Save(backupPath, exportSession);
    }

    public static VaultSession ImportPortableBackup(string backupPath, ReadOnlySpan<byte> backupPassphraseUtf8)
    {
        var mode = PeekUnlockMode(backupPath);
        if (mode != UnlockMode.MasterPassphrase)
            throw new CryptographicException("This file is tied to Windows DPAPI on its original PC. Export a portable .cvbak backup instead.");

        return Load(backupPath, backupPassphraseUtf8);
    }

    public static int MergeAccounts(VaultSession target, VaultSession imported)
    {
        int addedOrUpdated = 0;
        foreach (var src in imported.Accounts)
        {
            var existing = target.Accounts.FirstOrDefault(a =>
                a.Platform == src.Platform &&
                string.Equals(a.Login, src.Login, StringComparison.OrdinalIgnoreCase));

            if (existing is not null)
            {
                existing.Label = src.Label;
                existing.Handle = src.Handle;
                existing.Notes = src.Notes;
                existing.UsePasskey = src.UsePasskey;
                if (src.HasPassword) existing.SetPasswordUtf8(src.PasswordUtf8);
            }
            else
            {
                var copy = new AccountRecord
                {
                    Platform = src.Platform,
                    Label = src.Label,
                    Handle = src.Handle,
                    Login = src.Login,
                    Notes = src.Notes,
                    UsePasskey = src.UsePasskey
                };
                copy.SetPasswordUtf8(src.PasswordUtf8);
                target.Accounts.Add(copy);
            }
            addedOrUpdated++;
        }
        return addedOrUpdated;
    }

    private static void CombineKeys(ReadOnlySpan<byte> pbkdf2Key, ReadOnlySpan<byte> dpapiSecret, ReadOnlySpan<byte> salt, Span<byte> output)
    {
        byte[] ikm = new byte[pbkdf2Key.Length + dpapiSecret.Length];
        try
        {
            pbkdf2Key.CopyTo(ikm);
            dpapiSecret.CopyTo(ikm.AsSpan(pbkdf2Key.Length));
            HKDF.DeriveKey(HashAlgorithmName.SHA256, ikm, output, salt, HkdfInfo);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(ikm);
        }
    }

    private static byte[] SerializePayload(VaultSession session)
    {
        using var ms = new MemoryStream();
        using (var w = new Utf8JsonWriter(ms))
        {
            w.WriteStartObject();
            w.WriteStartObject("settings");
            w.WriteNumber("autoLockMinutes", Math.Clamp(session.Settings.AutoLockMinutes, 1, 60));
            w.WriteNumber("clipboardClearSeconds", Math.Clamp(session.Settings.ClipboardClearSeconds, 5, 60));
            w.WriteBoolean("prefillBattleNetEmail", session.Settings.PrefillBattleNetEmail);
            w.WriteBoolean("autoSubmitBattleNetLogin", session.Settings.AutoSubmitBattleNetLogin);
            w.WriteBoolean("lockOnMinimize", session.Settings.LockOnMinimize);
            w.WriteString("customBattleNetPath", session.Settings.CustomBattleNetPath ?? string.Empty);
            w.WriteString("customRiotClientPath", session.Settings.CustomRiotClientPath ?? string.Empty);
            w.WriteEndObject();

            w.WriteStartArray("accounts");
            foreach (var acc in session.Accounts)
            {
                w.WriteStartObject();
                w.WriteString("id", acc.Id);
                w.WriteNumber("platform", (int)acc.Platform);
                w.WriteString("label", acc.Label);
                w.WriteString("handle", acc.Handle);
                w.WriteString("login", acc.Login);
                w.WriteBase64String("pwB64", acc.PasswordUtf8);
                w.WriteString("notes", acc.Notes);
                w.WriteBoolean("usePasskey", acc.UsePasskey);
                w.WriteEndObject();
            }
            w.WriteEndArray();
            w.WriteEndObject();
        }

        byte[] result = ms.ToArray();
        if (ms.TryGetBuffer(out ArraySegment<byte> internalBuf) && internalBuf.Array is not null)
        {
            CryptographicOperations.ZeroMemory(internalBuf.Array.AsSpan(internalBuf.Offset, internalBuf.Count));
        }
        return result;
    }

    private static VaultSession DeserializePayload(ReadOnlySpan<byte> utf8Json)
    {
        var session = new VaultSession();
        var reader = new Utf8JsonReader(utf8Json);

        while (reader.Read())
        {
            if (reader.TokenType != JsonTokenType.PropertyName) continue;

            if (reader.ValueTextEquals("settings"u8))
            {
                reader.Read();
                ReadSettings(ref reader, session.Settings);
            }
            else if (reader.ValueTextEquals("accounts"u8))
            {
                reader.Read();
                ReadAccounts(ref reader, session.Accounts);
            }
            else
            {
                reader.Skip();
            }
        }

        return session;
    }

    private static void ReadSettings(ref Utf8JsonReader reader, VaultSettings settings)
    {
        if (reader.TokenType != JsonTokenType.StartObject) return;
        while (reader.Read() && reader.TokenType != JsonTokenType.EndObject)
        {
            if (reader.TokenType != JsonTokenType.PropertyName) continue;
            if (reader.ValueTextEquals("autoLockMinutes"u8)) { reader.Read(); settings.AutoLockMinutes = Math.Clamp(reader.GetInt32(), 1, 60); }
            else if (reader.ValueTextEquals("clipboardClearSeconds"u8)) { reader.Read(); settings.ClipboardClearSeconds = Math.Clamp(reader.GetInt32(), 5, 60); }
            else if (reader.ValueTextEquals("prefillBattleNetEmail"u8)) { reader.Read(); settings.PrefillBattleNetEmail = reader.GetBoolean(); }
            else if (reader.ValueTextEquals("autoSubmitBattleNetLogin"u8)) { reader.Read(); settings.AutoSubmitBattleNetLogin = reader.GetBoolean(); }
            else if (reader.ValueTextEquals("lockOnMinimize"u8)) { reader.Read(); settings.LockOnMinimize = reader.GetBoolean(); }
            else if (reader.ValueTextEquals("customBattleNetPath"u8)) { reader.Read(); settings.CustomBattleNetPath = reader.GetString() ?? string.Empty; }
            else if (reader.ValueTextEquals("customRiotClientPath"u8)) { reader.Read(); settings.CustomRiotClientPath = reader.GetString() ?? string.Empty; }
            else { reader.Read(); reader.Skip(); }
        }
    }

    private static void ReadAccounts(ref Utf8JsonReader reader, List<AccountRecord> accounts)
    {
        if (reader.TokenType != JsonTokenType.StartArray) return;
        while (reader.Read() && reader.TokenType != JsonTokenType.EndArray)
        {
            if (reader.TokenType != JsonTokenType.StartObject) continue;
            var acc = new AccountRecord();
            while (reader.Read() && reader.TokenType != JsonTokenType.EndObject)
            {
                if (reader.TokenType != JsonTokenType.PropertyName) continue;
                if (reader.ValueTextEquals("id"u8)) { reader.Read(); acc.Id = reader.GetString() ?? Guid.NewGuid().ToString("N"); }
                else if (reader.ValueTextEquals("platform"u8)) { reader.Read(); acc.Platform = (AccountPlatform)reader.GetInt32(); }
                else if (reader.ValueTextEquals("label"u8)) { reader.Read(); acc.Label = reader.GetString() ?? string.Empty; }
                else if (reader.ValueTextEquals("handle"u8)) { reader.Read(); acc.Handle = reader.GetString() ?? string.Empty; }
                else if (reader.ValueTextEquals("login"u8)) { reader.Read(); acc.Login = reader.GetString() ?? string.Empty; }
                else if (reader.ValueTextEquals("pwB64"u8))
                {
                    reader.Read();
                    byte[] rawPw = reader.GetBytesFromBase64();
                    try { acc.SetPasswordUtf8(rawPw); }
                    finally { CryptographicOperations.ZeroMemory(rawPw); }
                }
                else if (reader.ValueTextEquals("notes"u8)) { reader.Read(); acc.Notes = reader.GetString() ?? string.Empty; }
                else if (reader.ValueTextEquals("usePasskey"u8)) { reader.Read(); acc.UsePasskey = reader.GetBoolean(); }
                else { reader.Read(); reader.Skip(); }
            }
            accounts.Add(acc);
        }
    }
}

internal static class Win32Dpapi
{
    private const int CryptProtectUiForbidden = 0x1;

    [StructLayout(LayoutKind.Sequential)]
    private struct DataBlob
    {
        public int cbData;
        public IntPtr pbData;
    }

    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool CryptProtectData(
        ref DataBlob pDataIn,
        string? szDataDescr,
        ref DataBlob pOptionalEntropy,
        IntPtr pvReserved,
        IntPtr pPromptStruct,
        int dwFlags,
        out DataBlob pDataOut);

    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool CryptUnprotectData(
        ref DataBlob pDataIn,
        IntPtr ppszDataDescr,
        ref DataBlob pOptionalEntropy,
        IntPtr pvReserved,
        IntPtr pPromptStruct,
        int dwFlags,
        out DataBlob pDataOut);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr LocalFree(IntPtr hMem);

    [DllImport("kernel32.dll", EntryPoint = "RtlZeroMemory")]
    private static extern void ZeroNativeMemory(IntPtr dest, nuint size);

    public static byte[] Protect(ReadOnlySpan<byte> plaintext, ReadOnlySpan<byte> entropy)
    {
        byte[] dataCopy = plaintext.ToArray();
        byte[] entropyCopy = entropy.ToArray();
        GCHandle hData = GCHandle.Alloc(dataCopy, GCHandleType.Pinned);
        GCHandle hEntropy = GCHandle.Alloc(entropyCopy, GCHandleType.Pinned);
        DataBlob outBlob = default;

        try
        {
            var inBlob = new DataBlob { cbData = dataCopy.Length, pbData = hData.AddrOfPinnedObject() };
            var entBlob = new DataBlob { cbData = entropyCopy.Length, pbData = hEntropy.AddrOfPinnedObject() };

            if (!CryptProtectData(ref inBlob, "CreepyVault", ref entBlob, IntPtr.Zero, IntPtr.Zero, CryptProtectUiForbidden, out outBlob))
                throw new CryptographicException($"Windows DPAPI Protect failed (Win32 error {Marshal.GetLastWin32Error()}).");

            byte[] result = new byte[outBlob.cbData];
            Marshal.Copy(outBlob.pbData, result, 0, outBlob.cbData);
            return result;
        }
        finally
        {
            if (outBlob.pbData != IntPtr.Zero)
            {
                ZeroNativeMemory(outBlob.pbData, (nuint)outBlob.cbData);
                LocalFree(outBlob.pbData);
            }
            hData.Free();
            hEntropy.Free();
            CryptographicOperations.ZeroMemory(dataCopy);
        }
    }

    public static byte[] Unprotect(ReadOnlySpan<byte> protectedBlob, ReadOnlySpan<byte> entropy)
    {
        byte[] blobCopy = protectedBlob.ToArray();
        byte[] entropyCopy = entropy.ToArray();
        GCHandle hBlob = GCHandle.Alloc(blobCopy, GCHandleType.Pinned);
        GCHandle hEntropy = GCHandle.Alloc(entropyCopy, GCHandleType.Pinned);
        DataBlob outBlob = default;

        try
        {
            var inBlob = new DataBlob { cbData = blobCopy.Length, pbData = hBlob.AddrOfPinnedObject() };
            var entBlob = new DataBlob { cbData = entropyCopy.Length, pbData = hEntropy.AddrOfPinnedObject() };

            if (!CryptUnprotectData(ref inBlob, IntPtr.Zero, ref entBlob, IntPtr.Zero, IntPtr.Zero, CryptProtectUiForbidden, out outBlob))
                throw new CryptographicException($"Windows DPAPI Unprotect failed (Win32 error {Marshal.GetLastWin32Error()}).");

            byte[] result = new byte[outBlob.cbData];
            Marshal.Copy(outBlob.pbData, result, 0, outBlob.cbData);
            return result;
        }
        finally
        {
            if (outBlob.pbData != IntPtr.Zero)
            {
                ZeroNativeMemory(outBlob.pbData, (nuint)outBlob.cbData);
                LocalFree(outBlob.pbData);
            }
            hBlob.Free();
            hEntropy.Free();
        }
    }
}

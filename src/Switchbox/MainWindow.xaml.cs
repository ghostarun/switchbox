using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Ellipse = System.Windows.Shapes.Ellipse;

namespace CreepyVault;

internal partial class MainWindow : Window
{
    private readonly string _vaultPath = VaultStore.DefaultVaultPath;
    private readonly SecureClipboard _clipboard = new();
    private readonly DispatcherTimer _uiTimer;
    private readonly ObservableCollection<AccountCardVm> _cards = new();

    private VaultSession? _session;
    private AccountPlatform? _platformFilter;
    private DateTime _lastActivityUtc = DateTime.UtcNow;
    private DateTime? _clipboardExpiresUtc;
    private string _clipboardLabel = string.Empty;
    private CancellationTokenSource? _autoLoginCts;
    private bool _switchInProgress;
    private string? _switchingAccountId;
    private UnlockMode _detectedVaultMode;
    private UniformGrid? _cardsGrid;
    private bool _ready;
    private bool _unlocking;
    private bool _closed;
    private int _tickCount;

    // Inline modal state
    private readonly List<FrameworkElement> _modalStack = new();
    private VaultSession? _modalSession;
    private AccountRecord? _editing;
    private bool _passwordRevealed;
    private Action? _confirmAction;
    private UnlockMode _settingsOriginalMode;
    private int _setAutoLock;
    private int _setClipSecs;
    private bool _backupIsExport;
    private string? _importPath;

    private static readonly int[] AutoLockPresets = [1, 2, 3, 5, 10, 15, 20, 30, 45, 60];
    private static readonly int[] ClipPresets = [5, 8, 10, 12, 15, 20, 30, 45, 60];

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

    public MainWindow()
    {
        InitializeComponent();
        CardsList.ItemsSource = _cards;

        BuildPinDots(SetupPinDots);
        BuildPinDots(UnlockPinDots);
        BuildPinDots(SettingsPinDots);
        AttachPinGuard(SetupSecretBox, () => SetupPin.IsChecked == true);
        AttachPinGuard(SetupConfirmBox, () => SetupPin.IsChecked == true);
        AttachPinGuard(UnlockSecretBox, () => _detectedVaultMode == UnlockMode.PinAndDpapi);
        AttachPinGuard(SettingsNewPass, () => SelectedSettingsMode == UnlockMode.PinAndDpapi);
        AttachPinGuard(SettingsConfirmPass, () => SelectedSettingsMode == UnlockMode.PinAndDpapi);
        DataObject.AddCopyingHandler(EditorPasswordPlain, (_, e) => e.CancelCommand());

        _uiTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        _uiTimer.Tick += (_, _) => OnUiTick();
        _uiTimer.Start();

        SourceInitialized += (_, _) => ApplyWindowChrome();
        Loaded += (_, _) =>
        {
            if (!VaultStore.Exists(_vaultPath))
                ShowView(SetupView);
            else
                PrepareUnlockView(autoTryDpapi: true);
        };

        _ready = true;
        var ver = Assembly.GetExecutingAssembly().GetName().Version;
        string verText = ver is null ? "dev" : $"v{ver.Major}.{ver.Minor}.{ver.Build}";
        SidebarSubtitle.Text = $"{verText} · local vault";
        SettingsVersionText.Text = $"Switchbox {verText}";
        SetupMode_Changed(this, new RoutedEventArgs());
        PaintStatus("Ready.", Tone.Neutral);
    }

    // ───────────────────────────── Chrome & views ─────────────────────────────

    private void ApplyWindowChrome()
    {
        try
        {
            IntPtr hwnd = new WindowInteropHelper(this).Handle;
            _clipboard.SetOwnerWindow(hwnd);
            int dark = 1;
            DwmSetWindowAttribute(hwnd, 20, ref dark, sizeof(int));      // DWMWA_USE_IMMERSIVE_DARK_MODE
            int round = 2;
            DwmSetWindowAttribute(hwnd, 33, ref round, sizeof(int));     // DWMWA_WINDOW_CORNER_PREFERENCE = ROUND
            int border = ColorRef(0x22, 0x27, 0x36);
            DwmSetWindowAttribute(hwnd, 34, ref border, sizeof(int));    // DWMWA_BORDER_COLOR
            int caption = ColorRef(0x09, 0x0A, 0x0E);
            DwmSetWindowAttribute(hwnd, 35, ref caption, sizeof(int));   // DWMWA_CAPTION_COLOR
            int text = ColorRef(0xA3, 0xAA, 0xBA);
            DwmSetWindowAttribute(hwnd, 36, ref text, sizeof(int));      // DWMWA_TEXT_COLOR
        }
        catch { /* Older Windows builds: keep default chrome */ }
    }

    private static int ColorRef(byte r, byte g, byte b) => r | (g << 8) | (b << 16);

    private void ShowView(FrameworkElement target)
    {
        SetupView.Visibility = target == SetupView ? Visibility.Visible : Visibility.Collapsed;
        UnlockView.Visibility = target == UnlockView ? Visibility.Visible : Visibility.Collapsed;
        VaultView.Visibility = target == VaultView ? Visibility.Visible : Visibility.Collapsed;
        AnimateIn(target, 0);
    }

    private static void AnimateIn(FrameworkElement el, double fromY = 10)
    {
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        el.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(170)) { EasingFunction = ease });
        if (fromY == 0) return;
        if (el.RenderTransform is not TranslateTransform tt || tt.IsFrozen)
        {
            tt = new TranslateTransform();
            el.RenderTransform = tt;
        }
        tt.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(fromY, 0, TimeSpan.FromMilliseconds(220)) { EasingFunction = ease });
    }

    private static void Shake(FrameworkElement el)
    {
        if (el.RenderTransform is not TranslateTransform tt || tt.IsFrozen)
        {
            tt = new TranslateTransform();
            el.RenderTransform = tt;
        }
        var anim = new DoubleAnimationUsingKeyFrames { Duration = TimeSpan.FromMilliseconds(340) };
        double[] xs = [-9, 8, -6, 4, -2, 0];
        for (int i = 0; i < xs.Length; i++)
            anim.KeyFrames.Add(new EasingDoubleKeyFrame(xs[i], KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(55 * (i + 1)))));
        tt.BeginAnimation(TranslateTransform.XProperty, anim);
    }

    private Brush Res(string key) => (Brush)FindResource(key);

    // ───────────────────────────── PIN UX helpers ─────────────────────────────

    private static void AttachPinGuard(PasswordBox pb, Func<bool> isPin)
    {
        pb.PreviewTextInput += (_, e) =>
        {
            if (isPin() && !e.Text.All(char.IsAsciiDigit)) e.Handled = true;
        };
        pb.PreviewKeyDown += (_, e) =>
        {
            if (isPin() && e.Key == Key.Space) e.Handled = true;
        };
        DataObject.AddPastingHandler(pb, (_, e) =>
        {
            if (!isPin()) return;
            string? text = e.DataObject.GetDataPresent(DataFormats.UnicodeText)
                ? e.DataObject.GetData(DataFormats.UnicodeText) as string
                : null;
            if (string.IsNullOrEmpty(text) || !text.All(char.IsAsciiDigit)) e.CancelCommand();
        });
    }

    private static void BuildPinDots(Panel host)
    {
        host.Children.Clear();
        for (int i = 0; i < 12; i++)
            host.Children.Add(new Ellipse { Width = 7, Height = 7, Margin = new Thickness(3, 0, 3, 0), StrokeThickness = 1 });
    }

    private void UpdatePinDots(Panel host, int length)
    {
        Brush filled = length >= 4 ? Res("SafeBrush") : Res("TextBrush");
        for (int i = 0; i < host.Children.Count; i++)
        {
            var dot = (Ellipse)host.Children[i];
            if (i < length)
            {
                dot.Fill = filled;
                dot.Stroke = null;
            }
            else
            {
                dot.Fill = Brushes.Transparent;
                dot.Stroke = i < 4 ? Res("HairlineStrongBrush") : Res("HairlineBrush");
            }
        }
    }

    private void ConfigureSecretBox(PasswordBox pb, bool isPin, string placeholder, bool bigPin = true)
    {
        pb.Style = (Style)FindResource(isPin && bigPin ? "PinBox" : "SecretBox");
        pb.MaxLength = isPin ? 12 : 256;
        InputMethod.SetIsInputMethodEnabled(pb, !isPin);
        Ui.SetPlaceholder(pb, placeholder);
    }

    private static string FormatMode(UnlockMode mode) => mode switch
    {
        UnlockMode.MasterPassphrase => "Master Passphrase",
        UnlockMode.WindowsDpapi => "Windows DPAPI",
        UnlockMode.PassphraseAndDpapi => "Passphrase + DPAPI",
        UnlockMode.PinAndDpapi => "PIN + DPAPI",
        _ => "Unknown"
    };

    private static string DescribeMode(UnlockMode mode) => mode switch
    {
        UnlockMode.PassphraseAndDpapi => "Passphrase + Windows DPAPI. Double-locked: opening the vault needs your passphrase and this Windows account.",
        UnlockMode.PinAndDpapi => "PIN + Windows DPAPI. A quick 4–12 digit PIN, sealed to this Windows account.",
        UnlockMode.MasterPassphrase => "Master passphrase only. Portable across PCs (PBKDF2-SHA256 + AES-256-GCM).",
        _ => "Windows DPAPI only. Zero-password: unlocks automatically for this Windows user."
    };

    // ───────────────────────────── Setup ─────────────────────────────

    private UnlockMode SelectedSetupMode =>
        SetupBoth.IsChecked == true ? UnlockMode.PassphraseAndDpapi
        : SetupPin.IsChecked == true ? UnlockMode.PinAndDpapi
        : SetupPass.IsChecked == true ? UnlockMode.MasterPassphrase
        : UnlockMode.WindowsDpapi;

    private void SetupMode_Changed(object sender, RoutedEventArgs e)
    {
        if (!_ready) return;
        UnlockMode mode = SelectedSetupMode;
        bool needsSecret = mode != UnlockMode.WindowsDpapi;
        bool isPin = mode == UnlockMode.PinAndDpapi;

        SetupModeHint.Text = DescribeMode(mode);
        SetupSecretPanel.Visibility = needsSecret ? Visibility.Visible : Visibility.Collapsed;
        SetupDpapiNote.Visibility = needsSecret ? Visibility.Collapsed : Visibility.Visible;
        SetupPinDots.Visibility = isPin ? Visibility.Visible : Visibility.Collapsed;
        SetupSecretLabel.Text = isPin ? "Choose a PIN (4–12 digits)" : "Master passphrase";
        SetupConfirmLabel.Text = isPin ? "Confirm PIN" : "Confirm passphrase";
        ConfigureSecretBox(SetupSecretBox, isPin, isPin ? "Digits only" : "At least 8 characters");
        ConfigureSecretBox(SetupConfirmBox, isPin, "Repeat it");
        SetupSecretBox.Clear();
        SetupConfirmBox.Clear();
        UpdatePinDots(SetupPinDots, 0);
        SetupErrorText.Text = string.Empty;
        CreateVaultBtn.Content = needsSecret ? "Create encrypted vault" : "Create vault with Windows";
    }

    private void SetupSecret_PasswordChanged(object sender, RoutedEventArgs e)
    {
        if (_ready) UpdatePinDots(SetupPinDots, Ui.SecretLength(SetupSecretBox));
    }

    private async void CreateVault_Click(object sender, RoutedEventArgs e)
    {
        SetupErrorText.Text = string.Empty;
        UnlockMode mode = SelectedSetupMode;

        byte[] secretUtf8 = Array.Empty<byte>();
        VaultSession? session = null;
        try
        {
            string s1 = SetupSecretBox.Password;
            string s2 = SetupConfirmBox.Password;
            if (mode == UnlockMode.PinAndDpapi)
            {
                if (!VaultStore.IsValidPin(s1)) { FailSetup("PIN must be 4–12 digits (0–9 only).", SetupSecretBox); return; }
                if (s1 != s2) { FailSetup("PINs do not match.", SetupConfirmBox); return; }
                secretUtf8 = Encoding.UTF8.GetBytes(s1);
            }
            else if (mode != UnlockMode.WindowsDpapi)
            {
                if (s1.Length < 8) { FailSetup("Passphrase must be at least 8 characters.", SetupSecretBox); return; }
                if (s1 != s2) { FailSetup("Passphrases do not match.", SetupConfirmBox); return; }
                secretUtf8 = Encoding.UTF8.GetBytes(s1);
            }

            SetupSecretBox.Clear();
            SetupConfirmBox.Clear();
            SetupCard.IsEnabled = false;
            CreateVaultBtn.Content = "Encrypting…";

            session = new VaultSession { Mode = mode };
            if (secretUtf8.Length > 0) session.SetSessionPassphrase(secretUtf8);
            var pending = session;
            await Task.Run(() => VaultStore.Save(_vaultPath, pending));
            if (_closed) { session.Dispose(); return; }
            EnterUnlockedState(session, "Encrypted vault created locally.");
            session = null;
        }
        catch (Exception ex)
        {
            session?.Dispose();
            SetupErrorText.Text = ex.Message;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(secretUtf8);
            SetupCard.IsEnabled = true;
            CreateVaultBtn.Content = mode != UnlockMode.WindowsDpapi ? "Create encrypted vault" : "Create vault with Windows";
        }
    }

    private void FailSetup(string message, PasswordBox focus)
    {
        SetupErrorText.Text = message;
        Shake(SetupCard);
        focus.Focus();
    }

    // ───────────────────────────── Unlock ─────────────────────────────

    private void PrepareUnlockView(bool autoTryDpapi, string? message = null)
    {
        UnlockErrorText.Text = string.Empty;
        UnlockInfoText.Text = message ?? string.Empty;
        try
        {
            _detectedVaultMode = VaultStore.PeekUnlockMode(_vaultPath);
        }
        catch (Exception ex)
        {
            UnlockErrorText.Text = $"Vault unreadable: {ex.Message}";
            ShowView(UnlockView);
            return;
        }

        UnlockSecretBox.Clear();
        bool needsSecret = _detectedVaultMode != UnlockMode.WindowsDpapi;
        bool isPin = _detectedVaultMode == UnlockMode.PinAndDpapi;
        ConfigureSecretBox(UnlockSecretBox, isPin, isPin ? "Enter PIN" : "Master passphrase");
        UnlockSecretBox.Visibility = needsSecret ? Visibility.Visible : Visibility.Collapsed;
        UnlockPromptLabel.Visibility = needsSecret ? Visibility.Visible : Visibility.Collapsed;
        UnlockPinDots.Visibility = isPin ? Visibility.Visible : Visibility.Collapsed;
        UpdatePinDots(UnlockPinDots, 0);
        UnlockPromptLabel.Text = isPin ? "PIN (4–12 digits)" : "Master passphrase";
        UnlockSubtitle.Text = needsSecret ? "Vault locked" : "Sealed to your Windows account";
        UnlockModeText.Text = FormatMode(_detectedVaultMode);
        ResetUnlockButton();

        ShowView(UnlockView);
        if (!needsSecret && autoTryDpapi)
        {
            TryUnlockVault();
            return;
        }
        if (needsSecret)
            Dispatcher.BeginInvoke(DispatcherPriority.Input, () => UnlockSecretBox.Focus());
    }

    private void ResetUnlockButton()
    {
        UnlockBtn.Content = _detectedVaultMode != UnlockMode.WindowsDpapi ? "Unlock vault" : "Unlock with Windows";
    }

    private void UnlockSecret_PasswordChanged(object sender, RoutedEventArgs e)
    {
        if (!_ready) return;
        UpdatePinDots(UnlockPinDots, Ui.SecretLength(UnlockSecretBox));
        if (UnlockErrorText.Text.Length > 0) UnlockErrorText.Text = string.Empty;
    }

    private void UnlockVault_Click(object sender, RoutedEventArgs e) => TryUnlockVault();

    private async void TryUnlockVault()
    {
        if (_unlocking) return;
        UnlockErrorText.Text = string.Empty;
        byte[] secretUtf8 = Array.Empty<byte>();
        _unlocking = true;
        try
        {
            if (_detectedVaultMode != UnlockMode.WindowsDpapi)
            {
                string raw = UnlockSecretBox.Password;
                if (string.IsNullOrEmpty(raw))
                {
                    UnlockErrorText.Text = _detectedVaultMode == UnlockMode.PinAndDpapi ? "Enter your PIN to unlock." : "Enter your passphrase to unlock.";
                    Shake(UnlockCard);
                    return;
                }
                secretUtf8 = Encoding.UTF8.GetBytes(raw);
                UnlockSecretBox.Clear();
            }

            UnlockCard.IsEnabled = false;
            UnlockBtn.Content = "Unlocking…";
            UnlockInfoText.Text = string.Empty;
            byte[] pending = secretUtf8;
            VaultSession session = await Task.Run(() => VaultStore.Load(_vaultPath, pending));
            if (_closed) { session.Dispose(); return; }
            EnterUnlockedState(session, "Vault unlocked.");
        }
        catch (CryptographicException)
        {
            if (_detectedVaultMode == UnlockMode.PinAndDpapi) await Task.Delay(500);
            UnlockErrorText.Text = _detectedVaultMode == UnlockMode.WindowsDpapi
                ? "Windows DPAPI decryption failed for this Windows user."
                : _detectedVaultMode == UnlockMode.PinAndDpapi
                    ? "Incorrect PIN or corrupted vault."
                    : "Incorrect passphrase or corrupted vault.";
            Shake(UnlockCard);
        }
        catch (Exception ex)
        {
            UnlockErrorText.Text = ex.Message;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(secretUtf8);
            _unlocking = false;
            UnlockCard.IsEnabled = true;
            ResetUnlockButton();
            if (_session is null && UnlockSecretBox.Visibility == Visibility.Visible)
                UnlockSecretBox.Focus();
        }
    }

    // ───────────────────────────── Session lifecycle ─────────────────────────────

    private void EnterUnlockedState(VaultSession session, string status)
    {
        CloseAllModals();
        _session?.Dispose();
        _session = session;
        TouchActivity();
        UpdateSidebarMode();
        SearchBox.Text = string.Empty;
        _platformFilter = null;
        if (NavAll.IsChecked == true) RenderCards();
        else NavAll.IsChecked = true;
        RefreshPreflight();
        SetStatus(status);
        ShowView(VaultView);
    }

    private void UpdateSidebarMode()
    {
        if (_session is null) return;
        SidebarModeText.Text = $"{FormatMode(_session.Mode)} · auto-lock {_session.Settings.AutoLockMinutes}m";
    }

    private void LockVault(string reason)
    {
        CancelAutoLogin();
        CloseAllModals();
        ClearClipboardNow(null);
        _session?.Dispose();
        _session = null;
        _cards.Clear();
        PrepareUnlockView(autoTryDpapi: false, message: reason);
    }

    private void Lock_Click(object sender, RoutedEventArgs e) => LockVault("Vault locked.");

    // ───────────────────────────── Library / cards ─────────────────────────────

    private void Nav_Checked(object sender, RoutedEventArgs e)
    {
        if (!_ready) return;
        TouchActivity();
        _platformFilter = sender == NavBnet ? AccountPlatform.BattleNet
            : sender == NavRiot ? AccountPlatform.Riot
            : null;
        RenderCards();
    }

    private void SearchBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        TouchActivity();
        SearchPlaceholder.Visibility = string.IsNullOrEmpty(SearchBox.Text) ? Visibility.Visible : Visibility.Collapsed;
        RenderCards();
    }

    private void RenderCards()
    {
        _cards.Clear();
        if (_session is null) return;

        int all = _session.Accounts.Count;
        int bnet = _session.Accounts.Count(a => a.Platform == AccountPlatform.BattleNet);
        CountAll.Text = all.ToString();
        CountBnet.Text = bnet.ToString();
        CountRiot.Text = (all - bnet).ToString();

        StageTitle.Text = _platformFilter switch
        {
            AccountPlatform.BattleNet => "Battle.net",
            AccountPlatform.Riot => "Riot Client",
            _ => "All accounts"
        };

        string q = SearchBox.Text.Trim();
        var filtered = _session.Accounts.Where(acc =>
        {
            if (_platformFilter is not null && acc.Platform != _platformFilter.Value) return false;
            if (!string.IsNullOrEmpty(q) &&
                !acc.Label.Contains(q, StringComparison.OrdinalIgnoreCase) &&
                !acc.Handle.Contains(q, StringComparison.OrdinalIgnoreCase) &&
                !acc.Notes.Contains(q, StringComparison.OrdinalIgnoreCase))
                return false;
            return true;
        }).ToList();

        int scopeCount = _platformFilter is null ? all : _session.Accounts.Count(a => a.Platform == _platformFilter.Value);
        StageSubtitle.Text = string.IsNullOrEmpty(q)
            ? $"{scopeCount} {(scopeCount == 1 ? "account" : "accounts")} · encrypted locally"
            : $"{filtered.Count} of {scopeCount} match “{q}”";

        int clipSecs = _session.Settings.ClipboardClearSeconds;
        foreach (var acc in filtered)
            _cards.Add(new AccountCardVm(acc, !_switchInProgress, acc.Id == _switchingAccountId, clipSecs));

        if (filtered.Count == 0)
        {
            bool noAccounts = scopeCount == 0 && string.IsNullOrEmpty(q);
            EmptyIcon.Text = noAccounts ? "" : "";
            EmptyTitle.Text = noAccounts
                ? (_platformFilter is null ? "No accounts yet" : $"No {StageTitle.Text} accounts")
                : "No matches";
            EmptyBody.Text = noAccounts
                ? "Add your first Battle.net or Riot account. Everything is encrypted on this PC and never touches the network."
                : $"Nothing matches “{q}”. Try a label, BattleTag, Riot ID or note.";
            EmptyAddBtn.Visibility = noAccounts ? Visibility.Visible : Visibility.Collapsed;
            EmptyState.Visibility = Visibility.Visible;
        }
        else
        {
            EmptyState.Visibility = Visibility.Collapsed;
        }
    }

    private void CardsGrid_Loaded(object sender, RoutedEventArgs e)
    {
        _cardsGrid = sender as UniformGrid;
        UpdateCardColumns();
    }

    private void CardsScroll_SizeChanged(object sender, SizeChangedEventArgs e) => UpdateCardColumns();

    private void UpdateCardColumns()
    {
        if (_cardsGrid is null) return;
        double w = CardsScroll.ActualWidth - CardsScroll.Padding.Left - CardsScroll.Padding.Right;
        int cols = w >= 1060 ? 3 : w >= 560 ? 2 : 1;
        if (_cardsGrid.Columns != cols) _cardsGrid.Columns = cols;
    }

    private static AccountRecord? AccountFrom(object sender) =>
        (sender as FrameworkElement)?.DataContext is AccountCardVm vm ? vm.Account : null;

    private void CardSwitch_Click(object sender, RoutedEventArgs e) { if (AccountFrom(sender) is { } acc) RunSafeSwitch(acc); }
    private void CardLogin_Click(object sender, RoutedEventArgs e) { if (AccountFrom(sender) is { } acc) CopyAccountLogin(acc); }
    private void CardPass_Click(object sender, RoutedEventArgs e) { if (AccountFrom(sender) is { } acc) CopyAccountPassword(acc); }
    private void CardEdit_Click(object sender, RoutedEventArgs e) { if (AccountFrom(sender) is { } acc) OpenEditor(acc); }
    private void CardDelete_Click(object sender, RoutedEventArgs e) { if (AccountFrom(sender) is { } acc) DeleteAccount(acc); }

    // ───────────────────────────── Inline modal system ─────────────────────────────

    private bool ModalOpen => _modalStack.Count > 0;

    private void PushModal(FrameworkElement card, IInputElement? focus)
    {
        if (_modalStack.Count > 0)
        {
            _modalStack[^1].Visibility = Visibility.Collapsed;
        }
        else
        {
            ModalLayer.Visibility = Visibility.Visible;
            VaultView.IsHitTestVisible = false;
            ModalScrim.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(160)));
        }
        _modalStack.Add(card);
        card.Visibility = Visibility.Visible;
        AnimateIn(card, 12);
        Dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
        {
            if (focus is not null) focus.Focus();
            else card.MoveFocus(new TraversalRequest(FocusNavigationDirection.First));
        });
    }

    private void PopModal()
    {
        if (_modalStack.Count == 0) return;
        var card = _modalStack[^1];
        _modalStack.RemoveAt(_modalStack.Count - 1);
        card.Visibility = Visibility.Collapsed;
        ScrubModal(card);

        if (_modalStack.Count > 0)
        {
            var prev = _modalStack[^1];
            prev.Visibility = Visibility.Visible;
            AnimateIn(prev, 6);
        }
        else
        {
            ModalLayer.Visibility = Visibility.Collapsed;
            VaultView.IsHitTestVisible = true;
            _modalSession = null;
            _editing = null;
        }
    }

    private void CloseAllModals()
    {
        while (_modalStack.Count > 0) PopModal();
        _modalSession = null;
        _editing = null;
        _confirmAction = null;
        _importPath = null;
    }

    /// <summary>Wipes any secret a closing modal still holds.</summary>
    private void ScrubModal(FrameworkElement card)
    {
        if (card == EditorCard)
        {
            EditorPasswordBox.Clear();
            EditorPasswordPlain.Clear();
            SetPasswordReveal(false);
        }
        else if (card == SettingsCard)
        {
            SettingsNewPass.Clear();
            SettingsConfirmPass.Clear();
        }
        else if (card == BackupCard)
        {
            BackupPassBox.Clear();
            BackupConfirmBox.Clear();
            _importPath = null;
        }
        else if (card == ConfirmCard)
        {
            _confirmAction = null;
        }
    }

    private void ModalCancel_Click(object sender, RoutedEventArgs e) => PopModal();

    private void InvokeModalPrimary()
    {
        if (!ModalOpen) return;
        var top = _modalStack[^1];
        if (top == EditorCard) EditorSave_Click(this, new RoutedEventArgs());
        else if (top == SettingsCard) SettingsSave_Click(this, new RoutedEventArgs());
        else if (top == BackupCard) BackupOk_Click(this, new RoutedEventArgs());
        else if (top == ConfirmCard) ConfirmOk_Click(this, new RoutedEventArgs());
        else if (top == VerifyCard) PopModal();
    }

    private bool ModalSessionValid => _session is not null && ReferenceEquals(_session, _modalSession);

    // ───────────────────────────── Add / edit account ─────────────────────────────

    private void AddAccount_Click(object sender, RoutedEventArgs e) => OpenEditor(null);

    private void OpenEditor(AccountRecord? acc)
    {
        if (_session is null) return;
        TouchActivity();
        CloseAllModals();
        _editing = acc;
        _modalSession = _session;

        EditorTitle.Text = acc is null ? "Add account" : "Edit account";
        EditorSubtitle.Text = acc is null
            ? "Saved with AES-256-GCM to your local vault."
            : $"Changes to {acc.Label} are re-encrypted locally.";
        EditorSaveBtn.Content = acc is null ? "Add account" : "Save changes";
        if (acc?.Platform == AccountPlatform.Riot) EditorRiot.IsChecked = true;
        else EditorBnet.IsChecked = true;
        UpdateEditorPlatformHints();

        EditorLabel.Text = acc?.Label ?? string.Empty;
        EditorHandle.Text = acc?.Handle ?? string.Empty;
        EditorLogin.Text = acc?.Login ?? string.Empty;
        EditorNotes.Text = acc?.Notes ?? string.Empty;
        EditorUsePasskey.IsChecked = acc?.Platform == AccountPlatform.BattleNet && acc.UsePasskey;
        EditorPasswordBox.Clear();
        EditorPasswordPlain.Clear();
        SetPasswordReveal(false);
        string pwPlaceholder = acc is null ? "Encrypted in your vault" : "Leave blank to keep the saved password";
        Ui.SetPlaceholder(EditorPasswordBox, pwPlaceholder);
        Ui.SetPlaceholder(EditorPasswordPlain, pwPlaceholder);
        EditorPasswordHint.Text = acc is null ? string.Empty : acc.HasPassword ? "saved · blank keeps it" : "none saved";
        EditorError.Text = string.Empty;

        PushModal(EditorCard, EditorLabel);
        Dispatcher.BeginInvoke(DispatcherPriority.Input, () => EditorLabel.SelectAll());
    }

    private void EditorPlatform_Changed(object sender, RoutedEventArgs e)
    {
        if (_ready) UpdateEditorPlatformHints();
    }

    private void UpdateEditorPlatformHints()
    {
        bool riot = EditorRiot.IsChecked == true;
        EditorHandleLabel.Text = riot ? "Riot ID" : "BattleTag";
        Ui.SetPlaceholder(EditorHandle, riot ? "name#TAG" : "name#1234");
        EditorLoginLabel.Text = riot ? "Riot username" : "Login email";
        Ui.SetPlaceholder(EditorLogin, riot ? "riot_username" : "email@example.com");
        EditorPasskeyRow.Visibility = riot ? Visibility.Collapsed : Visibility.Visible;
        if (riot) EditorUsePasskey.IsChecked = false;
    }

    private void EditorReveal_Click(object sender, RoutedEventArgs e)
    {
        TouchActivity();
        SetPasswordReveal(!_passwordRevealed);
        (_passwordRevealed ? (Control)EditorPasswordPlain : EditorPasswordBox).Focus();
    }

    private void SetPasswordReveal(bool reveal)
    {
        if (reveal == _passwordRevealed) return;
        if (reveal)
        {
            EditorPasswordPlain.Text = EditorPasswordBox.Password;
            EditorPasswordBox.Clear();
            EditorPasswordPlain.CaretIndex = EditorPasswordPlain.Text.Length;
        }
        else
        {
            EditorPasswordBox.Password = EditorPasswordPlain.Text;
            EditorPasswordPlain.Clear();
        }
        _passwordRevealed = reveal;
        EditorPasswordPlain.Visibility = reveal ? Visibility.Visible : Visibility.Collapsed;
        EditorPasswordBox.Visibility = reveal ? Visibility.Collapsed : Visibility.Visible;
        Ui.SetIcon(EditorRevealBtn, reveal ? "" : "");
        EditorRevealBtn.ToolTip = reveal ? "Hide password" : "Show password";
    }

    private void EditorSave_Click(object sender, RoutedEventArgs e)
    {
        if (!ModalSessionValid) { CloseAllModals(); return; }
        TouchActivity();
        EditorError.Text = string.Empty;

        if (string.IsNullOrWhiteSpace(EditorLabel.Text))
        {
            EditorError.Text = "Enter a short label for this account.";
            Shake(EditorCard);
            EditorLabel.Focus();
            return;
        }
        if (string.IsNullOrWhiteSpace(EditorLogin.Text))
        {
            EditorError.Text = "Enter the login email or username.";
            Shake(EditorCard);
            EditorLogin.Focus();
            return;
        }

        var session = _session!;
        AccountPlatform platform = EditorRiot.IsChecked == true ? AccountPlatform.Riot : AccountPlatform.BattleNet;
        string raw = _passwordRevealed ? EditorPasswordPlain.Text : EditorPasswordBox.Password;
        byte[] pw = string.IsNullOrEmpty(raw) ? Array.Empty<byte>() : Encoding.UTF8.GetBytes(raw);
        EditorPasswordBox.Clear();
        EditorPasswordPlain.Clear();
        string label;
        try
        {
            bool usePasskey = platform == AccountPlatform.BattleNet && EditorUsePasskey.IsChecked == true;
            if (_editing is null)
            {
                var acc = new AccountRecord
                {
                    Platform = platform,
                    Label = EditorLabel.Text.Trim(),
                    Handle = EditorHandle.Text.Trim(),
                    Login = EditorLogin.Text.Trim(),
                    Notes = EditorNotes.Text.Trim(),
                    UsePasskey = usePasskey
                };
                acc.SetPasswordUtf8(pw);
                session.Accounts.Add(acc);
                label = acc.Label;
            }
            else
            {
                var acc = _editing;
                acc.Platform = platform;
                acc.Label = EditorLabel.Text.Trim();
                acc.Handle = EditorHandle.Text.Trim();
                acc.Login = EditorLogin.Text.Trim();
                acc.Notes = EditorNotes.Text.Trim();
                acc.UsePasskey = usePasskey;
                if (pw.Length > 0) acc.SetPasswordUtf8(pw);
                label = acc.Label;
            }
            VaultStore.Save(_vaultPath, session);
        }
        catch (Exception ex)
        {
            EditorError.Text = $"Could not save: {ex.Message}";
            return;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(pw);
        }

        bool isNew = _editing is null;
        PopModal();
        RenderCards();
        SetStatus(isNew ? $"Saved {label} to encrypted vault." : $"Updated {label}.");
    }

    // ───────────────────────────── Delete (confirm) ─────────────────────────────

    private void DeleteAccount(AccountRecord acc)
    {
        if (_session is not { } activeSession) return;
        TouchActivity();
        string who = string.IsNullOrWhiteSpace(acc.Handle) ? acc.Label : $"{acc.Label} ({acc.Handle})";
        ShowConfirm($"Delete {acc.Label}?",
            $"{who} will be removed from the local vault and zeroed from memory. This can't be undone.",
            "Delete account",
            () =>
            {
                if (_session is null || !ReferenceEquals(_session, activeSession)) return;
                _session.Accounts.Remove(acc);
                acc.Dispose();
                VaultStore.Save(_vaultPath, _session);
                RenderCards();
                SetStatus("Account removed and zeroed.");
            });
    }

    private void ShowConfirm(string title, string body, string okText, Action onConfirm)
    {
        CloseAllModals();
        _modalSession = _session;
        ConfirmTitle.Text = title;
        ConfirmBody.Text = body;
        ConfirmOkBtn.Content = okText;
        _confirmAction = onConfirm;
        PushModal(ConfirmCard, ConfirmOkBtn);
    }

    private void ConfirmOk_Click(object sender, RoutedEventArgs e)
    {
        var action = _confirmAction;
        bool valid = ModalSessionValid;
        PopModal();
        if (valid) action?.Invoke();
    }

    // ───────────────────────────── Settings ─────────────────────────────

    private UnlockMode SelectedSettingsMode =>
        SetModeBoth.IsChecked == true ? UnlockMode.PassphraseAndDpapi
        : SetModePin.IsChecked == true ? UnlockMode.PinAndDpapi
        : SetModePass.IsChecked == true ? UnlockMode.MasterPassphrase
        : UnlockMode.WindowsDpapi;

    private void Settings_Click(object sender, RoutedEventArgs e)
    {
        if (_session is not { } s) return;
        TouchActivity();
        CloseAllModals();
        _modalSession = s;
        _settingsOriginalMode = s.Mode;

        RadioButton modeRadio = s.Mode switch
        {
            UnlockMode.PassphraseAndDpapi => SetModeBoth,
            UnlockMode.PinAndDpapi => SetModePin,
            UnlockMode.MasterPassphrase => SetModePass,
            _ => SetModeDpapi
        };
        if (modeRadio.IsChecked == true) UpdateSettingsSecretUi();
        else modeRadio.IsChecked = true;

        _setAutoLock = Math.Clamp(s.Settings.AutoLockMinutes, 1, 60);
        _setClipSecs = Math.Clamp(s.Settings.ClipboardClearSeconds, 5, 60);
        UpdateStepperText();
        SetLockMin.IsChecked = s.Settings.LockOnMinimize;
        SetPrefill.IsChecked = s.Settings.PrefillBattleNetEmail;
        SetAutoSubmit.IsChecked = s.Settings.AutoSubmitBattleNetLogin;
        SetBnetPath.Text = s.Settings.CustomBattleNetPath;
        SetRiotPath.Text = s.Settings.CustomRiotClientPath;
        Ui.SetPlaceholder(SetBnetPath, "Auto-detect · " + (LauncherGuard.ResolveLauncherPath(AccountPlatform.BattleNet, s.Settings) ?? "not found"));
        Ui.SetPlaceholder(SetRiotPath, "Auto-detect · " + (LauncherGuard.ResolveLauncherPath(AccountPlatform.Riot, s.Settings) ?? "not found"));
        SettingsVaultPath.Text = _vaultPath;
        SettingsVaultPath.ToolTip = _vaultPath;
        SettingsBackupStatus.Visibility = Visibility.Collapsed;
        SettingsError.Text = string.Empty;
        SettingsScroll.ScrollToTop();

        PushModal(SettingsCard, null);
    }

    private void SettingsMode_Changed(object sender, RoutedEventArgs e)
    {
        if (_ready) UpdateSettingsSecretUi();
    }

    private bool SettingsMustEnterNew(UnlockMode mode) =>
        mode != UnlockMode.WindowsDpapi &&
        (_settingsOriginalMode == UnlockMode.WindowsDpapi ||
         (_settingsOriginalMode == UnlockMode.PinAndDpapi) != (mode == UnlockMode.PinAndDpapi));

    private void UpdateSettingsSecretUi()
    {
        UnlockMode mode = SelectedSettingsMode;
        bool needsSecret = mode != UnlockMode.WindowsDpapi;
        bool isPin = mode == UnlockMode.PinAndDpapi;
        bool mustEnterNew = SettingsMustEnterNew(mode);

        SettingsModeHint.Text = DescribeMode(mode);
        SettingsSecretPanel.Visibility = needsSecret ? Visibility.Visible : Visibility.Collapsed;
        SettingsPinDots.Visibility = isPin ? Visibility.Visible : Visibility.Collapsed;
        SettingsSecretLabel.Text = isPin
            ? (mustEnterNew ? "Set a 4–12 digit PIN (required)" : "New PIN · leave blank to keep the current PIN")
            : (mustEnterNew ? "Set a master passphrase · 8+ characters (required)" : "New passphrase · leave blank to keep the current one");
        ConfigureSecretBox(SettingsNewPass, isPin, isPin ? "New PIN" : "New passphrase", bigPin: false);
        ConfigureSecretBox(SettingsConfirmPass, isPin, isPin ? "Confirm PIN" : "Confirm passphrase", bigPin: false);
        SettingsNewPass.Clear();
        SettingsConfirmPass.Clear();
        UpdatePinDots(SettingsPinDots, 0);
        SettingsError.Text = string.Empty;
    }

    private void SettingsNewPass_PasswordChanged(object sender, RoutedEventArgs e)
    {
        if (_ready) UpdatePinDots(SettingsPinDots, Ui.SecretLength(SettingsNewPass));
    }

    private void UpdateStepperText()
    {
        AutoLockValue.Text = $"{_setAutoLock} min";
        ClipValue.Text = $"{_setClipSecs} s";
    }

    private static int StepPreset(int[] presets, int current, int direction)
    {
        if (direction > 0)
        {
            foreach (int p in presets) if (p > current) return p;
            return presets[^1];
        }
        for (int i = presets.Length - 1; i >= 0; i--) if (presets[i] < current) return presets[i];
        return presets[0];
    }

    private void AutoLockMinus_Click(object sender, RoutedEventArgs e) { _setAutoLock = StepPreset(AutoLockPresets, _setAutoLock, -1); UpdateStepperText(); }
    private void AutoLockPlus_Click(object sender, RoutedEventArgs e) { _setAutoLock = StepPreset(AutoLockPresets, _setAutoLock, +1); UpdateStepperText(); }
    private void ClipMinus_Click(object sender, RoutedEventArgs e) { _setClipSecs = StepPreset(ClipPresets, _setClipSecs, -1); UpdateStepperText(); }
    private void ClipPlus_Click(object sender, RoutedEventArgs e) { _setClipSecs = StepPreset(ClipPresets, _setClipSecs, +1); UpdateStepperText(); }

    private void BrowseBnet_Click(object sender, RoutedEventArgs e) => PickExe(SetBnetPath, "Select Battle.net Launcher");
    private void BrowseRiot_Click(object sender, RoutedEventArgs e) => PickExe(SetRiotPath, "Select RiotClientServices.exe");

    private void PickExe(TextBox target, string title)
    {
        var flowSession = _session;
        var dlg = new Microsoft.Win32.OpenFileDialog
        {
            Title = title,
            Filter = "Executables (*.exe)|*.exe",
            CheckFileExists = true
        };
        if (dlg.ShowDialog(this) == true && ReferenceEquals(_session, flowSession) && ModalOpen)
            target.Text = dlg.FileName;
        TouchActivity();
    }

    private void SettingsSave_Click(object sender, RoutedEventArgs e)
    {
        if (!ModalSessionValid) { CloseAllModals(); return; }
        TouchActivity();
        SettingsError.Text = string.Empty;

        UnlockMode chosen = SelectedSettingsMode;
        bool needsSecret = chosen != UnlockMode.WindowsDpapi;
        bool isPin = chosen == UnlockMode.PinAndDpapi;
        bool mustEnterNew = SettingsMustEnterNew(chosen);
        string newSecret = SettingsNewPass.Password;

        if (needsSecret && (!string.IsNullOrEmpty(newSecret) || mustEnterNew))
        {
            if (isPin)
            {
                if (!VaultStore.IsValidPin(newSecret)) { FailSettings("PIN must be 4–12 digits (numbers 0–9 only).", SettingsNewPass); return; }
                if (newSecret != SettingsConfirmPass.Password) { FailSettings("PINs do not match.", SettingsConfirmPass); return; }
            }
            else
            {
                if (newSecret.Length < 8) { FailSettings("Use at least 8 characters for the master passphrase.", SettingsNewPass); return; }
                if (newSecret != SettingsConfirmPass.Password) { FailSettings("Passphrases do not match.", SettingsConfirmPass); return; }
            }
        }

        byte[] newPass = needsSecret && !string.IsNullOrEmpty(newSecret) ? Encoding.UTF8.GetBytes(newSecret) : Array.Empty<byte>();
        SettingsNewPass.Clear();
        SettingsConfirmPass.Clear();
        var session = _session!;
        try
        {
            session.Mode = chosen;
            if (chosen == UnlockMode.WindowsDpapi)
                session.SetSessionPassphrase(ReadOnlySpan<byte>.Empty);
            else if (newPass.Length > 0)
                session.SetSessionPassphrase(newPass);

            session.Settings.AutoLockMinutes = _setAutoLock;
            session.Settings.ClipboardClearSeconds = _setClipSecs;
            session.Settings.PrefillBattleNetEmail = SetPrefill.IsChecked == true;
            session.Settings.AutoSubmitBattleNetLogin = SetAutoSubmit.IsChecked == true;
            session.Settings.LockOnMinimize = SetLockMin.IsChecked == true;
            session.Settings.CustomBattleNetPath = SetBnetPath.Text.Trim();
            session.Settings.CustomRiotClientPath = SetRiotPath.Text.Trim();

            VaultStore.Save(_vaultPath, session);
        }
        catch (Exception ex)
        {
            SettingsError.Text = $"Save failed: {ex.Message}";
            return;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(newPass);
        }

        PopModal();
        UpdateSidebarMode();
        RenderCards();
        SetStatus("Settings saved and vault re-encrypted.");
    }

    private void FailSettings(string message, PasswordBox focus)
    {
        SettingsError.Text = message;
        Shake(SettingsCard);
        focus.Focus();
    }

    // ───────────────────────────── Portable backup (.cvbak) ─────────────────────────────

    private void ExportBackup_Click(object sender, RoutedEventArgs e)
    {
        if (!ModalSessionValid) { CloseAllModals(); return; }
        TouchActivity();
        _backupIsExport = true;
        _importPath = null;
        BackupTitle.Text = "Set a backup passphrase";
        BackupBody.Text = "Encrypts the portable .cvbak independently of Windows. Use 8+ characters. You'll need it to import on another PC.";
        BackupConfirmPanel.Visibility = Visibility.Visible;
        BackupOkBtn.Content = "Continue";
        BackupError.Text = string.Empty;
        PushModal(BackupCard, BackupPassBox);
    }

    private void ImportBackup_Click(object sender, RoutedEventArgs e)
    {
        if (!ModalSessionValid) { CloseAllModals(); return; }
        TouchActivity();
        var flowSession = _session;
        var dlg = new Microsoft.Win32.OpenFileDialog
        {
            Title = "Import Switchbox backup",
            Filter = "Switchbox Portable Backup (*.cvbak)|*.cvbak|All Files (*.*)|*.*",
            CheckFileExists = true
        };
        if (dlg.ShowDialog(this) != true) return;
        if (!ReferenceEquals(_session, flowSession) || !ModalSessionValid) return;
        TouchActivity();

        _backupIsExport = false;
        _importPath = dlg.FileName;
        BackupTitle.Text = "Unlock backup";
        BackupBody.Text = $"{Path.GetFileName(dlg.FileName)} · enter the passphrase it was exported with. Accounts are merged and de-duplicated.";
        BackupConfirmPanel.Visibility = Visibility.Collapsed;
        BackupOkBtn.Content = "Decrypt & import";
        BackupError.Text = string.Empty;
        PushModal(BackupCard, BackupPassBox);
    }

    private void BackupOk_Click(object sender, RoutedEventArgs e)
    {
        if (!ModalSessionValid) { CloseAllModals(); return; }
        TouchActivity();
        BackupError.Text = string.Empty;
        var session = _session!;

        if (_backupIsExport)
        {
            if (BackupPassBox.Password.Length < 8) { FailBackup("Use at least 8 characters for the backup passphrase.", BackupPassBox); return; }
            if (BackupPassBox.Password != BackupConfirmBox.Password) { FailBackup("Passphrases do not match.", BackupConfirmBox); return; }

            var saveDlg = new Microsoft.Win32.SaveFileDialog
            {
                Title = "Export Switchbox backup",
                Filter = "Switchbox Portable Backup (*.cvbak)|*.cvbak",
                FileName = $"Switchbox-Backup-{DateTime.Now:yyyy-MM-dd}.cvbak",
                OverwritePrompt = true
            };
            if (saveDlg.ShowDialog(this) != true) return;
            if (!ModalSessionValid || !ReferenceEquals(_session, session)) return;
            TouchActivity();

            byte[] passUtf8 = Encoding.UTF8.GetBytes(BackupPassBox.Password);
            BackupPassBox.Clear();
            BackupConfirmBox.Clear();
            try
            {
                VaultStore.ExportPortableBackup(saveDlg.FileName, session, passUtf8);
                PopModal();
                ShowBackupResult($"Exported {session.Accounts.Count} account(s) to {Path.GetFileName(saveDlg.FileName)}.");
            }
            catch (Exception ex)
            {
                BackupError.Text = $"Export failed: {ex.Message}";
            }
            finally
            {
                CryptographicOperations.ZeroMemory(passUtf8);
            }
        }
        else
        {
            if (_importPath is null) { PopModal(); return; }
            if (string.IsNullOrEmpty(BackupPassBox.Password)) { FailBackup("Enter the backup passphrase.", BackupPassBox); return; }

            byte[] passUtf8 = Encoding.UTF8.GetBytes(BackupPassBox.Password);
            BackupPassBox.Clear();
            try
            {
                int count;
                using (var imported = VaultStore.ImportPortableBackup(_importPath, passUtf8))
                    count = VaultStore.MergeAccounts(session, imported);
                VaultStore.Save(_vaultPath, session);
                PopModal();
                RenderCards();
                SetStatus("Imported backup accounts and saved vault.");
                ShowBackupResult($"Imported {count} account(s) and saved them to your encrypted vault.");
            }
            catch (CryptographicException)
            {
                FailBackup("Wrong backup passphrase or invalid backup file.", BackupPassBox);
            }
            catch (Exception ex)
            {
                BackupError.Text = $"Import failed: {ex.Message}";
            }
            finally
            {
                CryptographicOperations.ZeroMemory(passUtf8);
            }
        }
    }

    private void FailBackup(string message, PasswordBox focus)
    {
        BackupError.Text = message;
        Shake(BackupCard);
        focus.Focus();
    }

    private void ShowBackupResult(string message)
    {
        SettingsBackupText.Text = message;
        SettingsBackupStatus.Visibility = Visibility.Visible;
        AnimateIn(SettingsBackupStatus, 4);
    }

    // ───────────────────────────── Safe Switch ─────────────────────────────

    private async void RunSafeSwitch(AccountRecord acc)
    {
        if (_session is null || _switchInProgress) return;
        TouchActivity();
        RefreshPreflight();

        bool runBnetAutoLogin = acc.Platform == AccountPlatform.BattleNet &&
                                _session.Settings.AutoSubmitBattleNetLogin &&
                                !string.IsNullOrWhiteSpace(acc.Login) && (acc.HasPassword || acc.UsePasskey);
        bool runRiotUia = acc.Platform == AccountPlatform.Riot &&
                          !string.IsNullOrWhiteSpace(acc.Login) && acc.HasPassword;
        bool usePasskey = acc.Platform == AccountPlatform.BattleNet && acc.UsePasskey;

        byte[] pwSnapshot = ((runBnetAutoLogin && !usePasskey) || runRiotUia) ? acc.PasswordUtf8.ToArray() : Array.Empty<byte>();
        string accLabel = acc.Label;
        string accLogin = acc.Login;
        var settings = _session.Settings;
        var activeSession = _session;

        _switchInProgress = true;
        _switchingAccountId = acc.Id;
        _autoLoginCts?.Dispose();
        _autoLoginCts = new CancellationTokenSource();
        CancellationToken ct = _autoLoginCts.Token;

        RenderCards();
        ShowStatusAction((runBnetAutoLogin || runRiotUia) ? "Cancel" : null);
        PaintStatus($"Switching launcher for {accLabel}…", Tone.Live);

        try
        {
            SwitchResult result = await Task.Run(() => LauncherGuard.SafeSwitch(acc, settings), ct);
            RefreshPreflight();

            if (!ReferenceEquals(_session, activeSession))
            {
                CryptographicOperations.ZeroMemory(pwSnapshot);
                return;
            }
            if (!result.Ok)
            {
                CryptographicOperations.ZeroMemory(pwSnapshot);
                SetStatus(result.Message, isWarning: true);
                return;
            }

            if (runBnetAutoLogin)
            {
                var preLogs = result.PreExistingBattleNetLogs ?? new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                SwitchResult loginRes = await Task.Run(() => BattleNetAutoLogin.CompleteLoginAsync(
                    accLabel, accLogin, pwSnapshot, _clipboard, preLogs,
                    hwnd => Dispatcher.Invoke(() => BattleNetAutoLogin.BringWindowToFront(hwnd)),
                    msg => Dispatcher.BeginInvoke(() => { TouchActivity(); PaintStatus(msg, Tone.Live); }),
                    ct, usePasskey: usePasskey), ct);
                SetStatus(loginRes.Message, isWarning: !loginRes.Ok);
            }
            else if (runRiotUia)
            {
                SwitchResult riotRes = await Task.Run(() => RiotUiaLogin.WaitFocusAndFillAsync(
                    accLabel, accLogin, pwSnapshot,
                    hwnd => Dispatcher.Invoke(() => BattleNetAutoLogin.BringWindowToFront(hwnd)),
                    msg => Dispatcher.BeginInvoke(() => { TouchActivity(); PaintStatus(msg, Tone.Live); }),
                    ct), ct);
                SetStatus(riotRes.Message, isWarning: !riotRes.Ok);
            }
            else if (!string.IsNullOrWhiteSpace(acc.Login))
            {
                if (_clipboard.CopySecretText(acc.Login))
                    StartClipboardCountdown($"{result.Message} · Paste login (Ctrl+V) ·");
                else
                    SetStatus($"{result.Message} · Clipboard busy — click Login.", isWarning: true);
            }
            else
            {
                SetStatus(result.Message);
            }
        }
        catch (OperationCanceledException)
        {
            CryptographicOperations.ZeroMemory(pwSnapshot);
            _clipboard.ClearIfOwned();
            SetStatus("Launcher auto-login cancelled.", isWarning: true);
        }
        catch (Exception ex)
        {
            CryptographicOperations.ZeroMemory(pwSnapshot);
            _clipboard.ClearIfOwned();
            SetStatus($"Switch error: {ex.Message}", isWarning: true);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(pwSnapshot);
            _switchInProgress = false;
            _switchingAccountId = null;
            ShowStatusAction(_clipboardExpiresUtc.HasValue ? "Clear now" : null);
            RenderCards();
        }
    }

    private void CancelAutoLogin()
    {
        try { _autoLoginCts?.Cancel(); } catch { }
    }

    // ───────────────────────────── Clipboard ─────────────────────────────

    private void CopyAccountLogin(AccountRecord acc)
    {
        TouchActivity();
        if (_clipboard.CopySecretText(acc.Login))
            StartClipboardCountdown($"Login ({acc.Label}) copied ·");
        else
            SetStatus("Could not open Windows clipboard.", isWarning: true);
    }

    private void CopyAccountPassword(AccountRecord acc)
    {
        TouchActivity();
        if (_clipboard.CopySecretUtf8(acc.PasswordUtf8))
            StartClipboardCountdown($"Password ({acc.Label}) copied ·");
        else
            SetStatus("Could not open Windows clipboard.", isWarning: true);
    }

    private void StatusActionBtn_Click(object sender, RoutedEventArgs e)
    {
        TouchActivity();
        if (_switchInProgress)
        {
            CancelAutoLogin();
            SetStatus("Auto-login cancelled.", isWarning: true);
        }
        else
        {
            ClearClipboardNow("Clipboard cleared.");
        }
    }

    private void StartClipboardCountdown(string label)
    {
        int seconds = _session?.Settings.ClipboardClearSeconds ?? 12;
        _clipboardLabel = label;
        _clipboardExpiresUtc = DateTime.UtcNow.AddSeconds(seconds);
        if (!_switchInProgress) ShowStatusAction("Clear now");
        ClipBar.Visibility = Visibility.Visible;
        ClipBarScale.BeginAnimation(ScaleTransform.ScaleXProperty,
            new DoubleAnimation(1, 0, TimeSpan.FromSeconds(seconds)));
        UpdateClipboardStatus();
    }

    private void ClearClipboardNow(string? statusMessage)
    {
        bool hadOwned = _clipboard.HasActiveSecret;
        bool cleared = _clipboard.ClearIfOwned();
        if (hadOwned && !cleared && _clipboard.HasActiveSecret)
        {
            SetStatus("Clipboard busy — click Clear now to retry.", isWarning: true);
            return;
        }
        StopClipboardTracking();
        if (statusMessage is not null) SetStatus(statusMessage);
    }

    private void StopClipboardTracking()
    {
        _clipboardExpiresUtc = null;
        _clipboardLabel = string.Empty;
        ClipBarScale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
        ClipBar.Visibility = Visibility.Collapsed;
        if (!_switchInProgress) ShowStatusAction(null);
    }

    private void UpdateClipboardStatus()
    {
        if (!_clipboardExpiresUtc.HasValue) return;
        int remain = Math.Max(1, (int)Math.Ceiling((_clipboardExpiresUtc.Value - DateTime.UtcNow).TotalSeconds));
        PaintStatus($"{_clipboardLabel} hidden from Win+V · auto-wipes in {remain}s", Tone.Live);
    }

    // ───────────────────────────── Timer, preflight, status ─────────────────────────────

    private void OnUiTick()
    {
        _tickCount++;
        if (_clipboardExpiresUtc.HasValue)
        {
            if (!_clipboard.HasActiveSecret)
            {
                StopClipboardTracking();
                SetStatus("Clipboard replaced externally · tracking stopped.");
            }
            else if (DateTime.UtcNow >= _clipboardExpiresUtc.Value)
            {
                ClearClipboardNow("Clipboard auto-wiped.");
            }
            else
            {
                UpdateClipboardStatus();
            }
        }

        if (_session is not null)
        {
            if (_tickCount % 20 == 0 && !_switchInProgress) RefreshPreflight();
            int lockMin = Math.Clamp(_session.Settings.AutoLockMinutes, 1, 60);
            if ((DateTime.UtcNow - _lastActivityUtc).TotalMinutes >= lockMin)
                LockVault($"Auto-locked after {lockMin}m idle.");
        }
    }

    private void RefreshPreflight()
    {
        string? game = LauncherGuard.FindActiveGameProcess();
        bool safe = game is null;
        PreflightPill.Background = Res(safe ? "SafeSoftBrush" : "AmberSoftBrush");
        PreflightPill.BorderBrush = Res(safe ? "SafeLineBrush" : "AmberLineBrush");
        PreflightText.Foreground = Res(safe ? "SafeBrush" : "AmberBrush");
        PreflightDot.Fill = Res(safe ? "SafeBrush" : "AmberBrush");
        PreflightGlow.Color = safe ? Color.FromRgb(0x34, 0xD3, 0x99) : Color.FromRgb(0xF5, 0xB7, 0x4F);
        PreflightText.Text = safe ? "Safe · Offline" : $"In game · {game}";
    }

    private enum Tone { Neutral, Ok, Warn, Live }

    private void PaintStatus(string text, Tone tone)
    {
        StatusText.Text = text;
        StatusText.Foreground = Res(tone switch
        {
            Tone.Warn => "DangerTextBrush",
            Tone.Live => "AmberBrush",
            _ => "TextSecondaryBrush"
        });
        StatusDot.Fill = Res(tone switch
        {
            Tone.Warn => "DangerTextBrush",
            Tone.Live => "AmberBrush",
            Tone.Ok => "SafeBrush",
            _ => "TextFaintBrush"
        });
    }

    private void SetStatus(string text, bool isWarning = false)
    {
        if (_clipboardExpiresUtc.HasValue && !isWarning) return;
        PaintStatus(text, isWarning ? Tone.Warn : Tone.Ok);
    }

    private void ShowStatusAction(string? content)
    {
        if (content is null)
        {
            StatusActionBtn.Visibility = Visibility.Collapsed;
            ShortcutHint.Visibility = Visibility.Visible;
        }
        else
        {
            StatusActionBtn.Content = content;
            StatusActionBtn.Visibility = Visibility.Visible;
            ShortcutHint.Visibility = Visibility.Collapsed;
        }
    }

    internal void ReportUnhandled(Exception ex) => PaintStatus($"Unexpected error: {ex.Message}", Tone.Warn);

    // ───────────────────────────── Window events & keyboard ─────────────────────────────

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        TouchActivity();
        bool ctrl = Keyboard.Modifiers == ModifierKeys.Control;
        bool focusOnButton = Keyboard.FocusedElement is ButtonBase;

        if (_session is not null && ctrl && e.Key == Key.L)
        {
            e.Handled = true;
            LockVault("Vault locked (Ctrl+L).");
            return;
        }

        if (ModalOpen)
        {
            if (e.Key == Key.Escape) { e.Handled = true; PopModal(); }
            else if (e.Key == Key.Enter && !focusOnButton) { e.Handled = true; InvokeModalPrimary(); }
            return;
        }

        if (SetupView.Visibility == Visibility.Visible)
        {
            if (e.Key == Key.Enter && !focusOnButton) { e.Handled = true; CreateVault_Click(this, new RoutedEventArgs()); }
            return;
        }
        if (UnlockView.Visibility == Visibility.Visible)
        {
            if (e.Key == Key.Enter && !focusOnButton) { e.Handled = true; TryUnlockVault(); }
            return;
        }
        if (_session is null) return;

        if (ctrl && e.Key == Key.F)
        {
            e.Handled = true;
            SearchBox.Focus();
            SearchBox.SelectAll();
        }
        else if (ctrl && e.Key == Key.N)
        {
            e.Handled = true;
            OpenEditor(null);
        }
        else if (e.Key == Key.Escape)
        {
            if (_switchInProgress) { e.Handled = true; CancelAutoLogin(); }
            else if (_clipboardExpiresUtc.HasValue) { e.Handled = true; ClearClipboardNow("Clipboard cleared (Esc)."); }
            else if (SearchBox.IsKeyboardFocused && SearchBox.Text.Length > 0) { e.Handled = true; SearchBox.Clear(); }
        }
    }

    private void Window_PreviewInput(object sender, InputEventArgs e) => TouchActivity();

    private void Window_Activated(object? sender, EventArgs e)
    {
        TouchActivity();
        if (_session is not null) RefreshPreflight();
    }

    private void Window_StateChanged(object? sender, EventArgs e)
    {
        if (WindowState == WindowState.Minimized && _session?.Settings.LockOnMinimize == true)
            LockVault("Vault locked on minimize.");
    }

    private void Window_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        double max = Math.Max(320, AppRoot.ActualHeight - 48);
        SettingsCard.MaxHeight = max;
        EditorCard.MaxHeight = max;
    }

    private void Window_Closing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        _closed = true;
        CancelAutoLogin();
        CloseAllModals();
        _uiTimer.Stop();
        _clipboard.ClearIfOwned();
        _session?.Dispose();
        _session = null;
    }

    private void TouchActivity() => _lastActivityUtc = DateTime.UtcNow;

    // ───────────────────────────── Verify Offline & Security ─────────────────────────────

    private void VerifyOffline_Click(object sender, MouseButtonEventArgs e)
    {
        TouchActivity();
        var refs = Assembly.GetExecutingAssembly().GetReferencedAssemblies();
        int netCount = refs.Count(a =>
            a.Name is not null &&
            (a.Name.Contains("Net", StringComparison.OrdinalIgnoreCase) ||
             a.Name.Contains("Http", StringComparison.OrdinalIgnoreCase) ||
             a.Name.Contains("Web", StringComparison.OrdinalIgnoreCase)));
        VerifyAssembliesText.Text = netCount == 0
            ? $"✓ 0 network assemblies linked ({refs.Length} total .NET/WPF references)"
            : $"Warning: {netCount} network-named assemblies detected";

        if (File.Exists(_vaultPath))
        {
            var fi = new FileInfo(_vaultPath);
            byte[] hdr = new byte[4];
            using (var fs = File.OpenRead(_vaultPath)) fs.ReadExactly(hdr);
            string magic = Encoding.ASCII.GetString(hdr);
            VerifyVaultText.Text = $"✓ Vault encrypted on disk: {magic} header · AES-256-GCM · {fi.Length:N0} bytes";
        }
        else
        {
            VerifyVaultText.Text = "No vault file created yet.";
        }

        string exePath = Environment.ProcessPath ?? Process.GetCurrentProcess().MainModule?.FileName ?? "Switchbox.exe";
        int pid = Environment.ProcessId;
        var v = Assembly.GetExecutingAssembly().GetName().Version;
        string vTag = v is null ? "dev" : $"v{v.Major}.{v.Minor}.{v.Build}";
        VerifyProcessText.Text = $"{vTag} · PID {pid} · {exePath}";

        VerifyConnCmd.Text = $"$p={pid}; Get-NetTCPConnection -OwningProcess $p -EA 0; Get-NetUDPEndpoint -OwningProcess $p -EA 0";
        VerifyFirewallCmd.Text = $"New-NetFirewallRule -DisplayName \"Switchbox (Offline Block)\" -Direction Outbound -Program \"{exePath}\" -Action Block";
        VerifyFeedback.Text = string.Empty;

        PushModal(VerifyCard, null);
    }

    private void VerifyCopyConnCmd_Click(object sender, RoutedEventArgs e)
    {
        TouchActivity();
        try
        {
            Clipboard.SetText(VerifyConnCmd.Text);
            VerifyFeedback.Text = "Copied PowerShell connection check command — paste into PowerShell to verify.";
        }
        catch { VerifyFeedback.Text = "Could not copy command to clipboard."; }
    }

    private void VerifyCopyFirewallCmd_Click(object sender, RoutedEventArgs e)
    {
        TouchActivity();
        try
        {
            Clipboard.SetText(VerifyFirewallCmd.Text);
            VerifyFeedback.Text = "Copied Windows Firewall block command — paste into Admin PowerShell to apply.";
        }
        catch { VerifyFeedback.Text = "Could not copy command to clipboard."; }
    }

    private void CheckForUpdates_Click(object sender, RoutedEventArgs e)
    {
        TouchActivity();
        string baseDir = AppContext.BaseDirectory;
        string updater = Path.Combine(baseDir, "Update-Switchbox.bat");
        if (!File.Exists(updater))
            updater = Path.GetFullPath(Path.Combine(baseDir, "..", "scripts", "Update-Switchbox.bat"));

        if (!File.Exists(updater))
        {
            ShowBackupResult("Update-Switchbox.bat not found next to Switchbox.exe — download the latest portable ZIP from GitHub Releases.");
            return;
        }

        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = updater,
                WorkingDirectory = Path.GetDirectoryName(updater) ?? baseDir,
                UseShellExecute = true
            });
            ShowBackupResult("Launched Update-Switchbox.bat — Switchbox will restart automatically if a newer release is found.");
        }
        catch (Exception ex)
        {
            ShowBackupResult($"Could not launch updater: {ex.Message}");
        }
    }
}

/// <summary>Immutable snapshot of one account for the card grid (no secrets).</summary>
internal sealed class AccountCardVm
{
    public AccountCardVm(AccountRecord account, bool canAct, bool isSwitching, int clipSeconds)
    {
        Account = account;
        Label = account.Label;
        Handle = account.Handle;
        MaskedLogin = string.IsNullOrWhiteSpace(account.Login) ? "no login" : account.MaskedLogin();
        Notes = account.Notes;
        IsBnet = account.Platform == AccountPlatform.BattleNet;
        HasPassword = account.HasPassword;
        UsePasskey = IsBnet && account.UsePasskey;
        CanAct = canAct;
        IsSwitching = isSwitching;
        CanCopyLogin = canAct && !string.IsNullOrWhiteSpace(account.Login);
        CanCopyPass = canAct && account.HasPassword;
        Initials = MakeInitials(account.Label);
        CopyLoginHint = $"Copy login · auto-wipes in {clipSeconds}s";
        CopyPassHint = $"Copy password · hidden from Win+V · auto-wipes in {clipSeconds}s";
        SwitchHint = IsBnet
            ? (UsePasskey
                ? "Close Battle.net, submit email and click 'Use passkey' for Windows Hello"
                : "Close Battle.net, reset its login session and relaunch for this account")
            : "Close Riot Client, relaunch and auto-fill sign-in (Esc cancels)";
    }

    internal AccountRecord Account { get; }
    public string Label { get; }
    public string Handle { get; }
    public bool HasHandle => !string.IsNullOrWhiteSpace(Handle);
    public string MaskedLogin { get; }
    public string Notes { get; }
    public bool HasNotes => !string.IsNullOrWhiteSpace(Notes);
    public bool IsBnet { get; }
    public string PlatformText => IsBnet ? "BATTLE.NET" : "RIOT";
    public bool HasPassword { get; }
    public bool UsePasskey { get; }
    public bool NoPassword => !HasPassword && !UsePasskey;
    public bool CanAct { get; }
    public bool IsSwitching { get; }
    public bool CanCopyLogin { get; }
    public bool CanCopyPass { get; }
    public string Initials { get; }
    public string SwitchText => IsSwitching ? "Switching…" : "Safe Switch";
    public string SwitchHint { get; }
    public string CopyLoginHint { get; }
    public string CopyPassHint { get; }

    private static string MakeInitials(string label)
    {
        var words = label.Split([' ', '-', '_', '.'], StringSplitOptions.RemoveEmptyEntries);
        if (words.Length == 0) return "?";
        if (words.Length == 1)
            return words[0].Length >= 2 ? char.ToUpperInvariant(words[0][0]) + words[0][1..2].ToLowerInvariant() : words[0].ToUpperInvariant();
        return string.Concat(char.ToUpperInvariant(words[0][0]), char.ToUpperInvariant(words[1][0]));
    }
}

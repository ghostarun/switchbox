using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace CreepyVault;

/// <summary>
/// Attached UI properties used by the obsidian theme templates (icons, hover brushes,
/// placeholders). Pure WPF, no third-party toolkit.
/// </summary>
public static class Ui
{
    public static readonly DependencyProperty IconProperty =
        DependencyProperty.RegisterAttached("Icon", typeof(string), typeof(Ui), new PropertyMetadata(null));
    public static string? GetIcon(DependencyObject d) => (string?)d.GetValue(IconProperty);
    public static void SetIcon(DependencyObject d, string? value) => d.SetValue(IconProperty, value);

    public static readonly DependencyProperty IconSizeProperty =
        DependencyProperty.RegisterAttached("IconSize", typeof(double), typeof(Ui), new PropertyMetadata(13.0));
    public static double GetIconSize(DependencyObject d) => (double)d.GetValue(IconSizeProperty);
    public static void SetIconSize(DependencyObject d, double value) => d.SetValue(IconSizeProperty, value);

    public static readonly DependencyProperty CornerRadiusProperty =
        DependencyProperty.RegisterAttached("CornerRadius", typeof(CornerRadius), typeof(Ui), new PropertyMetadata(new CornerRadius(8)));
    public static CornerRadius GetCornerRadius(DependencyObject d) => (CornerRadius)d.GetValue(CornerRadiusProperty);
    public static void SetCornerRadius(DependencyObject d, CornerRadius value) => d.SetValue(CornerRadiusProperty, value);

    public static readonly DependencyProperty HoverBackgroundProperty =
        DependencyProperty.RegisterAttached("HoverBackground", typeof(Brush), typeof(Ui), new PropertyMetadata(Brushes.Transparent));
    public static Brush GetHoverBackground(DependencyObject d) => (Brush)d.GetValue(HoverBackgroundProperty);
    public static void SetHoverBackground(DependencyObject d, Brush value) => d.SetValue(HoverBackgroundProperty, value);

    public static readonly DependencyProperty PressedBackgroundProperty =
        DependencyProperty.RegisterAttached("PressedBackground", typeof(Brush), typeof(Ui), new PropertyMetadata(Brushes.Transparent));
    public static Brush GetPressedBackground(DependencyObject d) => (Brush)d.GetValue(PressedBackgroundProperty);
    public static void SetPressedBackground(DependencyObject d, Brush value) => d.SetValue(PressedBackgroundProperty, value);

    public static readonly DependencyProperty HoverBorderBrushProperty =
        DependencyProperty.RegisterAttached("HoverBorderBrush", typeof(Brush), typeof(Ui), new PropertyMetadata(Brushes.Transparent));
    public static Brush GetHoverBorderBrush(DependencyObject d) => (Brush)d.GetValue(HoverBorderBrushProperty);
    public static void SetHoverBorderBrush(DependencyObject d, Brush value) => d.SetValue(HoverBorderBrushProperty, value);

    public static readonly DependencyProperty HoverForegroundProperty =
        DependencyProperty.RegisterAttached("HoverForeground", typeof(Brush), typeof(Ui), new PropertyMetadata(Brushes.White));
    public static Brush GetHoverForeground(DependencyObject d) => (Brush)d.GetValue(HoverForegroundProperty);
    public static void SetHoverForeground(DependencyObject d, Brush value) => d.SetValue(HoverForegroundProperty, value);

    /// <summary>Placeholder text for TextBox / PasswordBox templates.</summary>
    public static readonly DependencyProperty PlaceholderProperty =
        DependencyProperty.RegisterAttached("Placeholder", typeof(string), typeof(Ui), new PropertyMetadata(string.Empty, OnPlaceholderChanged));
    public static string GetPlaceholder(DependencyObject d) => (string)d.GetValue(PlaceholderProperty);
    public static void SetPlaceholder(DependencyObject d, string value) => d.SetValue(PlaceholderProperty, value);

    /// <summary>True while a PasswordBox is empty (tracked without materialising the secret as a string).</summary>
    public static readonly DependencyProperty IsEmptyProperty =
        DependencyProperty.RegisterAttached("IsEmpty", typeof(bool), typeof(Ui), new PropertyMetadata(true));
    public static bool GetIsEmpty(DependencyObject d) => (bool)d.GetValue(IsEmptyProperty);
    public static void SetIsEmpty(DependencyObject d, bool value) => d.SetValue(IsEmptyProperty, value);

    private static void OnPlaceholderChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not PasswordBox pb) return;
        pb.PasswordChanged -= OnPasswordChanged;
        pb.PasswordChanged += OnPasswordChanged;
        SetIsEmpty(pb, SecretLength(pb) == 0);
    }

    private static void OnPasswordChanged(object sender, RoutedEventArgs e)
    {
        if (sender is PasswordBox pb) SetIsEmpty(pb, SecretLength(pb) == 0);
    }

    /// <summary>Length of a PasswordBox secret via SecureString (no managed string copy).</summary>
    public static int SecretLength(PasswordBox pb)
    {
        using var s = pb.SecurePassword;
        return s.Length;
    }
}

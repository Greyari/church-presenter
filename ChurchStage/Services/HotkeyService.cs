#nullable enable

using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace ChurchStage.Services;

/// <summary>
/// Aksi pintasan papan ketik yang didukung oleh jendela operator.
/// </summary>
public enum HotkeyAction
{
    NextSlide,
    PreviousSlide,
    ClearText,
    BlackScreen,
    LogoScreen,
    Escape
}

/// <summary>
/// Layanan pengelolaan pintasan papan ketik (hotkey) untuk navigasi slide dan kontrol layar secara cepat.
/// Otomatis menonaktifkan pintasan saat fokus berada pada elemen input teks.
/// </summary>
public class HotkeyService
{
    /// <summary>
    /// Pemetaan tombol papan ketik ke aksi presentasi.
    /// </summary>
    public Dictionary<Key, HotkeyAction> Bindings { get; } = new()
    {
        [Key.Right] = HotkeyAction.NextSlide,
        [Key.Down] = HotkeyAction.NextSlide,
        [Key.Space] = HotkeyAction.NextSlide,
        [Key.PageDown] = HotkeyAction.NextSlide,

        [Key.Left] = HotkeyAction.PreviousSlide,
        [Key.Up] = HotkeyAction.PreviousSlide,
        [Key.PageUp] = HotkeyAction.PreviousSlide,

        [Key.F1] = HotkeyAction.ClearText,
        [Key.F2] = HotkeyAction.BlackScreen,
        [Key.F3] = HotkeyAction.LogoScreen,
        [Key.Escape] = HotkeyAction.Escape
    };

    /// <summary>
    /// Menangani event PreviewKeyDown. Mengembalikan false jika fokus sedang berada pada input teks
    /// atau tombol tidak terdaftar dalam <see cref="Bindings"/>.
    /// </summary>
    public bool HandlePreviewKeyDown(KeyEventArgs e, Action<HotkeyAction> onAction)
    {
        if (e == null || onAction == null)
        {
            return false;
        }

        // Jangan cegat kombinasi Ctrl atau Alt agar pintasan standar sistem tetap berjalan
        ModifierKeys modifiers = Keyboard.Modifiers;
        if ((modifiers & (ModifierKeys.Control | ModifierKeys.Alt)) != 0)
        {
            return false;
        }

        // Abaikan hotkey bila pengguna sedang mengetik di kotak teks atau ComboBox yang dapat diedit
        if (IsTextInputFocused(Keyboard.FocusedElement))
        {
            return false;
        }

        if (Bindings.TryGetValue(e.Key, out HotkeyAction action))
        {
            onAction(action);
            e.Handled = true;
            return true;
        }

        return false;
    }

    /// <summary>
    /// Memeriksa apakah elemen yang sedang fokus (atau induknya di pohon visual/logis) adalah kontrol input teks.
    /// </summary>
    private static bool IsTextInputFocused(IInputElement? focusedElement)
    {
        if (focusedElement == null)
        {
            return false;
        }

        if (IsEditableInputControl(focusedElement))
        {
            return true;
        }

        if (focusedElement is not DependencyObject current)
        {
            return false;
        }

        while (current != null)
        {
            if (IsEditableInputControl(current))
            {
                return true;
            }

            DependencyObject? parent = current is Visual
                ? VisualTreeHelper.GetParent(current)
                : null;

            parent ??= LogicalTreeHelper.GetParent(current);
            current = parent!;
        }

        return false;
    }

    private static bool IsEditableInputControl(object element)
    {
        if (element is TextBoxBase || element is PasswordBox)
        {
            return true;
        }

        if (element is ComboBox comboBox && comboBox.IsEditable)
        {
            return true;
        }

        return false;
    }
}

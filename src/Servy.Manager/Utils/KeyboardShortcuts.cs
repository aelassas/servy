using System.Windows.Input;

namespace Servy.Manager.Utils
{
    /// <summary>
    /// Recognizes the keyboard shortcuts that the Manager windows handle themselves.
    /// </summary>
    /// <remarks>
    /// The modifiers are compared exactly. Windows reports AltGr as Ctrl + Alt, so a flag test for Ctrl would also match
    /// AltGr combinations that type a character on some keyboard layouts (AltGr + A types an a with ogonek on the Polish
    /// (Programmers) layout).
    /// </remarks>
    public static class KeyboardShortcuts
    {
        /// <summary>
        /// Returns whether <paramref name="key"/> pressed with <paramref name="modifiers"/> is the Ctrl + A shortcut
        /// that selects all services.
        /// </summary>
        /// <param name="key">The key that was pressed.</param>
        /// <param name="modifiers">The modifier keys that were held down, as reported by <see cref="Keyboard.Modifiers"/>.</param>
        /// <returns>
        /// <see langword="true"/> if the key is <see cref="Key.A"/> and Ctrl is the only modifier; otherwise,
        /// <see langword="false"/>.
        /// </returns>
        public static bool IsSelectAll(Key key, ModifierKeys modifiers)
            => key == Key.A && modifiers == ModifierKeys.Control;
    }
}

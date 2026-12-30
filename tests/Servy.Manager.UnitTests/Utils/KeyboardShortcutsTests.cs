using Servy.Manager.Utils;
using System.Windows.Input;
using Xunit;

namespace Servy.Manager.UnitTests.Utils
{
    /// <summary>
    /// Tests for <see cref="KeyboardShortcuts"/>, which recognizes the keyboard shortcuts of the Manager windows.
    /// </summary>
    public class KeyboardShortcutsTests
    {
        [Fact]
        public void IsSelectAll_CtrlA_ReturnsTrue()
        {
            // Arrange
            var key = Key.A;
            var modifiers = ModifierKeys.Control;

            // Act
            var result = KeyboardShortcuts.IsSelectAll(key, modifiers);

            // Assert
            Assert.True(result);
        }

        [Theory]
        [InlineData(ModifierKeys.Control | ModifierKeys.Alt)]
        [InlineData(ModifierKeys.Control | ModifierKeys.Shift)]
        [InlineData(ModifierKeys.Control | ModifierKeys.Windows)]
        public void IsSelectAll_CtrlWithAnotherModifier_ReturnsFalse(ModifierKeys modifiers)
        {
            // Arrange - Windows reports AltGr as Ctrl + Alt, and AltGr + A types a letter on some layouts.
            var key = Key.A;

            // Act
            var result = KeyboardShortcuts.IsSelectAll(key, modifiers);

            // Assert
            Assert.False(result);
        }

        [Theory]
        [InlineData(Key.A, ModifierKeys.None)]
        [InlineData(Key.A, ModifierKeys.Shift)]
        [InlineData(Key.B, ModifierKeys.Control)]
        public void IsSelectAll_NotCtrlA_ReturnsFalse(Key key, ModifierKeys modifiers)
        {
            // Arrange
            var expected = false;

            // Act
            var result = KeyboardShortcuts.IsSelectAll(key, modifiers);

            // Assert
            Assert.Equal(expected, result);
        }
    }
}

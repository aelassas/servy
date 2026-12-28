using Servy.Testing;
using System;
using Xunit;

namespace Servy.UnitTests
{
    /// <summary>
    /// Tests for <c>App.SaveIfChanged(string, string, Func{string, bool})</c>, which writes the persisted
    /// <c>MainWindowHeight</c> when it changed and tells <c>App.SaveMainWindowHeight</c> whether to hold the new value.
    /// </summary>
    public class AppSaveIfChangedTests
    {
        [Fact]
        public void SaveIfChanged_WriteFailedThenSameHeightAfterRecovery_WritesItAgainAndThenNoMore()
        {
            // Arrange: the persisted height, held in memory, a normal height the user resized the window to, and a save
            // that fails once (the file is locked) and then succeeds
            var held = "700";
            var stored = "700";
            const string resized = "812.5";
            var writes = 0;
            Func<string, bool> persist = value =>
            {
                writes++;
                if (writes == 1)
                {
                    return false;
                }

                stored = value;
                return true;
            };

            // Act: the delayed save that fails, then the closing save of the same height, then one more identical save
            var savedWhileLocked = (bool)TestReflection.InvokeNonPublicStatic(typeof(App), "SaveIfChanged", held, resized, persist);
            var storedAfterFailure = stored;
            var savedAfterRecovery = (bool)TestReflection.InvokeNonPublicStatic(typeof(App), "SaveIfChanged", held, resized, persist);
            if (savedAfterRecovery)
            {
                held = resized;
            }

            var savedThird = (bool)TestReflection.InvokeNonPublicStatic(typeof(App), "SaveIfChanged", held, resized, persist);

            // Assert
            Assert.False(savedWhileLocked);
            Assert.Equal("700", storedAfterFailure);
            Assert.True(savedAfterRecovery);
            Assert.Equal("812.5", stored);
            Assert.False(savedThird);
            Assert.Equal(2, writes);
        }
    }
}

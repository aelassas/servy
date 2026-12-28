using System;
using System.Collections.Generic;
using Xunit;

namespace Servy.Manager.UnitTests
{
    /// <summary>
    /// Tests for <see cref="App.GetLayoutChanges(string, string, string, string, string, string)"/>, which selects the
    /// window layout settings that <see cref="App.SaveWindowLayout(string, string, string)"/> writes to AppSettings, and
    /// for <c>App.SaveLayoutChanges</c>, which writes them and returns the settings that were saved.
    /// </summary>
    public class AppWindowLayoutTests
    {
        [Fact]
        public void GetLayoutChanges_EveryValueChanged_ReturnsTheThreeSettingsUnderTheirConfigurationKeys()
        {
            // Act
            var changes = App.GetLayoutChanges(
                string.Empty, "10,20,1200,700,Normal",
                "Name=100", "Name=180",
                string.Empty, "Time=200");

            // Assert
            Assert.Equal(
                new[]
                {
                    new KeyValuePair<string, string>("MainWindowPlacement", "10,20,1200,700,Normal"),
                    new KeyValuePair<string, string>("ServicesColumnWidths", "Name=180"),
                    new KeyValuePair<string, string>("LogsColumnWidths", "Time=200"),
                },
                changes);
        }

        [Fact]
        public void GetLayoutChanges_NullOrUnchangedValue_IsLeftOut()
        {
            // Act: the placement is unchanged, the services widths are not supplied, the logs widths are cleared
            var changes = App.GetLayoutChanges(
                "10,20,1200,700,Normal", "10,20,1200,700,Normal",
                "Name=100", null,
                "Time=200", string.Empty);

            // Assert
            Assert.Equal(new[] { new KeyValuePair<string, string>("LogsColumnWidths", string.Empty) }, changes);
        }

        [Fact]
        public void GetLayoutChanges_NothingChanged_ReturnsNoSettings()
        {
            // Act
            var changes = App.GetLayoutChanges(
                "10,20,1200,700,Normal", "10,20,1200,700,Normal",
                "Name=100", "Name=100",
                string.Empty, null);

            // Assert
            Assert.Empty(changes);
        }

        [Fact]
        public void SaveLayoutChanges_WriteFailedThenSamePlacementAfterRecovery_WritesItAgainAndThenNoMore()
        {
            // Arrange: placement A saved and held, a move to B, and a save that fails once (the file is locked) and then
            // succeeds
            const string placementA = "0,0,800,600,Normal";
            const string placementB = "10,20,1200,700,Normal";
            var held = placementA;
            var stored = placementA;
            var writes = 0;
            Func<IReadOnlyList<KeyValuePair<string, string>>, bool> persist = changes =>
            {
                writes++;
                if (writes == 1)
                {
                    return false;
                }

                foreach (var change in changes)
                {
                    stored = change.Value;
                }

                return true;
            };

            // Act: the delayed save that fails, then the closing save of the same B, then one more identical save
            var savedWhileLocked = App.SaveLayoutChanges(held, placementB, string.Empty, null, string.Empty, null, persist);
            var storedAfterFailure = stored;
            var savedAfterRecovery = App.SaveLayoutChanges(held, placementB, string.Empty, null, string.Empty, null, persist);
            foreach (var change in savedAfterRecovery)
            {
                held = change.Value;
            }

            var savedThird = App.SaveLayoutChanges(held, placementB, string.Empty, null, string.Empty, null, persist);

            // Assert
            Assert.Empty(savedWhileLocked);
            Assert.Equal(placementA, storedAfterFailure);
            Assert.Equal(new[] { new KeyValuePair<string, string>("MainWindowPlacement", placementB) }, savedAfterRecovery);
            Assert.Equal(placementB, stored);
            Assert.Empty(savedThird);
            Assert.Equal(2, writes);
        }
    }
}

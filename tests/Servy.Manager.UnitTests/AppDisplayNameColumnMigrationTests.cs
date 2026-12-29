using System;
using System.Collections.Generic;
using Xunit;

namespace Servy.Manager.UnitTests
{
    /// <summary>
    /// Tests for <see cref="App.PersistDisplayNameColumnMigration(string, Func{IReadOnlyList{KeyValuePair{string, string}}, bool})"/>,
    /// which saves the services hidden columns and the Display Name column migration flag that
    /// <see cref="App.SaveDisplayNameColumnMigration(string)"/> writes to AppSettings.
    /// </summary>
    public class AppDisplayNameColumnMigrationTests
    {
        [Fact]
        public void PersistDisplayNameColumnMigration_WriteFailsOnceThenSucceeds_WritesTheListAndTheFlagInOneBatchEachTime()
        {
            // Arrange: a save that fails the first time, as when another process holds the configuration file
            var batches = new List<IReadOnlyList<KeyValuePair<string, string>>>();
            Func<IReadOnlyList<KeyValuePair<string, string>>, bool> persist = settings =>
            {
                batches.Add(settings);
                return batches.Count > 1;
            };
            var expected = new[]
            {
                new KeyValuePair<string, string>("ServicesHiddenColumns", "DisplayName,Pid"),
                new KeyValuePair<string, string>("IsDisplayNameColumnMigrated", "true"),
            };

            // Act: the migration save, then the save on the next start
            var savedWhileLocked = App.PersistDisplayNameColumnMigration("DisplayName,Pid", persist);
            var savedAfterRecovery = App.PersistDisplayNameColumnMigration("DisplayName,Pid", persist);

            // Assert: each save writes both settings in one batch, so a failed save cannot keep one without the other
            Assert.False(savedWhileLocked);
            Assert.True(savedAfterRecovery);
            Assert.Equal(2, batches.Count);
            Assert.Equal(expected, batches[0]);
            Assert.Equal(expected, batches[1]);
        }
    }
}

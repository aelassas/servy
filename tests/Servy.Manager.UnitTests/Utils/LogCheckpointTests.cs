using Servy.Manager.Models;
using Servy.Manager.Utils;
using Servy.Testing;
using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace Servy.Manager.UnitTests.Utils
{
    /// <summary>
    /// Tests how <see cref="LogCheckpoint"/> tells a cleared log file from one that only grew, and that
    /// <see cref="LogTailer"/> keeps its checkpoint up to date (issue #8633).
    /// </summary>
    public class LogCheckpointTests
    {
        private static readonly DateTime Created = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);

        [Theory]
        [InlineData(100, 100, 0, false)]  // unchanged
        [InlineData(100, 250, 0, false)]  // grew
        [InlineData(100, 99, 0, true)]    // cleared in place
        [InlineData(100, 250, 1, true)]   // replaced by another file
        [InlineData(0, 250, 1, false)]    // nothing had been read
        public void WasClearedBefore_ComparesPositionAndCreationTime(long position, long currentPosition, int createdLater, bool expected)
        {
            // Arrange
            var checkpoint = new LogCheckpoint(position, Created);
            var current = new HistoryResult(null, currentPosition, Created.AddSeconds(createdLater));

            // Act
            var result = checkpoint.WasClearedBefore(current);

            // Assert
            Assert.Equal(expected, result);
        }

        [Fact]
        public void WasClearedBefore_FileNotReadAgain_IsTrue()
        {
            // Arrange
            var checkpoint = new LogCheckpoint(100, Created);

            // Act
            var result = checkpoint.WasClearedBefore(null);

            // Assert
            Assert.True(result);
        }

        [Fact]
        public async Task Checkpoint_FollowsTheLiveTail()
        {
            // Arrange
            using (var log = new TempFile(".log").Write("one\n"))
            using (var tailer = new LogTailer())
            {
                var created = File.GetCreationTimeUtc(log.Path);
                var tail = tailer.RunFromPositionAsync(log.Path, LogType.StdOut, 4, created, CancellationToken.None);
                Assert.Equal(4, tailer.Checkpoint.Position);

                // Act: one whole line and the start of another one
                File.AppendAllText(log.Path, "two\nthr");
                var elapsed = Stopwatch.StartNew();
                while (tailer.Checkpoint.Position == 4 && elapsed.Elapsed < TimeSpan.FromSeconds(TestTimeouts.LogTailerWaitSeconds))
                {
                    await Task.Delay(10, CancellationToken.None);
                }

                // Assert: the unfinished line does not count as read
                Assert.Equal(8, tailer.Checkpoint.Position);
                Assert.Equal(created, tailer.Checkpoint.CreationTimeUtc);

                tailer.Dispose();
                await tail;
            }
        }
    }
}

using System;

namespace Servy.Manager.Utils
{
    /// <summary>
    /// Records how far a log file was read, so that a later read can tell whether the file was cleared since.
    /// </summary>
    public sealed class LogCheckpoint
    {
        /// <summary>
        /// Gets the byte position up to which the file was read.
        /// </summary>
        public long Position { get; }

        /// <summary>
        /// Gets the UTC creation time of the file that was read.
        /// </summary>
        public DateTime CreationTimeUtc { get; }

        /// <summary>
        /// Initializes a new instance of the <see cref="LogCheckpoint"/> class.
        /// </summary>
        /// <param name="position">The byte position up to which the file was read.</param>
        /// <param name="creationTimeUtc">The UTC creation time of the file.</param>
        public LogCheckpoint(long position, DateTime creationTimeUtc)
        {
            Position = position;
            CreationTimeUtc = creationTimeUtc;
        }

        /// <summary>
        /// Determines whether the log file was cleared, deleted or replaced after this checkpoint.
        /// </summary>
        /// <param name="current">The result of reading the file again, or <see langword="null"/> when it was not read.</param>
        /// <returns>
        /// <see langword="true"/> when the file is gone, shorter than <see cref="Position"/> or another file;
        /// <see langword="false"/> otherwise, and always when nothing had been read from it.
        /// </returns>
        public bool WasClearedBefore(HistoryResult current)
        {
            if (Position <= 0) return false;

            return current == null || current.CreationTimeUtc != CreationTimeUtc || current.Position < Position;
        }
    }
}

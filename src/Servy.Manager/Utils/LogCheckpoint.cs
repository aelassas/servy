using System;
using System.IO;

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
        /// Determines whether the log file was cleared, deleted or replaced after this checkpoint. Only opens the file and
        /// compares its length and creation time; no log lines are read.
        /// </summary>
        /// <param name="path">The path of the log file, or <see langword="null"/> when it may not be opened.</param>
        /// <returns>
        /// <see langword="true"/> when the file is gone, shorter than <see cref="Position"/> or another file;
        /// <see langword="false"/> otherwise, and always when nothing had been read from it.
        /// </returns>
        /// <exception cref="IOException">Thrown when the file cannot be opened, for example because it is locked.</exception>
        /// <exception cref="UnauthorizedAccessException">Thrown when access to the file is denied.</exception>
        public bool WasClearedBefore(string path)
        {
            if (Position <= 0) return false;
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) return true;

            // The open also finds a file that is locked or denied, which its metadata does not show
            using (var log = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            {
                return log.Length < Position || File.GetCreationTimeUtc(path) != CreationTimeUtc;
            }
        }
    }
}

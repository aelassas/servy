using Servy.Manager.Utils;
using System.Collections.Generic;

namespace Servy.Manager.Models
{
    /// <summary>
    /// The state of a paused console, kept until its service is resumed or changes, or until it is evicted (issues #8633 and #8634).
    /// </summary>
    public sealed class ConsolePausedState
    {
        /// <summary>
        /// Gets the process ID the service had. Another one means that the service was restarted.
        /// </summary>
        public int Pid { get; }

        /// <summary>
        /// Gets the path of the standard output log that was shown, or <see langword="null"/>.
        /// </summary>
        public string StdoutPath { get; }

        /// <summary>
        /// Gets the path of the standard error log that was shown, or <see langword="null"/>.
        /// </summary>
        public string StderrPath { get; }

        /// <summary>
        /// Gets the log lines the paused console held, whether or not the filter showed them.
        /// </summary>
        public IReadOnlyList<LogLine> Lines { get; }

        /// <summary>
        /// Gets or sets how far the standard output log was read when the console was paused, or <see langword="null"/> when it was not read.
        /// </summary>
        public LogCheckpoint StdoutCheckpoint { get; set; }

        /// <summary>
        /// Gets or sets how far the standard error log was read when the console was paused, or <see langword="null"/> when it was not read.
        /// </summary>
        public LogCheckpoint StderrCheckpoint { get; set; }

        /// <summary>
        /// Gets or sets the first line in view, or <see langword="null"/> when no line was. Set by the view.
        /// </summary>
        public LogLine TopLine { get; set; }

        /// <summary>
        /// Gets or sets the selected lines, in the order they were selected. Set by the view.
        /// </summary>
        public IReadOnlyList<LogLine> SelectedLines { get; set; } = new List<LogLine>();

        /// <summary>
        /// Initializes a new instance of the <see cref="ConsolePausedState"/> class.
        /// </summary>
        /// <param name="pid">The process ID of the service.</param>
        /// <param name="stdoutPath">The path of the standard output log, or <see langword="null"/>.</param>
        /// <param name="stderrPath">The path of the standard error log, or <see langword="null"/>.</param>
        /// <param name="lines">The log lines of the console, which are copied.</param>
        public ConsolePausedState(int pid, string stdoutPath, string stderrPath, IEnumerable<LogLine> lines)
        {
            Pid = pid;
            StdoutPath = stdoutPath;
            StderrPath = stderrPath;
            Lines = new List<LogLine>(lines);
        }
    }
}

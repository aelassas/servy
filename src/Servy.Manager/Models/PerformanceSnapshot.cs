using System.Collections.Generic;
using System.Windows.Media;

namespace Servy.Manager.Models
{
    /// <summary>
    /// The performance graphs of a service, kept while another service is shown (issue #8641).
    /// </summary>
    /// <remarks>
    /// Nothing is copied: the view model hands its buffers over when it saves a snapshot, and takes them back when it restores one.
    /// </remarks>
    public sealed class PerformanceSnapshot
    {
        /// <summary>
        /// Gets the process ID the service had. Another one means that the service was restarted.
        /// </summary>
        public int Pid { get; }

        /// <summary>
        /// Gets the CPU samples (%), from the oldest to the newest.
        /// </summary>
        public Queue<double> CpuValues { get; }

        /// <summary>
        /// Gets the RAM samples (MB), from the oldest to the newest.
        /// </summary>
        public Queue<double> RamValues { get; }

        /// <summary>
        /// Gets or sets the points of the CPU usage line.
        /// </summary>
        public PointCollection CpuPointCollection { get; set; } = new PointCollection();

        /// <summary>
        /// Gets or sets the points of the filled area beneath the CPU usage line.
        /// </summary>
        public PointCollection CpuFillPoints { get; set; } = new PointCollection();

        /// <summary>
        /// Gets or sets the points of the RAM usage line.
        /// </summary>
        public PointCollection RamPointCollection { get; set; } = new PointCollection();

        /// <summary>
        /// Gets or sets the points of the filled area beneath the RAM usage line.
        /// </summary>
        public PointCollection RamFillPoints { get; set; } = new PointCollection();

        /// <summary>
        /// Gets or sets the formatted CPU usage label.
        /// </summary>
        public string CpuUsage { get; set; } = string.Empty;

        /// <summary>
        /// Gets or sets the formatted RAM usage label.
        /// </summary>
        public string RamUsage { get; set; } = string.Empty;

        /// <summary>
        /// Initializes a new instance of the <see cref="PerformanceSnapshot"/> class.
        /// </summary>
        /// <param name="pid">The process ID of the service.</param>
        /// <param name="cpuValues">The CPU samples (%), which are not copied.</param>
        /// <param name="ramValues">The RAM samples (MB), which are not copied.</param>
        public PerformanceSnapshot(int pid, Queue<double> cpuValues, Queue<double> ramValues)
        {
            Pid = pid;
            CpuValues = cpuValues;
            RamValues = ramValues;
        }
    }
}

using Servy.Core.Config;
using Servy.Core.Data;
using Servy.Core.Helpers;
using Servy.Manager.Config;
using Servy.Manager.Design;
using Servy.Manager.Models;
using Servy.Manager.Resources;
using Servy.Manager.Services;
using Servy.UI.Services;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;

namespace Servy.Manager.ViewModels
{
    /// <summary>
    /// ViewModel responsible for monitoring and visualizing real-time performance data (CPU and RAM)
    /// for selected Windows services.
    /// </summary>
    public class PerformanceViewModel : MonitoringViewModelBase
    {
        #region Constants

        /// <summary>
        /// The number of data points maintained in the performance history buffers.
        /// A value of 101 yields 100 intervals across <see cref="GraphWidth"/>, so that the first
        /// rendered tick already spans the full width of the graph rather than growing in from the
        /// left over the following 100 ticks.
        /// </summary>
        private const int PerformanceHistoryCapacity = 101;

        /// <summary>
        /// The scaling headroom multiplier applied above the observed metric peak footprint.
        /// </summary>
        /// <remarks>
        /// This factor injects 20% vertical breathing room above the maximum data coordinate value
        /// in the chart's current window frame, preventing graph clipping at the top boundary.
        /// </remarks>
        private const double GraphScaleHeadroom = 1.2;

        /// <summary>
        /// Minimum CPU scale (%) so that the axis always spans the full normalised CPU range.
        /// </summary>
        /// <remarks>
        /// CPU usage is normalised to 0-100% of whole-machine capacity before it reaches the graph,
        /// so the axis never needs to be shorter than the metric's own range.
        /// </remarks>
        private const double MinCpuAxisMaximumPercent = 100.0;

        /// <summary>
        /// Minimum RAM scale (MB) to avoid flat graphs for small processes.
        /// </summary>
        private const double MinRamAxisMaximumMb = 10;

        #endregion

        #region Fields

        private readonly IServiceRepository _serviceRepository;

        private readonly IAppConfiguration _appConfig;
        private readonly IProcessHelper _processHelper;

        private Queue<double> _cpuValues = new Queue<double>();
        private Queue<double> _ramValues = new Queue<double>();

        // Graphs of the services that are not shown, by service name (Windows ignores its case)
        private readonly Dictionary<string, PerformanceSnapshot> _snapshots =
            new Dictionary<string, PerformanceSnapshot>(StringComparer.OrdinalIgnoreCase);
        // The names in _snapshots, from the least to the most recently used
        private readonly List<string> _snapshotOrder = new List<string>();
        private readonly int _maxCachedServices;

        #endregion

        #region Fields - Optimized Double Buffering

        // Working buffers reused across ticks; final snapshots cloned for thread-safe property exposure
        private readonly PointCollection _cpuBuffer = new PointCollection(PerformanceHistoryCapacity);
        private readonly PointCollection _cpuFillBuffer = new PointCollection(PerformanceHistoryCapacity + 2);
        private readonly PointCollection _ramBuffer = new PointCollection(PerformanceHistoryCapacity);
        private readonly PointCollection _ramFillBuffer = new PointCollection(PerformanceHistoryCapacity + 2);

        #endregion

        #region Properties - Service Data

        private PerformanceService _selectedService;
        /// <summary>
        /// Gets or sets the currently selected service for monitoring.
        /// Restarts monitoring upon change.
        /// </summary>
        /// <remarks>
        /// The graphs of the previous service are kept, and shown again when it is selected again with the same process ID,
        /// for up to <see cref="IAppConfiguration.PerformanceMaxCachedServices"/> services besides the one on screen (issue #8641).
        /// A service that is not shown is not polled: the next tick after a return finds a service that stopped or restarted.
        /// </remarks>
        public PerformanceService SelectedService
        {
            get => _selectedService;
            set
            {
                if (ReferenceEquals(_selectedService, value)) return;

                StopMonitoring();

                // Saved first, because a refreshed list selects a new item of the same service.
                // Evicted last, so a service is never evicted by the return to it.
                SaveSnapshot();
                var snapshot = TakeSnapshot(value);
                EvictSnapshots();

                _selectedService = value;
                OnPropertyChanged(nameof(SelectedService));

                CopyPidCommand.RaiseCanExecuteChanged();

                if (snapshot == null)
                {
                    ResetGraphsAndResynchronizePid();
                }
                else
                {
                    RestoreSnapshot(snapshot);
                }

                StartMonitoring();
            }
        }

        #endregion

        #region Properties - Graph Collections

        private PointCollection _cpuPointCollection = new PointCollection();
        /// <summary>
        /// Collection of points representing the CPU usage line.
        /// </summary>
        public PointCollection CpuPointCollection { get => _cpuPointCollection; set => Set(ref _cpuPointCollection, value); }

        private PointCollection _cpuFillPoints = new PointCollection();
        /// <summary>
        /// Collection of points representing the filled area beneath the CPU usage line.
        /// </summary>
        public PointCollection CpuFillPoints
        {
            get => _cpuFillPoints;
            set => Set(ref _cpuFillPoints, value);
        }

        private PointCollection _ramPointCollection = new PointCollection();
        /// <summary>
        /// Collection of points representing the RAM usage line.
        /// </summary>
        public PointCollection RamPointCollection { get => _ramPointCollection; set => Set(ref _ramPointCollection, value); }

        private PointCollection _ramFillPoints = new PointCollection();
        /// <summary>
        /// Collection of points representing the filled area beneath the RAM usage line.
        /// </summary>
        public PointCollection RamFillPoints
        {
            get => _ramFillPoints;
            set => Set(ref _ramFillPoints, value);
        }

        #endregion

        #region Properties - UI State & Search

        /// <summary>
        /// Gets the fixed width of the performance graph drawing surface in device-independent pixels.
        /// </summary>
        public double GraphWidth { get; } = 400;

        /// <summary>
        /// Gets the fixed height of the performance graph drawing surface in device-independent pixels.
        /// </summary>
        public double GraphHeight { get; } = 200;

        private string _cpuUsage = Strings.Text_NotAvailable;

        /// <summary>
        /// Gets or sets the formatted, localized CPU usage percentage string displayed in the view template.
        /// </summary>
        public string CpuUsage
        {
            get => _cpuUsage;
            set => Set(ref _cpuUsage, value);
        }

        private string _ramUsage = Strings.Text_NotAvailable;

        /// <summary>
        /// Gets or sets the formatted, localized RAM usage metrics string (e.g., "45.2 MB") displayed in the view template.
        /// </summary>
        public string RamUsage
        {
            get => _ramUsage;
            set => Set(ref _ramUsage, value);
        }

        #endregion

        #region Constructors

        /// <summary>
        /// Initializes a new instance of the <see cref="PerformanceViewModel"/> class.
        /// </summary>
        /// <param name="serviceRepository">Repository for service data access.</param>
        /// <param name="serviceCommands">Commands for service operations.</param>
        /// <param name="appConfig">Application configuration settings.</param>
        /// <param name="cursorService">Service used to control the cursor state.</param>
        /// <param name="processHelper">The process helper used to collect process-tree CPU/RAM metrics and format them for display.</param>
        /// <param name="uiDispatcher">Dispatcher for UI thread operations.</param>
        public PerformanceViewModel(
            IServiceRepository serviceRepository,
            IServiceCommands serviceCommands,
            IAppConfiguration appConfig,
            ICursorService cursorService,
            IProcessHelper processHelper,
            IUiDispatcher uiDispatcher
            ) : base(cursorService, uiDispatcher, serviceCommands)
        {
            _serviceRepository = serviceRepository ?? throw new ArgumentNullException(nameof(serviceRepository));
            _appConfig = appConfig ?? throw new ArgumentNullException(nameof(appConfig));
            _processHelper = processHelper ?? throw new ArgumentNullException(nameof(processHelper));
            _maxCachedServices = _appConfig.PerformanceMaxCachedServices;

            InitTimer();
        }

        /// <summary>
        /// Design-Time constructor.
        /// </summary>
        public PerformanceViewModel() : this(
            new UI.Design.DesignTimeServiceRepository(),
            new DesignTimeServiceCommands(),
            new DesignTimeAppConfig(),
            new UI.Design.DesignTimeCursorService(),
            new UI.Design.DesignTimeProcessHelper(),
            new UI.Design.DesignTimeUiDispatcher()
            )
        { }

        #endregion

        #region MonitoringViewModelBase Implementation

        /// <inheritdoc />
        protected override ServiceItemBase SelectedServiceItem => SelectedService;

        /// <inheritdoc />
        protected override int RefreshIntervalMs => _appConfig.PerformanceRefreshIntervalMs;

        /// <inheritdoc />
        protected override ServiceItemBase CreateServiceItem(Service service)
        {
            return new PerformanceService { Name = service?.Name, Pid = service?.Pid };
        }

        /// <inheritdoc />
        protected override void ResetMonitoringState()
        {
            ResetGraphsAndResynchronizePid();
        }

        /// <inheritdoc />
        protected override async Task ApplyTickAsync(ServiceItemBase selection, CancellationToken token)
        {
            var currentSelection = (PerformanceService)selection;
            var currentPid = await _serviceRepository.GetServicePidAsync(currentSelection.Name, token);

            // Drop this tick if the user switched services while we were awaiting the DB call.
            if (!ReferenceEquals(currentSelection, _selectedService) || token.IsCancellationRequested) return;

            if (!currentPid.HasValue)
            {
                if (currentSelection.Pid != null)      // only act on the running -> stopped transition
                {
                    currentSelection.Pid = null;
                    ResetGraphsAndResynchronizePid();
                    CopyPidCommand.RaiseCanExecuteChanged();
                }
                return;
            }

            if (currentSelection.Pid != currentPid)
            {
                currentSelection.Pid = currentPid;
                ResetGraphsAndResynchronizePid();
                CopyPidCommand.RaiseCanExecuteChanged();
            }

            int pid = currentSelection.Pid.Value;

            var processMetrics = await Task.Run(() =>
            {
                _processHelper.MaintainCache();
                return _processHelper.GetProcessTreeMetrics(pid);
            }, token);

            if (token.IsCancellationRequested) return;
            if (!ReferenceEquals(currentSelection, _selectedService)) return;

            double rawRamMb = processMetrics.RamUsage / (double)AppConfig.BytesInMegabyte;

            CpuUsage = _processHelper.FormatCpuUsage(processMetrics.CpuUsage);
            RamUsage = _processHelper.FormatRamUsage(processMetrics.RamUsage);

            AddPoint(processMetrics.CpuUsage, MetricType.Cpu);
            AddPoint(rawRamMb, MetricType.Ram);
        }

        #endregion

        #region Private Methods - Logic & Calculation

        /// <summary>
        /// Resets the graph display values and data collections to their initial state,
        /// and re-synchronises the PID label with the current selection.
        /// </summary>
        /// <remarks>Call this method to clear existing CPU and RAM usage data and prepare the graphs for
        /// fresh input. This is typically used when reinitializing the display or after a data source change.</remarks>
        private void ResetGraphsAndResynchronizePid()
        {
            // 1. Reset display values
            CpuUsage = Strings.Text_NotAvailable;
            RamUsage = Strings.Text_NotAvailable;

            // Set PID text to match current selection
            if (_selectedService != null)
            {
                SetPidText(_selectedService);
            }
            else
            {
                Pid = Strings.Text_NotAvailable;
            }

            // 2. Clear and SEED the data history with PerformanceHistoryCapacity zeros
            // This ensures the graph line spans the whole width immediately
            _cpuValues = new Queue<double>(Enumerable.Repeat(0.0, PerformanceHistoryCapacity));
            _ramValues = new Queue<double>(Enumerable.Repeat(0.0, PerformanceHistoryCapacity));

            // 3. Reset the UI collections to empty (they will update on next tick)
            CpuPointCollection = new PointCollection();
            CpuFillPoints = new PointCollection();
            RamPointCollection = new PointCollection();
            RamFillPoints = new PointCollection();
        }

        /// <summary>
        /// Keeps the graphs of the selected service as the most recently used ones, so a return to that service can show them again.
        /// Does nothing for a service that is stopped or has no samples yet.
        /// </summary>
        private void SaveSnapshot()
        {
            if (_selectedService?.Pid == null || string.IsNullOrEmpty(_selectedService.Name) || CpuPointCollection.Count == 0) return;

            _snapshots[_selectedService.Name] = new PerformanceSnapshot(_selectedService.Pid.Value, _cpuValues, _ramValues)
            {
                CpuPointCollection = CpuPointCollection,
                CpuFillPoints = CpuFillPoints,
                RamPointCollection = RamPointCollection,
                RamFillPoints = RamFillPoints,
                CpuUsage = CpuUsage,
                RamUsage = RamUsage,
            };
            _snapshotOrder.Add(_selectedService.Name);
        }

        /// <summary>
        /// Removes the kept graphs of a service, so the selected service never has a second copy that could become outdated.
        /// </summary>
        /// <param name="service">The service, or <see langword="null"/>.</param>
        /// <returns>The kept graphs, or <see langword="null"/> when there are none or the service has another process now.</returns>
        private PerformanceSnapshot TakeSnapshot(PerformanceService service)
        {
            if (string.IsNullOrEmpty(service?.Name) || !_snapshots.TryGetValue(service.Name, out var snapshot)) return null;

            RemoveSnapshot(service.Name);
            return snapshot.Pid == service.Pid ? snapshot : null;
        }

        /// <summary>
        /// Drops the least recently used graphs until no more than
        /// <see cref="IAppConfiguration.PerformanceMaxCachedServices"/> services are left besides the one on screen.
        /// </summary>
        private void EvictSnapshots()
        {
            while (_snapshots.Count > _maxCachedServices)
            {
                RemoveSnapshot(_snapshotOrder[0]);
            }
        }

        /// <summary>
        /// Drops the kept graphs of a service, which frees their place for another service.
        /// </summary>
        /// <param name="serviceName">The name of the service.</param>
        private void RemoveSnapshot(string serviceName)
        {
            _snapshots.Remove(serviceName);
            _snapshotOrder.RemoveAll(name => string.Equals(name, serviceName, StringComparison.OrdinalIgnoreCase));
        }

        /// <summary>
        /// Shows the kept graphs of the selected service again; the next samples are added to them.
        /// </summary>
        /// <param name="snapshot">The kept graphs.</param>
        private void RestoreSnapshot(PerformanceSnapshot snapshot)
        {
            SetPidText(_selectedService);

            _cpuValues = snapshot.CpuValues;
            _ramValues = snapshot.RamValues;

            CpuPointCollection = snapshot.CpuPointCollection;
            CpuFillPoints = snapshot.CpuFillPoints;
            RamPointCollection = snapshot.RamPointCollection;
            RamFillPoints = snapshot.RamFillPoints;
            CpuUsage = snapshot.CpuUsage;
            RamUsage = snapshot.RamUsage;
        }

        /// <summary>
        /// Processes new performance data and updates the point collections using an optimized
        /// double-buffering approach to minimize GC allocations.
        /// </summary>
        /// <param name="newValue">The latest raw value captured from the process.</param>
        /// <param name="metricType">The type of metric (CPU or RAM) being updated.</param>
        private void AddPoint(double newValue, MetricType metricType)
        {
            var isCpu = metricType == MetricType.Cpu;
            var valueHistory = isCpu ? _cpuValues : _ramValues;

            valueHistory.Enqueue(newValue);

            if (valueHistory.Count > PerformanceHistoryCapacity)
            {
                valueHistory.Dequeue();
            }

            double currentMax = 0;
            // A foreach over a Queue<T> uses a struct enumerator (0 bytes allocated).
            // This is microscopically fast for 100 items and guarantees perfect accuracy.
            foreach (var val in valueHistory)
            {
                if (val > currentMax)
                {
                    currentMax = val;
                }
            }

            // Grow the axis with the observed peak (plus headroom), but never below the fixed
            // per-metric floor, so small processes don't fill the graph.
            double displayMax = isCpu
                ? Math.Max(currentMax * GraphScaleHeadroom, MinCpuAxisMaximumPercent)
                : Math.Max(currentMax * GraphScaleHeadroom, MinRamAxisMaximumMb);

            var lineBuffer = isCpu ? _cpuBuffer : _ramBuffer;
            var fillBuffer = isCpu ? _cpuFillBuffer : _ramFillBuffer;

            lineBuffer.Clear();
            fillBuffer.Clear();

            double stepX = GraphWidth / (PerformanceHistoryCapacity - 1);
            int i = 0;

            foreach (var val in valueHistory)
            {
                double x = i * stepX;
                double ratio = val / displayMax;
                double y = GraphHeight - (ratio * GraphHeight);

                var point = new Point(x, y);
                lineBuffer.Add(point);
                fillBuffer.Add(point);

                i++;
            }

            // Close the fill polygon
            fillBuffer.Add(new Point(fillBuffer[fillBuffer.Count - 1].X, GraphHeight));
            fillBuffer.Add(new Point(fillBuffer[0].X, GraphHeight));

            // Update the UI-bound collections
            if (isCpu)
            {
                CpuPointCollection = lineBuffer.Clone();
                CpuFillPoints = fillBuffer.Clone();
            }
            else
            {
                RamPointCollection = lineBuffer.Clone();
                RamFillPoints = fillBuffer.Clone();
            }
        }

        #endregion
    }
}

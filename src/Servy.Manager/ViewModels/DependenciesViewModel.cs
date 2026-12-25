using Servy.Core.Data;
using Servy.Core.Logging;
using Servy.Core.Services;
using Servy.Manager.Config;
using Servy.Manager.Design;
using Servy.Manager.Models;
using Servy.Manager.Resources;
using Servy.Manager.Services;
using Servy.UI.Commands;
using Servy.UI.Services;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Input;

namespace Servy.Manager.ViewModels
{
    /// <summary>
    /// ViewModel for the Dependency view for viewing service dependencies.
    /// </summary>
    public class DependenciesViewModel : MonitoringViewModelBase
    {
        #region Fields

        private readonly IServiceRepository _serviceRepository;
        private readonly IServiceManager _serviceManager;

        private CancellationTokenSource _loadTreeCts;

        private readonly IAppConfiguration _appConfig;
        private readonly IMessageBoxService _messageBoxService;

        // Expansion states of the services that are not shown, by service name (Windows ignores its case)
        private readonly Dictionary<string, HashSet<string>> _expansions =
            new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
        // The names in _expansions, from the least to the most recently used
        private readonly List<string> _expansionOrder = new List<string>();
        private readonly int _maxCachedServices;

        // Expansion state of the selected service until its tree is loaded; from then on, the tree itself has it
        private HashSet<string> _pendingExpansion;

        #endregion

        #region Properties - Service Data

        private DependencyService _selectedService;

        /// <summary>
        /// Gets or sets the currently selected service.
        /// Changing this reloads the dependency tree and restarts PID monitoring for the new service.
        /// </summary>
        /// <remarks>
        /// The expanded and collapsed nodes of the previous service are kept, and applied to its current dependencies when it is
        /// selected again, for up to <see cref="IAppConfiguration.DependenciesMaxCachedServices"/> services besides the one on screen (issue #8642).
        /// </remarks>
        public DependencyService SelectedService
        {
            get => _selectedService;
            set
            {
                if (ReferenceEquals(_selectedService, value)) return;

                // Saved first, because a refreshed list selects a new item of the same service.
                // Evicted last, so a service is never evicted by the return to it.
                SaveExpansion();
                _pendingExpansion = TakeExpansion(value);
                EvictExpansions();
                DependencyTree.Clear();   // its state is saved; the load below must not read it as the tree of the new selection

                _selectedService = value;
                OnPropertyChanged(nameof(SelectedService));
                OnPropertyChanged(nameof(IsServiceSelected));
                SetPidText(value); // value may be null; SetPidText already falls back to NotAvailable
                _ = LoadDependencyTreeAsync(null);
                CopyPidCommand.RaiseCanExecuteChanged();
                StopMonitoring();
                StartMonitoring();
            }
        }

        /// <summary>
        /// Indicates whether a service is selected or not.
        /// </summary>
        public bool IsServiceSelected { get => SelectedService != null; }

        /// <summary>
        /// Service dependency tree.
        /// </summary>
        public ObservableCollection<ServiceDependencyNode> DependencyTree { get; } = new ObservableCollection<ServiceDependencyNode>();

        #endregion

        #region Commands

        /// <summary>
        /// Command to refresh dependency tree.
        /// </summary>
        public IAsyncCommand RefreshCommand { get; }

        /// <summary>
        /// Command to expand all dependency tree.
        /// </summary>
        public ICommand ExpandAllCommand { get; }

        /// <summary>
        /// Command to collapse all dependency tree nodes.
        /// </summary>
        public ICommand CollapseAllCommand { get; }

        #endregion

        #region Constructors

        /// <summary>
        /// Initializes a new instance of the <see cref="DependenciesViewModel"/> class.
        /// </summary>
        /// <param name="serviceRepository">Repository for service data access.</param>
        /// <param name="serviceManager">Service manager.</param>
        /// <param name="serviceCommands">Commands for service operations.</param>
        /// <param name="appConfig">Application configuration settings.</param>
        /// <param name="cursorService">Service used to control the cursor state.</param>
        /// <param name="uiDispatcher">Dispatcher for UI thread operations.</param>
        /// <param name="messageBoxService">Service used to display modal dialogs (e.g. error popups).</param>
        public DependenciesViewModel(
            IServiceRepository serviceRepository,
            IServiceManager serviceManager,
            IServiceCommands serviceCommands,
            IAppConfiguration appConfig,
            ICursorService cursorService,
            IUiDispatcher uiDispatcher,
            IMessageBoxService messageBoxService) : base(cursorService, uiDispatcher, serviceCommands)
        {
            _serviceRepository = serviceRepository ?? throw new ArgumentNullException(nameof(serviceRepository));
            _serviceManager = serviceManager ?? throw new ArgumentNullException(nameof(serviceManager));
            _appConfig = appConfig ?? throw new ArgumentNullException(nameof(appConfig));
            _messageBoxService = messageBoxService ?? throw new ArgumentNullException(nameof(messageBoxService));
            _maxCachedServices = _appConfig.DependenciesMaxCachedServices;

            RefreshCommand = new AsyncCommand(LoadDependencyTreeAsync, name: nameof(RefreshCommand));
            ExpandAllCommand = new RelayCommand<object>(_ => SetExpansion(DependencyTree, true));
            CollapseAllCommand = new RelayCommand<object>(_ => SetExpansion(DependencyTree, false));

            InitTimer();
        }

        /// <summary>
        /// Design-Time constructor.
        /// </summary>
        public DependenciesViewModel() : this(
            new UI.Design.DesignTimeServiceRepository(),
            new UI.Design.DesignTimeServiceManager(),
            new DesignTimeServiceCommands(),
            new DesignTimeAppConfig(),
            new UI.Design.DesignTimeCursorService(),
            new UI.Design.DesignTimeUiDispatcher(),
            new UI.Design.DesignTimeMessageBoxService()
            )
        { }

        #endregion

        #region MonitoringViewModelBase Implementation

        /// <inheritdoc />
        protected override ServiceItemBase SelectedServiceItem => SelectedService;

        /// <inheritdoc />
        protected override int RefreshIntervalMs => _appConfig.DependenciesRefreshIntervalMs;

        /// <inheritdoc />
        protected override ServiceItemBase CreateServiceItem(Service service)
        {
            return new DependencyService { Name = service?.Name, Pid = service?.Pid };
        }

        /// <inheritdoc />
        protected override void ResetMonitoringState()
        {
            ResetPid();
        }

        /// <inheritdoc />
        protected override async Task ApplyTickAsync(ServiceItemBase selection, CancellationToken token)
        {
            var currentSelection = (DependencyService)selection;
            var currentPid = await _serviceRepository.GetServicePidAsync(currentSelection.Name, token);

            // Drop this tick if the user switched services while we were awaiting the DB call.
            if (!ReferenceEquals(currentSelection, SelectedService) || token.IsCancellationRequested) return;

            if (!currentPid.HasValue)
            {
                if (currentSelection.Pid != null)      // only act on the running -> stopped transition
                {
                    ResetPid();
                    currentSelection.Pid = null;
                    CopyPidCommand.RaiseCanExecuteChanged();
                }
                return;
            }

            if (currentSelection.Pid != currentPid)
            {
                currentSelection.Pid = currentPid;
                CopyPidCommand.RaiseCanExecuteChanged();
                SetPidText(currentSelection);
            }
        }

        #endregion

        #region Private Methods

        /// <summary>
        /// Iteratively sets the expansion state of the specified collection of dependency nodes and all their children.
        /// Uses an explicit stack to prevent stack overflow on deep graphs and a visited set to guard against cycles.
        /// </summary>
        /// <param name="nodes">The collection of <see cref="ServiceDependencyNode"/> to process.</param>
        /// <param name="isExpanded">
        /// <see langword="true"/> to expand the nodes; <see langword="false"/> to collapse them.
        /// </param>
        private void SetExpansion(IEnumerable<ServiceDependencyNode> nodes, bool isExpanded)
        {
            var visited = new HashSet<ServiceDependencyNode>();
            var stack = new Stack<ServiceDependencyNode>(nodes);

            while (stack.Count > 0)
            {
                var node = stack.Pop();
                if (!visited.Add(node)) continue;

                node.IsExpanded = isExpanded;

                if (node.Dependencies != null)
                {
                    foreach (var child in node.Dependencies)
                    {
                        stack.Push(child);
                    }
                }
            }
        }

        /// <summary>
        /// Lists a node and everything below it, each with its path of service names from the root (for example <c>Parent\Child</c>).
        /// A service that several branches depend on is listed once per branch.
        /// Uses an explicit stack to prevent stack overflow on deep graphs, and does not enter a node again below itself.
        /// </summary>
        /// <param name="root">The root of the tree.</param>
        /// <returns>The nodes and their paths; a node always comes before its dependencies.</returns>
        private static IEnumerable<(ServiceDependencyNode Node, string Path)> WalkPaths(ServiceDependencyNode root)
        {
            var ancestors = new HashSet<ServiceDependencyNode>();
            var stack = new Stack<(ServiceDependencyNode Node, string Path)>();
            stack.Push((root, root.ServiceName));

            while (stack.Count > 0)
            {
                var (node, path) = stack.Pop();
                if (path == null)
                {
                    ancestors.Remove(node);   // everything below this node is done
                    continue;
                }

                if (!ancestors.Add(node)) continue;

                yield return (node, path);

                stack.Push((node, null));
                foreach (var child in node.Dependencies)
                {
                    // Windows does not allow a backslash in a service name
                    stack.Push((child, path + "\\" + child.ServiceName));
                }
            }
        }

        /// <summary>
        /// Collects the paths of the nodes that are not in their default state: a collapsed root, and every other node that is expanded.
        /// </summary>
        /// <param name="root">The root of the tree.</param>
        /// <returns>A case-insensitive set of paths; empty when the root has no dependencies.</returns>
        private static HashSet<string> CollectExpansion(ServiceDependencyNode root)
        {
            var expansion = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (root.Dependencies.Count == 0) return expansion;

            foreach (var (node, path) in WalkPaths(root))
            {
                var isExpandedByDefault = ReferenceEquals(node, root);
                if (node.IsExpanded != isExpandedByDefault)
                {
                    expansion.Add(path);
                }
            }

            return expansion;
        }

        /// <summary>
        /// Expands or collapses every node of a tree. A node whose path is not in the specified set gets its default state:
        /// expanded for the root, collapsed for every other node.
        /// </summary>
        /// <param name="root">The root of the tree.</param>
        /// <param name="expansion">
        /// The paths returned by <see cref="CollectExpansion"/>, or <see langword="null"/> to use the default state everywhere.
        /// </param>
        private static void RestoreExpansion(ServiceDependencyNode root, HashSet<string> expansion)
        {
            foreach (var (node, path) in WalkPaths(root))
            {
                var isExpandedByDefault = ReferenceEquals(node, root);
                var isDefault = expansion == null || !expansion.Contains(path);
                node.IsExpanded = isDefault ? isExpandedByDefault : !isExpandedByDefault;
            }
        }

        /// <summary>
        /// Indicates whether <see cref="DependencyTree"/> shows the dependencies of the specified service. It does not while they
        /// are being loaded, after a load that failed, or when Windows could not read the service.
        /// </summary>
        /// <param name="serviceName">The name of the service.</param>
        /// <returns><see langword="true"/> when the tree on screen is the one of that service; otherwise, <see langword="false"/>.</returns>
        private bool IsTreeLoaded(string serviceName)
        {
            return DependencyTree.Count > 0
                && !DependencyTree[0].IsUnavailable
                && string.Equals(DependencyTree[0].ServiceName, serviceName, StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// Keeps the expansion state of the selected service as the most recently used one. When its tree is not loaded, the state
        /// that was still waiting for that tree is kept. Does nothing when every node has its default state.
        /// </summary>
        private void SaveExpansion()
        {
            var serviceName = _selectedService?.Name;
            var expansion = IsTreeLoaded(serviceName) ? CollectExpansion(DependencyTree[0]) : _pendingExpansion;
            if (string.IsNullOrEmpty(serviceName) || expansion == null || expansion.Count == 0) return;

            _expansions[serviceName] = expansion;
            _expansionOrder.Add(serviceName);
        }

        /// <summary>
        /// Removes the kept expansion state of a service, so the selected service never has a second copy that could become outdated.
        /// </summary>
        /// <param name="service">The service, or <see langword="null"/>.</param>
        /// <returns>The kept expansion state, or <see langword="null"/> when there is none.</returns>
        private HashSet<string> TakeExpansion(DependencyService service)
        {
            var serviceName = service?.Name;
            if (string.IsNullOrEmpty(serviceName) || !_expansions.TryGetValue(serviceName, out var expansion)) return null;

            RemoveExpansion(serviceName);
            return expansion;
        }

        /// <summary>
        /// Drops the least recently used expansion states until no more than
        /// <see cref="IAppConfiguration.DependenciesMaxCachedServices"/> services are left besides the one on screen.
        /// </summary>
        private void EvictExpansions()
        {
            while (_expansions.Count > _maxCachedServices)
            {
                RemoveExpansion(_expansionOrder[0]);
            }
        }

        /// <summary>
        /// Drops the kept expansion state of a service, which frees its place for another service.
        /// </summary>
        /// <param name="serviceName">The name of the service.</param>
        private void RemoveExpansion(string serviceName)
        {
            _expansions.Remove(serviceName);
            _expansionOrder.RemoveAll(name => string.Equals(name, serviceName, StringComparison.OrdinalIgnoreCase));
        }

        #endregion

        #region Public Methods

        /// <summary>
        /// Asynchronously retrieves and sets the dependency tree for the current selected service.
        /// </summary>
        /// <param name="parameter">Optional command parameter (not used).</param>
        /// <returns>A task that completes when the load has finished, been superseded by a newer load, or failed.</returns>
        public async Task LoadDependencyTreeAsync(object parameter)
        {
            // 1. Thread-safe atomic swap to cancel any existing load operation
            var newCts = new CancellationTokenSource();
            var token = newCts.Token;
            var oldCts = Interlocked.Exchange(ref _loadTreeCts, newCts);
            Helpers.Helper.CancelAndDisposeSafely(oldCts);

            string serviceName = null;
            try
            {
                if (SelectedService == null)
                {
                    DependencyTree.Clear();   // explicit reset to empty is fine here
                    return;
                }
                serviceName = SelectedService.Name;

                // A refresh keeps the branches as they are, except that it opens the root again.
                if (IsTreeLoaded(serviceName))
                {
                    _pendingExpansion = CollectExpansion(DependencyTree[0]);
                    _pendingExpansion.Remove(DependencyTree[0].ServiceName);
                }

                IsBusy = true;
                DependencyTree.Clear();

                // 2. Offload the synchronous SCM call to a background thread
                var root = await Task.Run(() =>
                    _serviceManager.GetDependencies(serviceName, cancellationToken: token), token);

                // 3. Check if we are still on the same service/task before updating UI
                if (token.IsCancellationRequested) return;

                if (root != null)
                {
                    RestoreExpansion(root, _pendingExpansion);
                    DependencyTree.Add(root);
                }

                // The tree has the state now, and a service that is not installed has none.
                // A service that Windows could not read keeps it for the next load.
                if (root == null || !root.IsUnavailable)
                {
                    _pendingExpansion = null;
                }
            }
            catch (OperationCanceledException) { /* Ignored */ }
            catch (Exception ex)
            {
                Logger.Error($"Failed to load dependency tree for {serviceName}", ex);
                await _messageBoxService.ShowErrorAsync(Strings.Msg_FailedToLoadDependencyTree, UiAppConfig.Caption);
            }
            finally
            {
                if (ReferenceEquals(Volatile.Read(ref _loadTreeCts), newCts))
                {
                    IsBusy = false;
                }
            }
        }

        /// <summary>
        /// Cleans up resources, cancels background tasks, and explicitly unsubscribes
        /// from timer events to prevent memory leaks.
        /// </summary>
        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                // Dispose Tree Loading CTS
                var oldLoadTreeCts = Interlocked.Exchange(ref _loadTreeCts, null);
                Helpers.Helper.CancelAndDisposeSafely(oldLoadTreeCts);
            }

            base.Dispose(disposing);
        }

        #endregion
    }
}

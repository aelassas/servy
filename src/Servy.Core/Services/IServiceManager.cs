using Servy.Core.Common;
using Servy.Core.DTOs;
using Servy.Core.Enums;
using System.Collections.Generic;
using System.ComponentModel;
using System.ServiceProcess;
using System.Threading;
using System.Threading.Tasks;

namespace Servy.Core.Services
{
    /// <summary>
    /// Defines the contract for managing Windows services within Servy,
    /// including installation, uninstallation, starting, stopping, and restarting.
    /// Implementations handle low-level service control operations and configuration,
    /// including process monitoring, logging, and recovery options.
    /// </summary>
    /// <remarks>
    /// This interface deliberately mixes asynchronous and synchronous patterns:
    /// <list type="bullet">
    /// <item>
    /// <description><b>Async Writes:</b> Lifecycle operations (Start, Stop, Install) are asynchronous
    /// as they involve long-running process transitions.</description>
    /// </item>
    /// <item>
    /// <description><b>Sync Reads:</b> State interrogation is synchronous because the underlying
    /// <see cref="ServiceController"/> and Win32 SCM APIs are inherently blocking.
    /// <see cref="GetServiceStatus"/> and <see cref="GetServiceStartupType"/> are single-service queries
    /// and cheap. <see cref="IsServiceInstalled"/>, <see cref="GetAllServices"/> and
    /// <see cref="GetDependencies"/> enumerate or walk the whole SCM and must not be called on a UI
    /// thread (see #1978, #1996).</description>
    /// </item>
    /// </list>
    /// </remarks>
    public interface IServiceManager
    {
        /// <summary>
        /// Installs a Windows service using a wrapper executable that launches the real target executable
        /// with the specified arguments and working directory. If a service whose name differs only in letter
        /// casing already exists in the database, the existing OS service is uninstalled first to avoid a
        /// duplicate/orphaned service registration.
        /// </summary>
        /// <param name="options">The options containing all configuration parameters for the service installation, including paths, names, and environment variables.</param>
        /// <param name="cancellationToken">A <see cref="CancellationToken"/> to observe while waiting for the installation to complete.</param>
        /// <returns>An <see cref="OperationResult"/> indicating whether the installation was successful and providing error details upon failure.</returns>
        /// <exception cref="ArgumentNullException">Thrown if <paramref name="options"/> is null.</exception>
        /// <exception cref="ArgumentException">Thrown if <see cref="InstallServiceOptions.ServiceName"/>, <see cref="InstallServiceOptions.WrapperExePath"/>, or <see cref="InstallServiceOptions.RealExePath"/> is null or empty.</exception>
        /// <exception cref="OperationCanceledException">Thrown when <paramref name="cancellationToken"/> is cancelled.</exception>
        /// <remarks>
        /// A failure to open the Service Control Manager or to create or update the service is caught and
        /// returned as a failed <see cref="OperationResult"/>, not thrown as a <see cref="Win32Exception"/>;
        /// cancellation still propagates as <see cref="OperationCanceledException"/>.
        /// </remarks>
        Task<OperationResult> InstallServiceAsync(InstallServiceOptions options, CancellationToken cancellationToken = default);

        /// <summary>
        /// Stops and uninstalls a Windows service, subsequently removing its metadata from the local database.
        /// </summary>
        /// <param name="serviceName">The unique identifier (internal name) of the Windows service to be removed.</param>
        /// <param name="cancellationToken">A <see cref="CancellationToken"/> to observe while waiting for the service to stop or for database operations.</param>
        /// <returns>An <see cref="OperationResult"/> indicating whether the uninstallation was successful or providing diagnostic info if it failed.</returns>
        /// <exception cref="ArgumentException">Thrown if <paramref name="serviceName"/> is null, empty, or only contains whitespace.</exception>
        /// <exception cref="OperationCanceledException">Thrown when <paramref name="cancellationToken"/> is cancelled.</exception>
        /// <remarks>
        /// A service that has no record in the local database is removed only when it runs one of Servy's service wrappers,
        /// so a Servy service whose record was lost stays removable. Any other service is left untouched and a failed
        /// <see cref="OperationResult"/> is returned; the same goes for a service whose executable cannot be read.
        /// </remarks>
        Task<OperationResult> UninstallServiceAsync(string serviceName, CancellationToken cancellationToken = default);

        /// <summary>
        /// Revokes the access to the removed service's log folder that was granted to the account it ran under, and the
        /// vault access and the Servy host named pipe access as well when no remaining service still runs under that
        /// account.
        /// </summary>
        /// <param name="formerService">
        /// The service's database record as it was before the removal, read with <c>decrypt: false</c>;
        /// <c>null</c> does nothing.
        /// </param>
        /// <param name="cancellationToken">A <see cref="CancellationToken"/> to observe while revoking.</param>
        /// <returns>A task that completes once the revocation has been attempted.</returns>
        /// <remarks>
        /// <see cref="UninstallServiceAsync"/> already performs this step on both of its paths, including the
        /// one that deletes an orphan database record. This member exposes the same step to a front end that
        /// deletes such a record directly. A revocation that fails is logged and never propagates, so a
        /// removal is never failed by it.
        /// </remarks>
        Task RevokeVaultAccessIfUnusedAsync(ServiceDto formerService, CancellationToken cancellationToken = default);

        /// <summary>
        /// Starts the specified Windows service and waits for it to reach the <see cref="ServiceControllerStatus.Running"/> state.
        /// </summary>
        /// <param name="serviceName">The unique name of the service to start.</param>
        /// <param name="logSuccessfulStart">Indicates whether to log a success message once the service has successfully reached the running state.</param>
        /// <param name="cancellationToken">A <see cref="CancellationToken"/> to cancel the start request or the wait loop.</param>
        /// <returns>An <see cref="OperationResult"/> indicating if the start sequence and optional wait period completed successfully.</returns>
        /// <exception cref="ArgumentException">Thrown if <paramref name="serviceName"/> is null, empty, or only contains whitespace.</exception>
        /// <exception cref="OperationCanceledException">Thrown when <paramref name="cancellationToken"/> is cancelled.</exception>
        Task<OperationResult> StartServiceAsync(string serviceName, bool logSuccessfulStart = true, CancellationToken cancellationToken = default);

        /// <summary>
        /// Stops the specified Windows service and waits for it to reach the <see cref="ServiceControllerStatus.Stopped"/> state.
        /// </summary>
        /// <param name="serviceName">The unique name of the service to stop.</param>
        /// <param name="logSuccessfulStop">Indicates whether to log a success message once the service has successfully reached the stopped state.</param>
        /// <param name="cancellationToken">A <see cref="CancellationToken"/> to cancel the stop request or the wait loop.</param>
        /// <returns>An <see cref="OperationResult"/> indicating if the stop sequence and optional wait period completed successfully.</returns>
        /// <exception cref="ArgumentException">Thrown if <paramref name="serviceName"/> is null, empty, or only contains whitespace.</exception>
        /// <exception cref="OperationCanceledException">Thrown when <paramref name="cancellationToken"/> is cancelled.</exception>
        Task<OperationResult> StopServiceAsync(string serviceName, bool logSuccessfulStop = true, CancellationToken cancellationToken = default);

        /// <summary>
        /// Restarts the specified Windows service by performing an asynchronous stop followed by an asynchronous start.
        /// </summary>
        /// <param name="serviceName">The unique name of the service to restart.</param>
        /// <param name="logSuccessfulRestart">Indicates whether to log a success message once the full restart cycle is complete.</param>
        /// <param name="cancellationToken">A <see cref="CancellationToken"/> used to cancel any part of the restart sequence.</param>
        /// <returns>An <see cref="OperationResult"/> indicating if the entire stop-and-start sequence completed successfully.</returns>
        /// <exception cref="ArgumentException">Thrown if <paramref name="serviceName"/> is null, empty, or only contains whitespace.</exception>
        /// <exception cref="OperationCanceledException">Thrown when <paramref name="cancellationToken"/> is cancelled.</exception>
        Task<OperationResult> RestartServiceAsync(string serviceName, bool logSuccessfulRestart = true, CancellationToken cancellationToken = default);

        /// <summary>
        /// Starts the specified service through an explicit Start action (Desktop App, Manager, CLI, PowerShell). When the stored
        /// service has <see cref="ServiceDto.PreserveServiceState"/> on, the Service Control Manager is first set to its preserved
        /// automatic startup type (<see cref="ServiceDto.PreservedStartupType"/>, with the delayed auto-start flag), then the service
        /// is started, and the startup type is set back to Manual if the start fails (#8384). A start that times out while the
        /// service is still starting, or that finds it running after all, keeps the automatic startup type (#8579). Otherwise
        /// this is exactly <see cref="StartServiceAsync"/>.
        /// </summary>
        /// <param name="serviceName">The unique name of the service to start.</param>
        /// <param name="logSuccessfulStart">Indicates whether to log a success message once the service has reached the running state.</param>
        /// <param name="cancellationToken">A <see cref="CancellationToken"/> to cancel the start request or the wait loop.</param>
        /// <returns>
        /// The result of the start. A startup type that could not be changed does not fail it: it is logged as a warning.
        /// </returns>
        /// <exception cref="ArgumentException">Thrown if <paramref name="serviceName"/> is null, empty, or only contains whitespace.</exception>
        /// <exception cref="OperationCanceledException">Thrown when <paramref name="cancellationToken"/> is cancelled.</exception>
        Task<OperationResult> StartServicePreservingStateAsync(string serviceName, bool logSuccessfulStart = true, CancellationToken cancellationToken = default);

        /// <summary>
        /// Stops the specified service through an explicit Stop action. When the stored service has
        /// <see cref="ServiceDto.PreserveServiceState"/> on, the Service Control Manager is set to Manual once the service has
        /// stopped; a stop that fails or times out leaves the startup type unchanged (#8384). Dependent services are stopped by the
        /// Service Control Manager as usual, and their startup types are never changed. Otherwise this is exactly
        /// <see cref="StopServiceAsync"/>.
        /// </summary>
        /// <param name="serviceName">The unique name of the service to stop.</param>
        /// <param name="logSuccessfulStop">Indicates whether to log a success message once the service has reached the stopped state.</param>
        /// <param name="cancellationToken">A <see cref="CancellationToken"/> to cancel the stop request or the wait loop.</param>
        /// <returns>
        /// The result of the stop. A startup type that could not be changed does not fail it: it is logged as a warning.
        /// </returns>
        /// <exception cref="ArgumentException">Thrown if <paramref name="serviceName"/> is null, empty, or only contains whitespace.</exception>
        /// <exception cref="OperationCanceledException">Thrown when <paramref name="cancellationToken"/> is cancelled.</exception>
        Task<OperationResult> StopServicePreservingStateAsync(string serviceName, bool logSuccessfulStop = true, CancellationToken cancellationToken = default);

        /// <summary>
        /// Restarts the specified service through an explicit Restart action. When the stored service has
        /// <see cref="ServiceDto.PreserveServiceState"/> on, the stop phase never sets Manual and the start phase applies the
        /// preserved automatic startup type exactly as <see cref="StartServicePreservingStateAsync"/> does, so a stopped Manual
        /// service ends up running with its automatic type (#8384). Otherwise this is exactly <see cref="RestartServiceAsync"/>.
        /// </summary>
        /// <param name="serviceName">The unique name of the service to restart.</param>
        /// <param name="logSuccessfulRestart">Indicates whether to log a success message once the full restart cycle is complete.</param>
        /// <param name="cancellationToken">A <see cref="CancellationToken"/> used to cancel any part of the restart sequence.</param>
        /// <returns>
        /// The result of the restart. A startup type that could not be changed does not fail it: it is logged as a warning.
        /// </returns>
        /// <exception cref="ArgumentException">Thrown if <paramref name="serviceName"/> is null, empty, or only contains whitespace.</exception>
        /// <exception cref="OperationCanceledException">Thrown when <paramref name="cancellationToken"/> is cancelled.</exception>
        Task<OperationResult> RestartServicePreservingStateAsync(string serviceName, bool logSuccessfulRestart = true, CancellationToken cancellationToken = default);

        /// <summary>
        /// Reads whether the stored service has <see cref="ServiceDto.PreserveServiceState"/> on (#8384).
        /// </summary>
        /// <param name="serviceName">The name of the service to look up.</param>
        /// <param name="cancellationToken">A token that cancels the repository read.</param>
        /// <returns><c>true</c> when the option is on; <c>false</c> when it is off, when the service is not stored, or when the record cannot be read (logged as a warning).</returns>
        /// <exception cref="OperationCanceledException">Thrown when <paramref name="cancellationToken"/> is cancelled.</exception>
        Task<bool> PreservesServiceStateAsync(string serviceName, CancellationToken cancellationToken = default);

        /// <summary>
        /// Retrieves the current status of the specified Windows service.
        /// </summary>
        /// <param name="serviceName">The unique name of the service to interrogate.</param>
        /// <param name="cancellationToken">Optional cancellation token for the status query.</param>
        /// <returns>
        /// A <see cref="ServiceControllerStatus"/> value representing the current status, or <c>null</c>
        /// if the status could not be determined: the service does not exist, was uninstalled mid-query,
        /// or could not be opened (for example access denied). A <c>null</c> is not proof of absence;
        /// use <see cref="IsServiceInstalled"/> to distinguish.
        /// </returns>
        /// <exception cref="ArgumentException">Thrown if <paramref name="serviceName"/> is null, empty, or only contains whitespace.</exception>
        /// <exception cref="OperationCanceledException">Thrown when <paramref name="cancellationToken"/> is already cancelled when the method is called.</exception>
        ServiceControllerStatus? GetServiceStatus(string serviceName, CancellationToken cancellationToken = default);

        /// <summary>
        /// Determines whether a Windows service with the specified name is currently installed on the local machine.
        /// </summary>
        /// <param name="serviceName">The unique internal name of the Windows service to check.</param>
        /// <param name="cancellationToken">Optional cancellation token for the installation check.</param>
        /// <returns>
        /// <c>true</c> if a service with the specified name exists in the SCM;
        /// otherwise, <c>false</c>.
        /// </returns>
        /// <exception cref="ArgumentException">Thrown if <paramref name="serviceName"/> is null, empty, or only contains whitespace.</exception>
        /// <exception cref="OperationCanceledException">Thrown when <paramref name="cancellationToken"/> is already cancelled when the method is called.</exception>
        bool IsServiceInstalled(string serviceName, CancellationToken cancellationToken = default);

        /// <summary>
        /// Gets the startup configuration type (e.g., Automatic, Manual, Disabled) of a Windows service.
        /// </summary>
        /// <param name="serviceName">The unique internal name of the Windows service.</param>
        /// <param name="cancellationToken">Optional cancellation token for the configuration query.</param>
        /// <returns>
        /// A <see cref="ServiceStartType"/> value if the service is found; otherwise, <see cref="ServiceStartType.Unknown"/>.
        /// </returns>
        /// <exception cref="ArgumentException">Thrown if <paramref name="serviceName"/> is null, empty, or only contains whitespace.</exception>
        /// <exception cref="OperationCanceledException">Thrown when <paramref name="cancellationToken"/> is already cancelled when the method is called.</exception>
        ServiceStartType GetServiceStartupType(string serviceName, CancellationToken cancellationToken = default);

        /// <summary>
        /// Retrieves all Windows services registered on the local machine and maps them to high-level <see cref="ServiceInfo"/> objects.
        /// </summary>
        /// <param name="cancellationToken">A <see cref="CancellationToken"/> to observe while enumerating services.</param>
        /// <returns>A list of <see cref="ServiceInfo"/> objects representing all found services, including status, startup types, and descriptions.</returns>
        /// <exception cref="Win32Exception">Thrown if opening the Service Control Manager fails via native APIs.</exception>
        /// <exception cref="OperationCanceledException">Thrown when <paramref name="cancellationToken"/> is cancelled.</exception>
        List<ServiceInfo> GetAllServices(CancellationToken cancellationToken = default);

        /// <summary>
        /// Gets the dependency tree for the specified Windows service - i.e. the services that this
        /// service depends on (resolved recursively). Reverse dependencies (services that depend on
        /// this one) are not included.
        /// </summary>
        /// <param name="serviceName">The unique internal name of the service.</param>
        /// <param name="cancellationToken">Optional cancellation token for the dependency query.</param>
        /// <returns>
        /// A <see cref="ServiceDependencyNode"/> representing the recursive dependency hierarchy,
        /// or <c>null</c> if the service is not installed. Services that cannot be fully resolved
        /// (e.g. access denied) are represented by placeholder nodes within the returned tree;
        /// unexpected failures propagate as exceptions rather than returning <c>null</c>.
        /// </returns>
        /// <exception cref="ArgumentException">Thrown if <paramref name="serviceName"/> is null, empty, or only contains whitespace.</exception>
        /// <exception cref="OperationCanceledException">Thrown when <paramref name="cancellationToken"/> is cancelled.</exception>
        ServiceDependencyNode GetDependencies(string serviceName, CancellationToken cancellationToken = default);
    }
}

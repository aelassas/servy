using Servy.Manager.Models;
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace Servy.Manager.Services
{
    /// <summary>
    /// Defines commands and operations related to service management.
    /// Provides methods for searching, starting, stopping, restarting,
    /// configuring, installing, uninstalling, removing,
    /// importing/exporting services, and copying service PIDs.
    /// </summary>
    public interface IServiceCommands : IDisposable
    {
        /// <summary>
        /// Searches for services matching the specified search text.
        /// </summary>
        /// <param name="searchText">The text to match against service names and descriptions.</param>
        /// <param name="calculatePerf">Whether to calculate CPU and RAM for the services.</param>
        /// <param name="cancellationToken">Optional cancellation token.</param>
        /// <returns>A collection of <see cref="Service"/> objects that match the search.</returns>
        /// <exception cref="OperationCanceledException">Thrown when <paramref name="cancellationToken"/> is cancelled.</exception>
        Task<List<Service>> SearchServicesAsync(string searchText, bool calculatePerf, CancellationToken cancellationToken = default);

        /// <summary>
        /// Starts the specified service.
        /// </summary>
        /// <param name="service">The service to start.</param>
        /// <param name="showMessageBox">Whether to show a message box on success or failure.</param>
        /// <param name="cancellationToken">Optional cancellation token.</param>
        /// <returns>True if the service started successfully; otherwise, false.</returns>
        /// <exception cref="OperationCanceledException">Thrown when <paramref name="cancellationToken"/> is cancelled.</exception>
        Task<bool> StartServiceAsync(Service service, bool showMessageBox = true, CancellationToken cancellationToken = default);

        /// <summary>
        /// Stops the specified service.
        /// </summary>
        /// <param name="service">The service to stop.</param>
        /// <param name="showMessageBox">Whether to show a message box on success or failure.</param>
        /// <param name="cancellationToken">Optional cancellation token.</param>
        /// <returns>True if the service stopped successfully; otherwise, false.</returns>
        /// <exception cref="OperationCanceledException">Thrown when <paramref name="cancellationToken"/> is cancelled.</exception>
        Task<bool> StopServiceAsync(Service service, bool showMessageBox = true, CancellationToken cancellationToken = default);

        /// <summary>
        /// Restarts the specified service.
        /// </summary>
        /// <param name="service">The service to restart.</param>
        /// <param name="showMessageBox">Whether to show a message box on success or failure.</param>
        /// <param name="cancellationToken">Optional cancellation token.</param>
        /// <returns>True if the service restarted successfully; otherwise, false.</returns>
        /// <exception cref="OperationCanceledException">Thrown when <paramref name="cancellationToken"/> is cancelled.</exception>
        Task<bool> RestartServiceAsync(Service service, bool showMessageBox = true, CancellationToken cancellationToken = default);

        /// <summary>
        /// Opens the configuration app for the specified service.
        /// </summary>
        /// <param name="service">The service to configure.</param>
        /// <param name="cancellationToken">Optional cancellation token.</param>
        /// <returns>A task that represents the asynchronous operation.</returns>
        /// <exception cref="OperationCanceledException">Thrown when <paramref name="cancellationToken"/> is cancelled.</exception>
        Task ConfigureServiceAsync(Service service, CancellationToken cancellationToken = default);

        /// <summary>
        /// Installs the specified service.
        /// </summary>
        /// <remarks>
        /// When executables or startup directories in the saved configuration do not exist on this machine, lists them and asks
        /// whether to install anyway; the service then installs, and only starting it checks the paths.
        /// </remarks>
        /// <param name="service">The service to install.</param>
        /// <param name="cancellationToken">Optional cancellation token.</param>
        /// <returns>True if the service was installed successfully; otherwise, false.</returns>
        /// <exception cref="OperationCanceledException">Thrown when <paramref name="cancellationToken"/> is cancelled.</exception>
        Task<bool> InstallServiceAsync(Service service, CancellationToken cancellationToken = default);

        /// <summary>
        /// Uninstalls the specified service.
        /// </summary>
        /// <param name="service">The service to uninstall.</param>
        /// <param name="cancellationToken">Optional cancellation token.</param>
        /// <returns>True if the service was uninstalled successfully; otherwise, false.</returns>
        /// <exception cref="OperationCanceledException">Thrown when <paramref name="cancellationToken"/> is cancelled.</exception>
        Task<bool> UninstallServiceAsync(Service service, CancellationToken cancellationToken = default);

        /// <summary>
        /// Removes the specified service from the repository.
        /// </summary>
        /// <param name="service">The service to remove.</param>
        /// <param name="cancellationToken">Optional cancellation token.</param>
        /// <returns>True if the service was removed successfully; otherwise, false.</returns>
        /// <exception cref="OperationCanceledException">Thrown when <paramref name="cancellationToken"/> is cancelled.</exception>
        Task<bool> RemoveServiceAsync(Service service, CancellationToken cancellationToken = default);

        /// <summary>
        /// Exports the specified service configuration to an XML file.
        /// </summary>
        /// <param name="service">The service to export.</param>
        /// <param name="cancellationToken">Optional cancellation token.</param>
        /// <returns>A task that represents the asynchronous operation.</returns>
        /// <exception cref="OperationCanceledException">Thrown when <paramref name="cancellationToken"/> is cancelled.</exception>
        Task ExportServiceToXmlAsync(Service service, CancellationToken cancellationToken = default);

        /// <summary>
        /// Exports the specified service configuration to a JSON file.
        /// </summary>
        /// <param name="service">The service to export.</param>
        /// <param name="cancellationToken">Optional cancellation token.</param>
        /// <returns>A task that represents the asynchronous operation.</returns>
        /// <exception cref="OperationCanceledException">Thrown when <paramref name="cancellationToken"/> is cancelled.</exception>
        Task ExportServiceToJsonAsync(Service service, CancellationToken cancellationToken = default);

        /// <summary>
        /// Imports service configurations from an XML file.
        /// </summary>
        /// <param name="cancellationToken">Optional cancellation token.</param>
        /// <returns>A task that represents the asynchronous operation.</returns>
        /// <exception cref="OperationCanceledException">Thrown when <paramref name="cancellationToken"/> is cancelled.</exception>
        Task ImportXmlConfigAsync(CancellationToken cancellationToken = default);

        /// <summary>
        /// Imports service configurations from a JSON file.
        /// </summary>
        /// <param name="cancellationToken">Optional cancellation token.</param>
        /// <returns>A task that represents the asynchronous operation.</returns>
        /// <exception cref="OperationCanceledException">Thrown when <paramref name="cancellationToken"/> is cancelled.</exception>
        Task ImportJsonConfigAsync(CancellationToken cancellationToken = default);

        /// <summary>
        /// Copies the PID of the specified service to the clipboard.
        /// </summary>
        /// <param name="service">The service whose PID should be copied to the clipboard.</param>
        /// <param name="cancellationToken">Optional cancellation token.</param>
        /// <returns>A task that represents the asynchronous operation.</returns>
        /// <exception cref="OperationCanceledException">Thrown when <paramref name="cancellationToken"/> is cancelled.</exception>
        Task CopyPidAsync(Service service, CancellationToken cancellationToken = default);
    }
}

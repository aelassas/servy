using Servy.Core.Config;
using Servy.Core.Enums;
using Servy.Core.Helpers;
using Servy.Manager.Models;
using Servy.Manager.Resources;

namespace Servy.Manager.Mappers
{
    /// <summary>
    /// Maps domain Service objects to WPF Service models for UI binding.
    /// </summary>
    public static class ServiceMapper
    {
        /// <summary>
        /// Maps a <see cref="Core.Domain.Service"/> to a <see cref="Service"/>.
        /// </summary>
        /// <remarks>
        /// <para>
        /// <b>Performance Note:</b> This method makes no Service Control Manager query.
        /// Volatile OS-level states (Status, IsInstalled, StartupType) are initialized to placeholder
        /// defaults to prevent blocking the UI thread with SCM queries during bulk mapping.
        /// The one live read is the CPU and RAM snapshot of the process tree, taken on a thread-pool thread
        /// when <paramref name="calculatePerf"/> is <see langword="true"/> and the service has a PID.
        /// </para>
        /// <para>
        /// These placeholders (the status and startup type render as "Fetching...") are expected to be reconciled
        /// by the background monitoring loop immediately following the initial load.
        /// </para>
        /// </remarks>
        /// <param name="service">The domain service instance.</param>
        /// <param name="isDesktopAppAvailable">Indicates whether the configuration application is available.</param>
        /// <param name="calculatePerf">Whether to calculate CPU and RAM usage.</param>
        /// <param name="processHelper">Injected process helper used to gather usage metrics.</param>
        /// <param name="cancellationToken">Optional cancellation token.</param>
        /// <returns>
        /// A UI-friendly <see cref="Service"/> model, or <see langword="null"/> when <paramref name="service"/> is null or has no name.
        /// </returns>
        public static async Task<Service?> ToModelAsync(
            Core.Domain.Service? service,
            bool isDesktopAppAvailable,
            bool calculatePerf,
            IProcessHelper processHelper,
            CancellationToken cancellationToken = default)
        {
            if (service == null || string.IsNullOrEmpty(service.Name)) return null;
            cancellationToken.ThrowIfCancellationRequested();

            double? cpuUsage = null;
            long? ramUsage = null;
            if (calculatePerf && service.Pid.HasValue)
            {
                var processMetrics = await Task.Run(() => processHelper.GetProcessTreeMetrics(service.Pid.Value), cancellationToken);
                cpuUsage = processMetrics.CpuUsage;
                ramUsage = processMetrics.RamUsage;
            }

            return new Service
            {
                Name = service.Name,
                DisplayName = service.DisplayName ?? string.Empty,
                Description = service.Description ?? string.Empty,
                StartupType = null,
                Status = ServiceStatus.None,
                LogOnAs = service.RunAsLocalSystem ? Strings.Account_LocalSystem : GetLogOnAsDisplayName(service.UserAccount),
                IsInstalled = false,
                IsDesktopAppAvailable = isDesktopAppAvailable,
                Pid = service.Pid,
                CpuUsage = cpuUsage,
                RamUsage = ramUsage,
                StdoutPath = service.StdoutPath ?? string.Empty,
                StderrPath = service.StderrPath ?? string.Empty,
                ActiveStdoutPath = service.ActiveStdoutPath ?? string.Empty,
                ActiveStderrPath = service.ActiveStderrPath ?? string.Empty,
            };
        }

        /// <summary>
        /// Converts a <see cref="ServiceItemBase"/> into its corresponding <see cref="Service"/> UI model.
        /// </summary>
        /// <param name="item">The source service item to be converted.</param>
        /// <returns>
        /// A populated <see cref="Service"/> object if <paramref name="item"/> is not null; otherwise, <see langword="null"/>.
        /// </returns>
        /// <remarks>
        /// This method facilitates the mapping between UI/DTO service items and the WPF Service UI model.
        /// It provides a full model projection from <see cref="ServiceItemBase"/>: if the input is a
        /// <see cref="ConsoleService"/>, the <c>StdoutPath</c> and <c>StderrPath</c> properties are preserved
        /// on the resulting model for UI completeness.
        /// </remarks>
        public static Service? ToModel(ServiceItemBase? item)
        {
            if (item == null) return null;
            var service = new Service
            {
                Name = item.Name,
                Pid = item.Pid,
            };
            if (item is ConsoleService consoleService)
            {
                service.StdoutPath = consoleService.StdoutPath ?? string.Empty;
                service.StderrPath = consoleService.StderrPath ?? string.Empty;
            }
            return service;
        }

        /// <summary>
        /// Resolves the appropriate display name for a service's logon account based on the raw session string provided by the system.
        /// </summary>
        /// <param name="userSession">The raw account name or session string retrieved from the service configuration or the Windows Service Control Manager (SCM).</param>
        /// <returns>
        /// The display label for the matched built-in account (Local System, Local Service or Network Service),
        /// or <paramref name="userSession"/> unchanged when it does not match a built-in alias set.
        /// A null or empty input is treated as Local System.
        /// </returns>
        public static string GetLogOnAsDisplayName(string? userSession)
        {
            // Resolving display name for service account identity.
            // If the string is null, empty, or matches the internal "LocalSystem" SCM name, we return the localized UI label.
            if (string.IsNullOrEmpty(userSession))
                return Strings.Account_LocalSystem;

            if (ServiceAccounts.LocalSystemAliases.Contains(userSession))
                return Strings.Account_LocalSystem;

            if (ServiceAccounts.LocalServiceAliases.Contains(userSession))
                return Strings.Account_LocalService;

            if (ServiceAccounts.NetworkServiceAliases.Contains(userSession))
                return Strings.Account_NetworkService;

            return userSession;
        }
    }
}

using Servy.CLI.Models;
using Servy.CLI.Options;
using Servy.CLI.Resources;
using Servy.Core.Data;
using Servy.Core.Services;
using System;
using System.Threading;
using System.Threading.Tasks;

namespace Servy.CLI.Commands
{
    /// <summary>
    /// Command to restart an existing Windows service.
    /// </summary>
    public class RestartServiceCommand : BaseCommand
    {
        private readonly IServiceManager _serviceManager;
        private readonly IServiceRepository _serviceRepository;

        /// <summary>
        /// Initializes a new instance of the <see cref="RestartServiceCommand"/> class.
        /// </summary>
        /// <param name="serviceManager">Service manager to perform service operations.</param>
        /// <param name="serviceRepository">Service repository, read to skip the Disabled pre-check for a service that preserves its state across system reboots.</param>
        /// <exception cref="ArgumentNullException">
        /// Thrown when <paramref name="serviceManager"/> or <paramref name="serviceRepository"/> is <c>null</c>.
        /// </exception>
        public RestartServiceCommand(IServiceManager serviceManager, IServiceRepository serviceRepository)
        {
            _serviceManager = serviceManager ?? throw new ArgumentNullException(nameof(serviceManager));
            _serviceRepository = serviceRepository ?? throw new ArgumentNullException(nameof(serviceRepository));
        }

        /// <summary>
        /// Executes the restart of the service with the specified options.
        /// </summary>
        /// <remarks>
        /// The restart goes through <see cref="IServiceManager.RestartServicePreservingStateAsync"/>, so a service that
        /// preserves its state across system reboots gets its preserved automatic startup type in the start phase (#8384).
        /// For any other service it is the plain restart.
        /// </remarks>
        /// <param name="opts">Restart service options.</param>
        /// <param name="cancellationToken">Optional cancellation token.</param>
        /// <returns>A <see cref="CommandResult"/> indicating success or failure.</returns>
        public async Task<CommandResult> ExecuteAsync(RestartServiceOptions opts, CancellationToken cancellationToken = default)
        {
            var action = string.Format(Strings.Msg_RestartServiceAction, opts.ServiceName);
            var suggestion = Strings.Msg_RestartServiceSuggestion;

            return await ExecuteServiceOperationAsync(
                commandName: "restart",
                action: action,
                suggestion: suggestion,
                serviceName: opts.ServiceName,
                serviceManager: _serviceManager,
                operation: (token) => _serviceManager.RestartServicePreservingStateAsync(opts.ServiceName, cancellationToken: token),
                successMessageFormatter: (name) => string.Format(Strings.Msg_RestartSuccess, name),
                preCheck: NotDisabledPreCheck(_serviceManager, _serviceRepository, opts.ServiceName),
                cancellationToken: cancellationToken);
        }
    }
}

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
    /// Command to start an existing Windows service.
    /// </summary>
    public class StartServiceCommand : BaseCommand
    {
        private readonly IServiceManager _serviceManager;
        private readonly IServiceRepository _serviceRepository;

        /// <summary>
        /// Initializes a new instance of the <see cref="StartServiceCommand"/> class.
        /// </summary>
        /// <param name="serviceManager">Service manager to perform service operations.</param>
        /// <param name="serviceRepository">Service repository, read to skip the Disabled pre-check for a service that preserves its state across system reboots.</param>
        /// <exception cref="ArgumentNullException">
        /// Thrown when <paramref name="serviceManager"/> or <paramref name="serviceRepository"/> is <c>null</c>.
        /// </exception>
        public StartServiceCommand(IServiceManager serviceManager, IServiceRepository serviceRepository)
        {
            _serviceManager = serviceManager ?? throw new ArgumentNullException(nameof(serviceManager));
            _serviceRepository = serviceRepository ?? throw new ArgumentNullException(nameof(serviceRepository));
        }

        /// <summary>
        /// Executes the start of the service with the specified options.
        /// </summary>
        /// <remarks>
        /// The start goes through <see cref="IServiceManager.StartServicePreservingStateAsync"/>, so a service that preserves
        /// its state across system reboots gets its preserved automatic startup type (#8384). For any other service it is the
        /// plain start.
        /// </remarks>
        /// <param name="opts">Start service options.</param>
        /// <param name="cancellationToken">Optional cancellation token.</param>
        /// <returns>A <see cref="CommandResult"/> indicating success or failure.</returns>
        public async Task<CommandResult> ExecuteAsync(StartServiceOptions opts, CancellationToken cancellationToken = default)
        {
            var action = string.Format(Strings.Msg_StartServiceAction, opts.ServiceName);
            var suggestion = Strings.Msg_StartServiceSuggestion;

            return await ExecuteServiceOperationAsync(
                commandName: "start",
                action: action,
                suggestion: suggestion,
                serviceName: opts.ServiceName,
                serviceManager: _serviceManager,
                operation: (token) => _serviceManager.StartServicePreservingStateAsync(opts.ServiceName, cancellationToken: token),
                successMessageFormatter: (name) => string.Format(Strings.Msg_StartSuccess, name),
                preCheck: NotDisabledPreCheck(_serviceManager, _serviceRepository, opts.ServiceName),
                cancellationToken: cancellationToken);
        }
    }
}

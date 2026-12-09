using Servy.CLI.Models;
using Servy.CLI.Options;
using Servy.CLI.Resources;
using Servy.Core.Services;
using System;
using System.Threading;
using System.Threading.Tasks;

namespace Servy.CLI.Commands
{
    /// <summary>
    /// Command to stop a running Windows service.
    /// </summary>
    public class StopServiceCommand : BaseCommand
    {
        private readonly IServiceManager _serviceManager;

        /// <summary>
        /// Initializes a new instance of the <see cref="StopServiceCommand"/> class.
        /// </summary>
        /// <param name="serviceManager">Service manager to perform service operations.</param>
        /// <exception cref="ArgumentNullException">
        /// Thrown when <paramref name="serviceManager"/> is <c>null</c>.
        /// </exception>
        public StopServiceCommand(IServiceManager serviceManager)
        {
            _serviceManager = serviceManager ?? throw new ArgumentNullException(nameof(serviceManager));
        }

        /// <summary>
        /// Executes the stop of the service with the specified options.
        /// </summary>
        /// <remarks>
        /// The stop goes through <see cref="IServiceManager.StopServicePreservingStateAsync"/>, so a service that preserves
        /// its state across system reboots is set to Manual once it has stopped (#8384). For any other service it is the
        /// plain stop.
        /// </remarks>
        /// <param name="opts">Options containing the service name to stop.</param>
        /// <param name="cancellationToken">Optional cancellation token.</param>
        /// <returns>A <see cref="CommandResult"/> indicating the result of the stop operation.</returns>
        public async Task<CommandResult> ExecuteAsync(StopServiceOptions opts, CancellationToken cancellationToken = default)
        {
            var action = string.Format(Strings.Msg_StopServiceAction, opts.ServiceName);
            var suggestion = Strings.Msg_StopServiceSuggestion;

            return await ExecuteServiceOperationAsync(
                commandName: "stop",
                action: action,
                suggestion: suggestion,
                serviceName: opts.ServiceName,
                serviceManager: _serviceManager,
                operation: (token) => _serviceManager.StopServicePreservingStateAsync(opts.ServiceName, cancellationToken: token),
                successMessageFormatter: (name) => string.Format(Strings.Msg_StopSuccess, name),
                cancellationToken: cancellationToken);
        }
    }
}

using Servy.Services;
using System.Threading.Tasks;

namespace Servy.Design
{
    /// <summary>
    /// No-op implementation of <see cref="IPasswordPromptService"/> for XAML design-time support.
    /// </summary>
    public class DesignTimePasswordPromptService : IPasswordPromptService
    {
        /// <summary>
        /// Shows nothing and reports the prompt as canceled.
        /// </summary>
        /// <param name="userAccount">The account the service logs on as (ignored).</param>
        /// <returns>A completed task whose result is <c>null</c>.</returns>
        public Task<string> PromptForPasswordAsync(string userAccount) => Task.FromResult<string>(null);
    }
}

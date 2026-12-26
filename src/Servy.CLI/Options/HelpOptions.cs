using CommandLine;

namespace Servy.CLI.Options
{
    /// <summary>
    /// Names the 'help' verb for <see cref="Helpers.Helper.GetVerbs"/> and the no-argument default in
    /// <c>Program.RunAsync</c>. It is not registered with the parser: <c>help</c> is CommandLineParser's
    /// built-in verb, which prints its own description in the verb list.
    /// </summary>
    [Verb("help")]
    public class HelpOptions : GlobalOptionsBase
    {
    }
}

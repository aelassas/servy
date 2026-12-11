using Servy.CLI.Runtime;
using System;
using System.IO;
using System.Text;

namespace Servy.CLI.Helpers
{
    /// <summary>
    /// Makes servy-cli write standard output and standard error as UTF-8 (no BOM) when they are redirected, so
    /// non-ASCII text reaches a caller that reads the streams (the PowerShell module, a pipe or a file) intact (#8415).
    /// </summary>
    /// <remarks>
    /// A redirected console writer otherwise encodes with the console's OEM code page, which turns European
    /// diacritics into <c>?</c> or U+FFFD, best-fits <c>&#169;</c> to <c>c</c> and loses Chinese, Japanese and Korean
    /// text before the caller reads it. <see cref="Console.OutputEncoding"/> is not changed, so the code page of the
    /// user's console stays as it is, and a stream that is not redirected keeps its interactive console writer.
    /// </remarks>
    internal static class RedirectedOutputEncoding
    {
        /// <summary>
        /// The encoding of the redirected writers: UTF-8 without a byte order mark, so the output does not start with
        /// <c>EF BB BF</c>.
        /// </summary>
        internal static readonly Encoding Utf8WithoutBom = new UTF8Encoding(false);

        /// <summary>
        /// Replaces <see cref="Console.Out"/> when standard output is redirected, and <see cref="Console.Error"/> when
        /// standard error is redirected, with a UTF-8 writer over the matching standard stream. A stream that is not
        /// redirected keeps its writer, and its stream is not opened.
        /// </summary>
        /// <param name="console">Reports whether standard output and standard error are redirected.</param>
        /// <param name="openStandardOutput">Opens the standard output stream; production passes <see cref="Console.OpenStandardOutput()"/>.</param>
        /// <param name="openStandardError">Opens the standard error stream; production passes <see cref="Console.OpenStandardError()"/>.</param>
        internal static void UseUtf8WhenRedirected(IConsoleEnvironment console, Func<Stream> openStandardOutput, Func<Stream> openStandardError)
        {
            if (console.IsOutputRedirected)
            {
                Console.SetOut(CreateUtf8Writer(openStandardOutput()));
            }

            if (console.IsErrorRedirected)
            {
                Console.SetError(CreateUtf8Writer(openStandardError()));
            }
        }

        /// <summary>
        /// Creates a writer that encodes as UTF-8 without a byte order mark and flushes after every write, so output
        /// interleaves with the other stream in the order it was written and nothing is lost when the process exits.
        /// </summary>
        /// <param name="stream">The standard stream to write to.</param>
        /// <returns>A <see cref="StreamWriter"/> over <paramref name="stream"/> with <see cref="StreamWriter.AutoFlush"/> set.</returns>
        internal static StreamWriter CreateUtf8Writer(Stream stream)
            => new StreamWriter(stream, Utf8WithoutBom) { AutoFlush = true };
    }
}

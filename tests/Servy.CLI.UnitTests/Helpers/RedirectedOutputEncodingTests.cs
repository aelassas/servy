using Servy.CLI.Helpers;
using Servy.CLI.Runtime;
using System;
using System.IO;
using System.Text;
using Xunit;

namespace Servy.CLI.UnitTests.Helpers
{
    [Collection(ConsoleTestCollection.Name)]
    public class RedirectedOutputEncodingTests
    {
        /// <summary>
        /// European diacritics, the copyright sign, and Chinese, Japanese and Korean text: what the OEM code page
        /// corrupted before #8415.
        /// </summary>
        private const string NonAsciiText = "Service\u00E4\u00C4 \u00A9 \u4E2D\u6587 \u65E5\u672C\u8A9E \uD55C\uAD6D\uC5B4";

        /// <summary>
        /// A settable <see cref="IConsoleEnvironment"/> for the redirection checks of
        /// <see cref="RedirectedOutputEncoding.UseUtf8WhenRedirected"/>.
        /// </summary>
        private sealed class FakeConsoleEnvironment : IConsoleEnvironment
        {
            /// <summary>Gets a value indicating whether the process can interact with a desktop; always <see langword="true"/>.</summary>
            public bool UserInteractive => true;

            /// <summary>Gets or sets a value indicating whether standard output is redirected.</summary>
            public bool IsOutputRedirected { get; set; }

            /// <summary>Gets or sets a value indicating whether standard error is redirected.</summary>
            public bool IsErrorRedirected { get; set; }

            /// <summary>Not read by the code under test.</summary>
            /// <returns>Never returns.</returns>
            /// <exception cref="NotSupportedException">Always.</exception>
            public IntPtr GetConsoleWindow() => throw new NotSupportedException();

            /// <summary>Not read by the code under test.</summary>
            /// <returns>Never returns.</returns>
            /// <exception cref="NotSupportedException">Always.</exception>
            public int GetWindowHeight() => throw new NotSupportedException();
        }

        [Fact]
        public void CreateUtf8Writer_NonAsciiText_WritesUtf8WithoutBomAndFlushesEachWrite()
        {
            // Arrange
            using (var stream = new MemoryStream())
            using (var writer = RedirectedOutputEncoding.CreateUtf8Writer(stream))
            {
                // Act
                writer.Write(NonAsciiText);

                // Assert
                Assert.Equal(new UTF8Encoding(false).GetBytes(NonAsciiText), stream.ToArray());
            }
        }

        [Fact]
        public void UseUtf8WhenRedirected_BothStreamsRedirected_ConsoleOutAndErrorWriteUtf8ToTheStandardStreams()
        {
            // Arrange
            var originalOut = Console.Out;
            var originalError = Console.Error;
            var console = new FakeConsoleEnvironment { IsOutputRedirected = true, IsErrorRedirected = true };
            var stdout = new MemoryStream();
            var stderr = new MemoryStream();

            try
            {
                // Act
                RedirectedOutputEncoding.UseUtf8WhenRedirected(console, () => stdout, () => stderr);
                Console.Out.Write(NonAsciiText);
                Console.Error.Write(NonAsciiText);

                // Assert
                var expected = new UTF8Encoding(false).GetBytes(NonAsciiText);
                Assert.Equal(expected, stdout.ToArray());
                Assert.Equal(expected, stderr.ToArray());
            }
            finally
            {
                Console.SetOut(originalOut);
                Console.SetError(originalError);
            }
        }

        [Fact]
        public void UseUtf8WhenRedirected_NeitherStreamRedirected_KeepsTheConsoleWritersAndOpensNoStream()
        {
            // Arrange
            var originalOut = Console.Out;
            var originalError = Console.Error;
            var console = new FakeConsoleEnvironment { IsOutputRedirected = false, IsErrorRedirected = false };
            var streamsOpened = 0;

            try
            {
                // Act
                RedirectedOutputEncoding.UseUtf8WhenRedirected(
                    console,
                    () => { streamsOpened++; return new MemoryStream(); },
                    () => { streamsOpened++; return new MemoryStream(); });

                // Assert
                Assert.Same(originalOut, Console.Out);
                Assert.Same(originalError, Console.Error);
                Assert.Equal(0, streamsOpened);
            }
            finally
            {
                Console.SetOut(originalOut);
                Console.SetError(originalError);
            }
        }

        [Theory]
        [InlineData(true, false)]
        [InlineData(false, true)]
        public void UseUtf8WhenRedirected_OneStreamRedirected_ReplacesOnlyThatStreamsWriter(bool outputRedirected, bool errorRedirected)
        {
            // Arrange
            var originalOut = Console.Out;
            var originalError = Console.Error;
            var console = new FakeConsoleEnvironment { IsOutputRedirected = outputRedirected, IsErrorRedirected = errorRedirected };
            var stdout = new MemoryStream();
            var stderr = new MemoryStream();

            try
            {
                // Act
                RedirectedOutputEncoding.UseUtf8WhenRedirected(console, () => stdout, () => stderr);
                var outReplaced = !ReferenceEquals(originalOut, Console.Out);
                var errorReplaced = !ReferenceEquals(originalError, Console.Error);

                // Assert
                Assert.Equal(outputRedirected, outReplaced);
                Assert.Equal(errorRedirected, errorReplaced);
            }
            finally
            {
                Console.SetOut(originalOut);
                Console.SetError(originalError);
            }
        }
    }
}

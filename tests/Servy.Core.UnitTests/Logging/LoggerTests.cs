using Servy.Core.Config;
using Servy.Core.Enums;
using Servy.Core.IO;
using Servy.Core.Logging;
using Servy.Core.Native;
using Servy.Testing;
using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text.RegularExpressions;
using System.Threading;
using Xunit;

namespace Servy.Core.UnitTests.Logging
{
    [CollectionDefinition(Name, DisableParallelization = true)]
    public class LoggerCollection
    {
        /// <summary>Collection name; reference this instead of repeating the string literal.</summary>
        public const string Name = "LoggerSequential";

        // Enforces strict sequential isolation across the execution suite
    }

    /// <summary>
    /// Comprehensive unit tests for the Logger class, executed sequentially
    /// due to the static nature of the target class to avoid file lock contention.
    /// </summary>
    [Collection(LoggerCollection.Name)] // Ensures tests don't run in parallel and fight over the static _writer
    public class LoggerTests : IDisposable
    {
        private readonly string _testFileName;
        private readonly string _fullLogPath;
        private readonly string _initFallbackPath;
        private readonly string _writeFallbackPath;

        public LoggerTests()
        {
            // Arrange
            // Reset the static state to ensure pure test isolation
            Logger.Shutdown();
            ResetFallbackCounters();

            _testFileName = $"TestLog_{Guid.NewGuid():N}.log";
            _fullLogPath = Path.Combine(AppConfig.LogsFolderPath, _testFileName);
            _initFallbackPath = Path.Combine(AppConfig.LogsFolderPath, "LoggerInitializationErrors.log");
            _writeFallbackPath = Path.Combine(AppConfig.LogsFolderPath, "LoggerWriteErrors.log");

            CleanupFiles();
        }

        public void Dispose()
        {
            // Arrange & Act
            Logger.Shutdown();
            CleanupFiles();
        }

        private void CleanupFiles()
        {
            try { if (File.Exists(_fullLogPath)) File.Delete(_fullLogPath); } catch { }
            try { if (File.Exists(_initFallbackPath)) File.Delete(_initFallbackPath); } catch { }
            try { if (File.Exists(_writeFallbackPath)) File.Delete(_writeFallbackPath); } catch { }
        }

        private void ResetFallbackCounters()
        {
            TestReflection.SetFieldStatic(typeof(Logger), "_initFallbackWriteCount", 0);
            TestReflection.SetFieldStatic(typeof(Logger), "_logFallbackWriteCount", 0);
        }

        /// <summary>
        /// Isolates the formatted exception block that follows <paramref name="logMessage"/>
        /// in the log file, failing with a clear message if the entry is absent.
        /// </summary>
        private static string IsolateExceptionSegment(string content, string logMessage)
        {
            int index = content.IndexOf(logMessage, StringComparison.Ordinal);

            Assert.True(index >= 0, $"Log entry '{logMessage}' was not found in the log file.");

            return content.Substring(index).TrimEnd();
        }

        /// <summary>
        /// Counts only the structural closing brackets that terminate the segment,
        /// ignoring any ']' embedded in exception messages or stack traces.
        /// </summary>
        private static int CountStructuralClosingBrackets(string exceptionSegment)
        {
            var matches = Regex.Matches(exceptionSegment, @"\]+$");

            return matches.Count > 0 ? matches[0].Value.Length : 0;
        }

        #region Initialization & Core Logic Tests

        [Fact]
        public void Initialize_WithValidFileName_CreatesLogFile()
        {
            // Arrange & Act
            Logger.Initialize(_testFileName);
            Logger.Info("Initialization test");
            Logger.Shutdown();

            // Assert
            Assert.True(File.Exists(_fullLogPath));
            string content = File.ReadAllText(_fullLogPath);
            Assert.Contains("Initialization test", content);
        }

        [Fact]
        public void Initialize_WithNullFileName_GracefullySkipsInitialization()
        {
            // Arrange
            // Ensure the static logger infrastructure is flushed and reset before testing bounds
            Logger.Shutdown();

            // Capture a directory listing snapshot to verify no file system leaks occur
            var logDirectory = new DirectoryInfo(AppConfig.LogsFolderPath);
            int initialLogFileCount = logDirectory.Exists ? logDirectory.GetFiles("*.log").Length : 0;

            // Act
            Logger.Initialize((string)null);
            Logger.Info("Should drop silently and never instantiate a stream handle.");

            // Assert
            // 1. Structural State Check: verify '_writer' is null
            var internalWriter = TestReflection.GetFieldStatic<RotatingStreamWriter>(typeof(Logger), "_writer");
            Assert.Null(internalWriter);

            // 2. Error Fallback Isolation Check: Ensure null is treated as a purposeful skip, not an initialization error
            Assert.False(File.Exists(_initFallbackPath), "A fallback error log was written for a graceful skip condition.");

            // 3. File System Leak Check: Guarantee no alternative default or hardcoded log file materialized on disk
            logDirectory.Refresh(); // Exists is cached since the snapshot above
            int currentLogFileCount = logDirectory.Exists ? logDirectory.GetFiles("*.log").Length : 0;
            Assert.Equal(initialLogFileCount, currentLogFileCount);
        }

        [Fact]
        public void Initialize_WithNullFileName_OnALiveLogger_ShutsTheWriterDown()
        {
            // Arrange
            Logger.Initialize(_testFileName);
            Logger.Info("Before the reset");

            // Act
            Logger.Initialize((string)null);
            Logger.Info("After the reset");

            // Assert
            Assert.Null(TestReflection.GetFieldStatic<RotatingStreamWriter>(typeof(Logger), "_writer"));
            string content = File.ReadAllText(_fullLogPath);
            Assert.Contains("Before the reset", content);
            Assert.DoesNotContain("After the reset", content);
        }

        [Fact]
        public void Initialize_WithEmptyFileName_OnALiveLogger_ShutsTheWriterDown()
        {
            // Arrange
            Logger.Initialize(_testFileName);
            Logger.Info("Before the reset");

            // Act
            Logger.Initialize(string.Empty);
            Logger.Info("After the reset");

            // Assert
            Assert.Null(TestReflection.GetFieldStatic<RotatingStreamWriter>(typeof(Logger), "_writer"));
            Assert.DoesNotContain("After the reset", File.ReadAllText(_fullLogPath));
        }

        [Fact]
        public void Initialize_WhenFileNameIsInvalid_FailsSilentlyAndWritesToFallback()
        {
            // Arrange
            // A NUL character passes Path.Combine, which does not validate characters, and is
            // then rejected with an ArgumentException by the managed path check in the writer's
            // constructor (the Path.GetFullPath(path) its reparse-point check runs first), before
            // any Win32 CreateFile call is made.
            string illegalFileName = "Invalid\0Char.log";

            // Act
            Logger.Initialize(illegalFileName);

            // Assert
            Assert.True(File.Exists(_initFallbackPath), "Initialization fallback log should have been created.");
            string fallbackContent = File.ReadAllText(_initFallbackPath);
            Assert.Contains($"Failed to initialize logger with file '{illegalFileName}'. Exception: System.ArgumentException: ", fallbackContent);
        }

        [Theory]
        [InlineData(AppConfig.LoggerMaxFallbackWrites - 1, true)]  // the last write the budget allows
        [InlineData(AppConfig.LoggerMaxFallbackWrites, false)]     // budget spent
        public void Initialize_FailureFallback_StopsWritingOnceTheBudgetIsSpent(int writesAlreadyMade, bool expectWritten)
        {
            // Arrange
            TestReflection.SetFieldStatic(typeof(Logger), "_initFallbackWriteCount", writesAlreadyMade);

            // Act
            Logger.Initialize("Invalid\0Char.log");

            // Assert
            Assert.Equal(expectWritten, File.Exists(_initFallbackPath));
        }

        [Fact]
        public void Initialize_WhenItFailsOnALiveLogger_KeepsTheCurrentWriter()
        {
            // Arrange
            Logger.Initialize(_testFileName);
            Logger.Info("Before the failed initialization");

            // Act
            Logger.Initialize("Invalid\0Char.log");
            Logger.Info("After the failed initialization");
            Logger.Shutdown();

            // Assert
            Assert.True(File.Exists(_initFallbackPath), "The initialization should have failed.");
            string content = File.ReadAllText(_fullLogPath);
            Assert.Contains("Before the failed initialization", content);
            Assert.Contains("After the failed initialization", content);
        }

        [Fact]
        public void Reinitialization_DisposesThePreviousWriter()
        {
            // Arrange
            Logger.Initialize(_testFileName);
            var previous = TestReflection.GetFieldStatic<RotatingStreamWriter>(typeof(Logger), "_writer");
            Assert.NotNull(previous);

            // Act
            Logger.Initialize(_testFileName);

            // Assert
            Assert.NotSame(previous, TestReflection.GetFieldStatic<RotatingStreamWriter>(typeof(Logger), "_writer"));
            Assert.True(TestReflection.GetField<bool>(previous, "_disposed"));
        }

        [Fact]
        public void Log_WhenWriteFails_WritesToFallbackLog()
        {
            // Arrange: 1. Initialize and write an initial baseline line to force file creation on disk
            Logger.Initialize(_testFileName);
            Logger.Info("Establishing file context on disk");
            Logger.Shutdown(); // Flush and release the handle so the test can lock it

            // Assert
            Assert.True(File.Exists(_fullLogPath), "Baseline log file should exist before locking.");

            // Arrange: 2. Re-initialize the logger, then lock the file entirely from outside system operations
            Logger.Initialize(_testFileName);

            using (var lockStream = new FileStream(_fullLogPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            {
                // Act: Attempt a write while the file stream is locked by another process context
                Logger.Info("This write should trigger an internal IOException due to the lock.");
            }

            // Assert: Verify that the runtime failure routed cleanly to the write fallback log file
            Assert.True(File.Exists(_writeFallbackPath), "Write fallback log should have been created.");
            string fallbackContent = File.ReadAllText(_writeFallbackPath);
            Assert.Matches(@"Failed to write log entry: \S", fallbackContent);
        }

        [Theory]
        [InlineData(AppConfig.LoggerMaxFallbackWrites - 1, true)]  // the last write the budget allows
        [InlineData(AppConfig.LoggerMaxFallbackWrites, false)]     // budget spent
        public void Log_ReentrantFallback_StopsWritingOnceTheBudgetIsSpent(int writesAlreadyMade, bool expectWritten)
        {
            // Arrange
            Logger.Initialize(_testFileName); // resets both counters, so the sentinel is set afterwards
            TestReflection.SetFieldStatic(typeof(Logger), "_logFallbackWriteCount", writesAlreadyMade);

            try
            {
                TestReflection.SetFieldStatic(typeof(Logger), "_isLogging", true);

                // Act
                Logger.Warn("Fallback budget probe");
            }
            finally
            {
                TestReflection.SetFieldStatic(typeof(Logger), "_isLogging", false);
            }

            // Assert
            Assert.Equal(expectWritten, File.Exists(_writeFallbackPath));
        }

        [Theory]
        [InlineData(AppConfig.LoggerMaxFallbackWrites - 1, true)]  // the last write the budget allows
        [InlineData(AppConfig.LoggerMaxFallbackWrites, false)]     // budget spent
        public void Log_WriteFailureFallback_StopsWritingOnceTheBudgetIsSpent(int writesAlreadyMade, bool expectWritten)
        {
            // Arrange
            Logger.Initialize(_testFileName);
            Logger.Info("Establishing file context on disk");
            Logger.Shutdown(); // Flush and release the handle so the test can lock it
            Logger.Initialize(_testFileName); // resets both counters, so the sentinel is set afterwards
            TestReflection.SetFieldStatic(typeof(Logger), "_logFallbackWriteCount", writesAlreadyMade);

            // Act
            using (var lockStream = new FileStream(_fullLogPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            {
                Logger.Info("This write should fail on the lock.");
            }

            // Assert
            Assert.Equal(expectWritten, File.Exists(_writeFallbackPath));
        }

        [Fact]
        public void FallbackLogs_WithACustomLogDirectory_AreWrittenInThatDirectory()
        {
            // Arrange
            var customDirectory = Path.Combine(Path.GetTempPath(), "ServyTestLogs", Guid.NewGuid().ToString("N"));
            var customLogPath = Path.Combine(customDirectory, _testFileName);
            var customInitFallback = Path.Combine(customDirectory, "LoggerInitializationErrors.log");
            var customWriteFallback = Path.Combine(customDirectory, "LoggerWriteErrors.log");
            try
            {
                Logger.Initialize(_testFileName, logDirectory: customDirectory);
                Logger.Info("Establishing file context on disk");
                Logger.Shutdown(); // Flush and release the handle so the test can lock the file
                Logger.Initialize(_testFileName); // no directory on purpose: the custom one is remembered

                // Act
                using (new FileStream(customLogPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
                {
                    Logger.Info("This write should fail on the lock.");
                }

                try
                {
                    TestReflection.SetFieldStatic(typeof(Logger), "_isLogging", true);
                    Logger.Warn("Reentrant probe");
                }
                finally
                {
                    TestReflection.SetFieldStatic(typeof(Logger), "_isLogging", false);
                }

                Logger.Initialize("Invalid\0Char.log");

                // Assert
                string writeFallback = File.Exists(customWriteFallback) ? File.ReadAllText(customWriteFallback) : string.Empty;
                Assert.Contains("Failed to write log entry: ", writeFallback);
                Assert.Contains("RE-ENTRANT LOGGER AVOIDED: Reentrant probe", writeFallback);
                Assert.True(File.Exists(customInitFallback), "The initialization fallback log should be in the custom directory.");
                Assert.False(File.Exists(_writeFallbackPath), "No write fallback log should be in the default directory.");
                Assert.False(File.Exists(_initFallbackPath), "No initialization fallback log should be in the default directory.");
            }
            finally
            {
                // The directory is sticky, so a failure must not leave it set for the next test
                Logger.Shutdown();
                Logger.Initialize(null, logDirectory: AppConfig.LogsFolderPath);
                try { Directory.Delete(customDirectory, recursive: true); } catch { }
            }
        }

        #endregion

        #region Log Level Tests

        [Fact]
        public void Log_RespectsConfiguredLogLevelThreshold()
        {
            // Arrange
            Logger.Initialize(_testFileName, LogLevel.Warn);

            // Act
            Logger.Debug("Hidden debug");
            Logger.Info("Hidden info");
            Logger.Warn("Visible warn");
            Logger.Error("Visible error");
            Logger.Shutdown();

            // Assert
            string content = File.ReadAllText(_fullLogPath);
            Assert.DoesNotContain("Hidden debug", content);
            Assert.DoesNotContain("Hidden info", content);
            Assert.Contains("Visible warn", content);
            Assert.Contains("Visible error", content);
        }

        [Fact]
        public void SetLogLevel_UpdatesThresholdAtRuntime()
        {
            // Arrange
            Logger.Initialize(_testFileName, LogLevel.Error);

            // Act
            Logger.Info("Hidden info 1");
            Logger.SetLogLevel(LogLevel.Info);
            Logger.Info("Visible info 2");
            Logger.Shutdown();

            // Assert
            string content = File.ReadAllText(_fullLogPath);
            Assert.DoesNotContain("Hidden info 1", content);
            Assert.Contains("Visible info 2", content);
        }

        #endregion

        #region Sanitization & Scannability Tests

        [Theory]
        [InlineData("Line1\nLine2", "Line1 ; Line2")]
        [InlineData("Line1\r\nLine2", "Line1 ; Line2")]
        [InlineData("Line1\rLine2", "Line1 ; Line2")]     // Lone carriage return
        [InlineData("Line1\u2028Line2", "Line1 ; Line2")] // Unicode Line Separator
        [InlineData("Line1\u2029Line2", "Line1 ; Line2")] // Unicode Paragraph Separator
        [InlineData("Line1\u0085Line2", "Line1 ; Line2")] // Next Line (NEL)
        [InlineData("Line1\vLine2", "Line1 Line2")]       // Vertical Tab
        [InlineData("Line1\fLine2", "Line1 Line2")]       // Form Feed
        public void Log_SanitizesMessage_MaintainsSingleLineContract(string rawMessage, string expectedFragment)
        {
            // Arrange
            Logger.Initialize(_testFileName);

            // Act
            Logger.Info(rawMessage);
            Logger.Shutdown();

            // Assert
            // Read the raw text: File.ReadAllLines strips every terminator it splits on, so a
            // CR or LF assertion made against one of its elements is true by construction.
            string content = File.ReadAllText(_fullLogPath);

            // The constructor gives every test a fresh, uniquely named log file, so this entry is the
            // file's only content - which is what lets the whole file be treated as one entry below.
            Assert.Contains(expectedFragment, content);

            // The entry must occupy exactly one physical line: the only newline in the file
            // is the terminator the writer appends.
            string entry = content.TrimEnd('\r', '\n');
            Assert.DoesNotContain("\n", entry);
            Assert.DoesNotContain("\r", entry);

            // The vertical separators ReadLine does not split on, and which the sanitizer
            // is specifically there to collapse.
            foreach (char forbidden in new[] { '\u2028', '\u2029', '\u0085', '\v', '\f' })
            {
                Assert.DoesNotContain(forbidden.ToString(), entry);
            }
        }

        [Fact]
        public void Log_MessageWithSurroundingWhitespace_IsTrimmed()
        {
            // Arrange
            Logger.Initialize(_testFileName);

            // Act
            Logger.Info("  \tindented message  ");
            Logger.Shutdown();

            // Assert
            Assert.EndsWith("[INFO] | indented message" + Environment.NewLine, File.ReadAllText(_fullLogPath));
        }

        #endregion

        #region Report Tests

        [Theory]
        [InlineData("- alpha: 1\n- beta: 2")]
        [InlineData("- alpha: 1\r\n- beta: 2")]
        public void Report_WritesTitleAndEveryBodyLineAsItsOwnEntry(string body)
        {
            // Arrange
            Logger.Initialize(_testFileName);

            // Act
            Logger.Report(LogLevel.Info, "[Startup Parameters]", body);
            Logger.Shutdown();

            // Assert
            string content = File.ReadAllText(_fullLogPath);
            string[] entries = ReadEntries(content);

            Assert.Equal(3, entries.Length);
            Assert.EndsWith("| [Startup Parameters]", entries[0]);
            Assert.EndsWith("| - alpha: 1", entries[1]);
            Assert.EndsWith("| - beta: 2", entries[2]);

            // The flattened rendering the single-line contract used to produce is what this replaces.
            Assert.DoesNotContain("- alpha: 1 ; - beta: 2", content);
        }

        [Fact]
        public void Report_PreservesBlankLinesAsTheirOwnEntries()
        {
            // Arrange
            Logger.Initialize(_testFileName);

            // Act
            Logger.Report(LogLevel.Info, "[Report]", "first section\n\nsecond section");
            Logger.Shutdown();

            // Assert
            // The blank line between the two sections is a line of the composed layout, so it
            // survives as an entry of its own rather than as a doubled " ; ; " separator.
            string[] entries = ReadEntries(File.ReadAllText(_fullLogPath));
            Assert.Equal(4, entries.Length);
            Assert.EndsWith("| first section", entries[1]);
            Assert.EndsWith("|", entries[2].TrimEnd());
            Assert.EndsWith("| second section", entries[3]);
        }

        [Fact]
        public void Report_BelowConfiguredLogLevel_WritesNothing()
        {
            // Arrange
            Logger.Initialize(_testFileName, LogLevel.Warn);

            // Act
            Logger.Report(LogLevel.Info, "[Hidden Report]", "hidden body line");
            Logger.Shutdown();

            // Assert
            string content = File.Exists(_fullLogPath) ? File.ReadAllText(_fullLogPath) : string.Empty;
            Assert.DoesNotContain("[Hidden Report]", content);
            Assert.DoesNotContain("hidden body line", content);
        }

        [Fact]
        public void Report_EmptyTitleAndBody_WritesNothing()
        {
            // Arrange
            Logger.Initialize(_testFileName);

            // Act
            Logger.Report(LogLevel.Info, string.Empty, string.Empty);
            Logger.Shutdown();

            // Assert
            string content = File.Exists(_fullLogPath) ? File.ReadAllText(_fullLogPath) : string.Empty;
            Assert.Empty(ReadEntries(content));
        }

        [Fact]
        public void Report_TitleWithEmptyBody_WritesOnlyTheTitleEntry()
        {
            // Arrange
            Logger.Initialize(_testFileName);

            // Act
            Logger.Report(LogLevel.Info, "[Only Title]", string.Empty);
            Logger.Shutdown();

            // Assert
            string[] entries = ReadEntries(File.ReadAllText(_fullLogPath));
            Assert.Single(entries);
            Assert.EndsWith("| [Only Title]", entries[0]);
        }

        [Fact]
        public void Report_EmptyTitleWithBody_WritesOnlyTheBodyLines()
        {
            // Arrange
            Logger.Initialize(_testFileName);

            // Act
            Logger.Report(LogLevel.Info, string.Empty, "alpha\nbeta");
            Logger.Shutdown();

            // Assert
            string[] entries = ReadEntries(File.ReadAllText(_fullLogPath));
            Assert.Equal(2, entries.Length);
            Assert.EndsWith("| alpha", entries[0]);
            Assert.EndsWith("| beta", entries[1]);
        }

        [Fact]
        public void Report_LevelNone_WritesNothingAndDoesNotThrow()
        {
            // Arrange
            Logger.Initialize(_testFileName, LogLevel.Debug);

            // Act
            var ex = Record.Exception(() => Logger.Report(LogLevel.None, "[None Report]", "none body line"));
            Logger.Shutdown();

            // Assert
            Assert.Null(ex);
            string content = File.Exists(_fullLogPath) ? File.ReadAllText(_fullLogPath) : string.Empty;
            Assert.Empty(ReadEntries(content));
        }

        /// <summary>
        /// Splits the captured log text into entries without depending on the host's line
        /// terminator, so the assertions read the same on the Windows runner and here.
        /// </summary>
        private static string[] ReadEntries(string content)
        {
            return content
                .Split('\n')
                .Select(line => line.TrimEnd('\r'))
                .Where(line => line.Length > 0)
                .ToArray();
        }

        #endregion

        #region Exception Formatting Tests

        [Fact]
        public void FormatException_UnrollsInnerExceptionsAndSanitizesStackTrace()
        {
            // Arrange
            Exception ex;
            try
            {
                try
                {
                    throw new InvalidOperationException("Inner fail");
                }
                catch (Exception inner)
                {
                    throw new ApplicationException("Outer fail\nMultiline", inner);
                }
            }
            catch (Exception caught)
            {
                ex = caught; // This successfully captures the ApplicationException
            }

            Logger.Initialize(_testFileName);

            // Act
            Logger.Error("Exception test", ex);
            Logger.Shutdown();

            // Assert
            string content = File.ReadAllText(_fullLogPath);

            // 1. Verify exception unrolling and string replacement patterns work
            Assert.Contains("Outer fail ; Multiline", content);
            Assert.Contains(" [Inner -> InvalidOperationException: Inner fail", content);

            // 2. Isolate the exact formatted exception segment text block
            string exceptionSegment = IsolateExceptionSegment(content, "Exception test");

            // Verify bracket matching directly on the isolated exception block.
            // Since there is one level of inner exceptions nested here, the segment must end
            // with a single closed bracket matching the "[Inner -> " opening block.
            Assert.EndsWith("]", exceptionSegment);

            // 3. Confirm that the isolated exception text contains zero raw line breaks
            Assert.DoesNotContain("\r", exceptionSegment);
            Assert.DoesNotContain("\n", exceptionSegment);
        }

        [Fact]
        public void FormatException_WritesTheEnglishLogMessage_InsteadOfTheDisplayLanguageMessage()
        {
            // Arrange
            // A Servy.Core message shown in the display language carries its English text in Exception.Data
            var ex = new InvalidOperationException("Message in the display language");
            ex.Data[NativeMethodsHelpers.LogMessageDataKey] = "English message for the log";

            Logger.Initialize(_testFileName);

            // Act
            Logger.Error("Localized exception test", ex);
            Logger.Shutdown();

            // Assert
            string content = File.ReadAllText(_fullLogPath);
            Assert.Contains("Localized exception test | Exception: InvalidOperationException: English message for the log", content);
            Assert.DoesNotContain("Message in the display language", content);
        }

        [Theory]
        [InlineData("")]  // Cut position at even offset into the payload.
        [InlineData("x")] // Odd offset: this is the row whose cut lands between the two halves of a pair.
        public void FormatException_HardTruncatesMassiveExceptions_AvoidsSurrogatePairSplitting(string parityPrefix)
        {
            // Arrange
            // DYNAMIC CAP BOUNDING: Derive payload constraints directly from AppConfig to prevent
            // regression breaks if exception truncation configuration thresholds fluctuate.
            // U+1F60A is a supplementary-plane code point, so UTF-16 encodes it as the surrogate pair
            // U+D83D U+DE0A - the two code units the truncation guard must not separate. A BMP
            // character such as a heart plus a variation selector would contain no surrogate at all.
            // The payload is run at both parities because the cut is derived from a fixed character cap:
            // only one of the two offsets puts the cut inside a pair and exercises the guard.
            string surrogatePair = char.ConvertFromUtf32(0x1F60A);
            int charCount = (AppConfig.LoggerMaxFormattedExceptionLength / 2) + 1024;
            string hugeSurrogateString = parityPrefix + string.Concat(Enumerable.Repeat(surrogatePair, charCount));
            var ex = new Exception(hugeSurrogateString);

            Logger.Initialize(_testFileName);

            // Act
            Logger.Error("Massive Error", ex);
            Logger.Shutdown();

            // Assert
            string content = File.ReadAllText(_fullLogPath);

            const string truncationMarker = "... [truncated]";
            Assert.Contains(truncationMarker, content);

            // Isolate the exact boundary text immediately preceding the truncation marker
            int cutIndex = content.IndexOf(truncationMarker, StringComparison.Ordinal);
            string truncatedHead = content.Substring(0, cutIndex);

            // The log is written through a UTF8Encoding with the default replacement fallback, so an
            // orphaned high surrogate never survives the round trip to disk: it is encoded as EF BF BD
            // and reads back as U+FFFD. Asserting that the boundary is NOT a high surrogate therefore
            // cannot fail, whatever the truncation does. Assert the positive shape instead - the cut must
            // land after a complete pair, so the last character before the marker is the LOW surrogate of
            // one - and assert that no replacement character reached the file at all.
            Assert.DoesNotContain("\uFFFD", truncatedHead, StringComparison.Ordinal);

            char boundaryChar = truncatedHead[truncatedHead.Length - 1];

            Assert.True(char.IsLowSurrogate(boundaryChar),
                "Regression: Truncation logic split a UTF-16 surrogate pair, so the character before the marker is not the end of a pair.");

            // Pin the guard across the whole truncated segment rather than sampling it at one position.
            for (int i = 0; i < truncatedHead.Length; i++)
            {
                if (!char.IsHighSurrogate(truncatedHead[i])) continue;

                Assert.True(i + 1 < truncatedHead.Length && char.IsLowSurrogate(truncatedHead[i + 1]),
                    $"Unpaired high surrogate at index {i} of the truncated segment.");
            }
        }

        [Fact]
        public void FormatException_TruncatesInsideNestedInnerException_ClosesEveryOpenContextWithinTheCap()
        {
            // Arrange
            // Two open "[Inner -> " contexts are outstanding when the cap is hit: Middle (depth 1)
            // and the huge leaf (depth 2). The only other truncation test puts its payload on a flat
            // exception, so the cut always lands at depth 0 where there is nothing to close.
            int cap = AppConfig.LoggerMaxFormattedExceptionLength;
            var leaf = new Exception(new string('x', cap + 1024));
            var ex = new Exception("Root", new Exception("Middle", leaf));

            Logger.Initialize(_testFileName);

            // Act
            Logger.Error("Nested truncation", ex);
            Logger.Shutdown();

            // Assert
            string segment = IsolateExceptionSegment(File.ReadAllText(_fullLogPath), "Nested truncation");
            const string exceptionPrefix = "Nested truncation | Exception: ";
            Assert.StartsWith(exceptionPrefix, segment);
            string formatted = segment.Substring(exceptionPrefix.Length);

            // Both open contexts are closed after the marker, so the segment stays scannable.
            Assert.Equal(2, Regex.Matches(formatted, Regex.Escape("[Inner -> ")).Count);
            Assert.EndsWith("... [truncated]]]", formatted);

            // The closing brackets are reserved inside the cap, not appended past it.
            Assert.Equal(cap, formatted.Length);
        }

        [Theory]
        [InlineData(0, false)] // exactly the cap
        [InlineData(1, true)]  // one character over
        public void FormatException_TruncatesOnlyAboveTheCap(int charactersOverTheCap, bool expectTruncated)
        {
            // Arrange
            // The exception is never thrown, so it has no stack trace: the formatted text is the type name, ": " and the message
            const string typePrefix = "Exception: ";
            var ex = new Exception(new string('x', AppConfig.LoggerMaxFormattedExceptionLength - typePrefix.Length + charactersOverTheCap));
            Logger.Initialize(_testFileName);

            // Act
            Logger.Error("Cap boundary", ex);
            Logger.Shutdown();

            // Assert
            string segment = IsolateExceptionSegment(File.ReadAllText(_fullLogPath), "Cap boundary");
            Assert.Equal(expectTruncated, segment.EndsWith("... [truncated]", StringComparison.Ordinal));
        }

        [Fact]
        public void FormatException_UnrollsAggregateExceptionSiblings_InCorrectChronologicalOrder()
        {
            // Arrange
            var exceptionA = new TimeoutException("Task A timed out");
            var exceptionB = new InvalidOperationException("Task B state invalid");

            // Wrap them inside a standard task framework composite exception
            var aggEx = new AggregateException("Batch process failed", exceptionA, exceptionB);

            Logger.Initialize(_testFileName);

            // Act
            Logger.Error("Aggregate processing fault", aggEx);
            Logger.Shutdown();

            // Assert
            string content = File.ReadAllText(_fullLogPath);

            // 1. Verify that the parent context is logged
            Assert.Contains("AggregateException: Batch process failed", content);

            // 2. Verify that BOTH sibling exceptions are logged via the stack walk rather than just the first one
            Assert.Contains("[Inner -> TimeoutException: Task A timed out]", content);
            Assert.Contains("[Inner -> InvalidOperationException: Task B state invalid]", content);

            // 3. Verify chronological order: Task A (left sibling) must be logged BEFORE Task B (right sibling)
            int indexA = content.IndexOf("Task A timed out", StringComparison.Ordinal);
            int indexB = content.IndexOf("Task B state invalid", StringComparison.Ordinal);

            Assert.True(indexA < indexB, "AggregateException siblings were not preserved in their chronological declaration order.");
        }

        [Fact]
        public void FormatException_SiblingAfterANestedChain_ClosesEveryLevelOfTheChainFirst()
        {
            // Arrange
            var first = new InvalidOperationException("Task A failed", new TimeoutException("Cause of A"));
            var second = new InvalidOperationException("Task B failed");
            Logger.Initialize(_testFileName);

            // Act
            Logger.Error("Nested sibling", new AggregateException("Batch failed", first, second));
            Logger.Shutdown();

            // Assert: Task B is a sibling of Task A, not a child of it
            Assert.Contains(
                "[Inner -> InvalidOperationException: Task A failed [Inner -> TimeoutException: Cause of A]] [Inner -> InvalidOperationException: Task B failed]",
                File.ReadAllText(_fullLogPath));
        }

        [Fact]
        public void FormatException_UnrollsReflectionTypeLoadException_HandlesNullAndNonNullLoaderExceptions()
        {
            // Arrange
            var validLoaderEx = new TypeLoadException("Could not load assembly Servy.Service");

            // ReflectionTypeLoadException maps errors array explicitly to its internal LoaderExceptions property.
            // We add an explicit null element inside to ensure our loop's safety check ignores it.
            var loaderExceptions = new Exception[] { null, validLoaderEx };
            var classes = new Type[] { typeof(string) };

            var typeLoadEx = new ReflectionTypeLoadException(classes, loaderExceptions, "Type scanning failed across boundary");

            Logger.Initialize(_testFileName);

            // Act
            Logger.Error("Reflection execution pass", typeLoadEx);
            Logger.Shutdown();

            // Assert
            string content = File.ReadAllText(_fullLogPath);

            // 1. Verify parent exception metadata is preserved
            Assert.Contains("ReflectionTypeLoadException: Type scanning failed across boundary", content);

            // 2. Verify that the non-null loader error is extracted, unrolled, and enclosed correctly
            // The inner exception segment now correctly closes the inner context boundary without stray characters
            Assert.Contains("[Inner -> TypeLoadException: Could not load assembly Servy.Service]", content);

            // 3. Structural validation - Verify bracket balancing on the isolated exception block.
            // Isolate the formatted exception text block after our log message
            string exceptionSegment = IsolateExceptionSegment(content, "Reflection execution pass");

            // Since there is exactly one level of nested loader exceptions, the segment must
            // end with a single closed bracket matching the "[Inner -> " opening context block.
            Assert.EndsWith("]", exceptionSegment);
        }

        [Fact]
        public void FormatException_ReflectionTypeLoadException_KeepsTheLoaderExceptionsInOrder()
        {
            // Arrange
            var ex = new ReflectionTypeLoadException(
                new Type[] { typeof(string) },
                new Exception[] { new TypeLoadException("First loader fault"), null, new TypeLoadException("Second loader fault") },
                "Type scanning failed");
            Logger.Initialize(_testFileName);

            // Act
            Logger.Error("Loader order", ex);
            Logger.Shutdown();

            // Assert
            Assert.Contains(
                "[Inner -> TypeLoadException: First loader fault] [Inner -> TypeLoadException: Second loader fault]",
                File.ReadAllText(_fullLogPath));
        }

        [Fact]
        public void FormatException_WithThreeInnerExceptions_BalancesBracketsPerfectly()
        {
            // Arrange
            Exception ex;
            try
            {
                try
                {
                    try
                    {
                        try
                        {
                            throw new TimeoutException("Third inner level fault");
                        }
                        catch (Exception level3)
                        {
                            throw new ArgumentException("Second inner level fault", level3);
                        }
                    }
                    catch (Exception level2)
                    {
                        throw new InvalidOperationException("First inner level fault", level2);
                    }
                }
                catch (Exception level1)
                {
                    throw new Exception("Root level context", level1);
                }
            }
            catch (Exception caught)
            {
                ex = caught;
            }

            Logger.Initialize(_testFileName);

            // Act
            Logger.Error("Nested chain execution pass", ex);
            Logger.Shutdown();

            // Assert
            string content = File.ReadAllText(_fullLogPath);

            // Verify all exception types and messages are preserved in the single-line string
            Assert.Contains("Exception: Root level context", content);
            Assert.Contains("[Inner -> InvalidOperationException: First inner level fault", content);
            Assert.Contains("[Inner -> ArgumentException: Second inner level fault", content);
            Assert.Contains("[Inner -> TimeoutException: Third inner level fault", content);

            // Isolate the exception text block to run structural calculations
            string exceptionSegment = IsolateExceptionSegment(content, "Nested chain execution pass");

            // Calculate bracket balance via structural closing brackets at the tail end
            var openTokensCount = Regex.Matches(exceptionSegment, Regex.Escape("[Inner -> ")).Count;
            var closeBracketsCount = CountStructuralClosingBrackets(exceptionSegment);

            // ASSERTIONS:
            // 1. There must be exactly 3 "[Inner -> " opened tokens.
            Assert.Equal(3, openTokensCount);

            // 2. The number of closing brackets must match the number of opened ones.
            Assert.Equal(openTokensCount, closeBracketsCount);

            // 3. The structural brackets close out the entire string block
            // after the final exception's stack trace context.
            Assert.EndsWith("]]]", exceptionSegment);
            Assert.Contains("Third inner level fault (at ", exceptionSegment);
        }

        [Fact]
        public void FormatException_RespectsMaxInnerExceptionDepthLimit_PreventsInfiniteLoopHangs()
        {
            // Arrange
            // Clear out any structural inheritance by starting from a clean base exception
            var currentEx = new Exception("Root Exception Context");

            // Build the chain downwards: the Root exception contains Inner1, which contains Inner2, etc.
            // We create exactly enough depth to overflow the threshold safely
            int targetOverflow = AppConfig.LoggerMaxInnerExceptionDepth + 5;
            for (int i = 1; i <= targetOverflow; i++)
            {
                currentEx = new Exception($"Depth level {i} wrapper", currentEx);
            }

            Logger.Initialize(_testFileName);

            // Act
            Logger.Error("Deeply nested exception test", currentEx);
            Logger.Shutdown();

            // Assert
            string content = File.ReadAllText(_fullLogPath);

            // 1. Verify the outermost exception wrapper is captured cleanly
            Assert.Contains($"Exception: Depth level {targetOverflow} wrapper", content);

            // 2. Verify that the deepest "Root" text was dropped because it exceeded the depth safety cutoff
            Assert.DoesNotContain("Root Exception Context", content);

            // 3. Verify that the depth truncation marker is emitted explicitly
            Assert.Contains("[Inner -> ... depth limit reached]", content);

            // 4. Isolate the exact formatted exception text segment to avoid picking up layout brackets
            string exceptionSegment = IsolateExceptionSegment(content, "Deeply nested exception test");

            // 5. Calculate depth by counting structural depth tracking brackets inside the exception block
            int innerBracketCount = exceptionSegment.Split(new[] { "[Inner -> " }, StringSplitOptions.None).Length - 1;
            // STRUCTURAL BRACKET COUNT: Target only the structural closing brackets that terminate the inner exception blocks at the tail end.
            int closingBracketCount = CountStructuralClosingBrackets(exceptionSegment);

            // Exactly the configured number of levels is unrolled: MaxDepth - 1 real inner contexts plus
            // the single depth-limit marker, which also opens an "[Inner -> " token. An upper bound alone
            // would also accept a cap that fires too early and silently drops levels the limit promises.
            Assert.Equal(AppConfig.LoggerMaxInnerExceptionDepth, innerBracketCount);

            // The deepest level kept is MaxDepth - 1 below the outermost wrapper, and the next one down is
            // the first dropped. "Depth level 5 wrapper" is not a substring of "Depth level 15 wrapper",
            // because the character after "level " differs, so the negative check cannot match a kept level.
            int deepestKept = targetOverflow - (AppConfig.LoggerMaxInnerExceptionDepth - 1);
            Assert.Contains($"Exception: Depth level {deepestKept} wrapper", exceptionSegment);
            Assert.DoesNotContain($"Depth level {deepestKept - 1} wrapper", exceptionSegment);

            // The closing brackets will be exactly innerBracketCount because the
            // structural depth 0 root exception correctly skips closing tags.
            Assert.Equal(innerBracketCount, closingBracketCount);
        }

        [Fact]
        public void FormatException_SiblingAfterAChainOverTheDepthLimit_IsStillWritten()
        {
            // Arrange
            var deep = new Exception("Deep end");
            for (int i = 0; i < AppConfig.LoggerMaxInnerExceptionDepth; i++)
            {
                deep = new Exception("Deep wrapper", deep);
            }

            var sibling = new InvalidOperationException("Sibling after the deep chain");
            Logger.Initialize(_testFileName);

            // Act
            Logger.Error("Deep sibling", new AggregateException("Batch failed", deep, sibling));
            Logger.Shutdown();

            // Assert
            string content = File.ReadAllText(_fullLogPath);
            Assert.Contains("[Inner -> ... depth limit reached]", content);
            Assert.EndsWith(" [Inner -> InvalidOperationException: Sibling after the deep chain]", IsolateExceptionSegment(content, "Deep sibling"));
        }

        #endregion

        #region Dynamic Configuration Setters Tests

        [Fact]
        public void Setters_WhenCalledWithNewValues_ReinitializesWriter()
        {
            // Arrange
            Logger.Initialize(_testFileName);
            Logger.Info("First writer");

            // Inject a non-zero sentinel into _initFallbackWriteCount.
            // On a successful reconfiguration run, InternalInitialize() will reset this back to 0.
            const string targetCounterFieldName = "_initFallbackWriteCount";
            TestReflection.SetFieldStatic(typeof(Logger), targetCounterFieldName, 99);

            // Act: Call setters with values different from defaults to force InternalInitialize execution branches
            Logger.SetLogRotationSize(20);
            Logger.SetMaxBackupLogFiles(5);
            Logger.SetDateRotationType(DateRotationType.Daily);

            Logger.Info("Second writer");
            Logger.Shutdown();

            // Assert
            // 1. Functional Integrity: Verify that the logs were appended successfully across configurations
            string content = File.ReadAllText(_fullLogPath);
            Assert.Contains("First writer", content);
            Assert.Contains("Second writer", content);

            // 2. Behavioral Verification: Prove that re-initialization actually executed by checking the sentinel reset
            int finalCounterValue = TestReflection.GetFieldStatic<int>(typeof(Logger), targetCounterFieldName);
            Assert.Equal(0, finalCounterValue);
        }

        /// <summary>
        /// Pins the "value changed and a writer is live, so recreate it" arm of EACH runtime setter
        /// on its own. <see cref="Setters_WhenCalledWithNewValues_ReinitializesWriter"/> calls three
        /// setters in a row against a single sentinel, so the first call already resets it and only
        /// <see cref="Logger.SetLogRotationSize"/> is actually pinned there.
        /// </summary>
        [Theory]
        [InlineData(nameof(Logger.SetLogRotationSize))]
        [InlineData(nameof(Logger.SetMaxBackupLogFiles))]
        [InlineData(nameof(Logger.SetDateRotationType))]
        [InlineData(nameof(Logger.SetUseLocalTimeForRotation))]
        public void Setter_WhenCalledAloneWithNewValue_ReinitializesWriter(string setter)
        {
            // Arrange
            Logger.Initialize(
                _testFileName,
                logRotationSizeMB: 10,
                maxBackupLogFiles: 10,
                dateRotationType: DateRotationType.None,
                useLocalTimeForRotation: false);
            Logger.Info("Live writer");

            // InternalInitialize resets this counter, so 0 afterwards means this one setter recreated the writer.
            TestReflection.SetFieldStatic(typeof(Logger), "_initFallbackWriteCount", 99);

            // Act
            switch (setter)
            {
                case nameof(Logger.SetLogRotationSize): Logger.SetLogRotationSize(20); break;
                case nameof(Logger.SetMaxBackupLogFiles): Logger.SetMaxBackupLogFiles(5); break;
                case nameof(Logger.SetDateRotationType): Logger.SetDateRotationType(DateRotationType.Daily); break;
                case nameof(Logger.SetUseLocalTimeForRotation): Logger.SetUseLocalTimeForRotation(true); break;
                default: throw new ArgumentOutOfRangeException(nameof(setter), setter, "No arrangement for this setter.");
            }

            // Assert
            Assert.Equal(0, TestReflection.GetFieldStatic<int>(typeof(Logger), "_initFallbackWriteCount"));
        }

        [Theory]
        [InlineData(nameof(Logger.SetLogRotationSize))]
        [InlineData(nameof(Logger.SetMaxBackupLogFiles))]
        [InlineData(nameof(Logger.SetDateRotationType))]
        [InlineData(nameof(Logger.SetUseLocalTimeForRotation))]
        public void Setter_AfterShutdown_DoesNotBringTheWriterBack(string setter)
        {
            // Arrange
            Logger.Initialize(
                _testFileName,
                logRotationSizeMB: 10,
                maxBackupLogFiles: 10,
                dateRotationType: DateRotationType.None,
                useLocalTimeForRotation: false);
            Logger.Shutdown();

            // Act
            switch (setter)
            {
                case nameof(Logger.SetLogRotationSize): Logger.SetLogRotationSize(20); break;
                case nameof(Logger.SetMaxBackupLogFiles): Logger.SetMaxBackupLogFiles(5); break;
                case nameof(Logger.SetDateRotationType): Logger.SetDateRotationType(DateRotationType.Daily); break;
                case nameof(Logger.SetUseLocalTimeForRotation): Logger.SetUseLocalTimeForRotation(true); break;
                default: throw new ArgumentOutOfRangeException(nameof(setter), setter, "No arrangement for this setter.");
            }

            // Assert
            Assert.Null(TestReflection.GetFieldStatic<RotatingStreamWriter>(typeof(Logger), "_writer"));
        }

        [Fact]
        public void SetMaxBackupLogFiles_Zero_IsAcceptedAsUnlimited()
        {
            // Arrange
            Logger.Initialize(_testFileName, maxBackupLogFiles: 5);

            // Act
            Logger.SetMaxBackupLogFiles(0);

            // Assert
            // The live writer was recreated with 0, which means unlimited backups
            var writer = TestReflection.GetFieldStatic<RotatingStreamWriter>(typeof(Logger), "_writer");
            Assert.NotNull(writer);
            Assert.Equal(0, TestReflection.GetField<int>(writer, "_maxRotations"));
        }

        [Fact]
        public void Reinitialization_GrantsANewWriteFallbackBudget()
        {
            // Arrange
            Logger.Initialize(_testFileName);
            Logger.Info("Live writer");
            TestReflection.SetFieldStatic(typeof(Logger), "_logFallbackWriteCount", 99);

            // Act
            Logger.SetLogRotationSize(20); // a new value on a live writer recreates it

            // Assert
            Assert.Equal(0, TestReflection.GetFieldStatic<int>(typeof(Logger), "_logFallbackWriteCount"));
        }

        [Fact]
        public void Setters_WhenCalledWithSameValues_SkipsReinitialization()
        {
            // Arrange
            Logger.Initialize(
                _testFileName,
                logRotationSizeMB: 10,
                maxBackupLogFiles: 10,
                dateRotationType: DateRotationType.Daily,
                useLocalTimeForRotation: true);

            // The best way to assert it didn't recreate the writer is ensuring the fallback
            // counters weren't reset (which InternalInitialize does).
            TestReflection.SetFieldStatic(typeof(Logger), "_initFallbackWriteCount", 99);

            // Act
            Logger.SetLogRotationSize(10);                    // Unchanged
            Logger.SetMaxBackupLogFiles(10);                  // Unchanged
            Logger.SetDateRotationType(DateRotationType.Daily); // Unchanged
            Logger.SetUseLocalTimeForRotation(true);           // Unchanged

            // Assert
            int count = TestReflection.GetFieldStatic<int>(typeof(Logger), "_initFallbackWriteCount");
            Assert.Equal(99, count); // Proves InternalInitialize was bypassed
        }

        [Theory]
        [InlineData(0)]
        [InlineData(-5)]
        public void Initialize_NonPositiveRotationSize_FallsBackToTheDefault(int sizeMB)
        {
            // Arrange
            // (the fixture has already reset the static logger)

            // Act
            Logger.Initialize(_testFileName, logRotationSizeMB: sizeMB);

            // Assert
            Assert.Equal(AppConfig.DefaultRotationSizeMB, TestReflection.GetFieldStatic<int>(typeof(Logger), "_logRotationSizeMB"));
        }

        [Theory]
        [InlineData(-1, AppConfig.LoggerDefaultMaxBackupLogFiles)]
        [InlineData(0, 0)] // 0 means unlimited backups and must be kept, not replaced by the default
        public void Initialize_BackupCount_NegativeFallsBackToTheDefaultAndZeroIsKept(int requested, int expected)
        {
            // Arrange
            // (the fixture has already reset the static logger)

            // Act
            Logger.Initialize(_testFileName, maxBackupLogFiles: requested);

            // Assert
            Assert.Equal(expected, TestReflection.GetFieldStatic<int>(typeof(Logger), "_maxBackupLogFiles"));
        }

        [Fact]
        public void Initialize_LogDirectory_NullKeepsTheCurrentOneAndEmptyResetsIt()
        {
            // Arrange
            var customDirectory = Path.Combine(Path.GetTempPath(), "ServyTestLogs", Guid.NewGuid().ToString("N"));
            try
            {
                Logger.Initialize(null, logDirectory: customDirectory);

                // Act
                Logger.Initialize(null, logDirectory: null);
                var afterNull = Logger.EffectiveLogsPath;
                Logger.Initialize(null, logDirectory: string.Empty);
                var afterEmpty = Logger.EffectiveLogsPath;

                // Assert
                Assert.Equal(customDirectory, afterNull);
                Assert.Equal(AppConfig.LogsFolderPath, afterEmpty);
            }
            finally
            {
                // The directory is sticky, so a failure must not leave it set for the next test
                Logger.Initialize(null, logDirectory: AppConfig.LogsFolderPath);
            }
        }

        [Fact]
        public void Initialize_ExistingLogDirectoryWithAUsersRule_PurgesTheRuleAndKeepsInheritance()
        {
            // Arrange
            var logDirectory = new DirectoryInfo(Path.Combine(Path.GetTempPath(), "ServyTestLogs", Guid.NewGuid().ToString("N")));
            logDirectory.Create();
            var users = new SecurityIdentifier(WellKnownSidType.BuiltinUsersSid, null);
            var acl = logDirectory.GetAccessControl();
            acl.AddAccessRule(new FileSystemAccessRule(users, FileSystemRights.Write, AccessControlType.Allow));
            logDirectory.SetAccessControl(acl);
            try
            {
                // Act
                Logger.Initialize(_testFileName, logDirectory: logDirectory.FullName);

                // Assert
                var secured = logDirectory.GetAccessControl();
                var explicitRules = secured.GetAccessRules(true, false, typeof(SecurityIdentifier)).Cast<FileSystemAccessRule>();
                Assert.DoesNotContain(explicitRules, r => r.IdentityReference == users);
                Assert.False(secured.AreAccessRulesProtected, "The log directory must keep the entries it inherits.");
            }
            finally
            {
                // The directory is sticky, so a failure must not leave it set for the next test
                Logger.Initialize(null, logDirectory: AppConfig.LogsFolderPath);
                try { logDirectory.Delete(recursive: true); } catch { }
            }
        }

        [Theory]
        [InlineData(false, DateRotationType.Weekly, true)]
        [InlineData(true, DateRotationType.None, false)]
        public void Initialize_HandsEveryRotationSettingToTheWriter(bool enableSizeRotation, DateRotationType dateRotationType, bool useLocalTimeForRotation)
        {
            // Arrange
            // (the fixture has already reset the static logger)

            // Act
            Logger.Initialize(
                _testFileName,
                enableSizeRotation: enableSizeRotation,
                logRotationSizeMB: 42,
                dateRotationType: dateRotationType,
                useLocalTimeForRotation: useLocalTimeForRotation,
                maxBackupLogFiles: 7);

            // Assert: the live writer holds the values, not only the logger's own fields
            var writer = TestReflection.GetFieldStatic<RotatingStreamWriter>(typeof(Logger), "_writer");
            Assert.NotNull(writer);
            Assert.Equal(enableSizeRotation, TestReflection.GetField<bool>(writer, "_enableSizeRotation"));
            Assert.Equal(AppConfig.ToBytes(42), TestReflection.GetField<long>(writer, "_rotationSizeInBytes"));
            Assert.Equal(dateRotationType != DateRotationType.None, TestReflection.GetField<bool>(writer, "_enableDateRotation"));
            Assert.Equal(dateRotationType, TestReflection.GetField<DateRotationType>(writer, "_dateRotationType"));
            Assert.Equal(useLocalTimeForRotation, TestReflection.GetField<bool>(writer, "_useLocalTimeForRotation"));
            Assert.Equal(7, TestReflection.GetField<int>(writer, "_maxRotations"));
        }

        [Fact]
        public void Initialize_WithOnlyAFileName_UsesTheDocumentedDefaults()
        {
            // Arrange
            // (the fixture has already reset the static logger)

            // Act
            Logger.Initialize(_testFileName);

            // Assert
            var writer = TestReflection.GetFieldStatic<RotatingStreamWriter>(typeof(Logger), "_writer");
            Assert.NotNull(writer);
            Assert.Equal((int)LogLevel.Info, TestReflection.GetFieldStatic<int>(typeof(Logger), "_currentLogLevel"));
            Assert.Equal(AppConfig.DefaultEnableInternalLogSizeRotation, TestReflection.GetField<bool>(writer, "_enableSizeRotation"));
            Assert.Equal(AppConfig.ToBytes(AppConfig.DefaultRotationSizeMB), TestReflection.GetField<long>(writer, "_rotationSizeInBytes"));
            Assert.Equal(DateRotationType.None, TestReflection.GetField<DateRotationType>(writer, "_dateRotationType"));
            Assert.Equal(AppConfig.DefaultUseLocalTimeForRotation, TestReflection.GetField<bool>(writer, "_useLocalTimeForRotation"));
            Assert.Equal(AppConfig.LoggerDefaultMaxBackupLogFiles, TestReflection.GetField<int>(writer, "_maxRotations"));
        }

        [Fact]
        public void Setters_RejectNonPositiveSizeAndNegativeBackupCount_AndKeepTheCurrentValues()
        {
            // Arrange
            Logger.Initialize(_testFileName, logRotationSizeMB: 20, maxBackupLogFiles: 5);

            // Act
            Logger.SetLogRotationSize(0);
            Logger.SetMaxBackupLogFiles(-1);

            // Assert
            Assert.Equal(20, TestReflection.GetFieldStatic<int>(typeof(Logger), "_logRotationSizeMB"));
            Assert.Equal(5, TestReflection.GetFieldStatic<int>(typeof(Logger), "_maxBackupLogFiles"));
        }

        [Fact]
        public void SetUseLocalTimeForRotation_UpdatesTimestampTimezoneFormat()
        {
            // Arrange
            Logger.Initialize(_testFileName, useLocalTimeForRotation: false);

            // Act
            Logger.Info("Message UTC");
            Logger.SetUseLocalTimeForRotation(true);
            Logger.Info("Message Local");
            Logger.Shutdown();

            // Assert
            string[] lines = File.ReadAllLines(_fullLogPath);

            // Extract the targeted indices explicitly using their message payloads.
            int utcIndex = Array.FindIndex(lines, l => l.Contains("Message UTC"));
            int localIndex = Array.FindIndex(lines, l => l.Contains("Message Local"));

            Assert.True(utcIndex >= 0, "Could not find the UTC log line entry.");
            Assert.True(localIndex >= 0, "Could not find the Local log line entry.");

            // Validate the first log entry uses UTC "Z" marker
            Assert.Contains("Z] [INFO]", lines[utcIndex]);

            // Validate the second log entry uses the local timezone offset (e.g., +02:00 or -05:00)
            Assert.Matches(@"[+-]\d{2}:\d{2}\] \[INFO\] \|", lines[localIndex]);
        }

        #endregion

        #region Edge Cases

        [Fact]
        public void Log_EmptyOrNullMessage_ReturnsWithoutWriting()
        {
            // Arrange
            Logger.Initialize(_testFileName);

            // Act: Fire empty payloads that should trip the string.IsNullOrEmpty guard
            Logger.Info("");
            Logger.Info(null);
            Logger.Shutdown();

            // Assert: The file should never have been created on disk
            Assert.False(File.Exists(_fullLogPath), "Log file should not be created for empty or null messages.");
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        public void Error_WithNullOrEmptyMessageAndException_LogsTheFormattedExceptionAlone(string message)
        {
            // Arrange: an exception that was never thrown has no stack trace, so the entry is fully predictable
            Logger.Initialize(_testFileName);
            var ex = new InvalidOperationException("boom");

            // Act
            Logger.Error(message, ex);
            Logger.Shutdown();

            // Assert: the exception is logged on its own, with no empty message and no " | Exception: " separator
            Assert.True(File.Exists(_fullLogPath), "Log file should be created when an exception accompanies a null or empty message.");
            string content = File.ReadAllText(_fullLogPath);
            Assert.Contains("[ERROR] | InvalidOperationException: boom", content);
            Assert.DoesNotContain("| Exception:", content);
        }

        [Theory]
        [InlineData(LogLevel.Debug, "DEBUG")]
        [InlineData(LogLevel.Info, "INFO")]
        [InlineData(LogLevel.Warn, "WARN")]
        [InlineData(LogLevel.Error, "ERROR")]
        public void LeveledMethods_WithAMessageAndAnException_WriteBoth(LogLevel level, string levelName)
        {
            // Arrange
            // An exception that was never thrown has no stack trace, so the entry is fully predictable
            Logger.Initialize(_testFileName, LogLevel.Debug);
            var ex = new InvalidOperationException("boom");

            // Act
            switch (level)
            {
                case LogLevel.Debug: Logger.Debug("Operation failed", ex); break;
                case LogLevel.Info: Logger.Info("Operation failed", ex); break;
                case LogLevel.Warn: Logger.Warn("Operation failed", ex); break;
                case LogLevel.Error: Logger.Error("Operation failed", ex); break;
                default: throw new ArgumentOutOfRangeException(nameof(level), level, "No arrangement for this level.");
            }
            Logger.Shutdown();

            // Assert
            Assert.EndsWith(
                $"[{levelName}] | Operation failed | Exception: InvalidOperationException: boom" + Environment.NewLine,
                File.ReadAllText(_fullLogPath));
        }

        [Fact]
        public void Log_WhenReentrantLoggingDetected_WritesToFallbackLogAndShortCircuits()
        {
            // Arrange
            Logger.Initialize(_testFileName);

            try
            {
                // Force thread-static re-entrancy flag to true for the current execution context
                TestReflection.SetFieldStatic(typeof(Logger), "_isLogging", true);

                // Act
                Logger.Warn("Reentrant warning message");
            }
            finally
            {
                // Always restore _isLogging to false so subsequent tests on this thread are unaffected
                TestReflection.SetFieldStatic(typeof(Logger), "_isLogging", false);
            }

            Logger.Shutdown();

            // Assert
            // 1. The guard must short-circuit before the writer is ever touched, so the
            //    main log file is never created at all.
            Assert.False(File.Exists(_fullLogPath), "Re-entrant logging must short-circuit before writing; the main log file should not exist.");

            // 2. Verify fallback error log received the re-entrant warning message
            Assert.True(File.Exists(_writeFallbackPath), "Write fallback log should have been created for re-entrant logging.");
            string fallbackContent = File.ReadAllText(_writeFallbackPath);
            Assert.Contains("RE-ENTRANT LOGGER AVOIDED: Reentrant warning message", fallbackContent);
        }

        [Fact]
        public void Log_WhileAnotherThreadIsLogging_StillWritesToTheLog()
        {
            // Arrange
            Logger.Initialize(_testFileName);

            try
            {
                // The guard belongs to this thread only: a write in progress here must not divert other threads
                TestReflection.SetFieldStatic(typeof(Logger), "_isLogging", true);

                // Act
                var other = new Thread(() => Logger.Info("Entry from another thread"));
                other.Start();
                other.Join();
            }
            finally
            {
                TestReflection.SetFieldStatic(typeof(Logger), "_isLogging", false);
            }

            Logger.Shutdown();

            // Assert
            Assert.False(File.Exists(_writeFallbackPath), "An entry from another thread must not be treated as re-entrant.");
            Assert.Contains("Entry from another thread", File.ReadAllText(_fullLogPath));
        }

        [Fact]
        public void Log_WhenTheWriterLogsDuringAWrite_TheNestedEntryGoesToTheFallbackLog()
        {
            // Arrange: deleting the open log file makes the writer call Logger.Warn from inside the next write
            Logger.Initialize(_testFileName);
            Logger.Info("Before the deletion");
            File.Delete(_fullLogPath);

            // Act
            Logger.Info("Triggers the nested warning");
            Logger.Info("After the nested warning");
            Logger.Shutdown();

            // Assert
            Assert.True(File.Exists(_writeFallbackPath), "The nested warning should have been routed to the write fallback log.");
            string fallbackContent = File.ReadAllText(_writeFallbackPath);
            Assert.Contains($"RE-ENTRANT LOGGER AVOIDED: Log file '{_fullLogPath}' no longer exists", fallbackContent);
            string content = File.ReadAllText(_fullLogPath);
            Assert.DoesNotContain("no longer exists", content);
            Assert.Contains("After the nested warning", content);
        }

        [Fact]
        public void Info_ThaiBuddhistCulture_TimestampHasTheGregorianYear()
        {
            // Arrange
            var previous = CultureInfo.CurrentCulture;
            string log;

            // Act
            try
            {
                CultureInfo.CurrentCulture = new CultureInfo("th-TH");
                Assert.NotEqual(DateTime.UtcNow.Year.ToString(CultureInfo.InvariantCulture), DateTime.UtcNow.ToString("yyyy", CultureInfo.CurrentCulture)); // guards the premise
                log = LogCapture.Run(() => { Logger.Info("thai culture entry"); });
            }
            finally
            {
                CultureInfo.CurrentCulture = previous;
            }

            // Assert
            string line = log.Split('\n').Single(l => l.Contains("thai culture entry"));
            var stamp = DateTime.ParseExact(line.Substring(1, 19), "yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
            Assert.InRange(stamp, DateTime.UtcNow.AddDays(-2), DateTime.UtcNow.AddDays(2));
        }

        [Fact]
        public void Info_EntryPrefix_HasTheTimestampWithMilliseconds()
        {
            // Arrange
            Logger.Initialize(_testFileName, useLocalTimeForRotation: false);

            // Act
            Logger.Info("prefix probe");
            Logger.Shutdown();

            // Assert
            Assert.Matches(@"^\[\d{4}-\d{2}-\d{2} \d{2}:\d{2}:\d{2}\.\d{3}Z\] \[INFO\] \| prefix probe", File.ReadAllText(_fullLogPath));
        }

        [Fact]
        public void Shutdown_WhenAlreadyShutdown_DoesNotThrow()
        {
            // Arrange
            Logger.Initialize(_testFileName);
            Logger.Shutdown();

            // Act
            var ex = Record.Exception(() => Logger.Shutdown());

            // Assert
            Assert.Null(ex); // Graceful no-op on secondary shutdown
        }

        #endregion
    }
}

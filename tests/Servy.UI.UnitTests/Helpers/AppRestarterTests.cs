using Servy.Testing;
using Servy.UI.Helpers;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using Xunit;

namespace Servy.UI.UnitTests.Helpers
{
    // LogCapture re-initializes the process-wide static Logger, so every class that uses it runs in one collection
    [Collection("StaticLogger")]
    public class AppRestarterTests
    {
        private sealed class DisposalCountingProcess : Process
        {
            public int Disposals { get; private set; }

            protected override void Dispose(bool disposing)
            {
                if (disposing)
                {
                    Disposals++;
                }

                base.Dispose(disposing);
            }
        }

        private const string ExePath = @"C:\Program Files\Servy\Servy.exe";

        [Fact]
        public void BuildStartInfo_ArgumentsWithLanguageOption_DropsTheOptionAndQuotesTheRest()
        {
            // Arrange & Act
            var psi = AppRestarter.BuildStartInfo(ExePath, new[] { "--lang", "en", "false", "My Service", "--force-sr" });

            // Assert
            Assert.Equal(ExePath, psi.FileName);
            Assert.Equal("\"false\" \"My Service\" \"--force-sr\"", psi.Arguments);
            Assert.True(psi.UseShellExecute);
        }

        [Fact]
        public void BuildStartInfo_OnlyTheLanguageOption_PassesNoArguments()
        {
            // Arrange & Act
            var psi = AppRestarter.BuildStartInfo(ExePath, new[] { "--lang=zh-CN" });

            // Assert
            Assert.Equal(string.Empty, psi.Arguments);
        }

        [Fact]
        public void BuildStartInfo_NoArguments_PassesNoArguments()
        {
            // Arrange & Act
            var psi = AppRestarter.BuildStartInfo(ExePath, new string[0]);

            // Assert
            Assert.Equal(string.Empty, psi.Arguments);
        }

        [Fact]
        public void BuildStartInfo_NullArguments_PassesNoArguments()
        {
            // Arrange & Act
            var psi = AppRestarter.BuildStartInfo(ExePath, null);

            // Assert
            Assert.Equal(string.Empty, psi.Arguments);
        }

        [Fact]
        public void StartNewInstance_ExecutableKnown_StartsItOnceWithTheBuiltStartInfo()
        {
            // Arrange
            var started = new List<ProcessStartInfo>();

            // Act
            var result = AppRestarter.StartNewInstance(ExePath, new[] { "--lang", "zh-CN", "MyService" }, psi =>
            {
                started.Add(psi);
                return null;
            });

            // Assert
            Assert.True(result);
            var psiUsed = Assert.Single(started);
            Assert.Equal(ExePath, psiUsed.FileName);
            Assert.Equal("\"MyService\"", psiUsed.Arguments);
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("   ")]
        public void StartNewInstance_ExecutablePathUnknown_StartsNothingAndReturnsFalse(string executablePath)
        {
            // Arrange
            var calls = 0;

            // Act
            var result = AppRestarter.StartNewInstance(executablePath, new[] { "MyService" }, psi =>
            {
                calls++;
                return null;
            });

            // Assert
            Assert.False(result);
            Assert.Equal(0, calls);
        }

        [Fact]
        public void StartNewInstance_StartThrows_ReturnsFalseInsteadOfThrowing()
        {
            // Arrange & Act
            var result = AppRestarter.StartNewInstance(ExePath, null, psi => throw new InvalidOperationException("The executable could not be started."));

            // Assert
            Assert.False(result);
        }

        [Fact]
        public void StartNewInstance_StartReturnsAProcess_DisposesIt()
        {
            // Arrange
            var process = new DisposalCountingProcess();

            // Act
            var result = AppRestarter.StartNewInstance(ExePath, null, psi => process);

            // Assert
            Assert.True(result);
            Assert.Equal(1, process.Disposals);
        }

        [Fact]
        public void StartNewInstance_StartThrows_LogsTheReason()
        {
            // Arrange & Act
            var captured = LogCapture.Run(() => AppRestarter.StartNewInstance(
                ExePath, null, psi => throw new InvalidOperationException("The executable could not be started.")));

            // Assert
            Assert.False(captured.Result);
            Assert.Contains("Restart failed: The executable could not be started.", captured.Log);
        }

        [Fact]
        public void StartNewInstance_ExecutablePathUnknown_LogsThatThePathIsUnknown()
        {
            // Arrange & Act
            var captured = LogCapture.Run(() => AppRestarter.StartNewInstance(null, null, psi => null));

            // Assert
            Assert.False(captured.Result);
            Assert.Contains("Restart failed: the path of the running executable is unknown.", captured.Log);
        }

        [Fact]
        public void StartNewInstance_NullStart_ThrowsArgumentNullException()
        {
            // Arrange & Act
            var ex = Assert.Throws<ArgumentNullException>(() => AppRestarter.StartNewInstance(ExePath, null, null));

            // Assert
            Assert.Equal("start", ex.ParamName);
        }

        [Fact]
        public void Restart_NoRunningApplication_StartsNothing()
        {
            // Arrange
            var calls = 0;

            // Act
            AppRestarter.Restart(null, ExePath, new[] { "MyService" }, psi =>
            {
                calls++;
                return null;
            });

            // Assert
            Assert.Equal(0, calls);
        }

        [Fact]
        public void GetExecutablePath_CurrentProcess_ReturnsARootedPathOfAnExistingFile()
        {
            // Arrange & Act
            var path = AppRestarter.GetExecutablePath();

            // Assert
            Assert.False(string.IsNullOrWhiteSpace(path));
            Assert.True(System.IO.File.Exists(path), $"'{path}' does not exist.");
        }
    }
}

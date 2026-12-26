using Moq;
using Servy.Core.EnvironmentVariables;
using Servy.Core.Logging;
using Servy.Core.RegexWrapper;
using Servy.Service.Helpers;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Xunit;

namespace Servy.Service.UnitTests.Helpers
{
    [Collection(SequentialEnvTestsCollection.Name)]
    public class ProcessHelperTests
    {
        private readonly Mock<IServyLogger> _mockLogger;

        public ProcessHelperTests()
        {
            _mockLogger = new Mock<IServyLogger>();
        }

        /// <summary>
        /// Verifies that no warning was logged. ExpandAndAudit audits only the configured variables
        /// and the arguments (#6506), so inherited host variables cannot produce one.
        /// </summary>
        private void VerifyNoRealWarnings()
        {
            _mockLogger.Verify(l => l.Warn(It.IsAny<string>(), It.IsAny<Exception>()), Times.Never);
        }

        [Theory]
        [InlineData("%PATH%")]
        [InlineData("%ProgramFiles(x86)%")]
        [InlineData("%CommonProgramFiles(x86)%")]
        [InlineData("%DOTNET_ROOT(x86)%")]
        [InlineData("%MY-VAR-NAME%")]
        [InlineData("%VAR.NAME%")]
        [InlineData("%_UNDER_SCORE_123%")]
        public void EnvVarRegex_ValidPlaceholders_MatchesExpectedVariables(string input)
        {
            // Arrange & Act
            var matches = ProcessHelper.EnvVarRegex.MatchValues(input).ToList();

            // Assert
            Assert.Single(matches);
            Assert.Equal(input, matches[0]);
        }

        [Fact]
        public void EnvVarRegex_MultiplePlaceholdersInString_FindsAllMatches()
        {
            // Arrange
            string input = @"C:\Program Files\%MY_APP%\bin;%ProgramFiles(x86)%\Common;%DOTNET_ROOT%";

            // Act
            var matches = ProcessHelper.EnvVarRegex.MatchValues(input).ToList();

            // Assert
            Assert.Equal(3, matches.Count);
            Assert.Equal("%MY_APP%", matches[0]);
            Assert.Equal("%ProgramFiles(x86)%", matches[1]);
            Assert.Equal("%DOTNET_ROOT%", matches[2]);
        }

        [Theory]
        [InlineData("%%")]                  // Empty placeholder
        [InlineData("%VAR=VALUE%")]         // Contains assignment operator '='
        [InlineData("%VAR\rNAME%")]         // Contains carriage return
        [InlineData("%VAR\nNAME%")]         // Contains newline
        [InlineData("NO_PERCENTS_HERE")]    // Plain string
        public void EnvVarRegex_InvalidOrMalformedPlaceholders_DoesNotMatch(string input)
        {
            // Arrange & Act
            var matches = ProcessHelper.EnvVarRegex.MatchValues(input).ToList();

            // Assert
            Assert.Empty(matches);
        }

        [Fact]
        public void ExpandAndAudit_WhenValid_ReturnsExpandedValuesWithoutWarnings()
        {
            // Arrange
            var vars = new List<EnvironmentVariable> { new EnvironmentVariable { Name = "VAR", Value = "Value" } };
            string args = "arg1";

            // Act
            var result = ProcessHelper.ExpandAndAudit(vars, false, args, _mockLogger.Object, "Test");

            // Assert
            Assert.Equal("Value", result.env["VAR"]);
            Assert.Equal("arg1", result.expandedArgs);

            VerifyNoRealWarnings();
        }

        [Fact]
        public void ExpandAndAudit_AllowOverriddenRuntimeVars_IsForwardedToTheExpansion()
        {
            // Arrange
            var vars = new List<EnvironmentVariable> { new EnvironmentVariable { Name = "JAVA_OPTS", Value = "-Xmx2048m" } };

            // Act
            var allowed = ProcessHelper.ExpandAndAudit(vars, true, "arg1", _mockLogger.Object, "Test");
            var blocked = ProcessHelper.ExpandAndAudit(vars, false, "arg1", _mockLogger.Object, "Test");

            // Assert - the policy decides whether the configured Tier 2 value reaches the child environment
            Assert.Equal("-Xmx2048m", allowed.env["JAVA_OPTS"]);
            string blockedValue;
            blocked.env.TryGetValue("JAVA_OPTS", out blockedValue);
            Assert.NotEqual("-Xmx2048m", blockedValue);
        }

        [Fact]
        public void ExpandAndAudit_InheritedVariableWithPlaceholder_IsNotAudited()
        {
            // Arrange
            // #6506: only configured variables are audited. An inherited machine variable holding a
            // literal placeholder is not the service's misconfiguration and must not be reported.
            const string inheritedName = "SERVY_TEST_INHERITED_PLACEHOLDER";
            string original = Environment.GetEnvironmentVariable(inheritedName);
            Environment.SetEnvironmentVariable(inheritedName, "%SERVY_TEST_NOT_DEFINED%");

            try
            {
                var vars = new List<EnvironmentVariable> { new EnvironmentVariable { Name = "VAR", Value = "Value" } };

                // Act
                var result = ProcessHelper.ExpandAndAudit(vars, false, "arg1", _mockLogger.Object, "Test");

                // Assert
                Assert.Contains("%SERVY_TEST_NOT_DEFINED%", result.env[inheritedName]);
                _mockLogger.Verify(l => l.Warn(It.IsAny<string>(), It.IsAny<Exception>()), Times.Never);
            }
            finally
            {
                Environment.SetEnvironmentVariable(inheritedName, original);
            }
        }

        [Theory]
        [InlineData("JAVA_OPTS")] // Tier 2, blocked while the policy is off
        [InlineData("HOMEDRIVE")] // Tier 1, always blocked
        public void ExpandAndAudit_BlockedProtectedVariable_DoesNotAuditTheInheritedValue(string name)
        {
            // Arrange
            // #8721: a blocked override leaves the inherited value in the dictionary. Its placeholder
            // is the machine's, not the service's, so it must not be reported.
            string original = Environment.GetEnvironmentVariable(name);
            Environment.SetEnvironmentVariable(name, "%SERVY_TEST_NOT_DEFINED%");

            try
            {
                var vars = new List<EnvironmentVariable> { new EnvironmentVariable { Name = name, Value = "configured" } };

                // Act
                var result = ProcessHelper.ExpandAndAudit(vars, false, "arg1", _mockLogger.Object, "Test");

                // Assert
                Assert.Equal("%SERVY_TEST_NOT_DEFINED%", result.env[name]);
                VerifyNoRealWarnings();
            }
            finally
            {
                Environment.SetEnvironmentVariable(name, original);
            }
        }

        [Fact]
        public void ExpandAndAudit_PermittedRuntimeOverrideWithPlaceholder_IsAudited()
        {
            // Arrange - the policy permits the override, so the child gets the configured value
            var vars = new List<EnvironmentVariable> { new EnvironmentVariable { Name = "JAVA_OPTS", Value = "%SERVY_TEST_NOT_DEFINED%" } };

            // Act
            var result = ProcessHelper.ExpandAndAudit(vars, true, "arg1", _mockLogger.Object, "Test");

            // Assert
            Assert.Equal("%SERVY_TEST_NOT_DEFINED%", result.env["JAVA_OPTS"]);
            _mockLogger.Verify(l => l.Warn(
                "Unexpanded environment variable %SERVY_TEST_NOT_DEFINED% in [Test] Environment Variable 'JAVA_OPTS'",
                It.IsAny<Exception>()),
                Times.Once);
        }

        [Fact]
        public void ExpandAndAudit_WithUnexpandedPlaceholders_LogsWarnings()
        {
            // Arrange
            // Simulate that expansion failed to resolve the placeholder
            var vars = new List<EnvironmentVariable> { new EnvironmentVariable { Name = "VAR", Value = "%MISSING%" } };
            string args = "run %UNKNOWN%";

            // Act
            ProcessHelper.ExpandAndAudit(vars, false, args, _mockLogger.Object, "Prefix");

            // Assert
            _mockLogger.Verify(l => l.Warn(
                It.Is<string>(msg => msg == "Unexpanded environment variable %MISSING% in [Prefix] Environment Variable 'VAR'"),
                It.IsAny<Exception>()),
                Times.Once);

            _mockLogger.Verify(l => l.Warn(
                It.Is<string>(msg => msg == "Unexpanded environment variable %UNKNOWN% in [Prefix] Arguments"),
                It.IsAny<Exception>()),
                Times.Once);
        }

        [Fact]
        public void ExpandAndAudit_HandlesEmptyInputGracefully()
        {
            // Arrange & Act - should not throw or log for test inputs
            ProcessHelper.ExpandAndAudit(new List<EnvironmentVariable>(), false, "", _mockLogger.Object);

            // Assert
            VerifyNoRealWarnings();
        }

        [Fact]
        public void ExpandAndAudit_HandlesRegexTimeout_LogsError()
        {
            // Arrange
            var mockRegex = new Mock<IRegexWrapper>();
            mockRegex.Setup(r => r.MatchValues(It.IsAny<string>()))
                     .Throws(new RegexMatchTimeoutException());

            // Swap the static wrapper for the mock
            var original = ProcessHelper.EnvVarRegex;
            ProcessHelper.EnvVarRegex = mockRegex.Object;

            try
            {
                // Act
                // Pass a custom environment variable so the audit step executes
                ProcessHelper.ExpandAndAudit(new List<EnvironmentVariable> { new EnvironmentVariable { Name = "TRIGGER", Value = "trigger" } }, false, "trigger", _mockLogger.Object);

                // Assert
                _mockLogger.Verify(l => l.Error(
                    It.Is<string>(s => s.Contains("Regex timeout")),
                    It.IsAny<RegexMatchTimeoutException>()),
                    Times.AtLeastOnce);
            }
            finally
            {
                // Restore original
                ProcessHelper.EnvVarRegex = original;
            }
        }

        [Fact]
        public void ExpandAndAudit_StubbedMatchValues_WarnsOncePerReturnedPlaceholder()
        {
            // Arrange
            // MatchValues returns strings, so the warning branch is now stubbable: the old
            // MatchCollection return type had no accessible constructor, which left Throws()
            // as the only outcome a mock of this seam could express.
            var mockRegex = new Mock<IRegexWrapper>();
            mockRegex.Setup(r => r.MatchValues(It.IsAny<string>()))
                     .Returns(new[] { "%FOO%", "%BAR%" });

            var original = ProcessHelper.EnvVarRegex;
            ProcessHelper.EnvVarRegex = mockRegex.Object;

            try
            {
                // Act
                ProcessHelper.ExpandAndAudit(new List<EnvironmentVariable>(), false, "anything", _mockLogger.Object);

                // Assert
                _mockLogger.Verify(l => l.Warn(
                    It.Is<string>(msg => msg == "Unexpanded environment variable %FOO% in Arguments"),
                    It.IsAny<Exception>()),
                    Times.Once);

                _mockLogger.Verify(l => l.Warn(
                    It.Is<string>(msg => msg == "Unexpanded environment variable %BAR% in Arguments"),
                    It.IsAny<Exception>()),
                    Times.Once);
            }
            finally
            {
                // Restore original
                ProcessHelper.EnvVarRegex = original;
            }
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("    ")]
        public void ExpandAndAudit_HandlesNullOrEmptyContextPrefix(string prefix)
        {
            // Arrange
            var emptyVars = new List<EnvironmentVariable>();
            string rawArgs = "cmd %VAR%";

            // Act
            ProcessHelper.ExpandAndAudit(emptyVars, false, rawArgs, _mockLogger.Object, prefix);

            // Assert
            // Verify that a null, empty, or whitespace prefix does not leave stray brackets
            // like "[] Arguments" or "null Arguments" inside the audited error context message string.
            _mockLogger.Verify(l => l.Warn(
                It.Is<string>(msg => msg == "Unexpanded environment variable %VAR% in Arguments"),
                It.IsAny<Exception>()),
                Times.Once);
        }

        [Fact]
        public void ExpandAndAudit_ArgumentsReferencingCustomVariable_AreExpanded()
        {
            // Arrange
            var vars = new List<EnvironmentVariable> { new EnvironmentVariable { Name = "APP_HOME", Value = @"C:\App" } };
            string args = @"--config %APP_HOME%\config.json";

            // Act
            var result = ProcessHelper.ExpandAndAudit(vars, false, args, _mockLogger.Object, "Test");

            // Assert
            Assert.Equal(@"--config C:\App\config.json", result.expandedArgs);
            _mockLogger.Verify(l => l.Warn(It.Is<string>(s => s.Contains("Arguments")), It.IsAny<Exception>()), Times.Never);
        }

        [Fact]
        public void ExpandAndAudit_EscapedPercentsInVariable_DecodesWithoutUnexpandedWarning()
        {
            // Arrange
            // Two '%%' escapes decode to '50%off%', which looks like a placeholder only after decoding
            var vars = new List<EnvironmentVariable> { new EnvironmentVariable { Name = "LABEL", Value = "50%%off%%" } };

            // Act
            var result = ProcessHelper.ExpandAndAudit(vars, false, "arg1", _mockLogger.Object, "Test");

            // Assert
            Assert.Equal("50%off%", result.env["LABEL"]);
            _mockLogger.Verify(l => l.Warn(
                It.Is<string>(msg => msg.Contains("Unexpanded environment variable")),
                It.IsAny<Exception>()),
                Times.Never);
        }

        [Fact]
        public void ExpandAndAudit_EscapedPercentsInArguments_DecodesWithoutUnexpandedWarning()
        {
            // Arrange
            // The escaped date format decodes to '%Y%-%m%', which looks like two placeholders only after decoding
            var vars = new List<EnvironmentVariable>();
            string args = "--format %%Y%%-%%m%%";

            // Act
            var result = ProcessHelper.ExpandAndAudit(vars, false, args, _mockLogger.Object, "Test");

            // Assert
            Assert.Equal("--format %Y%-%m%", result.expandedArgs);
            _mockLogger.Verify(l => l.Warn(
                It.Is<string>(msg => msg.Contains("Unexpanded environment variable")),
                It.IsAny<Exception>()),
                Times.Never);
        }

        [Fact]
        public void ExpandAndAudit_NullLogger_SkipsWarningsAndStillExpands()
        {
            // Arrange
            // ProcessLauncher documents the logger parameter as "can be null", so every
            // logger?. call site inside the audit must take its null path.
            var vars = new List<EnvironmentVariable> { new EnvironmentVariable { Name = "VAR", Value = "%MISSING%" } };
            string args = "run %UNKNOWN%";

            // Act
            var result = ProcessHelper.ExpandAndAudit(vars, false, args, null, "Prefix");

            // Assert
            // Both placeholders stay unexpanded, so the warning site is reached with no logger to write to
            Assert.Equal("%MISSING%", result.env["VAR"]);
            Assert.Equal("run %UNKNOWN%", result.expandedArgs);
        }

        [Fact]
        public void ExpandAndAudit_NullLoggerOnRegexTimeout_SwallowsTimeoutWithoutLogging()
        {
            // Arrange
            var mockRegex = new Mock<IRegexWrapper>();
            mockRegex.Setup(r => r.MatchValues(It.IsAny<string>()))
                     .Throws(new RegexMatchTimeoutException());

            // Swap the static wrapper for the mock
            var original = ProcessHelper.EnvVarRegex;
            ProcessHelper.EnvVarRegex = mockRegex.Object;

            try
            {
                // Act
                // The timeout arm reports through logger?.Error; with a null logger it must stay silent
                var result = ProcessHelper.ExpandAndAudit(
                    new List<EnvironmentVariable> { new EnvironmentVariable { Name = "TRIGGER", Value = "trigger" } },
                    false, "trigger", null);

                // Assert
                Assert.Equal("trigger", result.env["TRIGGER"]);
                Assert.Equal("trigger", result.expandedArgs);
            }
            finally
            {
                // Restore original
                ProcessHelper.EnvVarRegex = original;
            }
        }
    }
}

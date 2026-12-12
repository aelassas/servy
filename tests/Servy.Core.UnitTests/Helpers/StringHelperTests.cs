using Servy.Core.EnvironmentVariables;
using Servy.Core.Helpers;
using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace Servy.Core.UnitTests.Helpers
{
    public class StringHelperTests
    {
        [Theory]
        [InlineData(null, "")]
        [InlineData("", "")]
        [InlineData("line1", "line1")]
        [InlineData("line1\r\nline2", "line1;line2")]
        [InlineData("line1\nline2", "line1;line2")]
        [InlineData("line1\rline2", "line1;line2")]
        [InlineData("line1\r\nline2;line3", "line1;line2;line3")]
        [InlineData("line1\rline2;line3", "line1;line2;line3")]
        [InlineData("line1\nline2;line3", "line1;line2;line3")]
        [InlineData("line1\r\nline2\nline3\rline4", "line1;line2;line3;line4")]
        [InlineData("VAR1=value1\r\nVAR2=value2\nVAR3=value3\rVAR4=value4", "VAR1=value1;VAR2=value2;VAR3=value3;VAR4=value4")]
        public void NormalizeString_ReplacesLineBreaksWithSemicolons(string input, string expected)
        {
            // Arrange & Act
            var result = StringHelper.NormalizeString(input);

            // Assert
            Assert.Equal(expected, result);
        }

        [Theory]
        [InlineData("PATH=C:\\foo\\\r\nTEMP=C:\\bar", "PATH=C:\\foo\\\\;TEMP=C:\\bar")]
        [InlineData("PATH=C:\\foo\\\nTEMP=C:\\bar", "PATH=C:\\foo\\\\;TEMP=C:\\bar")]
        [InlineData("PATH=C:\\foo\\\rTEMP=C:\\bar", "PATH=C:\\foo\\\\;TEMP=C:\\bar")]
        [InlineData("PATH=C:\\foo\\", "PATH=C:\\foo\\\\")] // End of string boundary check
        public void NormalizeString_ShouldDoubleTrailingBackslashes_WhenLineEndsWithBackslash(string input, string expected)
        {
            // Arrange & Act
            string result = StringHelper.NormalizeString(input);

            // Assert
            // Verifies that the backslash is doubled so downstream EscapedTokenizer interprets it as
            // a literal backslash followed by a separate record delimiter semicolon.
            Assert.Equal(expected, result);
        }

        [Theory]
        [InlineData("KEY=C:\\Foo\\\\\r\nNEXT=Val", "KEY=C:\\Foo\\\\;NEXT=Val")] // Trailing even run (2) before line break safely remains even (2)
        [InlineData("KEY=C:\\Foo\\\\", "KEY=C:\\Foo\\\\")]                      // Trailing even run (2) at EOF is left alone
        public void NormalizeString_ValidatesExplicitLineBreakParity(string input, string expected)
        {
            // Arrange & Act
            string result = StringHelper.NormalizeString(input);

            // Assert
            Assert.Equal(expected, result);
        }

        [Fact]
        public void EnvironmentVariable_FullRoundTripLifecycle_PreservesTrickyPunctuation()
        {
            // Arrange: Replicates all collision conditions specified in issue #1972
            var originalVars = new List<EnvironmentVariable>
            {
                new EnvironmentVariable { Name = "KEY_TRAILING_SLASH", Value = @"C:\Foo\" },
                new EnvironmentVariable { Name = "KEY_DOUBLE_SLASH", Value = @"C:\Bar\\" },
                new EnvironmentVariable { Name = "KEY_LITERAL_BACKSLASH_N", Value = "line1\\nline2" },
                new EnvironmentVariable { Name = "KEY_ESCAPED_SEMICOLON", Value = "value1;value2" },
                new EnvironmentVariable { Name = @"KEY_WITH\SLASH", Value = "SlashInKey" },
                new EnvironmentVariable { Name = "STANDARD_KEY", Value = "NormalValue" }
            };

            // Act
            // Convert raw structural model to single-line persistence string (Simulates initial load from DB).
            // Both halves are escaped, matching StringHelper.FormatEnvironmentVariables, so the Name
            // assertion below is exercised by a key that Escape actually alters.
            // Example layout: "KEY_TRAILING_SLASH=C:\\Foo\\;KEY_DOUBLE_SLASH=..."
            string serializedDbString = string.Join(";", originalVars.Select(v => $"{StringHelper.Escape(v.Name)}={StringHelper.Escape(v.Value)}"));

            // Step 1: Format for UI presentation (Multi-line layout)
            string uiText = StringHelper.FormatEnvironmentVariables(serializedDbString);

            // Step 2: Run the UI multi-line string through our updated, parity-aware normalization
            string singleLineSaveString = StringHelper.NormalizeString(uiText);

            // Step 3: Parse the saved string back into model objects
            List<EnvironmentVariable> processedVars = EnvironmentVariableParser.Parse(singleLineSaveString).ToList();

            // Assert
            Assert.Equal(originalVars.Count, processedVars.Count);

            for (int i = 0; i < originalVars.Count; i++)
            {
                Assert.Equal(originalVars[i].Name, processedVars[i].Name);
                Assert.Equal(originalVars[i].Value, processedVars[i].Value);
            }
        }

        [Theory]
        [InlineData(null, "")]
        [InlineData("", "")]
        [InlineData("singleDep", "singleDep")]
        [InlineData("dep1;dep2;dep3", "dep1|dep2|dep3")] // Environment.NewLine cannot appear in [InlineData]; '|' is a placeholder substituted below
        public void FormatServiceDependencies_ShouldReplaceSemicolonWithNewLine(string input, string expectedTemplate)
        {
            // Arrange
            string expected = expectedTemplate.Replace("|", Environment.NewLine);

            // Act
            var result = StringHelper.FormatServiceDependencies(input);

            // Assert
            Assert.Equal(expected, result);
        }

        [Fact]
        public void Escape_NullInput_ReturnsEmptyString()
        {
            // Arrange & Act
            var result = StringHelper.Escape(null);

            // Assert
            Assert.Equal(string.Empty, result);
        }

        [Fact]
        public void FormatEnvironmentVariables_ShouldEscapeSpecialCharactersCorrectly()
        {
            // Arrange
            // Each variable tests one or more escape sequences:
            // - VAR1: normal, no escaping
            // - VAR2: '=' in value
            // - VAR3: ';' in value
            // - VAR4: '"' in value
            // - VAR5: '\' in value
            // - VAR6: combinations of multiple escaped chars
            var rawVars = string.Join(";", new[]
            {
                "VAR1=val1",
                @"VAR2=a\=b",
                @"VAR3=x\;y",
                @"VAR4=hello \""world\""",
                @"VAR5=C:\path\to\file",
                "VAR6=combo\\=\\;\\\"end\\\""
            });

            // Act
            var result = StringHelper.FormatEnvironmentVariables(rawVars);

            // Assert
            var expected = string.Join(Environment.NewLine, new[]
            {
                "VAR1=val1",
                @"VAR2=a\=b",
                @"VAR3=x\;y",
                @"VAR4=hello \""world\""",
                @"VAR5=C:\\path\\to\\file",
                "VAR6=combo\\=\\;\\\"end\\\""
            });

            Assert.Equal(expected, result);
        }

        [Fact]
        public void FormatEnvironmentVariables_UnknownEscapeLetters_DoubleTheirBackslash()
        {
            // Arrange
            // The value carries the two-character sequences \r and \n, not a newline: Parse keeps the
            // backslash of an unknown escape, and Escape doubles it on the way back out.
            string rawInput = @"MULTILINE_KEY=line1\r\nline2;STANDARD_KEY=value2";

            // Act
            string formatted = StringHelper.FormatEnvironmentVariables(rawInput);

            // Assert
            Assert.Equal(string.Join(Environment.NewLine, new[] { @"MULTILINE_KEY=line1\\r\\nline2", "STANDARD_KEY=value2" }), formatted);
        }
    }
}

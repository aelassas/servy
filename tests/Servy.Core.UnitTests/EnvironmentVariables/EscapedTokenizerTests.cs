using Servy.Core.EnvironmentVariables;
using System;
using System.Linq;
using Xunit;

namespace Servy.Core.UnitTests.EnvironmentVariables
{
    /// <summary>
    /// Contains unit tests for the <see cref="EscapedTokenizer"/> class.
    /// Ensures functionality for splitting, indexing, and unescaping is verified.
    /// </summary>
    public class EscapedTokenizerTests
    {
        #region SplitByUnescapedDelimiters Tests

        /// <summary>
        /// Verifies that <see cref="EscapedTokenizer.SplitByUnescapedDelimiters"/> throws <see cref="ArgumentNullException"/>
        /// when passed null arguments.
        /// </summary>
        [Fact]
        public void SplitByUnescapedDelimiters_NullArguments_ThrowsArgumentNullException()
        {
            // Arrange & Act & Assert
            Assert.Throws<ArgumentNullException>(() => EscapedTokenizer.SplitByUnescapedDelimiters(null, new[] { ';' }));
            Assert.Throws<ArgumentNullException>(() => EscapedTokenizer.SplitByUnescapedDelimiters("input", null));
        }

        /// <summary>
        /// Verifies that <see cref="EscapedTokenizer.SplitByUnescapedDelimiters"/> correctly splits
        /// when delimiters are not escaped.
        /// </summary>
        [Fact]
        public void SplitByUnescapedDelimiters_NoEscape_SplitsCorrectly()
        {
            // Arrange
            string input = "key1=val1;key2=val2";
            char[] delimiters = { ';' };

            // Act
            var result = EscapedTokenizer.SplitByUnescapedDelimiters(input, delimiters);

            // Assert
            Assert.Equal(2, result.Length);
            Assert.Equal("key1=val1", result[0]);
            Assert.Equal("key2=val2", result[1]);
        }

        /// <summary>
        /// Verifies that delimiters preceded by an odd number of backslashes are not treated as split points,
        /// and guarantees backslash run sequences remain preserved within the extracted token segments.
        /// </summary>
        [Theory]
        [InlineData("key1=val1\\;stillKey1", new[] { "key1=val1\\;stillKey1" })] // Escaped semicolon -> single segment
        [InlineData("key1=val1\\\\;key2=val2", new[] { "key1=val1\\\\", "key2=val2" })] // Even backslashes -> unescaped split
        [InlineData("key1=val1\\\\\\;stillKey1", new[] { "key1=val1\\\\\\;stillKey1" })] // Triple backslashes -> escaped single segment
        public void SplitByUnescapedDelimiters_WithEscapes_RespectsOddEvenBackslashes(string input, string[] expectedSegments)
        {
            // Arrange
            char[] delimiters = { ';' };

            // Act
            var result = EscapedTokenizer.SplitByUnescapedDelimiters(input, delimiters);

            // Assert
            Assert.Equal(expectedSegments, result);
        }

        /// <summary>
        /// Verifies that a line feed preceded by a backslash is not a split point, so the segment that
        /// contains it stays whole and keeps the backslash for <see cref="EscapedTokenizer.Unescape"/>.
        /// </summary>
        [Fact]
        public void SplitByUnescapedDelimiters_EscapedNewlines_KeepsSegmentsTogether()
        {
            // Arrange
            string input = "line1\\\nline2"; // Literal '\' followed by LF
            char[] delimiters = { '\n' };

            // Act
            var result = EscapedTokenizer.SplitByUnescapedDelimiters(input, delimiters);

            // Assert
            Assert.Single(result);
            Assert.Equal("line1\\\nline2", result[0]);
        }

        /// <summary>
        /// Verifies delimiter splitting across delimiter sets, backslash-run parity, and boundary
        /// positions (delimiter at index 0, trailing delimiter, multiple delimiters).
        /// </summary>
        [Theory]
        // No delimiter
        [InlineData("abc", new[] { '=' }, new[] { "abc" })]
        // Unescaped delimiter
        [InlineData("a=b", new[] { '=' }, new[] { "a", "b" })]
        // Escaped delimiter (odd backslashes)
        [InlineData(@"a\=b", new[] { '=' }, new[] { @"a\=b" })]
        // Even backslashes -> Delimiter remains unescaped
        [InlineData(@"a\\=b", new[] { '=' }, new[] { @"a\\", "b" })]
        // Multiple unescaped delimiters
        [InlineData("a=b=c", new[] { '=' }, new[] { "a", "b", "c" })]
        // Trailing delimiter
        [InlineData("a=", new[] { '=' }, new[] { "a", "" })]
        // Delimiter at index 0 -> empty first segment
        [InlineData("=a", new[] { '=' }, new[] { "", "a" })]
        // Odd run of three backslashes -> escaped delimiter
        [InlineData(@"a\\\=b", new[] { '=' }, new[] { @"a\\\=b" })]
        // Multiple variations of delimiters mixed together
        [InlineData(@"a=b\;c;d", new[] { '=', ';' }, new[] { "a", @"b\;c", "d" })]
        public void SplitByUnescapedDelimiters_ConsolidatedMatrix_VaryingDelimitersAndEscapes(string input, char[] delimiters, string[] expected)
        {
            // Arrange & Act
            var result = EscapedTokenizer.SplitByUnescapedDelimiters(input, delimiters);

            // Assert
            Assert.Equal(expected, result);
        }

        /// <summary>
        /// Validates that SplitByUnescapedDelimiters treats standard backslash-escaped
        /// CR and LF control characters as part of the token value rather than splitting records on them.
        /// </summary>
        [Fact]
        public void SplitByUnescapedDelimiters_KeepsEscapedControlLineBreaksInternal()
        {
            // Arrange
            string input = "KEY1\\=value1\\;contains\\\r\\\ncontinued;KEY2\\=value2";

            // Act
            var tokens = EscapedTokenizer.SplitByUnescapedDelimiters(input, EscapedTokenizer.EnvVarRecordDelimiters)
                .Where(t => !string.IsNullOrWhiteSpace(t))
                .ToList();

            // Assert
            Assert.Equal(2, tokens.Count);
            Assert.Equal("KEY1\\=value1\\;contains\\\r\\\ncontinued", tokens[0]);
            Assert.Equal("KEY2\\=value2", tokens[1]);
        }

        #endregion

        #region IndexOfUnescapedChar Tests

        /// <summary>
        /// Verifies that <see cref="EscapedTokenizer.IndexOfUnescapedChar"/> throws <see cref="ArgumentNullException"/>
        /// when input is null.
        /// </summary>
        [Fact]
        public void IndexOfUnescapedChar_NullInput_ThrowsArgumentNullException()
        {
            // Arrange & Act & Assert
            Assert.Throws<ArgumentNullException>(() => EscapedTokenizer.IndexOfUnescapedChar(null, '='));
        }

        /// <summary>
        /// Verifies that <see cref="EscapedTokenizer.IndexOfUnescapedChar"/> finds the correct index
        /// only when the character is not escaped.
        /// </summary>
        [Theory]
        [InlineData("a=b", '=', 1)]
        [InlineData("a\\=b", '=', -1)]
        [InlineData("a\\\\=b", '=', 3)]
        [InlineData("abc", '=', -1)]
        public void IndexOfUnescapedChar_BranchCoverage_ReturnsExpectedIndex(string input, char ch, int expected)
        {
            // Arrange & Act
            int result = EscapedTokenizer.IndexOfUnescapedChar(input, ch);

            // Assert
            Assert.Equal(expected, result);
        }

        /// <summary>
        /// Validates IndexOfUnescapedChar boundary evaluation rules, ensuring that a target character
        /// is ignored if it is preceded by an active escaping operator but detected normally otherwise.
        /// </summary>
        [Fact]
        public void IndexOfUnescapedChar_EscapedVsUnescapedTargets_LocatesCorrectIndex()
        {
            // Arrange
            string input = "PREFIX\\=HIDDEN=VALID_VALUE";

            // Act
            int index = EscapedTokenizer.IndexOfUnescapedChar(input, '=');

            // Assert
            Assert.Equal(14, index);
            Assert.Equal('=', input[index]);
        }

        #endregion

        #region IsEscapedAt Tests

        /// <summary>
        /// Verifies that <see cref="EscapedTokenizer.IsEscapedAt"/> throws <see cref="ArgumentNullException"/>
        /// when input is null.
        /// </summary>
        [Fact]
        public void IsEscapedAt_NullInput_ThrowsArgumentNullException()
        {
            // Arrange & Act & Assert
            Assert.Throws<ArgumentNullException>(() => EscapedTokenizer.IsEscapedAt(null, 0));
        }

        /// <summary>
        /// Verifies that <see cref="EscapedTokenizer.IsEscapedAt"/> evaluates backslash run length parity correctly
        /// to determine whether a character at a specific index is escaped.
        /// </summary>
        [Theory]
        [InlineData("a\"", 1, false)]       // No preceding backslash
        [InlineData("a\\\"", 2, true)]      // One backslash - escaped
        [InlineData("a\\\\\"", 3, false)]   // Two backslashes - unescaped
        [InlineData("\\\"", 1, true)]       // Run reaches index 0
        [InlineData("\"", 0, false)]        // Index 0, nothing before it
        public void IsEscapedAt_BackslashRunParity_ReturnsExpected(string input, int index, bool expected)
        {
            // Arrange & Act
            bool result = EscapedTokenizer.IsEscapedAt(input, index);

            // Assert
            Assert.Equal(expected, result);
        }

        #endregion

        #region Unescape Tests

        /// <summary>
        /// Verifies that <see cref="EscapedTokenizer.Unescape"/> handles null or empty inputs gracefully.
        /// </summary>
        [Theory]
        [InlineData(null, "")]
        [InlineData("", "")]
        public void Unescape_EmptyInput_ReturnsEmptyString(string input, string expected)
        {
            // Arrange & Act
            var result = EscapedTokenizer.Unescape(input);

            // Assert
            Assert.Equal(expected, result);
        }

        /// <summary>
        /// Verifies the fix for #1114, ensuring literal newlines and carriage returns
        /// preceded by an escape character have the escape backslash stripped.
        /// </summary>
        [Theory]
        [InlineData("val1\\;val2", "val1;val2")]
        [InlineData("val1\\=val2", "val1=val2")]
        [InlineData("val1\\\\val2", "val1\\val2")]
        [InlineData("val1\\\"val2", "val1\"val2")]
        [InlineData("line1\\\nline2", "line1\nline2")] // Literal backslash + actual LF
        [InlineData("line1\\\rline2", "line1\rline2")] // Literal backslash + actual CR
        [InlineData("ValueWith\\\r\\\nDoubleContinuation", "ValueWith\r\nDoubleContinuation")]
        public void Unescape_KnownEscapes_StripsBackslash(string input, string expected)
        {
            // Arrange & Act
            var result = EscapedTokenizer.Unescape(input);

            // Assert
            Assert.Equal(expected, result);
        }

        /// <summary>
        /// Verifies that backslashes followed by characters not in the unescape switch are preserved literally.
        /// </summary>
        [Theory]
        [InlineData("path\\to\\file", "path\\to\\file")]
        [InlineData("escape\\x", "escape\\x")]
        public void Unescape_UnknownEscapes_PreservesBackslash(string input, string expected)
        {
            // Arrange & Act
            var result = EscapedTokenizer.Unescape(input);

            // Assert
            Assert.Equal(expected, result);
        }

        /// <summary>
        /// Ensures that trailing escape symbols at the absolute bounds of an input boundary string
        /// fail closed and preserve the structural symbol literally instead of truncating or throwing out-of-bounds exceptions.
        /// </summary>
        [Theory]
        [InlineData("trailing\\", "trailing\\")]
        [InlineData("MalformedValue\\", "MalformedValue\\")]
        public void Unescape_TrailingBackslashAtStringBounds_PreservesBackslash(string input, string expected)
        {
            // Arrange & Act
            var result = EscapedTokenizer.Unescape(input);

            // Assert
            Assert.Equal(expected, result);
        }

        #endregion

        #region Delimiter / Unescape Parity Tests

        /// <summary>
        /// Verifies the containment invariant between <see cref="EscapedTokenizer.EnvVarRecordDelimiters"/>
        /// and the character set <see cref="EscapedTokenizer.Unescape"/> strips a backslash from.
        /// A delimiter is escapable so it can be kept inside a value; the split honours the escape, so
        /// Unescape has to strip that backslash. When the two sets diverge the value silently keeps a
        /// stray backslash - which is #1114 verbatim.
        /// </summary>
        [Fact]
        public void EveryRecordDelimiter_IsUnescapable()
        {
            // Arrange & Act & Assert
            foreach (char delimiter in EscapedTokenizer.EnvVarRecordDelimiters)
            {
                Assert.Equal(delimiter.ToString(), EscapedTokenizer.Unescape("\\" + delimiter));
            }

            // '=' is not a record delimiter but is the key/value separator IndexOfUnescapedChar honours,
            // so it carries the same requirement.
            Assert.Equal("=", EscapedTokenizer.Unescape("\\="));
        }

        /// <summary>
        /// Pins the contents of <see cref="EscapedTokenizer.EnvVarRecordDelimiters"/> so that adding a
        /// delimiter is a deliberate act: the author has to update this expectation, at which point
        /// <see cref="EveryRecordDelimiter_IsUnescapable"/> tells them whether Unescape needs the same
        /// character.
        /// </summary>
        [Fact]
        public void EnvVarRecordDelimiters_AreTheDocumentedThree()
        {
            // Arrange & Act & Assert
            Assert.Equal(new[] { ';', '\r', '\n' }, EscapedTokenizer.EnvVarRecordDelimiters);
        }

        #endregion
    }
}

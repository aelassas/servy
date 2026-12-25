using Microsoft.Extensions.Configuration;
using Servy.Core.Config;
using Servy.Core.Helpers;
using Servy.Core.UnitTests.Logging;
using Servy.Testing;

namespace Servy.Core.UnitTests.Helpers
{
    [Collection(LoggerCollection.Name)] // the clamping warnings are read back from the static Logger
    public class ConfigParserTests
    {
        public enum TestStatus
        {
            None = 0,
            Active = 1,
            Paused = 2
        }

        [Flags]
        public enum TestFlags
        {
            None = 0,
            A = 1,
            B = 2,
            Combined = 3
        }

        [Flags]
        public enum ULongFlagsEnum : ulong
        {
            None = 0UL,
            LowBit = 1UL,
            HighBit = 0x8000_0000_0000_0000UL // Exceeds long.MaxValue (9,223,372,036,854,775,807)
        }

        [Flags]
        public enum LongFlagsEnum : long
        {
            None = 0L,
            MemberOne = 1L,
            MemberTwo = 2L
        }

        public enum ByteBackedEnum : byte
        {
            None = 0,
            Member = 1
        }

        #region ParseInt Tests

        // Each input is exercised against more than one default, so a hardcoded fallback
        // cannot be mistaken for "the method returned defaultValue".
        [Theory]
        [InlineData(null, 10, 10)]
        [InlineData(null, -7, -7)]
        [InlineData("", 10, 10)]
        [InlineData("", 0, 0)]
        [InlineData("    ", 10, 10)]
        [InlineData("    ", int.MaxValue, int.MaxValue)]
        public void ParseInt_NullOrWhitespace_ReturnsDefault(string? input, int @default, int expected)
        {
            // Arrange & Act
            var result = ConfigParser.ParseInt(input, @default);

            // Assert
            Assert.Equal(expected, result);
        }

        [Fact]
        public void ParseInt_ValidInteger_ReturnsParsedValue()
        {
            // Arrange & Act
            var result = ConfigParser.ParseInt("42", 10);

            // Assert
            Assert.Equal(42, result);
        }

        [Fact]
        public void ParseInt_PaddedInput_ReturnsParsedValue()
        {
            // Arrange & Act
            var result = ConfigParser.ParseInt(" 42 ", 10);

            // Assert
            Assert.Equal(42, result);
        }

        [Theory]
        [InlineData("not-a-number", 10, 10)]
        [InlineData("not-a-number", -7, -7)]
        public void ParseInt_MalformedInput_ReturnsDefault(string input, int @default, int expected)
        {
            // Arrange & Act
            var result = ConfigParser.ParseInt(input, @default);

            // Assert
            Assert.Equal(expected, result);
        }

        #endregion

        #region ParseBool Tests

        // All three inputs are exercised in both polarities, as #3992 established for
        // ParseBool_InvalidInput: a single-polarity row cannot tell defaultValue apart from
        // a hardcoded return.
        [Theory]
        [InlineData(null, true, true)]
        [InlineData(null, false, false)]
        [InlineData("", true, true)]
        [InlineData("", false, false)]
        [InlineData("    ", true, true)]
        [InlineData("    ", false, false)]
        public void ParseBool_NullOrWhitespace_ReturnsDefault(string? input, bool @default, bool expected)
        {
            // Arrange & Act
            var result = ConfigParser.ParseBool(input, @default);

            // Assert
            Assert.Equal(expected, result);
        }

        [Theory]
        [InlineData("true", true)]
        [InlineData("True", true)]
        [InlineData("  TRUE  ", true)] // Verifies trimming behavior
        [InlineData("false", false)]
        [InlineData("False", false)]
        [InlineData("FALSE", false)]
        public void ParseBool_ValidStandardInput_ReturnsParsedValue(string input, bool expected)
        {
            // Arrange & Act
            var result = ConfigParser.ParseBool(input, !expected);

            // Assert
            Assert.Equal(expected, result);
        }

        [Theory]
        [InlineData("1", true)]
        [InlineData("yes", true)]
        [InlineData("Yes", true)]
        [InlineData("YES", true)]
        [InlineData("y", true)]
        [InlineData("Y", true)]
        [InlineData("on", true)]
        [InlineData("On", true)]
        [InlineData("ON", true)]
        [InlineData("0", false)]
        [InlineData("no", false)]
        [InlineData("No", false)]
        [InlineData("NO", false)]
        [InlineData("n", false)]
        [InlineData("N", false)]
        [InlineData("off", false)]
        [InlineData("Off", false)]
        [InlineData("OFF", false)]
        [InlineData("  yes  ", true)] // Verifies trimming on alias variants
        public void ParseBool_ValidSemanticAliases_ReturnsParsedValue(string input, bool expected)
        {
            // Arrange & Act
            var result = ConfigParser.ParseBool(input, !expected);

            // Assert
            Assert.Equal(expected, result);
        }

        [Theory]
        [InlineData("Maybe", true, true)]
        [InlineData("Maybe", false, false)]
        [InlineData("2", true, true)]
        [InlineData("none", false, false)]
        [InlineData("2", false, false)]
        [InlineData("none", true, true)]
        public void ParseBool_InvalidInput_ReturnsDefault(string input, bool @default, bool expected)
        {
            // Arrange & Act
            var result = ConfigParser.ParseBool(input, @default);

            // Assert
            Assert.Equal(expected, result);
        }

        #endregion

        #region ParseEnum (Numeric) Tests

        [Fact]
        public void ParseEnum_Int_Null_ReturnsDefault()
        {
            // Arrange & Act
            var result = ConfigParser.ParseEnum((int?)null, TestStatus.Paused);

            // Assert
            Assert.Equal(TestStatus.Paused, result);
        }

        [Fact]
        public void ParseEnum_Int_DefinedValue_ReturnsEnumMember()
        {
            // Arrange & Act
            var result = ConfigParser.ParseEnum(1, TestStatus.None);

            // Assert
            Assert.Equal(TestStatus.Active, result);
        }

        [Fact]
        public void ParseEnum_Int_UndefinedValue_ReturnsDefault()
        {
            // Arrange & Act
            var result = ConfigParser.ParseEnum(999, TestStatus.Paused);

            // Assert
            Assert.Equal(TestStatus.Paused, result);
        }

        [Theory]
        [InlineData(1, TestFlags.A)]
        [InlineData(3, TestFlags.Combined)]
        public void ParseEnum_Int_FlagsEnum_ValidValue_ReturnsParsedValue(int input, TestFlags expected)
        {
            // Arrange & Act
            var result = ConfigParser.ParseEnum(input, TestFlags.None);

            // Assert
            Assert.Equal(expected, result);
        }

        [Fact]
        public void ParseEnum_Int_FlagsEnum_UnmappedBits_ReturnsDefault()
        {
            // Arrange & Act
            var result = ConfigParser.ParseEnum(5, TestFlags.B);

            // Assert
            Assert.Equal(TestFlags.B, result);
        }

        [Fact]
        public void ParseEnum_Int_OverflowUnderlyingType_CatchesExceptionAndReturnsDefault()
        {
            // Arrange & Act
            var result = ConfigParser.ParseEnum(999, ByteBackedEnum.Member);

            // Assert
            Assert.Equal(ByteBackedEnum.Member, result);
        }

        #endregion

        #region ParseEnum (String) Tests

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("  ")]
        public void ParseEnum_String_NullOrWhitespace_ReturnsDefault(string? input)
        {
            // Arrange & Act
            var result = ConfigParser.ParseEnum(input, TestStatus.Paused);

            // Assert
            Assert.Equal(TestStatus.Paused, result);
        }

        [Theory]
        [InlineData("Active", TestStatus.Active)]
        [InlineData("active", TestStatus.Active)] // Case-insensitive check
        [InlineData("2", TestStatus.Paused)]      // Numeric string check
        public void ParseEnum_String_ValidInput_ReturnsParsedValue(string input, TestStatus expected)
        {
            // Arrange & Act
            var result = ConfigParser.ParseEnum(input, TestStatus.None);

            // Assert
            Assert.Equal(expected, result);
        }

        [Theory]
        [InlineData("A", TestFlags.A)]
        [InlineData("A, B", TestFlags.Combined)]
        [InlineData("1", TestFlags.A)]
        [InlineData("3", TestFlags.Combined)]
        public void ParseEnum_String_FlagsEnum_ValidInput_ReturnsParsedValue(string input, TestFlags expected)
        {
            // Arrange & Act
            var result = ConfigParser.ParseEnum(input, TestFlags.None);

            // Assert
            Assert.Equal(expected, result);
        }

        [Theory]
        [InlineData("5")]
        [InlineData("A, Invalid")]
        public void ParseEnum_String_FlagsEnum_UnmappedInput_ReturnsDefault(string input)
        {
            // Arrange & Act
            var result = ConfigParser.ParseEnum(input, TestFlags.B);

            // Assert
            Assert.Equal(TestFlags.B, result);
        }

        [Fact]
        public void ParseEnum_String_ULongFlagsEnum_ExceedingLongMax_UnmappedBits_ReturnsDefault()
        {
            // Arrange
            // 18446744073709551615 (0xFFFFFFFFFFFFFFFF) exceeds long.MaxValue and contains unmapped bits
            string unmappedULongString = "18446744073709551615";

            // Act
            var result = ConfigParser.ParseEnum(unmappedULongString, ULongFlagsEnum.None);

            // Assert
            Assert.Equal(ULongFlagsEnum.None, result);
        }

        [Fact]
        public void ParseEnum_String_ULongFlagsEnum_ExceedingLongMax_ValidValue_ReturnsParsedValue()
        {
            // Arrange
            // 9223372036854775808 (0x8000000000000000) exceeds long.MaxValue but is a valid defined member HighBit
            string validULongHighBitString = "9223372036854775808";

            // Act
            var result = ConfigParser.ParseEnum(validULongHighBitString, ULongFlagsEnum.None);

            // Assert
            Assert.Equal(ULongFlagsEnum.HighBit, result);
        }

        [Fact]
        public void ParseEnum_String_FlagsEnum_NegativeUnmappedInput_ReturnsDefault()
        {
            // Arrange & Act - unmapped negative value "-5" for a long-backed flags enum.
            // Both parse outcomes land on the default here: a rejected parse skips the block,
            // and an accepted one yields (LongFlagsEnum)(-5), whose ToString is the raw number,
            // so the flags parity check does not return early either. The assertion is therefore
            // blind to the culture the numeric parse runs under, and the culture scaffolding this
            // test used to carry described an axis it could not fail on.
            var result = ConfigParser.ParseEnum("-5", LongFlagsEnum.None);

            // Assert
            Assert.Equal(LongFlagsEnum.None, result);
        }

        [Theory]
        [InlineData("99")]
        [InlineData("999")]
        public void ParseEnum_String_UndefinedNumericInput_ReturnsDefault(string undefinedNumeric)
        {
            // Arrange & Act
            // Numeric values parse successfully but fail Enum.IsDefined verification, falling through to the default
            var result = ConfigParser.ParseEnum(undefinedNumeric, TestStatus.Paused);

            // Assert
            Assert.Equal(TestStatus.Paused, result);
        }

        [Fact]
        public void ParseEnum_String_MalformedText_ReturnsDefault()
        {
            // Arrange
            string malformedInput = "Banana";

            // Act
            // Non-numeric arbitrary text cannot be parsed by Enum.TryParse, executing the true malformed branch
            var result = ConfigParser.ParseEnum(malformedInput, TestStatus.Paused);

            // Assert
            Assert.Equal(TestStatus.Paused, result);
        }

        [Theory]
        [InlineData("Active, Paused")]
        [InlineData("Active, Active")]
        [InlineData("Active, 2")]
        public void ParseEnum_String_NonFlagsEnum_CommaSeparatedInput_ReturnsDefault(string commaSeparatedInput)
        {
            // Arrange
            var defaultValue = TestStatus.Paused;

            // Act
            // Enum.TryParse bitwise ORs comma-separated enum names even on non-Flags enums;
            // ConfigParser must reject comma-separated values for non-Flags enums to prevent unintended member mapping.
            var result = ConfigParser.ParseEnum(commaSeparatedInput, defaultValue);

            // Assert
            Assert.Equal(defaultValue, result);
        }

        #endregion

        #region GetConfigInt Tests

        [Fact]
        public void GetConfigInt_MissingKey_ReturnsDefault()
        {
            // Arrange
            var config = new ConfigurationBuilder()
                .AddInMemoryCollection()
                .Build();

            // Act
            var result = ConfigParser.GetConfigInt(config, "MissingKey", 10, 1, 100);

            // Assert
            Assert.Equal(10, result);
        }

        [Fact]
        public void GetConfigInt_ValidInRangeValue_ReturnsParsedValue()
        {
            // Arrange
            var settings = new Dictionary<string, string?>
            {
                { "RestartTimeoutSeconds", "30" }
            };
            var config = new ConfigurationBuilder()
                .AddInMemoryCollection(settings)
                .Build();

            // Act
            var result = ConfigParser.GetConfigInt(config, "RestartTimeoutSeconds", 10, 1, 60);

            // Assert
            Assert.Equal(30, result);
        }

        [Fact]
        public void GetConfigInt_MinBoundaryValue_ReturnsParsedValue()
        {
            // Arrange
            var settings = new Dictionary<string, string?>
            {
                { "ConsoleMaxLines", "10" }
            };
            var config = new ConfigurationBuilder()
                .AddInMemoryCollection(settings)
                .Build();

            // Act
            var result = ConfigParser.GetConfigInt(config, "ConsoleMaxLines", 100, 10, 10000);

            // Assert
            Assert.Equal(10, result);
        }

        [Fact]
        public void GetConfigInt_MaxBoundaryValue_ReturnsParsedValue()
        {
            // Arrange
            var settings = new Dictionary<string, string?>
            {
                { "ConsoleMaxLines", "10000" }
            };
            var config = new ConfigurationBuilder()
                .AddInMemoryCollection(settings)
                .Build();

            // Act
            var result = ConfigParser.GetConfigInt(config, "ConsoleMaxLines", 100, 10, 10000);

            // Assert
            Assert.Equal(10000, result);
        }

        [Fact]
        public void GetConfigInt_MalformedValue_ReturnsDefault()
        {
            // Arrange
            var settings = new Dictionary<string, string?>
            {
                { "RefreshIntervalInSeconds", "not-a-number" }
            };
            var config = new ConfigurationBuilder()
                .AddInMemoryCollection(settings)
                .Build();

            // Act
            var result = ConfigParser.GetConfigInt(config, "RefreshIntervalInSeconds", 5, 1, 60);

            // Assert
            Assert.Equal(5, result);
        }

        [Fact]
        public void GetConfigInt_BelowMin_ReturnsDefault()
        {
            // Arrange
            var settings = new Dictionary<string, string?>
            {
                { "ConsoleMaxLines", "0" }
            };
            var config = new ConfigurationBuilder()
                .AddInMemoryCollection(settings)
                .Build();

            // Act
            var result = ConfigParser.GetConfigInt(config, "ConsoleMaxLines", 100, 10, 10000);

            // Assert
            Assert.Equal(100, result);
        }

        [Fact]
        public void GetConfigInt_AboveMax_ReturnsDefault()
        {
            // Arrange
            var settings = new Dictionary<string, string?>
            {
                { "MaxBulkOperationParallelism", "100" }
            };
            var config = new ConfigurationBuilder()
                .AddInMemoryCollection(settings)
                .Build();

            // Act
            var result = ConfigParser.GetConfigInt(config, "MaxBulkOperationParallelism", 8, 1, 16);

            // Assert
            Assert.Equal(8, result);
        }

        [Theory]
        [InlineData(null, 10, null)]
        [InlineData("", 10, null)]
        [InlineData("10", 10, null)]
        [InlineData("0", 0, null)]
        [InlineData("50", 50, null)]
        [InlineData("-1", 0, "Configuration value '-1' for 'ConsoleMaxPausedServices' is out of the allowed range [0-50]. Using the nearest allowed value: 0.")]
        [InlineData("51", 50, "Configuration value '51' for 'ConsoleMaxPausedServices' is out of the allowed range [0-50]. Using the nearest allowed value: 50.")]
        [InlineData("many", 10, "Invalid integer value 'many' for ConsoleMaxPausedServices. Falling back to default: 10.")]
        public void GetConfigIntClamped_ConsoleMaxPausedServices_ClampsAndWarns(string? value, int expected, string? expectedWarning)
        {
            // Arrange
            var config = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?> { { "ConsoleMaxPausedServices", value } })
                .Build();

            // Act
            var captured = LogCapture.Run(() => ConfigParser.GetConfigIntClamped(config, "ConsoleMaxPausedServices",
                AppConfig.DefaultConsoleMaxPausedServices,
                AppConfig.MinConsoleMaxPausedServices,
                AppConfig.MaxConsoleMaxPausedServices));

            // Assert
            Assert.Equal(expected, captured.Result);
            if (expectedWarning == null)
                Assert.DoesNotContain("ConsoleMaxPausedServices", captured.Log);
            else
                Assert.Contains(expectedWarning, captured.Log);
        }

        [Theory]
        [InlineData(null, 10, null)]
        [InlineData("", 10, null)]
        [InlineData("10", 10, null)]
        [InlineData("0", 0, null)]
        [InlineData("50", 50, null)]
        [InlineData("-1", 0, "Configuration value '-1' for 'PerformanceMaxCachedServices' is out of the allowed range [0-50]. Using the nearest allowed value: 0.")]
        [InlineData("51", 50, "Configuration value '51' for 'PerformanceMaxCachedServices' is out of the allowed range [0-50]. Using the nearest allowed value: 50.")]
        [InlineData("many", 10, "Invalid integer value 'many' for PerformanceMaxCachedServices. Falling back to default: 10.")]
        public void GetConfigIntClamped_PerformanceMaxCachedServices_ClampsAndWarns(string? value, int expected, string? expectedWarning)
        {
            // Arrange
            var config = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?> { { "PerformanceMaxCachedServices", value } })
                .Build();

            // Act
            var captured = LogCapture.Run(() => ConfigParser.GetConfigIntClamped(config, "PerformanceMaxCachedServices",
                AppConfig.DefaultPerformanceMaxCachedServices,
                AppConfig.MinPerformanceMaxCachedServices,
                AppConfig.MaxPerformanceMaxCachedServices));

            // Assert
            Assert.Equal(expected, captured.Result);
            if (expectedWarning == null)
                Assert.DoesNotContain("PerformanceMaxCachedServices", captured.Log);
            else
                Assert.Contains(expectedWarning, captured.Log);
        }

        [Theory]
        [InlineData(null, 100, null)]
        [InlineData("", 100, null)]
        [InlineData("100", 100, null)]
        [InlineData("0", 0, null)]
        [InlineData("1000", 1000, null)]
        [InlineData("-1", 0, "Configuration value '-1' for 'DependenciesMaxCachedServices' is out of the allowed range [0-1000]. Using the nearest allowed value: 0.")]
        [InlineData("1001", 1000, "Configuration value '1001' for 'DependenciesMaxCachedServices' is out of the allowed range [0-1000]. Using the nearest allowed value: 1000.")]
        [InlineData("many", 100, "Invalid integer value 'many' for DependenciesMaxCachedServices. Falling back to default: 100.")]
        public void GetConfigIntClamped_DependenciesMaxCachedServices_ClampsAndWarns(string? value, int expected, string? expectedWarning)
        {
            // Arrange
            var config = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?> { { "DependenciesMaxCachedServices", value } })
                .Build();

            // Act
            var captured = LogCapture.Run(() => ConfigParser.GetConfigIntClamped(config, "DependenciesMaxCachedServices",
                AppConfig.DefaultDependenciesMaxCachedServices,
                AppConfig.MinDependenciesMaxCachedServices,
                AppConfig.MaxDependenciesMaxCachedServices));

            // Assert
            Assert.Equal(expected, captured.Result);
            if (expectedWarning == null)
                Assert.DoesNotContain("DependenciesMaxCachedServices", captured.Log);
            else
                Assert.Contains(expectedWarning, captured.Log);
        }

        #endregion
    }
}

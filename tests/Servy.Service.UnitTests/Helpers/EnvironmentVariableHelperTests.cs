using Servy.Core.Config;
using Servy.Core.EnvironmentVariables;
using Servy.Service.Helpers;
using Servy.Testing;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Xunit;

namespace Servy.Service.UnitTests.Helpers
{
    [Collection(SequentialEnvTestsCollection.Name)]
    public class EnvironmentVariableHelperTests : IDisposable
    {
        // Tracks temporarily modified OS environment variables and their exact original value to restore them precisely after each test pass
        private readonly Dictionary<string, string> _originalOsVars = new Dictionary<string, string>();

        public void Dispose()
        {
            // Cleanup OS environment state to ensure pristine, deterministic runs for subsequent tests
            foreach (var kvp in _originalOsVars)
            {
                Environment.SetEnvironmentVariable(kvp.Key, kvp.Value); // Supplying the original value (or null) safely restores state mutations
            }
        }

        private void SetTempOsVariable(string name, string value)
        {
            if (!_originalOsVars.ContainsKey(name))
            {
                _originalOsVars[name] = Environment.GetEnvironmentVariable(name);
            }
            Environment.SetEnvironmentVariable(name, value);
        }

        #region Input Guards & Null Handling

        [Fact]
        public void ExpandEnvironmentVariables_NullList_ReturnsSystemVariables()
        {
            // Arrange & Act
            var expanded = EnvironmentVariableHelper.ExpandEnvironmentVariables(null, allowOverriddenRuntimeVars: false);

            // Assert
            Assert.NotNull(expanded);
            Assert.True(expanded.ContainsKey("PATH"));
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        public void ExpandEnvironmentVariables_String_NullOrEmptyInput_ReturnsAsIs(string input)
        {
            // Arrange
            var dict = new Dictionary<string, string>();

            // Act
            var result = EnvironmentVariableHelper.ExpandEnvironmentVariables(input, dict);

            // Assert
            Assert.Equal(input, result);
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        public void ExpandWithDictionary_NullOrEmptyValue_ReturnsAsIs(string value)
        {
            // Arrange
            var dict = new Dictionary<string, string>
            {
                { "VAR", "Val" }
            };

            // Act
            var result = EnvironmentVariableHelper.ExpandWithDictionary(value, dict);

            // Assert
            Assert.Equal(value, result);
        }

        [Fact]
        public void ExpandWithDictionary_DictionaryContainsEmptyKeyEntry_EntryIsSkippedAndOtherEntriesStillExpand()
        {
            // Arrange - a dictionary accepts an empty string as a key (only null throws), so the
            // internal method has to defend its own contract against a caller that skips the name filter.
            var dict = new Dictionary<string, string>
            {
                { "", "should-be-skipped" },
                { "FOO", "bar" }
            };

            // Act - the "%%" in the input is exactly what the empty key's token would match if it were not skipped
            var result = EnvironmentVariableHelper.ExpandWithDictionary("%%-%FOO%-x", dict);

            // Assert - the empty-key entry substitutes nothing and the remaining entries still expand
            Assert.Equal("%%-bar-x", result);
        }

        [Fact]
        public void ExpandEnvironmentVariables_EmptyOrWhitespaceCustomNames_AreIgnored()
        {
            // Arrange
            var vars = new List<EnvironmentVariable>
            {
                new EnvironmentVariable { Name = "", Value = "Empty" },
                new EnvironmentVariable { Name = "    ", Value = "Whitespace" },
                new EnvironmentVariable { Name = null, Value = "Null" },
                new EnvironmentVariable { Name = "GOOD_VAR", Value = "KeptValue" },   // positive control
            };

            // Act
            var expanded = EnvironmentVariableHelper.ExpandEnvironmentVariables(vars, allowOverriddenRuntimeVars: false);

            // Assert - the malformed entries are dropped ...
            Assert.False(expanded.ContainsKey(""));
            Assert.False(expanded.ContainsKey("    "));
            Assert.DoesNotContain(expanded.Values, v => v == "Empty" || v == "Whitespace" || v == "Null");

            // ... and everything else survives
            Assert.Equal("KeptValue", expanded["GOOD_VAR"]);
            Assert.True(expanded.ContainsKey("PATH"));
        }

        [Fact]
        public void ExpandEnvironmentVariables_EmptyValueCustomVariable_ExpandsReferencesToEmptyString()
        {
            // Arrange
            var vars = new List<EnvironmentVariable>
            {
                new EnvironmentVariable { Name = "EMPTY_VAR", Value = "" },
                new EnvironmentVariable { Name = "USES_EMPTY", Value = "pre%EMPTY_VAR%post" }
            };

            // Act
            var expanded = EnvironmentVariableHelper.ExpandEnvironmentVariables(vars, allowOverriddenRuntimeVars: false);

            // Assert
            Assert.Equal(string.Empty, expanded["EMPTY_VAR"]);
            Assert.Equal("prepost", expanded["USES_EMPTY"]);
        }

        [Fact]
        public void ExpandEnvironmentVariables_NullValueCustomVariable_IsKeptButNotSubstituted()
        {
            // Arrange
            var vars = new List<EnvironmentVariable>
            {
                new EnvironmentVariable { Name = "NULL_VAR", Value = null },
                new EnvironmentVariable { Name = "USES_NULL", Value = "pre%NULL_VAR%post" }
            };

            // Act
            var expanded = EnvironmentVariableHelper.ExpandEnvironmentVariables(vars, allowOverriddenRuntimeVars: false);

            // Assert
            // Verify that the null-valued variable is skipped as a substitution source (reference remains literal)...
            Assert.Contains("%NULL_VAR%", expanded["USES_NULL"]);

            // ...and that the variable entry itself is retained in the dictionary with a null value.
            Assert.True(expanded.ContainsKey("NULL_VAR"));
            Assert.Null(expanded["NULL_VAR"]);
        }

        #endregion

        #region Standard Expansion Paths

        [Fact]
        public void ExpandEnvironmentVariables_ShouldExpandSystemVariable()
        {
            // Arrange
            var vars = new List<EnvironmentVariable>();
            string osSystemRoot = Environment.GetEnvironmentVariable("SystemRoot");
            Assert.False(string.IsNullOrEmpty(osSystemRoot), "Precondition failed: SystemRoot OS variable is not set.");

            // Act
            var expanded = EnvironmentVariableHelper.ExpandEnvironmentVariables(vars, allowOverriddenRuntimeVars: false);
            string result = EnvironmentVariableHelper.ExpandEnvironmentVariables("%SystemRoot%", expanded);

            // Assert
            Assert.Equal(osSystemRoot, expanded["SystemRoot"], ignoreCase: true);   // dictionary matches the OS
            Assert.Equal(osSystemRoot, result, ignoreCase: true);                   // string overload matches the OS
        }

        [Fact]
        public void ExpandEnvironmentVariables_ShouldIncludeCustomVariable()
        {
            // Arrange
            var vars = new List<EnvironmentVariable>
            {
                new EnvironmentVariable { Name = "MY_VAR", Value = "HelloWorld" }
            };

            // Act
            var expanded = EnvironmentVariableHelper.ExpandEnvironmentVariables(vars, allowOverriddenRuntimeVars: false);

            // Assert
            Assert.Equal("HelloWorld", expanded["MY_VAR"]);
        }

        [Fact]
        public void ExpandEnvironmentVariables_ShouldExpandCustomVariableReference()
        {
            // Arrange
            var vars = new List<EnvironmentVariable>
            {
                new EnvironmentVariable { Name = "LOG_DIR", Value = "C:\\Logs" },
                new EnvironmentVariable { Name = "APP_HOME", Value = "%LOG_DIR%\\bin" }
            };

            // Act
            var expanded = EnvironmentVariableHelper.ExpandEnvironmentVariables(vars, allowOverriddenRuntimeVars: false);

            // Assert
            Assert.Equal("C:\\Logs", expanded["LOG_DIR"]);
            Assert.Equal("C:\\Logs\\bin", expanded["APP_HOME"]);
        }

        [Fact]
        public void ExpandEnvironmentVariables_ReferenceInADifferentCase_IsExpandedByBothOverloads()
        {
            // Arrange - environment variable names ignore case on Windows
            var vars = new List<EnvironmentVariable>
            {
                new EnvironmentVariable { Name = "SERVY_TEST_LOG_DIR", Value = "C:\\Logs" },
                new EnvironmentVariable { Name = "SERVY_TEST_APP_HOME", Value = "%servy_test_log_dir%\\bin" }
            };

            // Act
            var expanded = EnvironmentVariableHelper.ExpandEnvironmentVariables(vars, allowOverriddenRuntimeVars: false);
            string result = EnvironmentVariableHelper.ExpandEnvironmentVariables("--log %Servy_Test_Log_Dir%", expanded);

            // Assert
            Assert.Equal("C:\\Logs\\bin", expanded["SERVY_TEST_APP_HOME"]);
            Assert.Equal("--log C:\\Logs", result);
        }

        [Fact]
        public void ExpandEnvironmentVariables_CustomRefToVarHoldingSystemPlaceholder_ResolvesFully()
        {
            // Arrange
            var vars = new List<EnvironmentVariable>
            {
                new EnvironmentVariable { Name = "LOG_DIR", Value = "%ProgramData%\\Servy\\logs" },
                new EnvironmentVariable { Name = "APP_HOME", Value = "%LOG_DIR%\\bin" }
            };

            // Act
            var expanded = EnvironmentVariableHelper.ExpandEnvironmentVariables(vars, allowOverriddenRuntimeVars: false);

            // Assert
            var programData = Environment.GetEnvironmentVariable("ProgramData");
            Assert.Equal($"{programData}\\Servy\\logs", expanded["LOG_DIR"]);
            Assert.Equal($"{programData}\\Servy\\logs\\bin", expanded["APP_HOME"]);
        }

        [Fact]
        public void ExpandEnvironmentVariables_InjectedSystemPlaceholderInADifferentCase_StillExpands()
        {
            // Arrange - SERVY_TEST_APP_HOME gets the system placeholder through SERVY_TEST_LOG_DIR
            SetTempOsVariable("SERVY_TEST_SYSTEM_DIR", "C:\\Data");
            var vars = new List<EnvironmentVariable>
            {
                new EnvironmentVariable { Name = "SERVY_TEST_LOG_DIR", Value = "%servy_test_system_dir%\\logs" },
                new EnvironmentVariable { Name = "SERVY_TEST_APP_HOME", Value = "%SERVY_TEST_LOG_DIR%\\bin" }
            };

            // Act
            var expanded = EnvironmentVariableHelper.ExpandEnvironmentVariables(vars, allowOverriddenRuntimeVars: false);

            // Assert
            Assert.Equal("C:\\Data\\logs\\bin", expanded["SERVY_TEST_APP_HOME"]);
        }

        [Fact]
        public void ExpandEnvironmentVariables_ShouldExpandMixedSystemAndCustomVariables()
        {
            // Arrange
            var vars = new List<EnvironmentVariable>
            {
                new EnvironmentVariable { Name = "MY_TEMP", Value = "%TEMP%\\MyApp" }
            };

            // Act
            var expanded = EnvironmentVariableHelper.ExpandEnvironmentVariables(vars, allowOverriddenRuntimeVars: false);
            string expected = Environment.GetEnvironmentVariable("TEMP") + "\\MyApp";

            // Assert
            Assert.Equal(expected, expanded["MY_TEMP"]);
        }

        [Fact]
        public void ExpandEnvironmentVariables_ShouldLeaveUnresolvedVariablesAsIs()
        {
            // Arrange
            var vars = new List<EnvironmentVariable>
            {
                new EnvironmentVariable { Name = "BROKEN", Value = "%DOES_NOT_EXIST%\\foo" }
            };

            // Act
            var expanded = EnvironmentVariableHelper.ExpandEnvironmentVariables(vars, allowOverriddenRuntimeVars: false);

            // Assert
            Assert.Contains("%DOES_NOT_EXIST%", expanded["BROKEN"]);
        }

        [Fact]
        public void ExpandEnvironmentVariables_InputString_ShouldExpandCorrectly()
        {
            // Arrange
            var vars = new List<EnvironmentVariable>
            {
                new EnvironmentVariable { Name = "APP_HOME", Value = "C:\\MyApp" }
            };

            var expanded = EnvironmentVariableHelper.ExpandEnvironmentVariables(vars, allowOverriddenRuntimeVars: false);

            // Act
            string input = "%APP_HOME%\\data";
            string result = EnvironmentVariableHelper.ExpandEnvironmentVariables(input, expanded);

            // Assert
            Assert.Equal("C:\\MyApp\\data", result);
        }

        [Fact]
        public void ExpandEnvironmentVariables_ReplacedSystemVariableReachedThroughAnotherVariable_UsesTheConfiguredValue()
        {
            // Arrange - SERVY_TEST_ROOT exists in the system and is replaced; LEAF reaches it through MIDDLE,
            // and ROOT is listed first, so only a second pass can substitute it in LEAF
            SetTempOsVariable("SERVY_TEST_ROOT", "C:\\Inherited");
            var vars = new List<EnvironmentVariable>
            {
                new EnvironmentVariable { Name = "SERVY_TEST_ROOT", Value = "C:\\Configured" },
                new EnvironmentVariable { Name = "SERVY_TEST_LEAF", Value = "%SERVY_TEST_MIDDLE%\\bin" },
                new EnvironmentVariable { Name = "SERVY_TEST_MIDDLE", Value = "%SERVY_TEST_ROOT%\\app" }
            };

            // Act
            var expanded = EnvironmentVariableHelper.ExpandEnvironmentVariables(vars, allowOverriddenRuntimeVars: false);

            // Assert
            Assert.Equal("C:\\Configured\\app", expanded["SERVY_TEST_MIDDLE"]);
            Assert.Equal("C:\\Configured\\app\\bin", expanded["SERVY_TEST_LEAF"]);
        }

        #endregion

        #region Percent Escaping (%%) Paths

        [Fact]
        public void ExpandEnvironmentVariables_DoublePercent_CollapsesToSinglePercent()
        {
            // Arrange
            var vars = new List<EnvironmentVariable>
            {
                new EnvironmentVariable { Name = "PROFIT_MARGIN", Value = "100%%" }
            };

            // Act
            var expanded = EnvironmentVariableHelper.ExpandEnvironmentVariables(vars, allowOverriddenRuntimeVars: false);

            // Assert
            // The literal '%%' should be safely decoded back to '%' after expansion passes.
            Assert.Equal("100%", expanded["PROFIT_MARGIN"]);
        }

        [Fact]
        public void ExpandEnvironmentVariables_DoublePercent_PreventsVariableExpansion()
        {
            // Arrange
            var vars = new List<EnvironmentVariable>
            {
                new EnvironmentVariable { Name = "LITERAL_TEMP", Value = "%%TEMP%%" }
            };

            // Act
            var expanded = EnvironmentVariableHelper.ExpandEnvironmentVariables(vars, allowOverriddenRuntimeVars: false);

            // Assert
            // The double percent should collapse to a single percent, leaving the literal placeholder intact
            // rather than expanding it to the system TEMP path.
            Assert.Equal("%TEMP%", expanded["LITERAL_TEMP"]);
        }

        [Fact]
        public void ExpandEnvironmentVariables_InputString_HandlesMixedEscapedAndUnescapedPercents()
        {
            // Arrange
            var vars = new List<EnvironmentVariable>
            {
                new EnvironmentVariable { Name = "MY_CUSTOM", Value = "Value" }
            };
            var expanded = EnvironmentVariableHelper.ExpandEnvironmentVariables(vars, allowOverriddenRuntimeVars: false);

            // Act
            // Tests an escaped 100%, an escaped variable marker, and a live variable marker side-by-side
            string input = "100%% of %%MY_CUSTOM%% is %MY_CUSTOM%";
            string result = EnvironmentVariableHelper.ExpandEnvironmentVariables(input, expanded);

            // Assert
            Assert.Equal("100% of %MY_CUSTOM% is Value", result);
        }

        [Fact]
        public void ExpandEnvironmentVariables_InjectedLiteralPercentVar_PreventsOSReExpansion()
        {
            // Arrange
            // User sets a custom variable to literally equal "%PATH%" using the escape sequence
            var vars = new List<EnvironmentVariable>
            {
                new EnvironmentVariable { Name = "CUSTOM_LITERAL", Value = "%%PATH%%" }
            };
            var expandedEnv = EnvironmentVariableHelper.ExpandEnvironmentVariables(vars, allowOverriddenRuntimeVars: false);

            // Verify the dictionary baseline is correct: contains literal "%PATH%"
            Assert.Equal("%PATH%", expandedEnv["CUSTOM_LITERAL"]);

            // Act
            // Reference that custom variable inside an input string template.
            // The string overload should substitute "%CUSTOM_LITERAL%" with "%PATH%",
            // but MUST NOT allow the underlying OS layer to expand "%PATH%" into the full system path string.
            string input = "Value=%CUSTOM_LITERAL%";
            string result = EnvironmentVariableHelper.ExpandEnvironmentVariables(input, expandedEnv);

            // Assert
            Assert.Equal("Value=%PATH%", result);
        }

        [Fact]
        public void ExpandEnvironmentVariables_InjectedLiteralPercentVar_MaintainsSystemPlaceholderResolution()
        {
            // Arrange
            // Set up a custom environment variable containing an escaped system variable name
            // sitting right next to an unescaped, live cross-referenced system placeholder.
            var vars = new List<EnvironmentVariable>
            {
                new EnvironmentVariable { Name = "MIXED_BAG", Value = "Escaped=%%SystemRoot%%, Real=%SystemRoot%" }
            };
            var expandedEnv = EnvironmentVariableHelper.ExpandEnvironmentVariables(vars, allowOverriddenRuntimeVars: false);

            // Act
            string input = "Result->%MIXED_BAG%";
            string result = EnvironmentVariableHelper.ExpandEnvironmentVariables(input, expandedEnv);

            // Assert
            string expectedSystemRoot = Environment.GetEnvironmentVariable("SystemRoot") ?? "C:\\Windows";
            string expectedString = $"Result->Escaped=%SystemRoot%, Real={expectedSystemRoot}";

            Assert.Equal(expectedString, result);
        }

        [Fact]
        public void ExpandEnvironmentVariables_InjectedLiteralPercentContent_DoesNotTriggerOsReExpansion()
        {
            // Arrange: Tests Issue #2300
            // We set up a custom variable that evaluates to a literal '%'.
            // When referenced inside another variable surrounding a real system variable keyword,
            // the resulting literal token sequence (e.g., %SystemRoot%) must NOT be expanded
            // by the Step 4 OS-level execution layer.
            string systemRootValue = Environment.GetEnvironmentVariable("SystemRoot");
            Assert.False(string.IsNullOrEmpty(systemRootValue), "Precondition failed: SystemRoot OS variable is not set.");

            var vars = new List<EnvironmentVariable>
            {
                new EnvironmentVariable { Name = "PERCENT", Value = "%" },
                new EnvironmentVariable { Name = "LITERAL_MSG", Value = "%PERCENT%SystemRoot%PERCENT%" }
            };

            // Act
            var expanded = EnvironmentVariableHelper.ExpandEnvironmentVariables(vars, allowOverriddenRuntimeVars: false);

            // Assert
            string resultValue = expanded["LITERAL_MSG"];

            // SSoT Parity Validation: The dictionary-builder must match the string-overload behavior.
            // The literal string text '%SystemRoot%' should remain completely intact as a user literal,
            // instead of aggressively expanding into the machine's actual system directory path (e.g., C:\Windows).
            Assert.Equal("%SystemRoot%", resultValue);
            Assert.NotEqual(systemRootValue, resultValue);
        }

        [Fact]
        public void ExpandEnvironmentVariables_SystemValueHoldingAPlaceholder_IsInsertedLiterally()
        {
            // Arrange - Windows expands one level only, so the placeholder inside the system value stays text
            SetTempOsVariable("SERVY_TEST_INNER", "C:\\Inner");
            SetTempOsVariable("SERVY_TEST_OUTER", "%SERVY_TEST_INNER%\\logs");
            var vars = new List<EnvironmentVariable>
            {
                new EnvironmentVariable { Name = "SERVY_TEST_TARGET", Value = "%SERVY_TEST_OUTER%\\app" }
            };

            // Act
            var expanded = EnvironmentVariableHelper.ExpandEnvironmentVariables(vars, allowOverriddenRuntimeVars: false);

            // Assert
            Assert.Equal("%SERVY_TEST_INNER%\\logs\\app", expanded["SERVY_TEST_TARGET"]);
        }

        #endregion

        #region Self-Referencing and Cycle Paths

        [Fact]
        public void ExpandEnvironmentVariables_DirectCircularReference_SafelyLeavesPlaceholders()
        {
            // Arrange: Tests Issue #2024
            var vars = new List<EnvironmentVariable>
            {
                new EnvironmentVariable { Name = "CYCLE_A", Value = "%CYCLE_B%" },
                new EnvironmentVariable { Name = "CYCLE_B", Value = "%CYCLE_A%" }
            };

            // Act
            var expanded = EnvironmentVariableHelper.ExpandEnvironmentVariables(vars, allowOverriddenRuntimeVars: false);

            // Assert
            // The fixed-point engine safely halts and leaves the unresolvable macro boundaries intact.
            // Due to isolated snapshot routing, each variable cleanly retains its fallback cycle token state.
            Assert.Equal("%CYCLE_A%", expanded["CYCLE_A"]);
            Assert.Equal("%CYCLE_B%", expanded["CYCLE_B"]);
        }

        [Fact]
        public void ExpandEnvironmentVariables_ShouldHandleSelfReferencingVariableGracefully_WhenNoOsValueExists()
        {
            // Arrange
            var vars = new List<EnvironmentVariable>
            {
                new EnvironmentVariable { Name = "NO_OS_VAR", Value = "%NO_OS_VAR%;\\bin" }
            };

            // Act
            var expanded = EnvironmentVariableHelper.ExpandEnvironmentVariables(vars, allowOverriddenRuntimeVars: false);

            // Assert
            // The self-referencing token should be skipped and remain safely intact in the string,
            // since there is no inherited OS value to append it to.
            Assert.Equal("%NO_OS_VAR%;\\bin", expanded["NO_OS_VAR"]);
        }

        [Fact]
        public void ExpandEnvironmentVariables_SelfReference_AppendsToInheritedOsValue()
        {
            // Arrange
            string osVarName = "TEST_OS_APPEND_PATH";
            SetTempOsVariable(osVarName, "C:\\BaseOSPath");

            var vars = new List<EnvironmentVariable>
            {
                new EnvironmentVariable { Name = osVarName, Value = $"%{osVarName}%;\\MyTools" }
            };

            // Act
            var expanded = EnvironmentVariableHelper.ExpandEnvironmentVariables(vars, allowOverriddenRuntimeVars: false);

            // Assert
            Assert.Equal("C:\\BaseOSPath;\\MyTools", expanded[osVarName]);
        }

        [Fact]
        public void ExpandEnvironmentVariables_SelfReference_DependentVariablesResolveCorrectly()
        {
            // Arrange
            // This tests the `else` block in the double-append prevention logic,
            // ensuring that if variable B depends on a self-referencing variable A,
            // variable B gets the fully resolved replacement string.
            string osVarName = "TEST_CORE_VAR";
            SetTempOsVariable(osVarName, "C:\\Inherited");

            var vars = new List<EnvironmentVariable>
            {
                new EnvironmentVariable { Name = osVarName, Value = $"%{osVarName}%\\Child" },
                new EnvironmentVariable { Name = "DEPENDENT_VAR", Value = $"%{osVarName}%\\Grandchild" }
            };

            // Act
            var expanded = EnvironmentVariableHelper.ExpandEnvironmentVariables(vars, allowOverriddenRuntimeVars: false);

            // Assert
            Assert.Equal("C:\\Inherited\\Child", expanded[osVarName]);
            Assert.Equal("C:\\Inherited\\Child\\Grandchild", expanded["DEPENDENT_VAR"]);
        }

        [Theory]
        [InlineData("SERVY_TEST_SELF_REF")]
        [InlineData("servy_test_self_ref")]   // the variable names itself in another case
        public void ExpandEnvironmentVariables_DependentOfASelfReference_InsertsTheInheritedValueLiterally(string selfReference)
        {
            // Arrange - "$$" is a substitution pattern in a regex replacement string, and must stay as it is
            const string name = "SERVY_TEST_SELF_REF";
            SetTempOsVariable(name, "C:\\Share$$");
            var vars = new List<EnvironmentVariable>
            {
                new EnvironmentVariable { Name = name, Value = $"%{selfReference}%\\Child" },
                new EnvironmentVariable { Name = "SERVY_TEST_DEPENDENT", Value = $"%{name}%\\Grandchild" }
            };

            // Act
            var expanded = EnvironmentVariableHelper.ExpandEnvironmentVariables(vars, allowOverriddenRuntimeVars: false);

            // Assert
            Assert.Equal("C:\\Share$$\\Child", expanded[name]);
            Assert.Equal("C:\\Share$$\\Child\\Grandchild", expanded["SERVY_TEST_DEPENDENT"]);
        }

        [Fact]
        public void ExpandEnvironmentVariables_ShouldHandleIndirectCircularReferencesGracefully()
        {
            // Arrange
            var vars = new List<EnvironmentVariable>
            {
                new EnvironmentVariable { Name = "A", Value = "%B%_suffix" },
                new EnvironmentVariable { Name = "B", Value = "prefix_%C%" },
                new EnvironmentVariable { Name = "C", Value = "foo_%A%" },
            };

            // Act
            var expanded = EnvironmentVariableHelper.ExpandEnvironmentVariables(vars, allowOverriddenRuntimeVars: false);

            // Assert
            // Pin down the precise literal values generated by the single-pass
            // security-masking architecture instead of a loose check. This guarantees any changes
            // to the core expansion/protection loop behavior will be explicitly tracked.
            Assert.Equal("prefix_%C%_suffix", expanded["A"]);
            Assert.Equal("prefix_foo_%A%", expanded["B"]);
            Assert.Equal("foo_%B%_suffix", expanded["C"]);
        }

        [Fact]
        public void ExpandEnvironmentVariables_SelfReferenceWithNoOsValue_WarnsOncePerVariable()
        {
            // Arrange: Tests Issue #6035 - the warning used to be emitted once per custom variable per
            // expansion pass, so a single mis-specified variable produced one identical line per sibling.
            var vars = new List<EnvironmentVariable>
            {
                new EnvironmentVariable { Name = "CYCLE_ONCE_VAR", Value = "%CYCLE_ONCE_VAR%;\\bin" },
                new EnvironmentVariable { Name = "SIBLING_ONE", Value = "one" },
                new EnvironmentVariable { Name = "SIBLING_TWO", Value = "%SIBLING_ONE%_two" },
                new EnvironmentVariable { Name = "SIBLING_THREE", Value = "%SIBLING_TWO%_three" },
                new EnvironmentVariable { Name = "SIBLING_FOUR", Value = "%SIBLING_THREE%_four" },
                new EnvironmentVariable { Name = "SIBLING_FIVE", Value = "%SIBLING_FOUR%_five" }
            };

            // Act
            string log = CaptureExpansionLog(() => EnvironmentVariableHelper.ExpandEnvironmentVariables(vars, allowOverriddenRuntimeVars: false));

            // Assert
            int warnings = CountOccurrences(log, "Direct cycle detected for variable 'CYCLE_ONCE_VAR'");
            Assert.Equal(1, warnings);

            // None of the five siblings refers to itself, so the line above is the only one
            Assert.Equal(1, CountOccurrences(log, "Direct cycle detected"));
        }

        [Fact]
        public void ExpandEnvironmentVariables_SelfReferenceWithInheritedOsValue_AppendsWithoutACycleWarning()
        {
            // Arrange
            const string name = "SERVY_TEST_APPEND_NO_WARNING";
            SetTempOsVariable(name, "C:\\BaseOSPath");
            var vars = new List<EnvironmentVariable>
            {
                new EnvironmentVariable { Name = name, Value = $"%{name}%;\\MyTools" }
            };
            Dictionary<string, string> expanded = null;

            // Act
            string log = CaptureExpansionLog(() => expanded = EnvironmentVariableHelper.ExpandEnvironmentVariables(vars, allowOverriddenRuntimeVars: false));

            // Assert
            Assert.Equal("C:\\BaseOSPath;\\MyTools", expanded[name]);
            Assert.DoesNotContain("Direct cycle detected", log);
        }

        [Fact]
        public void ExpandEnvironmentVariables_SelfReferenceInADifferentCase_WarnsAndLeavesThePlaceholder()
        {
            // Arrange
            var vars = new List<EnvironmentVariable>
            {
                new EnvironmentVariable { Name = "Cycle_Case_Var", Value = "%CYCLE_CASE_VAR%;\\bin" }
            };
            Dictionary<string, string> expanded = null;

            // Act
            string log = CaptureExpansionLog(() => expanded = EnvironmentVariableHelper.ExpandEnvironmentVariables(vars, allowOverriddenRuntimeVars: false));

            // Assert
            Assert.Equal(1, CountOccurrences(log, "Direct cycle detected for variable 'Cycle_Case_Var'"));
            Assert.Equal("%CYCLE_CASE_VAR%;\\bin", expanded["Cycle_Case_Var"]);
        }

        /// <summary>
        /// Runs <paramref name="act"/> with the static logger redirected into a private temporary directory
        /// and returns what it wrote. The direct-cycle diagnosis has no return value, so its log output
        /// is the only thing a test can observe.
        /// </summary>
        /// <param name="act">The call under test.</param>
        /// <returns>The captured log text.</returns>
        private static string CaptureExpansionLog(Action act)
        {
            return LogCapture.Run(() => { act(); });
        }

        private static int CountOccurrences(string haystack, string needle)
        {
            int count = 0;
            int index = haystack.IndexOf(needle, StringComparison.Ordinal);

            while (index >= 0)
            {
                count++;
                index = haystack.IndexOf(needle, index + needle.Length, StringComparison.Ordinal);
            }

            return count;
        }

        #endregion

        #region Security and Protected Variables

        [Fact]
        public void ExpandEnvironmentVariables_ShouldBlockProtectedVariableOverride()
        {
            // Arrange
            string systemPath = Environment.GetEnvironmentVariable("PATH");
            var vars = new List<EnvironmentVariable>
            {
                // Attempting to hijack the PATH
                new EnvironmentVariable { Name = "PATH", Value = "C:\\Attacker\\Bin" }
            };

            // Act
            var expanded = EnvironmentVariableHelper.ExpandEnvironmentVariables(vars, allowOverriddenRuntimeVars: false);

            // Assert
            // The custom value should be ignored; the system value must remain intact.
            Assert.NotEqual("C:\\Attacker\\Bin", expanded["PATH"]);
            Assert.Equal(systemPath, expanded["PATH"]);
        }

        [Fact]
        public void ExpandEnvironmentVariables_ShouldBeCaseInsensitiveForProtectedVariables()
        {
            // Arrange
            string systemComSpec = Environment.GetEnvironmentVariable("COMSPEC");
            string systemPath = Environment.GetEnvironmentVariable("PATH");
            string systemProfiler = Environment.GetEnvironmentVariable("COR_PROFILER");

            var vars = new List<EnvironmentVariable>
            {
                // Attempting to bypass the block framework using scrambled character casings
                new EnvironmentVariable { Name = "pAtH", Value = "C:\\Malicious" },
                new EnvironmentVariable { Name = "comspec", Value = "C:\\Malicious\\cmd.exe" },
                new EnvironmentVariable { Name = "cor_PROFILER", Value = "{EVIL-GUID}" }
            };

            // Act
            var expanded = EnvironmentVariableHelper.ExpandEnvironmentVariables(vars, allowOverriddenRuntimeVars: false);

            // Assert
            // Verify rejection of malicious values
            Assert.NotEqual("C:\\Malicious", expanded["PATH"]);
            Assert.NotEqual("C:\\Malicious\\cmd.exe", expanded["COMSPEC"]);

            // Verify that scrambled-case injection for COR_PROFILER is blocked across all casing keys
            Assert.False(expanded.TryGetValue("cor_PROFILER", out var customProfiler) && customProfiler == "{EVIL-GUID}");
            if (expanded.TryGetValue("COR_PROFILER", out var profilerVal))
            {
                Assert.NotEqual("{EVIL-GUID}", profilerVal);
                Assert.Equal(systemProfiler, profilerVal);
            }
            else
            {
                Assert.Null(systemProfiler);
            }

            // Verify true underlying system configuration value preservation (Symmetric Verification)
            Assert.Equal(systemPath, expanded["PATH"], ignoreCase: true);
            Assert.Equal(systemComSpec, expanded["COMSPEC"], ignoreCase: true);
        }

        [Fact]
        public void ExpandEnvironmentVariables_BlocksEveryVariableInProtectedSet_WhenOverrideDisabled()
        {
            // Arrange
            const string HijackSentinel = "__SERVY_HIJACK__";

            var userVars = EnvironmentVariableHelper.ProtectedVariableNames
                .Select(name => new EnvironmentVariable { Name = name, Value = HijackSentinel })
                .ToList();

            // Act
            var expanded = EnvironmentVariableHelper.ExpandEnvironmentVariables(userVars, allowOverriddenRuntimeVars: false);

            // Assert: Verify that no user-configured value overrode any protected variable
            var leakedVariables = EnvironmentVariableHelper.ProtectedVariableNames
                .Where(name => expanded.TryGetValue(name, out var val) && val == HijackSentinel)
                .ToList();

            Assert.True(leakedVariables.Count == 0,
                $"User configuration successfully overrode protected variable(s): {string.Join(", ", leakedVariables)}");
        }

        [Fact]
        public void ProtectedVariableSet_StillCoversKnownRuntimeInjectionVectors()
        {
            // Arrange: Key runtime injection, profiling, and hook vectors that MUST remain protected
            string[] requiredSecurityVectors =
            {
                "COR_ENABLE_PROFILING",
                "COR_PROFILER",
                "COR_PROFILER_PATH",
                "CORECLR_ENABLE_PROFILING",
                "CORECLR_PROFILER",
                "CORECLR_PROFILER_PATH",
                "DOTNET_STARTUP_HOOKS",
                "DOTNET_ADDITIONAL_DEPS",
                "DOTNET_SHARED_STORE",
                "DOTNET_ROOT"
            };

            // Act & Assert
            Assert.All(requiredSecurityVectors, name =>
            {
                Assert.Contains(name, EnvironmentVariableHelper.ProtectedVariableNames, StringComparer.OrdinalIgnoreCase);
            });
        }

        [Fact]
        public void ShouldBeCaseInsensitiveForProtectedVariables()
        {
            // Arrange
            var userVars = new List<EnvironmentVariable>
            {
                new EnvironmentVariable { Name = "pAtH", Value = "C:\\Evil" },
                new EnvironmentVariable { Name = "coMspeC", Value = "cmd_evil.exe" },
                new EnvironmentVariable { Name = "cor_PROFILER", Value = "{EVIL-GUID}" }
            };

            // Act
            var expanded = EnvironmentVariableHelper.ExpandEnvironmentVariables(userVars, allowOverriddenRuntimeVars: false);

            // Assert
            Assert.False(expanded.TryGetValue("pAtH", out var pathVal) && pathVal == "C:\\Evil");
            Assert.False(expanded.TryGetValue("coMspeC", out var comspecVal) && comspecVal == "cmd_evil.exe");
            Assert.False(expanded.TryGetValue("cor_PROFILER", out var profilerVal) && profilerVal == "{EVIL-GUID}");
        }

        [Fact]
        public void ExpandEnvironmentVariables_NonProtectedVariable_ReplacesTheInheritedOsValue()
        {
            // Arrange
            const string name = "SERVY_TEST_OVERRIDE_TARGET";
            SetTempOsVariable(name, "inherited-value");
            var vars = new List<EnvironmentVariable>
            {
                new EnvironmentVariable { Name = name, Value = "configured-value" }
            };

            // Act
            var expanded = EnvironmentVariableHelper.ExpandEnvironmentVariables(vars, allowOverriddenRuntimeVars: false);

            // Assert
            Assert.Equal("configured-value", expanded[name]);
        }

        [Fact]
        public void ExpandEnvironmentVariables_ImmutableCoreSystemVariables_NeverAllowedToOverridden_EvenWhenPolicyEnabled()
        {
            // Arrange
            string systemPath = Environment.GetEnvironmentVariable("PATH");
            string systemComSpec = Environment.GetEnvironmentVariable("COMSPEC");
            string systemWinDir = Environment.GetEnvironmentVariable("WINDIR");

            var userVars = EnvironmentVariableHelper.ImmutableProtectedVariableNames
                .Select(name => new EnvironmentVariable { Name = name, Value = "C:\\HackedPath" })
                .ToList();

            // Act: Enable allowOverriddenRuntimeVars policy flag
            var expanded = EnvironmentVariableHelper.ExpandEnvironmentVariables(userVars, allowOverriddenRuntimeVars: true);

            // Assert: Immutable core system variables (PATH, COMSPEC, WINDIR) must remain strictly intact
            Assert.NotEqual("C:\\HackedPath", expanded["PATH"]);
            Assert.Equal(systemPath, expanded["PATH"]);

            Assert.NotEqual("C:\\HackedPath", expanded["COMSPEC"]);
            Assert.Equal(systemComSpec, expanded["COMSPEC"]);

            Assert.NotEqual("C:\\HackedPath", expanded["WINDIR"]);
            Assert.Equal(systemWinDir, expanded["WINDIR"]);

            // Verify that zero immutable variables were overridden
            var leakedImmutableVars = EnvironmentVariableHelper.ImmutableProtectedVariableNames
                .Where(name => expanded.TryGetValue(name, out var val) && val == "C:\\HackedPath")
                .ToList();

            Assert.Empty(leakedImmutableVars);
        }

        [Fact]
        public void ExpandEnvironmentVariables_OverridableRuntimeVariables_AllowedWhenPolicyEnabled()
        {
            // Arrange
            var userVars = new List<EnvironmentVariable>
            {
                new EnvironmentVariable { Name = "JAVA_HOME", Value = "C:\\Program Files\\Java\\jdk-21" },
                new EnvironmentVariable { Name = "JAVA_OPTS", Value = "-Xmx2048m" },
                new EnvironmentVariable { Name = "CATALINA_OPTS", Value = "-Denv=production" },
                new EnvironmentVariable { Name = "NODE_OPTIONS", Value = "--max-old-space-size=4096" }
            };

            // Act: Enable allowOverriddenRuntimeVars policy flag
            var expanded = EnvironmentVariableHelper.ExpandEnvironmentVariables(userVars, allowOverriddenRuntimeVars: true);

            // Assert: Overridable runtime variables should be accepted and updated
            Assert.Equal("C:\\Program Files\\Java\\jdk-21", expanded["JAVA_HOME"]);
            Assert.Equal("-Xmx2048m", expanded["JAVA_OPTS"]);
            Assert.Equal("-Denv=production", expanded["CATALINA_OPTS"]);
            Assert.Equal("--max-old-space-size=4096", expanded["NODE_OPTIONS"]);
        }

        [Fact]
        public void ExpandEnvironmentVariables_EveryOverridableRuntimeVariable_AllowedWhenPolicyEnabled()
        {
            // Arrange
            // One distinct value per Tier 2 name, taken from the accessor so a newly added or moved name is covered
            // without editing this test. The values contain no '%', so expansion leaves them unchanged.
            var userVars = EnvironmentVariableHelper.OverridableProtectedVariableNames
                .Select(name => new EnvironmentVariable { Name = name, Value = "overridden-" + name })
                .ToList();

            // Act
            var expanded = EnvironmentVariableHelper.ExpandEnvironmentVariables(userVars, allowOverriddenRuntimeVars: true);

            // Assert
            var notOverridden = EnvironmentVariableHelper.OverridableProtectedVariableNames
                .Where(name => !expanded.TryGetValue(name, out var value) || value != "overridden-" + name)
                .ToList();
            Assert.Empty(notOverridden);
        }

        [Fact]
        public void ExpandEnvironmentVariables_OverridableRuntimeVariables_BlockedWhenPolicyDisabled()
        {
            // Arrange
            var userVars = new List<EnvironmentVariable>
            {
                new EnvironmentVariable { Name = "JAVA_HOME", Value = "C:\\Program Files\\Java\\jdk-21" },
                new EnvironmentVariable { Name = "JAVA_OPTS", Value = "-Xmx2048m" },
                new EnvironmentVariable { Name = "CATALINA_OPTS", Value = "-Denv=production" },
                new EnvironmentVariable { Name = "NODE_OPTIONS", Value = "--max-old-space-size=4096" }
            };

            // Act: Disable allowOverriddenRuntimeVars policy flag
            var expanded = EnvironmentVariableHelper.ExpandEnvironmentVariables(userVars, allowOverriddenRuntimeVars: false);

            // Assert: Overridable runtime variables should be blocked
            string javaHomeVal;
            string javaOptsVal;
            string catalinaOptsVal;
            string nodeOptsVal;

            expanded.TryGetValue("JAVA_HOME", out javaHomeVal);
            expanded.TryGetValue("JAVA_OPTS", out javaOptsVal);
            expanded.TryGetValue("CATALINA_OPTS", out catalinaOptsVal);
            expanded.TryGetValue("NODE_OPTIONS", out nodeOptsVal);

            Assert.NotEqual("C:\\Program Files\\Java\\jdk-21", javaHomeVal);
            Assert.NotEqual("-Xmx2048m", javaOptsVal);
            Assert.NotEqual("-Denv=production", catalinaOptsVal);
            Assert.NotEqual("--max-old-space-size=4096", nodeOptsVal);
        }

        [Fact]
        public void ExpandEnvironmentVariables_ProtectedVariables_LogTheDecisionTakenForEachTier()
        {
            // Arrange
            var vars = new List<EnvironmentVariable>
            {
                new EnvironmentVariable { Name = "PATH", Value = "C:\\Attacker\\Bin" },   // Tier 1: never overridable
                new EnvironmentVariable { Name = "JAVA_OPTS", Value = "-Xmx2048m" }       // Tier 2: overridable by policy
            };

            // Act
            string blockedLog = CaptureExpansionLog(() => EnvironmentVariableHelper.ExpandEnvironmentVariables(vars, allowOverriddenRuntimeVars: false));
            string allowedLog = CaptureExpansionLog(() => EnvironmentVariableHelper.ExpandEnvironmentVariables(vars, allowOverriddenRuntimeVars: true));

            // Assert - policy off: both are reported as blocked, and only the Tier 2 line names the setting that lifts it
            Assert.Contains("Blocked an attempt to override immutable system variable 'PATH'", blockedLog);
            Assert.Contains("Blocked an attempt to override protected runtime variable 'JAVA_OPTS'", blockedLog);
            Assert.Contains("Enable 'AllowOverriddenRuntimeVars' in service settings", blockedLog);
            Assert.DoesNotContain("permitted by service policy", blockedLog);

            // Assert - policy on: PATH is still reported as blocked, JAVA_OPTS is audited as permitted
            Assert.Contains("Blocked an attempt to override immutable system variable 'PATH'", allowedLog);
            Assert.Contains("Override for protected runtime variable 'JAVA_OPTS' permitted by service policy configuration", allowedLog);
            Assert.DoesNotContain("Blocked an attempt to override protected runtime variable", allowedLog);
        }

        #endregion

        #region Size Limitations and Truncation Sentinel Guard Paths

        [Fact]
        public void ExpandEnvironmentVariables_ExceedingMaxExpandedLength_TruncatesString()
        {
            // Arrange
            int maxLen = AppConfig.MaxEnvVarExpandedLength;

            // We create a base variable that is just over half the max length.
            // Referencing it twice in OVERFLOW will cause the inline expansion to breach the limit.
            string largePayload = new string('A', (maxLen / 2) + 100);

            var vars = new List<EnvironmentVariable>
            {
                new EnvironmentVariable { Name = "LARGE_BASE", Value = largePayload },
                new EnvironmentVariable { Name = "OVERFLOW_VAR", Value = "%LARGE_BASE%_%LARGE_BASE%" }
            };

            // Act
            var expanded = EnvironmentVariableHelper.ExpandEnvironmentVariables(vars, allowOverriddenRuntimeVars: false);

            // Assert
            Assert.Equal(maxLen, expanded["OVERFLOW_VAR"]?.Length);
        }

        [Fact]
        public void ExpandEnvironmentVariables_TruncationLandsExactlyOnTokenEnd_PreservesIntactToken()
        {
            // Arrange
            int maxLen = AppConfig.MaxEnvVarExpandedLength;
            string token = EnvironmentVariableHelper.PercentEscapeToken;

            // Allocate a payload that tracks the dynamic limit using an arithmetic safety offset.
            string largeChunk = new string('A', maxLen - 200);

            // Derive the remainder mathematically to hit exactly (maxLen + 1) during execution.
            // Target equation configuration: chunk length + fineTuningPad length + token length + 1 ("X") = maxLen + 1
            int padLength = (maxLen + 1) - largeChunk.Length - token.Length - 1;
            string fineTuningPad = new string('A', padLength);

            var vars = new List<EnvironmentVariable>
            {
                new EnvironmentVariable { Name = "LARGE_BLOCK", Value = largeChunk },
                // This composition is small (under maxLen) before expansion. Substituting %LARGE_BLOCK%
                // makes it exactly maxLen + 1, so ExpandWithDictionary's inline guard truncates it, with
                // the token ending exactly on the cut line.
                new EnvironmentVariable { Name = "OVERFLOW_VAR", Value = "%LARGE_BLOCK%" + fineTuningPad + token + "X" }
            };

            // Act
            var expanded = EnvironmentVariableHelper.ExpandEnvironmentVariables(vars, allowOverriddenRuntimeVars: false);

            // Assert
            string resultValue = expanded["OVERFLOW_VAR"];

            // TrimToSafeBoundary should find no token straddling the cut, drop only the trailing "X",
            // and let Step 5 safely collapse the intact token to '%'.
            Assert.True(resultValue.EndsWith("%"), $"Expected string to end with collapsed escape character '%' but got trailing value: {resultValue.Substring(resultValue.Length - 5)}");
            Assert.DoesNotContain(EnvironmentVariableHelper.PercentEscapeToken, resultValue);
            Assert.Equal(maxLen - token.Length + 1, resultValue.Length);
        }

        [Fact]
        public void ExpandEnvironmentVariables_TruncationSplitsToken_RollsBackToCleanBoundary()
        {
            // Arrange
            int maxLen = AppConfig.MaxEnvVarExpandedLength;
            string token = EnvironmentVariableHelper.PercentEscapeToken;

            // Align the token so that the truncation line (maxLen) cuts directly through its center
            int prefixLength = maxLen - (token.Length / 2);
            string targetPayload = new string('B', prefixLength) + token + "ExtendedContent";

            var vars = new List<EnvironmentVariable>
            {
                new EnvironmentVariable { Name = "FRAGMENT_VAR", Value = targetPayload }
            };

            // Act
            var expanded = EnvironmentVariableHelper.ExpandEnvironmentVariables(vars, allowOverriddenRuntimeVars: false);

            // Assert
            string resultValue = expanded["FRAGMENT_VAR"];

            // The rollback should discard the partial token entirely, meaning the string
            // should safely shorten past maxLen and contain only the baseline padding characters.
            Assert.True(resultValue.Length < maxLen, $"Expected string length ({resultValue.Length}) to be less than MaxLength ({maxLen}) due to fragment rollback.");
            Assert.True(resultValue.All(c => c == 'B'), "The string should only contain the padding prefix characters after rolling back.");
            Assert.DoesNotContain("\uFFFD", resultValue, StringComparison.Ordinal);
            Assert.DoesNotContain(EnvironmentVariableHelper.PercentEscapeToken, resultValue);
        }

        [Theory]
        [InlineData(true)]    // only the token's first character is before the cut: last position of the scan window
        [InlineData(false)]   // all but its last character are before the cut: first position of the scan window
        public void ExpandEnvironmentVariables_TokenAtEitherEndOfTheSplitWindow_RollsBackToTheTokenStart(bool onlyFirstCharacterBeforeTheCut)
        {
            // Arrange
            int maxLen = AppConfig.MaxEnvVarExpandedLength;
            string token = EnvironmentVariableHelper.PercentEscapeToken;
            int charactersBeforeTheCut = onlyFirstCharacterBeforeTheCut ? 1 : token.Length - 1;
            int prefixLength = maxLen - charactersBeforeTheCut;

            var vars = new List<EnvironmentVariable>
            {
                new EnvironmentVariable { Name = "FRAGMENT_VAR", Value = new string('B', prefixLength) + token + "ExtendedContent" }
            };
            Dictionary<string, string> expanded = null;

            // Act
            string log = CaptureExpansionLog(() => expanded = EnvironmentVariableHelper.ExpandEnvironmentVariables(vars, allowOverriddenRuntimeVars: false));

            // Assert
            string resultValue = expanded["FRAGMENT_VAR"];
            Assert.Equal(prefixLength, resultValue.Length);
            Assert.True(resultValue.All(c => c == 'B'), "A fragment of the escape token survived the truncation.");
            Assert.Contains($"split at boundary position {prefixLength}.", log);
        }

        [Fact]
        public void ExpandEnvironmentVariables_StringOverload_SplitTokenAtLengthCap_IsSanitizedInline()
        {
            // Arrange
            int maxLen = AppConfig.MaxEnvVarExpandedLength;
            string token = EnvironmentVariableHelper.PercentEscapeToken;

            // Position the split boundary within the internal dictionary lookup runner
            int prefixLength = maxLen - (token.Length / 2);
            string largePayload = new string('C', prefixLength) + token + "OverflowContent";

            var dictionaryContext = new Dictionary<string, string>
            {
                { "TRIGGER_VAR", largePayload }
            };

            // Act
            // Force an inline token replacement truncation by referencing our massive variable definition
            var resultValue = EnvironmentVariableHelper.ExpandEnvironmentVariables("%TRIGGER_VAR%", dictionaryContext);

            // Assert
            // The output should be safely sanitized of broken tokens even when bypassing parent macro loops
            Assert.True(resultValue.Length < maxLen, "The internal inline guard within ExpandWithDictionary should trigger and discard the split token.");
            Assert.True(resultValue.All(c => c == 'C'), "The output string must contain only sanitized baseline padding values.");
            Assert.DoesNotContain("\uFFFD", resultValue, StringComparison.Ordinal);
            Assert.DoesNotContain(EnvironmentVariableHelper.PercentEscapeToken, resultValue);
        }

        [Fact]
        public void ExpandEnvironmentVariables_VariableLongerThanTheCap_WarnsWithTheVariableName()
        {
            // Arrange
            // No placeholder in the value, so only the per-variable guard can truncate it
            var vars = new List<EnvironmentVariable>
            {
                new EnvironmentVariable { Name = "TOO_LONG_VAR", Value = new string('B', AppConfig.MaxEnvVarExpandedLength + 10) }
            };

            // Act
            string log = CaptureExpansionLog(() => EnvironmentVariableHelper.ExpandEnvironmentVariables(vars, allowOverriddenRuntimeVars: false));

            // Assert
            Assert.Contains($"Expansion of 'TOO_LONG_VAR' exceeded {AppConfig.MaxEnvVarExpandedLength} characters", log);
            Assert.DoesNotContain("Inline expansion exceeded", log);
        }

        [Fact]
        public void ExpandEnvironmentVariables_StringOverload_ReplacementCrossesTheCap_WarnsFromTheInlineGuard()
        {
            // Arrange
            var context = new Dictionary<string, string> { { "TRIGGER_VAR", new string('C', AppConfig.MaxEnvVarExpandedLength + 10) } };

            // Act
            string log = CaptureExpansionLog(() => EnvironmentVariableHelper.ExpandEnvironmentVariables("%TRIGGER_VAR%", context));

            // Assert
            Assert.Contains($"Inline expansion exceeded {AppConfig.MaxEnvVarExpandedLength} characters during token replacement", log);
        }

        [Fact]
        public void ExpandEnvironmentVariables_TruncationSplitsToken_LogsTheRollbackPosition()
        {
            // Arrange
            // Same layout as TruncationSplitsToken_RollsBackToCleanBoundary
            int maxLen = AppConfig.MaxEnvVarExpandedLength;
            string token = EnvironmentVariableHelper.PercentEscapeToken;
            int prefixLength = maxLen - (token.Length / 2);
            var vars = new List<EnvironmentVariable>
            {
                new EnvironmentVariable { Name = "FRAGMENT_VAR", Value = new string('B', prefixLength) + token + "ExtendedContent" }
            };

            // Act
            string log = CaptureExpansionLog(() => EnvironmentVariableHelper.ExpandEnvironmentVariables(vars, allowOverriddenRuntimeVars: false));

            // Assert
            // The token starts right after the padding, so that is the position the cut is moved back to
            Assert.Contains($"split at boundary position {prefixLength}.", log);
        }

        #endregion

        #region System variables added after the service started (#7393)

        /// <summary>
        /// Removes a System variable from this process, as if it had been added to Windows after the service started,
        /// and records its value so <see cref="Dispose"/> restores it.
        /// </summary>
        /// <param name="name">The System variable to remove.</param>
        private void RemoveOsVariable(string name)
        {
            if (!_originalOsVars.ContainsKey(name))
            {
                _originalOsVars[name] = Environment.GetEnvironmentVariable(name);
            }

            Environment.SetEnvironmentVariable(name, null);
        }

        [Fact]
        public void ExpandEnvironmentVariables_StringOverload_SystemVariableMissingFromTheProcess_IsResolvedFromTheRegistry()
        {
            // Arrange: "OS" is a System variable on every Windows installation
            RemoveOsVariable("OS");

            // Act
            var result = EnvironmentVariableHelper.ExpandEnvironmentVariables("--platform %OS%", new Dictionary<string, string>());

            // Assert
            Assert.Equal("--platform Windows_NT", result);
        }

        [Fact]
        public void ExpandEnvironmentVariables_ListOverload_CustomVariableReferringToAMissingSystemVariable_IsResolvedFromTheRegistry()
        {
            // Arrange
            RemoveOsVariable("OS");
            var vars = new List<EnvironmentVariable> { new EnvironmentVariable { Name = "TARGET_OS", Value = "%OS%-x64" } };

            // Act
            var result = EnvironmentVariableHelper.ExpandEnvironmentVariables(vars, allowOverriddenRuntimeVars: false);

            // Assert: the custom variable resolves, and the child process gets the System variable itself
            Assert.Equal("Windows_NT-x64", result["TARGET_OS"]);
            Assert.Equal("Windows_NT", result["OS"]);
        }

        #endregion
    }
}

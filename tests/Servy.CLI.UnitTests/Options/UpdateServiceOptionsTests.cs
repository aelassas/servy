using CommandLine;
using Servy.CLI.Options;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System;
using Xunit;

namespace Servy.CLI.UnitTests.Options
{
    /// <summary>
    /// Covers how the command line is parsed into <see cref="UpdateServiceOptions"/>.
    /// </summary>
    public class UpdateServiceOptionsTests
    {
        /// <summary>
        /// Checks that only the name is required, and that an update with only the name and <c>--quiet</c> has no changes.
        /// </summary>
        [Fact]
        public void Parse_NameOnly_HasNoUpdates()
        {
            // Arrange
            string[] args = { "update", "--name=Svc", "--quiet" };

            // Act
            var options = Parse(args);

            // Assert
            Assert.Equal("Svc", options.ServiceName);
            Assert.Null(options.ProcessPath);
            Assert.False(options.HasUpdates());
        }

        /// <summary>
        /// Checks that an empty string on the command line is told apart from an option that was not given.
        /// </summary>
        [Fact]
        public void Parse_EmptyString_IsAnUpdate()
        {
            // Arrange
            string[] args = { "update", "--name=Svc", "--description", "", "--params", "" };

            // Act
            var options = Parse(args);

            // Assert
            Assert.Equal(string.Empty, options.ServiceDescription);
            Assert.Equal(string.Empty, options.ProcessParameters);
            Assert.Null(options.ServiceDisplayName);
            Assert.True(options.HasUpdates());
        }

        /// <summary>
        /// Checks that every switch that turns a setting on has a switch that turns it off, that both parse, and that each of
        /// them counts as an update.
        /// </summary>
        [Fact]
        public void Parse_EverySwitchOfInstall_HasADisableSwitch()
        {
            // Arrange
            // --enableRotation is the deprecated name of --enableSizeRotation, and --quiet changes no setting
            var enableSwitches = SwitchNames(typeof(InstallServiceOptions)).Except(new[] { "enableRotation", "quiet" }).ToArray();
            var updateSwitches = SwitchNames(typeof(UpdateServiceOptions));

            foreach (var enableSwitch in enableSwitches)
            {
                var setting = enableSwitch.StartsWith("enable", StringComparison.Ordinal) ? enableSwitch.Substring("enable".Length) : enableSwitch;
                var disableSwitch = "disable" + char.ToUpperInvariant(setting[0]) + setting.Substring(1);

                // Act
                var enabled = Parse(new[] { "update", "--name=Svc", "--" + enableSwitch });
                var disabled = Parse(new[] { "update", "--name=Svc", "--" + disableSwitch });

                // Assert
                Assert.Contains(enableSwitch, updateSwitches);
                Assert.Contains(disableSwitch, updateSwitches);
                Assert.True(enabled.HasUpdates());
                Assert.True(disabled.HasUpdates());
            }

            Assert.Equal(12, enableSwitches.Length);
        }

        /// <summary>
        /// Checks that <c>update</c> has every option of <c>install</c>, and that <c>--path</c> is required by
        /// <c>install</c> only.
        /// </summary>
        [Fact]
        public void Options_ComparedWithInstall_AreTheSameWithAnOptionalPath()
        {
            // Arrange
            var installOptions = OptionsOf(typeof(InstallServiceOptions));

            // Act
            var updateOptions = OptionsOf(typeof(UpdateServiceOptions));

            // Assert
            Assert.Empty(installOptions.Keys.Except(updateOptions.Keys));
            Assert.All(updateOptions.Keys.Except(installOptions.Keys), name => Assert.StartsWith("disable", name));
            Assert.Equal(new[] { "name", "path" }, installOptions.Values.Where(o => o.Required).Select(o => o.LongName).OrderBy(name => name));
            Assert.Equal(new[] { "name" }, updateOptions.Values.Where(o => o.Required).Select(o => o.LongName));
        }

        /// <summary>
        /// Checks that every sensitive option of <c>install</c> is marked sensitive on <c>update</c> as well.
        /// </summary>
        [Fact]
        public void SensitiveOptions_ComparedWithInstall_AreTheSame()
        {
            // Arrange
            var expected = SensitiveNames(typeof(InstallServiceOptions));

            // Act
            var actual = SensitiveNames(typeof(UpdateServiceOptions));

            // Assert
            Assert.Equal(10, expected.Length);
            Assert.Equal(expected, actual);
        }

        /// <summary>
        /// Checks that no option of <c>update</c> states a default of <c>install</c> as its own. An omitted option keeps its
        /// stored value on <c>update</c>, so a shared help text has to say that the default is the one of a new service.
        /// </summary>
        [Fact]
        public void HelpText_StatesADefault_NamesItAsTheDefaultOfANewService()
        {
            // Arrange
            const string newServiceDefault = "Default for a new service: ";
            var options = OptionsOf(typeof(UpdateServiceOptions)).Values;

            // Act
            // Case-sensitive: the lowercase "defaults to the service working directory" is true for both commands
            var withDefault = options.Where(o => o.HelpText.Contains("Default")).ToArray();
            var misleading = withDefault
                .Where(o => o.HelpText.Replace(newServiceDefault, string.Empty).Contains("Default"))
                .Select(o => o.LongName);

            // Assert
            Assert.NotEmpty(withDefault);
            Assert.Empty(misleading);
        }

        /// <summary>
        /// Checks that the help text of <c>--user</c> says what an omitted account means for a new and for an updated service.
        /// </summary>
        [Fact]
        public void HelpText_User_SaysThatAnUpdatedServiceKeepsItsAccount()
        {
            // Arrange
            var options = OptionsOf(typeof(UpdateServiceOptions));

            // Act
            var helpText = options["user"].HelpText;

            // Assert
            Assert.Contains("If this option is not set, a new service runs under Local System and an updated service keeps its account.", helpText);
        }

        /// <summary>
        /// Parses an <c>update</c> command line with the settings the CLI uses.
        /// </summary>
        /// <param name="args">The arguments, the verb included.</param>
        /// <returns>The parsed options.</returns>
        private static UpdateServiceOptions Parse(string[] args)
        {
            var result = new Parser(with => with.HelpWriter = null).ParseArguments<InstallServiceOptions, UpdateServiceOptions>(args);
            return Assert.IsType<UpdateServiceOptions>(Assert.IsAssignableFrom<Parsed<object>>(result).Value);
        }

        /// <summary>
        /// Lists the options of a command by their long name.
        /// </summary>
        /// <param name="type">The options class.</param>
        /// <returns>The options.</returns>
        private static Dictionary<string, OptionAttribute> OptionsOf(Type type)
        {
            return type.GetProperties()
                .Select(p => p.GetCustomAttribute<OptionAttribute>())
                .Where(o => o != null)
                .ToDictionary(o => o.LongName, o => o);
        }

        /// <summary>
        /// Lists the long names of the switches of a command.
        /// </summary>
        /// <param name="type">The options class.</param>
        /// <returns>The names, in alphabetical order.</returns>
        private static string[] SwitchNames(Type type)
        {
            return type.GetProperties()
                .Where(p => p.PropertyType == typeof(bool))
                .Select(p => p.GetCustomAttribute<OptionAttribute>().LongName)
                .OrderBy(name => name, StringComparer.Ordinal)
                .ToArray();
        }

        /// <summary>
        /// Lists the long names of the sensitive options of a command.
        /// </summary>
        /// <param name="type">The options class.</param>
        /// <returns>The names, in alphabetical order.</returns>
        private static string[] SensitiveNames(Type type)
        {
            return type.GetProperties()
                .Where(p => p.GetCustomAttribute<SensitiveAttribute>() != null)
                .Select(p => p.GetCustomAttribute<OptionAttribute>().LongName)
                .OrderBy(name => name, StringComparer.Ordinal)
                .ToArray();
        }
    }
}

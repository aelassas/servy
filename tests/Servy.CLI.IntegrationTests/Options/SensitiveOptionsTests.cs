using CommandLine;
using Servy.CLI.Options;
using Servy.Testing;
using System.Diagnostics;
using System.Reflection;
using System.Text.RegularExpressions;

namespace Servy.CLI.IntegrationTests.Options
{
    public class SensitiveOptionsTests
    {
        [Fact]
        public void SensitiveOptions_MustBeListedInServyPsm1()
        {
            // Arrange
            var psm1Path = Helper.GetServyPsm1Path();
            Assert.True(File.Exists(psm1Path), $"Servy.psm1 file not found at path: {psm1Path}");
            var psm1Content = File.ReadAllText(psm1Path);

            // Extract the elements inside the $sensitiveFields = @(...) block using Regex
            var sensitiveFieldsBlockRegex = new Regex(@"\$sensitiveFields\s*=\s*@\(([\s\S]*?)\)");
            var match = sensitiveFieldsBlockRegex.Match(psm1Content);
            Assert.True(match.Success, "Could not locate $sensitiveFields array in Servy.psm1.");

            var fieldsBlock = match.Groups[1].Value;
            bool evaluatedAnyProperties = false;
            var declared = new HashSet<string>(StringComparer.Ordinal);

            // Act & Assert
            foreach (var type in CliOptionTypes.All)
            {
                var sensitiveProperties = type.GetProperties()
                    .Where(p => p.GetCustomAttribute<SensitiveAttribute>() != null)
                    .ToList();

                foreach (var prop in sensitiveProperties)
                {
                    evaluatedAnyProperties = true;
                    var optionAttr = prop.GetCustomAttribute<OptionAttribute>();
                    Assert.NotNull(optionAttr);

                    var optionName = optionAttr.LongName;
                    Assert.False(string.IsNullOrWhiteSpace(optionName),
                        $"[Sensitive] attribute applied to '{prop.Name}', but no valid Option LongName was found.");

                    declared.Add(optionName);

                    // Verify that the PowerShell array string block contains the exact Option Name enclosed in quotes
                    bool isListed = fieldsBlock.Contains($"\"{optionName}\"") || fieldsBlock.Contains($"'{optionName}'");

                    Assert.True(isListed,
                        $"CRITICAL: Sensitive CLI option '--{optionName}' (Property: {prop.Name}) is missing from the $sensitiveFields array in Servy.psm1. This will cause sensitive data to leak into logs.");
                }
            }

            Assert.True(evaluatedAnyProperties, "No properties marked with [Sensitive] were found or evaluated during the parsing loop.");

            // The reverse direction: a name in $sensitiveFields that no [Sensitive] option carries.
            // It arises when an option is renamed (the old name stays behind) or when an option loses
            // the attribute, and the module builds its masking alternation from this array alone, so a
            // stale entry silently widens the regex. A set comparison reports every difference at once.
            var listed = new HashSet<string>(
                Regex.Matches(fieldsBlock, "[\"']([^\"']+)[\"']").Cast<Match>().Select(m => m.Groups[1].Value),
                StringComparer.Ordinal);

            Assert.True(listed.SetEquals(declared),
                $"$sensitiveFields in Servy.psm1 and the [Sensitive] options disagree. Only in Servy.psm1: {string.Join(", ", listed.Except(declared))}. Only in C#: {string.Join(", ", declared.Except(listed))}");
        }

        [Fact]
        public void SensitiveOptions_MustNotBeInServyPsm1ParamMapping()
        {
            // Arrange
            var psm1Path = Helper.GetServyPsm1Path();
            Assert.True(File.Exists(psm1Path), $"Servy.psm1 file not found at path: {psm1Path}");
            var psm1Content = File.ReadAllText(psm1Path);

            // Extract the elements inside the $paramMapping = @{...} block of Get-ServyOptionArgs, which
            // Install-ServyService and Update-ServyService share: the flags that are built into the servy-cli.exe command line (readable through Win32_Process)
            var paramMappingBlockRegex = new Regex(@"\$paramMapping\s*=\s*@\{([\s\S]*?)\}");
            var match = paramMappingBlockRegex.Match(psm1Content);
            Assert.True(match.Success, "Could not locate $paramMapping hashtable in Servy.psm1.");

            var mappedFlags = new HashSet<string>(
                Regex.Matches(match.Groups[1].Value, "[\"']--([^\"']+)[\"']\\s*=").Cast<Match>().Select(m => m.Groups[1].Value),
                StringComparer.OrdinalIgnoreCase);
            Assert.NotEmpty(mappedFlags);

            var sensitiveOptionNames = CliOptionTypes.All
                .SelectMany(type => type.GetProperties())
                .Where(p => p.GetCustomAttribute<SensitiveAttribute>() != null)
                .Select(p => p.GetCustomAttribute<OptionAttribute>()?.LongName)
                .Where(name => !string.IsNullOrWhiteSpace(name))
                .ToList();

            // Act
            var leaked = sensitiveOptionNames.Where(name => mappedFlags.Contains(name!)).ToList();

            // Assert
            Assert.NotEmpty(sensitiveOptionNames);
            Assert.True(leaked.Count == 0,
                $"Sensitive CLI options are passed on the servy-cli.exe command line by $paramMapping in Servy.psm1 instead of through a SERVY_* environment variable (Resolve-SecureParameter): {string.Join(", ", leaked)}");
        }

        /// <summary>
        /// Checks that <c>Update-ServyService</c> can pass every option of <c>servy-cli update</c>: each long name is quoted in
        /// <c>Servy.psm1</c>, in the function itself or in the option table it shares with <c>Install-ServyService</c>.
        /// </summary>
        [Fact]
        public void UpdateOptions_AreAllPassedByUpdateServyService()
        {
            // Arrange
            var psm1Content = File.ReadAllText(Helper.GetServyPsm1Path());
            var passed = new HashSet<string>(
                new[] { "Get-ServyOptionArgs", "Update-ServyService" }
                    .Select(name => Regex.Match(psm1Content, @"function " + name + @" \{[\s\S]*?\n\}").Value)
                    .SelectMany(body => Regex.Matches(body, "\"--([A-Za-z]+)\"").Cast<Match>())
                    .Select(m => m.Groups[1].Value),
                StringComparer.Ordinal);

            // --quiet is added by Invoke-ServyCli, and --enableRotation is the deprecated name of --enableSizeRotation
            var expected = typeof(UpdateServiceOptions).GetProperties()
                .Select(p => p.GetCustomAttribute<OptionAttribute>()?.LongName)
                .Where(name => name != null && name != "quiet" && name != "enableRotation")
                .ToList();

            // Act
            var missing = expected.Where(name => !passed.Contains(name!)).ToList();

            // Assert
            Assert.NotEmpty(expected);
            Assert.True(missing.Count == 0, $"Options of servy-cli update that Update-ServyService does not pass: {string.Join(", ", missing)}");
        }

        /// <summary>
        /// Checks that <c>Format-SecureLogMessage</c> masks every sensitive option of <c>servy-cli update</c>, by running the
        /// function in Windows PowerShell.
        /// </summary>
        [Fact]
        public void UpdateSensitiveOptions_AreMaskedByFormatSecureLogMessage()
        {
            // Arrange
            var psm1Content = File.ReadAllText(Helper.GetServyPsm1Path());
            var function = Regex.Match(psm1Content, @"function Format-SecureLogMessage \{[\s\S]*?\n\}").Value;
            var names = typeof(UpdateServiceOptions).GetProperties()
                .Where(p => p.GetCustomAttribute<SensitiveAttribute>() != null)
                .Select(p => p.GetCustomAttribute<OptionAttribute>()!.LongName)
                .ToList();
            var commandLine = string.Join(" ", names.Select(name => $"--{name}=\"secret-{name}\"")) + " --description=\"shown\"";
            var script = Path.Combine(Path.GetTempPath(), $"ServyMask_{Guid.NewGuid():N}.ps1");
            File.WriteAllText(script, function + "\nFormat-SecureLogMessage -Text '" + commandLine + "'\n");

            try
            {
                var startInfo = new ProcessStartInfo("powershell.exe", $"-NoProfile -NonInteractive -ExecutionPolicy Bypass -File \"{script}\"")
                {
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    CreateNoWindow = true,
                };

                // The variable of a PowerShell 7 host makes Windows PowerShell load modules it cannot run
                startInfo.EnvironmentVariables.Remove("PSModulePath");

                // Act
                string output;
                using (var process = Process.Start(startInfo)!)
                {
                    output = process.StandardOutput.ReadToEnd();
                    process.WaitForExit();
                }

                // Assert
                // PowerShell wraps long output lines when it is redirected
                output = Regex.Replace(output, @"\r?\n", string.Empty);
                Assert.Equal(10, names.Count);
                Assert.DoesNotContain("secret-", output);
                Assert.Contains("--description=\"shown\"", output);
            }
            finally
            {
                File.Delete(script);
            }
        }
    }
}

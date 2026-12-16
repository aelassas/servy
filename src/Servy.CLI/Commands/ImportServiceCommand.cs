using Servy.CLI.Enums;
using Servy.CLI.Helpers;
using Servy.CLI.Models;
using Servy.CLI.Options;
using Servy.CLI.Resources;
using Servy.Core.Data;
using Servy.Core.DTOs;
using Servy.Core.Helpers;
using Servy.Core.Logging;
using Servy.Core.Mappers;
using Servy.Core.Security;
using Servy.Core.Services;
using Servy.Core.Validation;
using System;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using System.Threading.Tasks;

namespace Servy.CLI.Commands
{
    /// <summary>
    /// Command to import a service configuration file (XML or JSON) and optionally install the service.
    /// </summary>
    public class ImportServiceCommand : BaseCommand
    {
        private readonly IServiceRepository _serviceRepository;
        private readonly IServiceManager _serviceManager;
        private readonly IXmlServiceValidator _xmlServiceValidator;
        private readonly IJsonServiceValidator _jsonServiceValidator;
        private readonly IProcessHelper _processHelper;

        /// <summary>
        /// Initializes a new instance of the <see cref="ImportServiceCommand"/> class.
        /// </summary>
        /// <param name="serviceRepository">The service repository for persisting configurations.</param>
        /// <param name="serviceManager">Manager to control Windows services.</param>
        /// <param name="xmlServiceValidator">Validator for XML service configurations.</param>
        /// <param name="jsonServiceValidator">Validator for JSON service configurations.</param>
        /// <param name="processHelper">Helper for process related formatting and parsing.</param>
        /// <exception cref="ArgumentNullException">
        /// Thrown when <paramref name="serviceRepository"/>, <paramref name="serviceManager"/>,
        /// <paramref name="xmlServiceValidator"/>, <paramref name="jsonServiceValidator"/>, or
        /// <paramref name="processHelper"/> is <c>null</c>.
        /// </exception>
        public ImportServiceCommand(
            IServiceRepository serviceRepository,
            IServiceManager serviceManager,
            IXmlServiceValidator xmlServiceValidator,
            IJsonServiceValidator jsonServiceValidator,
            IProcessHelper processHelper)
        {
            _serviceRepository = serviceRepository ?? throw new ArgumentNullException(nameof(serviceRepository));
            _xmlServiceValidator = xmlServiceValidator ?? throw new ArgumentNullException(nameof(xmlServiceValidator));
            _jsonServiceValidator = jsonServiceValidator ?? throw new ArgumentNullException(nameof(jsonServiceValidator));
            _serviceManager = serviceManager ?? throw new ArgumentNullException(nameof(serviceManager));
            _processHelper = processHelper ?? throw new ArgumentNullException(nameof(processHelper));
        }

        /// <summary>
        /// Executes the import of a service configuration file.
        /// Validates the file, imports it, and optionally installs the service.
        /// </summary>
        /// <param name="opts">Import service options.</param>
        /// <param name="cancellationToken">Optional cancellation token.</param>
        /// <returns>A <see cref="CommandResult"/> indicating success or failure.</returns>
        [SuppressMessage("Trimming", "IL2026", Justification = "Serializer types are preserved via linker.xml")]
        public async Task<CommandResult> ExecuteAsync(ImportServiceOptions opts, CancellationToken cancellationToken = default)
        {
            var action = string.Format(Strings.Msg_ImportServiceAction, opts.Path);
            var suggestion = Strings.Msg_ImportServiceSuggestion;

            return await ExecuteWithHandlingAsync("import", action, suggestion, async () =>
            {
                // Validate configuration file type
                if (!Helpers.Helper.TryParseFileType(opts.ConfigFileType, out var configFileType, out var parseError))
                    return CommandResult.Fail(parseError);

                // Validate file path presence
                if (string.IsNullOrWhiteSpace(opts.Path))
                    return CommandResult.Fail(Strings.Msg_PathRequired);

                // Pre-flight elevation check
                if (!BypassElevationCheck)
                {
                    SecurityHelper.EnsureAdministrator();
                }

                // ROBUSTNESS: Delegate the complex path canonicalization, UNC blocking, and
                // defense-in-depth symlink/junction guard checks to the centralized ImportGuard.
                var securityResult = ImportGuard.ValidatePathSecurityAndSize(opts.Path, out string content);
                if (!securityResult.IsValid || content == null)
                {
                    Logger.Error(securityResult.ErrorMessage);
                    return CommandResult.Fail(securityResult.ErrorMessage);
                }

                // Extract the fully resolved, safe path token
                string fullPath = securityResult.ValidPath.ResolvedPath;

                // Process the content ImportGuard already read and size-checked, based on its type (fullPath is used only in the log lines below)
                CommandResult result;

                switch (configFileType)
                {
                    case ConfigFileType.Xml:
                        result = await ProcessXmlAsync(opts, content, cancellationToken: cancellationToken);
                        break;
                    case ConfigFileType.Json:
                        result = await ProcessJsonAsync(opts, content, cancellationToken: cancellationToken);
                        break;
                    default:
                        return CommandResult.Fail(string.Format(Strings.Msg_UnsupportedFileType, opts.ConfigFileType));
                }

                if (result.IsSuccess)
                {
                    Logger.Info($"Successfully imported {configFileType} configuration from {fullPath}.");
                }
                else
                {
                    Logger.Error($"Failed to import {configFileType} configuration from {fullPath}. Error: {result.Message}");
                }

                return result;
            });
        }

        /// <summary>
        /// Validates and imports an XML service configuration file.
        /// </summary>
        /// <param name="opts">Import service options.</param>
        /// <param name="content">The content of the XML configuration file.</param>
        /// <param name="cancellationToken">Optional cancellation token</param>
        /// <returns>A <see cref="CommandResult"/> indicating success or failure.</returns>
        private Task<CommandResult> ProcessXmlAsync(ImportServiceOptions opts, string content, CancellationToken cancellationToken = default)
        {
            return ProcessImportInternalAsync(
                opts,
                content,
                "XML",
                // The tuple element types are spelled out because C# 7.3 cannot target-type a
                // conditional whose two branches each leave a different element as a bare null.
                xmlContent => _xmlServiceValidator.TryValidate(xmlContent, opts.SkipPathValidation, out var err, out var dto)
                    ? (true, (string)null, dto)
                    : (false, err, (ServiceDto)null),
                dto => _serviceRepository.UpsertAsync(
                        dto,
                        preserveExistingRuntimeState: true,
                        preserveExistingCredentials: true,
                        cancellationToken: cancellationToken
                        ),
                cancellationToken: cancellationToken);
        }

        /// <summary>
        /// Validates and imports a JSON service configuration file.
        /// </summary>
        /// <param name="opts">Import service options.</param>
        /// <param name="content">The content of the JSON configuration file.</param>
        /// <param name="cancellationToken">Optional cancellation token</param>
        /// <returns>A <see cref="CommandResult"/> indicating success or failure.</returns>
        [SuppressMessage("Trimming", "IL2026", Justification = "Serializer types are preserved via linker.xml")]
        private Task<CommandResult> ProcessJsonAsync(ImportServiceOptions opts, string content, CancellationToken cancellationToken = default)
        {
            return ProcessImportInternalAsync(
                opts,
                content,
                "JSON",
                // The tuple element types are spelled out because C# 7.3 cannot target-type a
                // conditional whose two branches each leave a different element as a bare null.
                jsonContent => _jsonServiceValidator.TryValidate(jsonContent, opts.SkipPathValidation, out var err, out var dto)
                    ? (true, (string)null, dto)
                    : (false, err, (ServiceDto)null),
                dto => _serviceRepository.UpsertAsync(
                        dto,
                        preserveExistingRuntimeState: true,
                        preserveExistingCredentials: true,
                        cancellationToken: cancellationToken
                        ),
                cancellationToken: cancellationToken);
        }

        /// <summary>
        /// Core logic for processing service imports across different formats.
        /// </summary>
        /// <param name="opts">Import service options; <see cref="ImportServiceOptions.InstallService"/> decides whether step 4 runs,
        /// and <see cref="ImportServiceOptions.SkipPathValidation"/> whether a configured path that does not exist is a warning
        /// instead of an error.</param>
        /// <param name="content">The raw configuration file content, already read and size-checked by the caller.</param>
        /// <param name="formatName">The format label used in messages ("XML" or "JSON").</param>
        /// <param name="validator">Format-specific validation; parses <paramref name="content"/> once and returns
        /// whether it is valid, the error text when it is not, and the parsed definition when it is.</param>
        /// <param name="repoImporter">Persists the deserialized DTO and returns the number of affected rows.</param>
        /// <param name="cancellationToken">Optional cancellation token.</param>
        /// <returns>A <see cref="CommandResult"/> indicating success or the first failing step.</returns>
        private async Task<CommandResult> ProcessImportInternalAsync(
             ImportServiceOptions opts,
             string content,
             string formatName,
             Func<string, (bool Valid, string Error, ServiceDto Dto)> validator,
             Func<ServiceDto, Task<int>> repoImporter,
             CancellationToken cancellationToken = default)
        {
            // 1. Format Validation, which also materializes the definition (one parse per import)
            var (isValid, error, dto) = validator(content);
            if (!isValid)
                return CommandResult.Fail(string.Format(Strings.Msg_ImportFormatInvalid, formatName, error));

            if (dto == null)
                return CommandResult.Fail(Strings.Msg_ImportDeserializationFailure);

            // 2. Path validation. With --skipPathValidation only an empty required path fails here; the paths that do not
            // exist on this machine are kept as they are and listed in a warning.
            var pathValidation = ValidateServicePaths(dto, opts.SkipPathValidation);
            if (!pathValidation.IsSuccess)
                return pathValidation;

            var warning = string.Empty;
            if (opts.SkipPathValidation)
            {
                var notFound = ServicePathValidator.FindNonExistentPaths(dto, _processHelper.ValidatePath);
                if (notFound.Count > 0)
                {
                    var pathList = ServicePathValidator.FormatPathList(notFound);
                    Logger.Warn($"Importing service '{dto.Name}' with paths that do not exist on this machine (--skipPathValidation):{Environment.NewLine}{pathList}");
                    warning = string.Format(Strings.Msg_ImportPathsNotFound, pathList) + Environment.NewLine;
                }
            }

            // 3. Repository Import (only after validation passes). A stored row that no longer decrypts is never
            // overwritten; say why, with what to do, rather than a generic failure.
            int affected;
            try
            {
                affected = await repoImporter(dto);
            }
            catch (ServiceDecryptionFailedException ex)
            {
                return CommandResult.Fail(ex.Message);
            }
            if (affected <= 0)
            {
                Logger.Error($"Repository upsert for service '{dto.Name}' reported 0 affected rows.");
                return CommandResult.Fail(string.Format(Strings.Msg_ImportRepoFailure, formatName));
            }

            if (!opts.InstallService)
                return CommandResult.Ok(warning + string.Format(Strings.Msg_ImportSuccessNoInstall, formatName));

            // 4. Installation
            var installResult = await TryInstallServiceAsync(dto.Name ?? string.Empty, formatName, cancellationToken);
            return installResult.IsSuccess ? CommandResult.Ok(warning + installResult.Message) : installResult;
        }

        /// <summary>
        /// Validates all system paths defined in the service DTO using reflection-based attribute discovery.
        /// </summary>
        /// <param name="service">The service configuration DTO to validate.</param>
        /// <param name="skipPathExistenceChecks">When <c>true</c>, only an empty required path is a failure; whether a path
        /// resolves has already been checked by the format validator, and whether it exists is not checked.</param>
        /// <returns>A <see cref="CommandResult"/> indicating success or the specific validation failure.</returns>
        private CommandResult ValidateServicePaths(ServiceDto service, bool skipPathExistenceChecks)
        {
            Func<string, bool, bool> validatePath = _processHelper.ValidatePath;
            if (skipPathExistenceChecks)
                validatePath = (path, isFile) => true;

            var violation = ServicePathValidator.FindFirstViolation(service, validatePath);
            if (violation != null)
            {
                // ExecutablePath keeps the CLI-specific message because it interpolates the offending value.
                if (violation.Property.Name == nameof(ServiceDto.ExecutablePath))
                {
                    return CommandResult.Fail(string.Format(
                        Strings.Msg_InvalidExecutablePath,
                        violation.Value ?? string.Empty));
                }

                return CommandResult.Fail(violation.ResolveErrorMessage());
            }

            return CommandResult.Ok();
        }

        /// <summary>
        /// Attempts to install a service by its name.
        /// </summary>
        /// <param name="serviceName">The name of the service to install.</param>
        /// <param name="format">The configuration file format (XML or JSON).</param>
        /// <param name="cancellationToken">Optional cancellation token.</param>
        /// <returns>A <see cref="CommandResult"/> indicating success or failure of installation.</returns>
        private async Task<CommandResult> TryInstallServiceAsync(string serviceName, string format, CancellationToken cancellationToken = default)
        {
            // 1. Retrieve the service domain object
            var serviceDto = await _serviceRepository.GetByNameAsync(serviceName, decrypt: true, cancellationToken: cancellationToken);

            if (serviceDto == null)
            {
                Logger.Error($"Service lookup failed after import. Service: {serviceName}");
                return CommandResult.Fail(string.Format(Strings.Msg_ImportInstallLookupFailure, serviceName));
            }

            var serviceDomain = ServiceDtoMapper.ToDomain(_serviceManager, serviceDto);

            // 2. Attempt service installation
            var res = await serviceDomain.InstallAsync(isCLI: true, cancellationToken: cancellationToken);

            if (res.IsSuccess)
            {
                Logger.Info($"Service imported and installed successfully: {serviceName}");
                return CommandResult.Ok(string.Format(Strings.Msg_ImportInstallSuccess, format, serviceName));
            }

            Logger.Error($"Installation failed for {serviceName}: {res.ErrorMessage}");
            return res.ToFailure();
        }

    }
}

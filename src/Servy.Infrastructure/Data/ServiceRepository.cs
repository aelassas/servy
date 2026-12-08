using Servy.Core.Config;
using Servy.Core.Data;
using Servy.Core.DTOs;
using Servy.Core.Logging;
using Servy.Core.Security;
using Servy.Core.Services;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace Servy.Infrastructure.Data
{
    /// <summary>
    /// Repository for managing <see cref="ServiceDto"/> entities in the database.
    /// Encrypts every field listed in <c>SensitiveFields</c> (the account password, the heartbeat URL, the parameters of the
    /// process, its hooks and its failure program, and the environment variables of the process and its pre-launch hook)
    /// before it is stored and decrypts it on read, and builds its SQL from <see cref="SqlConstants"/> so the statements
    /// cannot diverge.
    /// </summary>
    public class ServiceRepository : IServiceRepository
    {
        private const string CorruptMarkerFormat = DecryptionFailureMarker.CorruptFormat;
        private const string LegacyBlockedMarker = DecryptionFailureMarker.LegacyBlocked;
        private const string OriginalDescriptionSeparator = DecryptionFailureMarker.OriginalDescriptionSeparator;

        private readonly IDapperExecutor _dapper;
        private readonly ISecureData _secureData;
        private readonly IXmlServiceSerializer _xmlServiceSerializer;
        private readonly IJsonServiceSerializer _jsonServiceSerializer;

        /// <summary>
        /// A centralized registry of sensitive fields that require encryption at rest.
        /// Iterating this array prevents divergence between encryption and decryption paths.
        /// </summary>
        private static readonly (Func<ServiceDto, string> Get, Action<ServiceDto, string> Set, string Name)[] SensitiveFields =
        {
            (d => d.Parameters,                      (d, v) => d.Parameters = v,                      nameof(ServiceDto.Parameters)),
            (d => d.FailureProgramParameters,       (d, v) => d.FailureProgramParameters = v,       nameof(ServiceDto.FailureProgramParameters)),
            (d => d.PreLaunchParameters,            (d, v) => d.PreLaunchParameters = v,            nameof(ServiceDto.PreLaunchParameters)),
            (d => d.PostLaunchParameters,           (d, v) => d.PostLaunchParameters = v,           nameof(ServiceDto.PostLaunchParameters)),
            (d => d.Password,                       (d, v) => d.Password = v,                       nameof(ServiceDto.Password)),
            (d => d.EnvironmentVariables,           (d, v) => d.EnvironmentVariables = v,           nameof(ServiceDto.EnvironmentVariables)),
            (d => d.PreLaunchEnvironmentVariables, (d, v) => d.PreLaunchEnvironmentVariables = v, nameof(ServiceDto.PreLaunchEnvironmentVariables)),
            (d => d.PreStopParameters,              (d, v) => d.PreStopParameters = v,              nameof(ServiceDto.PreStopParameters)),
            (d => d.PostStopParameters,             (d, v) => d.PostStopParameters = v,             nameof(ServiceDto.PostStopParameters)),
            (d => d.HeartbeatUrl,                   (d, v) => d.HeartbeatUrl = v,                   nameof(ServiceDto.HeartbeatUrl)),
        };

        /// <summary>
        /// Initializes a new instance of the <see cref="ServiceRepository"/> class.
        /// </summary>
        /// <param name="dapper">The Dapper executor used to perform database operations. Must not be null.</param>
        /// <param name="secureData">The service that encrypts and decrypts the sensitive fields. Must not be null.</param>
        /// <param name="xmlServiceSerializer">The service responsible for serializing XML. Must not be null.</param>
        /// <param name="jsonServiceSerializer">The service responsible for serializing JSON. Must not be null.</param>
        /// <exception cref="ArgumentNullException">Thrown if any dependency is null.</exception>
        public ServiceRepository(
            IDapperExecutor dapper,
            ISecureData secureData,
            IXmlServiceSerializer xmlServiceSerializer,
            IJsonServiceSerializer jsonServiceSerializer
            )
        {
            _dapper = dapper ?? throw new ArgumentNullException(nameof(dapper));
            _secureData = secureData ?? throw new ArgumentNullException(nameof(secureData));
            _xmlServiceSerializer = xmlServiceSerializer ?? throw new ArgumentNullException(nameof(xmlServiceSerializer));
            _jsonServiceSerializer = jsonServiceSerializer ?? throw new ArgumentNullException(nameof(jsonServiceSerializer));
        }

        #region DTO methods

        /// <inheritdoc />
        public virtual async Task<int> UpsertAsync(ServiceDto service, bool preserveExistingRuntimeState, bool preserveExistingCredentials, CancellationToken cancellationToken = default)
        {
            EnsureStoredRowDecryptable(service, await GetByNameAsync(service?.Name, decrypt: false, cancellationToken));
            var encryptedService = CreateEncryptedClone(service);

            // The PreserveServiceState column is NOT NULL (#8384): an explicit NULL would fail the insert, where an
            // absent value means the default
            encryptedService.PreserveServiceState = encryptedService.PreserveServiceState ?? AppConfig.DefaultPreserveServiceState;

            await PatchRuntimeStateAsync(
                incoming: encryptedService,
                preserveExistingRuntimeState: preserveExistingRuntimeState,
                preserveExistingCredentials: preserveExistingCredentials,
                cancellationToken: cancellationToken);

            var sql = $@"
                INSERT INTO {SqlConstants.ServicesTableName} ({SqlConstants.InsertColumns})
                VALUES ({SqlConstants.InsertValues})
                ON CONFLICT(Name COLLATE UNICODE_NOCASE) DO UPDATE SET
                {SqlConstants.UpsertSet};
                SELECT id FROM {SqlConstants.ServicesTableName} WHERE Name = @Name COLLATE UNICODE_NOCASE;";

            var id = await _dapper.ExecuteScalarAsync<int>(sql, encryptedService, cancellationToken: cancellationToken);
            service.Id = id;

            return id;
        }

        /// <inheritdoc />
        public virtual async Task<int> DeleteAsync(string name, CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(name)) return 0;

            string sql = $"DELETE FROM {SqlConstants.ServicesTableName} WHERE Name = @Name COLLATE UNICODE_NOCASE;";

            return await ResolveWithLegacyFallbackAsync(
                sql: sql,
                queryExecutor: (executedSql, parameters) => _dapper.ExecuteAsync(executedSql, parameters, cancellationToken: cancellationToken),
                name: name,
                fallbackEvaluationPredicate: rowsAffected => rowsAffected == 0,
                cancellationToken: cancellationToken
            );
        }

        /// <inheritdoc />
        public virtual async Task<ServiceDto> GetByNameAsync(string name, bool decrypt = true, CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(name)) return null;

            string sql = $"SELECT * FROM {SqlConstants.ServicesTableName} WHERE Name = @Name COLLATE UNICODE_NOCASE;";
            var dto = await ResolveByNameAsync<ServiceDto>(sql, name, cancellationToken: cancellationToken);

            if (decrypt) SafeDecrypt(dto);
            return dto;
        }

        /// <inheritdoc />
        public virtual async Task<int?> GetServicePidAsync(string name, CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(name)) return null;
            string sql = $"SELECT Pid FROM {SqlConstants.ServicesTableName} WHERE Name = @Name COLLATE UNICODE_NOCASE LIMIT 1;";
            var pid = await ResolveByNameAsync<int?>(sql, name, cancellationToken: cancellationToken);
            return pid;
        }

        /// <inheritdoc />
        public virtual async Task<ServiceConsoleStateDto> GetServiceConsoleStateAsync(string name, CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(name)) return null;
            string sql = $@"
                SELECT Pid, ActiveStdoutPath, ActiveStderrPath
                FROM {SqlConstants.ServicesTableName}
                WHERE Name = @Name COLLATE UNICODE_NOCASE
                LIMIT 1;";
            var dto = await ResolveByNameAsync<ServiceConsoleStateDto>(sql, name, cancellationToken: cancellationToken);
            return dto;
        }

        /// <inheritdoc />
        public virtual async Task<int> UpdateRuntimeStateAsync(string name, ServiceRuntimeStateDto state, CancellationToken cancellationToken = default)
        {
            if (state == null) throw new ArgumentNullException(nameof(state));
            if (string.IsNullOrWhiteSpace(name)) return 0;

            string previousStopTimeout = state.UpdatePreviousStopTimeout ? ", PreviousStopTimeout = @PreviousStopTimeout" : string.Empty;
            string sql = $@"
                UPDATE {SqlConstants.ServicesTableName}
                SET Pid = @Pid, ActiveStdoutPath = @ActiveStdoutPath, ActiveStderrPath = @ActiveStderrPath{previousStopTimeout}
                WHERE Name = @Name COLLATE UNICODE_NOCASE;";

            return await ExecuteByNameAsync(sql, name, n => new
            {
                Name = n,
                state.Pid,
                state.ActiveStdoutPath,
                state.ActiveStderrPath,
                state.PreviousStopTimeout,
            }, cancellationToken);
        }

        /// <inheritdoc />
        public virtual async Task<int> UpdateDescriptionAndStartupTypeAsync(string name, string description, int? startupType, CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(name)) return 0;

            string startupTypeAssignment = startupType.HasValue ? ", StartupType = @StartupType" : string.Empty;
            string sql = $@"
                UPDATE {SqlConstants.ServicesTableName}
                SET Description = @Description{startupTypeAssignment}
                WHERE Name = @Name COLLATE UNICODE_NOCASE;";

            return await ExecuteByNameAsync(sql, name, n => new
            {
                Name = n,
                Description = description,
                StartupType = startupType,
            }, cancellationToken);
        }

        /// <inheritdoc />
        public virtual async Task<RestartAttemptsDto> GetRestartAttemptsAsync(string name, CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(name)) return null;
            string sql = $@"
                SELECT Name, RestartAttempts, RestartAttemptsUpdatedAtTicks
                FROM {SqlConstants.ServicesTableName}
                WHERE Name = @Name COLLATE UNICODE_NOCASE
                LIMIT 1;";

            var row = await ResolveByNameAsync<ServiceDto>(sql, name, cancellationToken);
            if (row == null) return null;

            return new RestartAttemptsDto
            {
                Attempts = row.RestartAttempts.GetValueOrDefault() < 0 ? 0 : row.RestartAttempts.GetValueOrDefault(),
                UpdatedAtUtc = row.RestartAttemptsUpdatedAtTicks.HasValue
                    && row.RestartAttemptsUpdatedAtTicks.Value >= DateTime.MinValue.Ticks
                    && row.RestartAttemptsUpdatedAtTicks.Value <= DateTime.MaxValue.Ticks
                    ? new DateTime(row.RestartAttemptsUpdatedAtTicks.Value, DateTimeKind.Utc)
                    : (DateTime?)null,
            };
        }

        /// <inheritdoc />
        public virtual async Task<int> UpdateRestartAttemptsAsync(string name, int attempts, DateTime updatedAtUtc, CancellationToken cancellationToken = default)
        {
            if (attempts < 0) throw new ArgumentOutOfRangeException(nameof(attempts), "The restart attempts counter cannot be negative.");
            if (string.IsNullOrWhiteSpace(name)) return 0;

            string sql = $@"
                UPDATE {SqlConstants.ServicesTableName}
                SET RestartAttempts = @RestartAttempts, RestartAttemptsUpdatedAtTicks = @RestartAttemptsUpdatedAtTicks
                WHERE Name = @Name COLLATE UNICODE_NOCASE;";

            long ticks = updatedAtUtc.Kind == DateTimeKind.Local ? updatedAtUtc.ToUniversalTime().Ticks : updatedAtUtc.Ticks;
            return await ExecuteByNameAsync(sql, name, n => new
            {
                Name = n,
                RestartAttempts = attempts,
                RestartAttemptsUpdatedAtTicks = ticks,
            }, cancellationToken);
        }

        /// <inheritdoc />
        public virtual async Task<IEnumerable<ServiceDto>> GetAllAsync(bool decrypt = true, CancellationToken cancellationToken = default)
        {
            string sql = $"SELECT * FROM {SqlConstants.ServicesTableName} ORDER BY Name COLLATE UNICODE_NOCASE ASC;";
            var list = await _dapper.QueryAsync<ServiceDto>(sql, cancellationToken: cancellationToken);

            if (decrypt) SafeDecryptAll(list, cancellationToken);

            return list;
        }

        /// <inheritdoc />
        public virtual async Task<IEnumerable<ServiceDto>> SearchAsync(string keyword, bool decrypt = true, CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(keyword))
            {
                return await GetAllAsync(decrypt, cancellationToken: cancellationToken);
            }

            var all = await GetAllAsync(decrypt, cancellationToken: cancellationToken);
            var needle = keyword.Trim();

            return all.Where(s =>
                (s.Name?.IndexOf(needle, StringComparison.OrdinalIgnoreCase) >= 0) ||
                (s.Description?.IndexOf(needle, StringComparison.OrdinalIgnoreCase) >= 0))
                .ToList();
        }

        /// <inheritdoc />
        public virtual async Task<string> ExportXmlAsync(string name, CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(name)) return string.Empty;

            var service = await GetByNameAsync(name, decrypt: true, cancellationToken: cancellationToken);
            if (service == null) return string.Empty;

            // A row read with a field that does not decrypt comes back with every sensitive field cleared, and one refused
            // for its pre-v2 encryption with ciphertext still in the fields that were not decrypted. Written to a file
            // either would look complete, and an import would store it over the real values.
            if (DecryptionFailureMarker.HasDecryptionFailure(service))
                throw service.LegacyEncryptionBlocked
                    ? ServiceDecryptionFailedException.ForLegacyEncryption(service.Name, null, null)
                    : new ServiceDecryptionFailedException(service.Name, null);

            // The serializer logs and swallows its own failure and returns null. An empty string here would read as "no such
            // service" and be written to the export file as an empty export, so a failure for a service that exists is thrown.
            return _xmlServiceSerializer.Serialize(service)
                ?? throw new InvalidOperationException($"The configuration of service '{service.Name}' could not be serialized to XML.");
        }

        /// <inheritdoc />
        public virtual async Task<string> ExportJsonAsync(string name, CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(name)) return string.Empty;
            var service = await GetByNameAsync(name, decrypt: true, cancellationToken: cancellationToken);
            if (service == null) return string.Empty;

            // A row read with a field that does not decrypt comes back with every sensitive field cleared, and one refused
            // for its pre-v2 encryption with ciphertext still in the fields that were not decrypted. Written to a file
            // either would look complete, and an import would store it over the real values.
            if (DecryptionFailureMarker.HasDecryptionFailure(service))
                throw service.LegacyEncryptionBlocked
                    ? ServiceDecryptionFailedException.ForLegacyEncryption(service.Name, null, null)
                    : new ServiceDecryptionFailedException(service.Name, null);

            // The serializer logs and swallows its own failure and returns null. An empty string here would read as "no such
            // service" and be written to the export file as an empty export, so a failure for a service that exists is thrown.
            return _jsonServiceSerializer.Serialize(service)
                ?? throw new InvalidOperationException($"The configuration of service '{service.Name}' could not be serialized to JSON.");
        }

        #endregion

        #region Private Helpers

        /// <summary>
        /// Runs an asynchronous single-row lookup by service name, through the legacy
        /// whitespace fallback helper.
        /// </summary>
        /// <typeparam name="T">The expected return type of the database record or primitive scalar value.</typeparam>
        /// <param name="sql">The target parameterized SQL statement to execute.</param>
        /// <param name="name">The name of the service used to query the data store layer.</param>
        /// <param name="cancellationToken">A token to monitor for cancellation requests during the asynchronous sequence.</param>
        /// <returns>
        /// A task representing the asynchronous operation. The task result contains the retrieved
        /// value of type <typeparamref name="T"/> if matched; otherwise, the default value of <typeparamref name="T"/>.
        /// </returns>
        private Task<T> ResolveByNameAsync<T>(string sql, string name, CancellationToken cancellationToken)
        {
            return ResolveWithLegacyFallbackAsync(
                sql: sql,
                queryExecutor: (executedSql, parameters) => _dapper.QuerySingleOrDefaultAsync<T>(executedSql, parameters, cancellationToken: cancellationToken),
                name: name,
                fallbackEvaluationPredicate: result => EqualityComparer<T>.Default.Equals(result, default),
                cancellationToken: cancellationToken
            );
        }

        /// <summary>
        /// Executes a write keyed by service name with the same legacy whitespace fallback as the reads: the trimmed name
        /// first, then the verbatim name when nothing was written and the two differ (Servy &lt;= 8.3 rows).
        /// </summary>
        /// <param name="sql">The parameterized SQL statement to execute (must use a @Name parameter).</param>
        /// <param name="name">The service name as given.</param>
        /// <param name="parametersFor">Builds the statement's parameters for one variant of the name.</param>
        /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
        /// <returns>The number of rows written.</returns>
        private async Task<int> ExecuteByNameAsync(string sql, string name, Func<string, object> parametersFor, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var trimmed = name.Trim();
            var rows = await _dapper.ExecuteAsync(sql, parametersFor(trimmed), cancellationToken: cancellationToken);

            if (rows == 0 && name != trimmed)
            {
                cancellationToken.ThrowIfCancellationRequested();
                rows = await _dapper.ExecuteAsync(sql, parametersFor(name), cancellationToken: cancellationToken);
            }

            return rows;
        }

        /// <summary>
        /// Orchestrates an asynchronous data store command using a unified legacy whitespace fallback execution pattern.
        /// Evaluates the primary trimmed criteria, conditionally routing to verbatim untrimmed parameters if a historical
        /// record configuration (Servy &lt;= 8.3 zombie rows) matches the evaluation predicate.
        /// </summary>
        /// <typeparam name="T">The type of the expected query return payload or operational status identifier.</typeparam>
        /// <param name="sql">The parameterized SQL statement to execute (must use a @Name parameter).</param>
        /// <param name="queryExecutor">Delegate that runs <paramref name="sql"/> with the supplied parameters.</param>
        /// <param name="name">The service name as given; queried trimmed first, then verbatim.</param>
        /// <param name="fallbackEvaluationPredicate">Returns true when the trimmed-name result is "empty" and the verbatim-name fallback should be attempted.</param>
        /// <param name="cancellationToken">A token to monitor for cancellation requests; checked before each query.</param>
        /// <returns>A task representing the asynchronous orchestration. The task result contains the trimmed-name query, or the verbatim-name fallback result for legacy whitespace rows.</returns>
        private static async Task<T> ResolveWithLegacyFallbackAsync<T>(
            string sql,
            Func<string, object, Task<T>> queryExecutor,
            string name,
            Func<T, bool> fallbackEvaluationPredicate,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var result = await queryExecutor(sql, new { Name = name.Trim() });

            // Legacy rows (Servy <= 8.3) stored Name with whitespace verbatim.
            if (fallbackEvaluationPredicate(result) && name != name.Trim())
            {
                cancellationToken.ThrowIfCancellationRequested();
                result = await queryExecutor(sql, new { Name = name });
            }

            return result;
        }

        /// <summary>
        /// Safely attempts decryption on a single DTO, channeling errors to isolation logic.
        /// </summary>
        private void SafeDecrypt(ServiceDto dto)
        {
            if (dto == null) return;

            try
            {
                DecryptDto(dto);
            }
            catch (SecureDataLegacyBlockedException ex)
            {
                HandleLegacyBlockedDecryption(dto, ex);
            }
            catch (InvalidOperationException ex)
            {
                HandleCorruptServiceDecryption(dto, ex);
            }
        }

        /// <summary>
        /// Flags a record whose ciphertext was refused by legacy policy. The payload was never examined,
        /// so the record is intact; the field that was refused and the ones after it are left as stored ciphertext,
        /// while the ones <see cref="DecryptDto"/> had already decrypted stay in clear text.
        /// </summary>
        private void HandleLegacyBlockedDecryption(ServiceDto dto, SecureDataLegacyBlockedException ex)
        {
            if (dto == null) return;

            Logger.Warn($"Legacy ciphertext refused by policy for service '{dto.Name}'. {ex.Message}");

            // The marker is display text; this flag is what every save-side refusal reads, so a stored
            // marker left behind by a v9.5 save (#5186) cannot refuse a row whose secrets do decrypt.
            dto.DecryptionFailed = true;
            dto.LegacyEncryptionBlocked = true;

            dto.Description = $"{LegacyBlockedMarker}{OriginalDescriptionSeparator}{dto.Description}";
        }

        /// <summary>
        /// Iterates over a collection of DTOs, validating cancellation boundaries and executing safe field isolation.
        /// </summary>
        private void SafeDecryptAll(IEnumerable<ServiceDto> list, CancellationToken cancellationToken)
        {
            foreach (var dto in list)
            {
                cancellationToken.ThrowIfCancellationRequested();
                SafeDecrypt(dto);
            }
        }

        /// <summary>
        /// Reads the stored row of the same service and copies its runtime state, its credentials, or both into the
        /// incoming DTO, as the two flags ask. This ensures that a write over a running service does not clobber
        /// its PID or active log paths, which would break Manager tracking, and that an import does not erase the
        /// stored account.
        /// </summary>
        /// <param name="incoming">The encrypted clone <see cref="UpsertAsync"/> is about to write; it is modified in place.</param>
        /// <param name="preserveExistingRuntimeState">Required flag to preserve runtime state (PID, ActiveStdoutPath, ActiveStderrPath, PreviousStopTimeout, RestartAttempts and its timestamp).</param>
        /// <param name="preserveExistingCredentials">Required flag to preserve existing credentials (RunAsLocalSystem, UserAccount, Password).</param>
        /// <param name="cancellationToken">A token to cancel the asynchronous operation.</param>
        private async Task PatchRuntimeStateAsync(ServiceDto incoming, bool preserveExistingRuntimeState, bool preserveExistingCredentials, CancellationToken cancellationToken)
        {
            if (!preserveExistingRuntimeState && !preserveExistingCredentials) return;

            if (string.IsNullOrWhiteSpace(incoming.Name)) return;

            // Fetch the stored row without decrypting it: incoming is already the encrypted clone, so the password
            // copied into it must still be ciphertext, or it would be written to the database in clear text.
            var existing = await GetByNameAsync(incoming.Name, decrypt: false, cancellationToken: cancellationToken);

            if (existing != null)
                ApplyRuntimeState(
                    incoming: incoming,
                    existing: existing,
                    preserveExistingRuntimeState: preserveExistingRuntimeState,
                    preserveExistingCredentials: preserveExistingCredentials
                    );
        }

        /// <summary>
        /// Copies the stored row's runtime state and, when asked, its credentials into an incoming configuration
        /// before it is written, so a write that does not carry them does not erase them.
        /// </summary>
        /// <remarks>
        /// <para>
        /// <b>Single Source of Truth (SSoT):</b> This utility acts as the centralized authority for tracking fields
        /// that are excluded from external export files: the runtime state and credentials marked <c>[JsonIgnore]</c> and
        /// <c>[XmlIgnore]</c>, and <c>UserAccount</c> when <see cref="ServiceDto.ShouldSerializeUserAccount"/> returns false.
        /// </para>
        /// <para>
        /// If these fields are omitted on import, the update would overwrite <c>Pid</c> and the active
        /// log paths with <c>NULL</c>, and the Manager would lose track of the running process.
        /// </para>
        /// </remarks>
        /// <param name="incoming">The fresh configuration DTO targeted for database persistence.</param>
        /// <param name="existing">The row currently stored in the database for the same service name.</param>
        /// <param name="preserveExistingRuntimeState">Required flag to preserve runtime state (PID, ActiveStdoutPath, ActiveStderrPath, PreviousStopTimeout, RestartAttempts and its timestamp).</param>
        /// <param name="preserveExistingCredentials">Required flag to preserve existing credentials (RunAsLocalSystem, UserAccount, Password),
        /// unless <paramref name="incoming"/> names a passwordless account (a local one with no password included), which is then kept,
        /// or the stored account is itself passwordless (one an export writes), which is then reset to the LocalSystem baseline.</param>
        private static void ApplyRuntimeState(ServiceDto incoming, ServiceDto existing, bool preserveExistingRuntimeState, bool preserveExistingCredentials)
        {
            if (preserveExistingRuntimeState)
            {
                // Runtime state - never present in export files
                incoming.Pid = existing.Pid;
                incoming.ActiveStdoutPath = existing.ActiveStdoutPath;
                incoming.ActiveStderrPath = existing.ActiveStderrPath;
                incoming.PreviousStopTimeout = existing.PreviousStopTimeout;
                incoming.RestartAttempts = existing.RestartAttempts;
                incoming.RestartAttemptsUpdatedAtTicks = existing.RestartAttemptsUpdatedAtTicks;
            }

            // A passwordless account named by the import file is applied as it stands: it carries no secret, so
            // the file holds the whole identity and keeping the stored one would silently discard it. The import
            // keeps a local account only after a blank-password logon for it succeeded, so one that reaches this
            // point with no password is passwordless too, and no second logon is attempted here.
            var incomingIsPasswordless = incoming.RunAsLocalSystem == false
                && string.IsNullOrEmpty(incoming.Password)
                && ServiceAccounts.CanBePasswordless(incoming.UserAccount);
            if (preserveExistingCredentials && !incomingIsPasswordless)
            {
                // A stored passwordless account is written to every export, so a file that does not name it had
                // it removed: the service goes back to the password-less LocalSystem baseline instead.
                if (existing.ShouldSerializeUserAccount())
                {
                    incoming.RunAsLocalSystem = AppConfig.DefaultRunAsLocalSystem;
                    incoming.UserAccount = null;
                    incoming.Password = null;
                    return;
                }

                // Credentials & account - an account that needs a password is excluded from export for
                // security, so it must be preserved on import so updates do not wipe it.
                incoming.RunAsLocalSystem = existing.RunAsLocalSystem;
                incoming.UserAccount = existing.UserAccount;
                incoming.Password = existing.Password;

                // Say so here, where it is decided: the import notice only describes the file, which never
                // carries a password, so it cannot tell the operator that this account was kept.
                if (existing.RunAsLocalSystem == false
                    && !string.IsNullOrEmpty(existing.UserAccount)
                    && !string.IsNullOrEmpty(existing.Password))
                {
                    Logger.Info($"Import: Service '{incoming.Name}' already exists with the logon account '{existing.UserAccount}', which has a stored password. " +
                                "An import file never carries a password, so the stored account and its password are kept.");
                }
            }
        }

        /// <summary>
        /// Refuses to write a service whose stored row has a sensitive field that no longer decrypts with the current key,
        /// or that was itself read from such a row, so the stored ciphertext is never replaced with blanks. A stored field
        /// that uses the disabled pre-v2 encryption is refused with a message of its own, because the key is not involved.
        /// </summary>
        /// <param name="incoming">The service about to be written.</param>
        /// <param name="stored">The service's row as stored, not decrypted, or <see langword="null"/> when it has none.</param>
        /// <exception cref="ServiceDecryptionFailedException">Thrown when the row cannot be decrypted; nothing is written.</exception>
        private void EnsureStoredRowDecryptable(ServiceDto incoming, ServiceDto stored)
        {
            if (incoming == null) return;

            if (DecryptionFailureMarker.HasDecryptionFailure(incoming) && stored != null)
            {
                var refused = incoming.LegacyEncryptionBlocked
                    ? ServiceDecryptionFailedException.ForLegacyEncryption(incoming.Name, null, null)
                    : new ServiceDecryptionFailedException(incoming.Name, null);
                Logger.Error(refused.LogMessage);
                throw refused;
            }

            if (stored == null) return;

            foreach (var (get, _, name) in SensitiveFields)
            {
                try
                {
                    DecryptIfPresent(get(stored));
                }
                catch (SecureDataLegacyBlockedException ex)
                {
                    // Policy refusal of pre-v2 ciphertext: the key is not involved, so say so and name the route that works.
                    var refused = ServiceDecryptionFailedException.ForLegacyEncryption(stored.Name ?? incoming.Name, name, ex);
                    Logger.Error(refused.LogMessage, ex);
                    throw refused;
                }
                catch (Exception ex)
                {
                    var refused = new ServiceDecryptionFailedException(stored.Name ?? incoming.Name, name, ex);
                    Logger.Error(refused.LogMessage, ex);
                    throw refused;
                }
            }
        }

        /// <summary>
        /// Creates a shallow clone of the ServiceDto and encrypts sensitive fields.
        /// This prevents double-encryption and unintended mutation of the input object.
        /// </summary>
        /// <param name="source">The original DTO to clone and encrypt.</param>
        /// <returns>A new <see cref="ServiceDto"/> instance with sensitive fields encrypted.</returns>
        /// <exception cref="ArgumentNullException">Thrown when the target input source reference parameter is null.</exception>
        /// <exception cref="InvalidOperationException">Thrown when a specific field fails to encrypt.</exception>
        private ServiceDto CreateEncryptedClone(ServiceDto source)
        {
            if (source == null)
            {
                throw new ArgumentNullException(nameof(source));
            }

            // 1. Perform the shallow clone to isolate mutations from the original DTO
            var clone = (ServiceDto)source.Clone();

            // Strip any temporary UI decryption error markers from the description before persisting
            if (!string.IsNullOrEmpty(clone.Description))
            {
                clone.Description = DecryptionFailureMarker.Strip(clone.Description);
            }

            // 2. Iterate the SensitiveFields triplets to maintain parity with the decryption path
            foreach (var (get, set, name) in SensitiveFields)
            {
                try
                {
                    // EncryptIfPresent handles null/whitespace checks before invoking _secureData.Encrypt
                    set(clone, EncryptIfPresent(get(clone)));
                }
                catch (Exception ex)
                {
                    // 3. Log granular failure details to pinpoint the exact field causing the drift
                    Logger.Error($"Failed to encrypt field '{name}' for service '{source.Name}'.", ex);

                    // 4. Rethrow a descriptive exception to prevent an unencrypted or half-encrypted
                    // DTO from being persisted to the database.
                    throw new InvalidOperationException($"Encryption failed for field '{name}' on service '{source.Name}'.", ex);
                }
            }

            return clone;
        }

        /// <summary>
        /// Decrypts sensitive fields of a <see cref="ServiceDto"/> in-place.
        /// </summary>
        /// <param name="dto">The DTO to decrypt. If null, the method returns immediately.</param>
        /// <exception cref="InvalidOperationException">Thrown when a specific field fails to decrypt.</exception>
        private void DecryptDto(ServiceDto dto)
        {
            if (dto == null) return;

            foreach (var (get, set, name) in SensitiveFields)
            {
                try
                {
                    // DecryptIfPresent handles the null/whitespace check internally
                    set(dto, DecryptIfPresent(get(dto)));
                }
                catch (SecureDataLegacyBlockedException)
                {
                    // Policy refusal, not a decryption failure - propagate the classification intact.
                    throw;
                }
                catch (Exception ex)
                {
                    // Log with specific field and service context for faster triage
                    Logger.Error($"Failed to decrypt field '{name}' for service '{dto.Name}'.", ex);

                    // Rethrowing prevents the caller from operating on a DTO with mixed plaintext and ciphertext
                    throw new InvalidOperationException($"Decryption failed for field '{name}' on service '{dto.Name}'.", ex);
                }
            }
        }

        /// <summary>
        /// Encrypts a string if it is not null or white space.
        /// </summary>
        private string EncryptIfPresent(string value)
            => string.IsNullOrWhiteSpace(value) ? value : _secureData.Encrypt(value);

        /// <summary>
        /// Decrypts a string if it is not null or white space.
        /// </summary>
        private string DecryptIfPresent(string value)
            => string.IsNullOrWhiteSpace(value) ? value : _secureData.Decrypt(value);

        /// <summary>
        /// Gracefully handles individual record decryption failures to isolate data corruption.
        /// This prevents a single invalid row from poisoning multi-record queries.
        /// </summary>
        private void HandleCorruptServiceDecryption(ServiceDto dto, InvalidOperationException ex)
        {
            if (dto == null) return;

            // Capture the original root cause name if available for actionable diagnostic feedback
            string rootCauseName = ex.InnerException?.GetType().Name ?? ex.GetType().Name;

            // The marker is display text; this flag is what every save-side refusal reads, so a stored
            // marker left behind by a v9.5 save (#5186) cannot refuse a row whose secrets do decrypt.
            dto.DecryptionFailed = true;

            // Explicitly update descriptions to flag the target record in the UI
            dto.Description = $"{string.Format(CorruptMarkerFormat, rootCauseName)}{OriginalDescriptionSeparator}{dto.Description}";

            // Scrub every sensitive field via the SensitiveFields delegate table
            foreach (var field in SensitiveFields)
            {
                field.Set(dto, null);
            }
        }

        #endregion
    }
}

// Copyright 2026 Peaceful Studio OÜ
// SPDX-License-Identifier: Apache-2.0

using System.Data;
using System.Data.Common;
using System.Diagnostics;
using Canton.Ledger.Abstractions;
using Canton.Ledger.Kernel.Streams;
using Canton.Ledger.Kernel.Telemetry;
using Daml.Runtime;
using Daml.Runtime.Contracts;
using Daml.Runtime.Data;
using Daml.Runtime.Serialization;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Npgsql;

namespace Canton.Ledger.Pqs.Client;

/// <summary>
/// Implementation of <see cref="IPqsClient"/> using Npgsql for PostgreSQL queries.
/// </summary>
internal sealed partial class PqsClient : IPqsClient
{
    private static readonly ActivitySource ActivitySource = LedgerActivitySource.Create<PqsClient>();

    private const string SelectActiveSql = "SELECT contract_id, payload FROM active(@typeId)";
    private const string PageLimitParameter = "@pageLimit";
    private const string PageOffsetParameter = "@pageOffset";

    private readonly PqsClientOptions _options;
    private readonly ILogger _logger;
    private readonly Func<CancellationToken, ValueTask<NpgsqlConnection>> _openConnectionAsync;
    private readonly Func<NpgsqlCommand, CommandBehavior, CancellationToken, Task<DbDataReader>> _executeReaderAsync;
    private readonly int _queryBudgetCharacters;

    internal PqsClient(IOptions<PqsClientOptions> options, ILogger<PqsClient>? logger = null)
        : this((options ?? throw new ArgumentNullException(nameof(options))).Value, openConnectionAsync: null, logger)
    {
    }

    internal PqsClient(
        PqsClientOptions options,
        Func<CancellationToken, ValueTask<NpgsqlConnection>>? openConnectionAsync,
        ILogger<PqsClient>? logger,
        Func<NpgsqlCommand, CommandBehavior, CancellationToken, Task<DbDataReader>>? executeReaderAsync = null,
        int queryBudgetCharacters = PqsQueryBudget.Characters)
    {
        _queryBudgetCharacters = queryBudgetCharacters;
        _options = ValidateOptions(options);
        _logger = (logger ?? NullLogger<PqsClient>.Instance).RedactingExceptionsUnless(_options.EmitPartyAndContractSpanTags);
        _openConnectionAsync = openConnectionAsync ?? OpenConnectionFromOptionsAsync;
        _executeReaderAsync = executeReaderAsync ?? ExecuteReaderDirectlyAsync;
    }

    private static async Task<DbDataReader> ExecuteReaderDirectlyAsync(
        NpgsqlCommand command, CommandBehavior behavior, CancellationToken cancellationToken) =>
        await command.ExecuteReaderAsync(behavior, cancellationToken).ConfigureAwait(false);

    private async ValueTask<NpgsqlConnection> OpenConnectionFromOptionsAsync(CancellationToken cancellationToken)
    {
        var connection = new NpgsqlConnection(_options.ConnectionString);
        try
        {
            await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
            return connection;
        }
        catch
        {
            await connection.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    private static PqsClientOptions ValidateOptions(PqsClientOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentException.ThrowIfNullOrWhiteSpace(options.ConnectionString);
        return options;
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<Contract<T>>> QueryAsync<T>(
        CancellationToken cancellationToken = default)
        where T : ITemplate, IDamlRecord<T>
    {
        return ExecuteQueryManyAsync<T>(
            SelectActiveSql,
            configureParams: null,
            cancellationToken);
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<Contract<T>>> QueryAsync<T>(
        PqsPage page,
        CancellationToken cancellationToken = default)
        where T : ITemplate, IDamlRecord<T>
    {
        ArgumentNullException.ThrowIfNull(page);

        return ExecuteQueryManyAsync<T>(
            WithPageClause(SelectActiveSql),
            cmd => AddPageParameters(cmd, page),
            cancellationToken);
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<InterfaceContract<TInterface, TView>>> QueryAsync<TInterface, TView>(
        CancellationToken cancellationToken = default)
        where TInterface : IDamlInterface, IHasView<TView>
        where TView : IDamlRecord<TView> =>
        ExecuteProjectingQueryManyAsync(
            SelectActiveSql,
            GetDamlTypeId<TInterface>(),
            configureParams: null,
            (contractId, payloadJson) =>
                DeserializeInterfaceContract<TInterface, TView>(contractId, payloadJson),
            cancellationToken);

    /// <inheritdoc />
    public Task<IReadOnlyList<InterfaceContract<TInterface, TView>>> QueryAsync<TInterface, TView>(
        PqsPage page,
        CancellationToken cancellationToken = default)
        where TInterface : IDamlInterface, IHasView<TView>
        where TView : IDamlRecord<TView>
    {
        ArgumentNullException.ThrowIfNull(page);

        return ExecuteProjectingQueryManyAsync(
            WithPageClause(SelectActiveSql),
            GetDamlTypeId<TInterface>(),
            cmd => AddPageParameters(cmd, page),
            (contractId, payloadJson) =>
                DeserializeInterfaceContract<TInterface, TView>(contractId, payloadJson),
            cancellationToken);
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<Contract<T>>> QueryAsync<T>(
        PqsFilter filter,
        CancellationToken cancellationToken = default)
        where T : ITemplate, IDamlRecord<T>
    {
        ArgumentNullException.ThrowIfNull(filter);

        var (sql, parameters) = BuildFilteredQuery(filter);
        return ExecuteQueryManyAsync<T>(
            sql,
            cmd => ApplyParameters(cmd, parameters),
            cancellationToken);
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<Contract<T>>> QueryAsync<T>(
        PqsFilter filter,
        PqsPage page,
        CancellationToken cancellationToken = default)
        where T : ITemplate, IDamlRecord<T>
    {
        ArgumentNullException.ThrowIfNull(filter);
        ArgumentNullException.ThrowIfNull(page);

        var (sql, parameters) = BuildFilteredQuery(filter);
        return ExecuteQueryManyAsync<T>(
            WithPageClause(sql),
            cmd =>
            {
                ApplyParameters(cmd, parameters);
                AddPageParameters(cmd, page);
            },
            cancellationToken);
    }

    /// <inheritdoc />
    public Task<Contract<T>?> QueryOneAsync<T>(
        PqsFilter filter,
        CancellationToken cancellationToken = default)
        where T : ITemplate, IDamlRecord<T>
    {
        ArgumentNullException.ThrowIfNull(filter);

        var (sql, parameters) = BuildFilteredQuery(filter);
        return ExecuteQueryOneAsync<T>(
            sql + " LIMIT 1",
            cmd => ApplyParameters(cmd, parameters),
            cancellationToken);
    }

    /// <inheritdoc />
    public Task<Contract<T>?> FetchByIdAsync<T>(
        ContractId<T> contractId,
        CancellationToken cancellationToken = default)
        where T : ITemplate, IDamlRecord<T>
    {
        ArgumentNullException.ThrowIfNull(contractId);

        return ExecuteQueryOneAsync<T>(
            "SELECT contract_id, payload FROM active(@typeId) WHERE contract_id = @contractId LIMIT 1",
            cmd => cmd.Parameters.AddWithValue("@contractId", contractId.Value),
            cancellationToken);
    }

    /// <inheritdoc />
    public Task<InterfaceContract<TInterface, TView>?> FetchByIdAsync<TInterface, TView>(
        ContractId<TInterface> contractId,
        CancellationToken cancellationToken = default)
        where TInterface : IDamlInterface, IHasView<TView>
        where TView : IDamlRecord<TView>
    {
        ArgumentNullException.ThrowIfNull(contractId);

        return ExecuteProjectingQueryOneAsync(
            "SELECT contract_id, payload FROM active(@typeId) WHERE contract_id = @contractId LIMIT 1",
            GetDamlTypeId<TInterface>(),
            cmd => cmd.Parameters.AddWithValue("@contractId", contractId.Value),
            (fetchedContractId, payloadJson) =>
                DeserializeInterfaceContract<TInterface, TView>(fetchedContractId, payloadJson),
            cancellationToken);
    }

    /// <inheritdoc />
    public Task<bool> ExistsAsync<T>(
        ContractId<T> contractId,
        CancellationToken cancellationToken = default)
        where T : ITemplate
    {
        ArgumentNullException.ThrowIfNull(contractId);

        var templateId = TemplateExtensions.GetTemplateId<T>();

        return ExecuteWithDiagnosticsAsync(
            "PqsExists",
            "SELECT 1 FROM active(@typeId) WHERE contract_id = @contractId LIMIT 1",
            templateId,
            cmd => cmd.Parameters.AddWithValue("@contractId", contractId.Value),
            notFoundResult: false,
            async (command, _) =>
            {
                var result = await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
                var exists = result is not null;

                LogQueryOneResult(_logger, exists ? "found" : "not found", templateId);
                return exists;
            },
            cancellationToken);
    }

    internal static (string Sql, IReadOnlyList<(string Name, object Value)> Parameters) BuildFilteredQuery(
        PqsFilter filter)
    {
        var parameters = new List<(string Name, object Value)>();
        var paramIndex = 0;
        var whereClause = filter.ToSqlClause(parameters, ref paramIndex);

        return ($"{SelectActiveSql} WHERE {whereClause}", parameters);
    }

    private static void ApplyParameters(NpgsqlCommand cmd, IReadOnlyList<(string Name, object Value)> parameters)
    {
        foreach (var (name, value) in parameters)
            cmd.Parameters.AddWithValue(name, value);
    }

    internal static string WithPageClause(string sql) =>
        $"{sql} ORDER BY contract_id LIMIT {PageLimitParameter} OFFSET {PageOffsetParameter}";

    private static void AddPageParameters(NpgsqlCommand cmd, PqsPage page)
    {
        cmd.Parameters.AddWithValue(PageLimitParameter, page.Limit);
        cmd.Parameters.AddWithValue(PageOffsetParameter, page.Offset);
    }

    private Task<IReadOnlyList<Contract<T>>> ExecuteQueryManyAsync<T>(
        string sql,
        Action<NpgsqlCommand>? configureParams,
        CancellationToken cancellationToken)
        where T : ITemplate, IDamlRecord<T> =>
        ExecuteProjectingQueryManyAsync(
            sql,
            TemplateExtensions.GetTemplateId<T>(),
            configureParams,
            (contractId, payloadJson) => DeserializeContract<T>(contractId, payloadJson),
            cancellationToken);

    private Task<IReadOnlyList<TItem>> ExecuteProjectingQueryManyAsync<TItem>(
        string sql,
        string identifier,
        Action<NpgsqlCommand>? configureParams,
        Func<string, string, TItem> project,
        CancellationToken cancellationToken)
    {
        return ExecuteWithDiagnosticsAsync<IReadOnlyList<TItem>>(
            "PqsQuery",
            sql,
            identifier,
            configureParams,
            notFoundResult: [],
            async (command, activity) =>
            {
                var items = new List<TItem>();
                var budget = new PqsQueryBudget(_queryBudgetCharacters);
                var reader = await _executeReaderAsync(command, CommandBehavior.SequentialAccess, cancellationToken).ConfigureAwait(false);
                await using (reader.ConfigureAwait(false))
                {
                    while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
                    {
                        items.Add(
                            await ProjectRowAsync(command, reader, budget, project, cancellationToken).ConfigureAwait(false));
                    }

                    LogQueryResult(_logger, items.Count, identifier);
                    activity?.SetTag(LedgerActivityTagNames.CantonPqsResultCount, items.Count);
                    return items;
                }
            },
            cancellationToken);
    }

    private Task<Contract<T>?> ExecuteQueryOneAsync<T>(
        string sql,
        Action<NpgsqlCommand>? configureParams,
        CancellationToken cancellationToken)
        where T : ITemplate, IDamlRecord<T> =>
        ExecuteProjectingQueryOneAsync(
            sql,
            TemplateExtensions.GetTemplateId<T>(),
            configureParams,
            (contractId, payloadJson) => DeserializeContract<T>(contractId, payloadJson),
            cancellationToken);

    private Task<TItem?> ExecuteProjectingQueryOneAsync<TItem>(
        string sql,
        string identifier,
        Action<NpgsqlCommand>? configureParams,
        Func<string, string, TItem> project,
        CancellationToken cancellationToken)
        where TItem : class
    {
        return ExecuteWithDiagnosticsAsync<TItem?>(
            "PqsQueryOne",
            sql,
            identifier,
            configureParams,
            notFoundResult: null,
            async (command, _) =>
            {
                var reader = await _executeReaderAsync(command, CommandBehavior.SequentialAccess, cancellationToken).ConfigureAwait(false);
                await using (reader.ConfigureAwait(false))
                {
                    if (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
                    {
                        var budget = new PqsQueryBudget(_queryBudgetCharacters);
                        var item = await ProjectRowAsync(command, reader, budget, project, cancellationToken)
                            .ConfigureAwait(false);
                        LogQueryOneResult(_logger, "found", identifier);
                        return item;
                    }

                    LogQueryOneResult(_logger, "not found", identifier);
                    return null;
                }
            },
            cancellationToken);
    }

    private static async Task<TItem> ProjectRowAsync<TItem>(
        NpgsqlCommand command,
        DbDataReader reader,
        PqsQueryBudget budget,
        Func<string, string, TItem> project,
        CancellationToken cancellationToken)
    {
        try
        {
            var contractId = await BoundedPayloadReader.ReadContractIdAsync(reader, 0, budget, cancellationToken)
                .ConfigureAwait(false);
            var payloadJson = await BoundedPayloadReader.ReadPayloadAsync(reader, 1, budget, cancellationToken)
                .ConfigureAwait(false);
            return project(contractId, payloadJson);
        }
        catch (ResponseTooLargeException)
        {
            // Npgsql: disposing a reader that still has unread rows reads them all off the wire
            // unless the command was cancelled first.
            command.Cancel();
            throw;
        }
    }

    private async Task<TResult> ExecuteWithDiagnosticsAsync<TResult>(
        string activityName,
        string sql,
        string typeId,
        Action<NpgsqlCommand>? configureParams,
        TResult notFoundResult,
        Func<NpgsqlCommand, Activity?, Task<TResult>> runQuery,
        CancellationToken cancellationToken)
    {
        using var activity = ActivitySource.StartActivity(activityName);
        activity?.SetTag(LedgerActivityTagNames.DamlTemplateId, typeId);

        LogQueryStart(_logger, typeId);

        try
        {
            var connection = await _openConnectionAsync(cancellationToken).ConfigureAwait(false);
            await using (connection.ConfigureAwait(false))
            {
                var command = new NpgsqlCommand(sql, connection);
                await using (command.ConfigureAwait(false))
                {
                    command.Parameters.AddWithValue("@typeId", typeId);
                    configureParams?.Invoke(command);

                    return await runQuery(command, activity).ConfigureAwait(false);
                }
            }
        }
        catch (PostgresException ex) when (IsTypeNotFoundError(ex))
        {
            LogTypeNotFound(_logger, typeId);
            return notFoundResult;
        }
        catch (Exception ex) when (StreamEventClassifier.IsNotCancellation(ex))
        {
            LogQueryError(_logger, ex, typeId);
            activity.RecordException(ex, StatusDescriptionOf(ex));
            throw;
        }
    }

    private string StatusDescriptionOf(Exception failure) =>
        _options.EmitPartyAndContractSpanTags ? failure.Message : failure.GetType().Name;

    // Workaround for PQS's active() function: it raises P0001 "Identifier not found" when no
    // contracts of a given type have ever been created, which is semantically "no
    // results" rather than an error.
    internal static bool IsTypeNotFoundError(PostgresException ex) =>
        ex.SqlState == "P0001" && ex.MessageText.StartsWith("Identifier not found:", StringComparison.Ordinal);

    internal static Contract<T> DeserializeContract<T>(string contractId, string payloadJson)
        where T : ITemplate, IDamlRecord<T> =>
        new(new ContractId<T>(contractId), DamlLfJsonReader.Read<T>(payloadJson));

    internal static InterfaceContract<TInterface, TView> DeserializeInterfaceContract<TInterface, TView>(
        string contractId,
        string payloadJson)
        where TInterface : IDamlInterface, IHasView<TView>
        where TView : IDamlRecord<TView> =>
        new(new ContractId<TInterface>(contractId), DamlLfJsonReader.Read<TView>(payloadJson));

    /// <summary>
    /// Builds the package-name-qualified identifier PQS <c>active()</c> expects
    /// (<c>{packageName}:{moduleName}:{entityName}</c>) from a Daml type's compile-time
    /// <see cref="DamlTypeDescriptor"/>, resolving a template id or an interface id uniformly.
    /// </summary>
    /// <exception cref="InvalidOperationException">
    /// Thrown when the descriptor carries an empty package name — a silent fall-back would produce
    /// an identifier that matches nothing in PQS.
    /// </exception>
    internal static string GetDamlTypeId<T>() where T : IDamlType
    {
        var descriptor = T.DamlTypeId;
        if (string.IsNullOrEmpty(descriptor.PackageName))
        {
            throw new InvalidOperationException(
                $"Daml type '{typeof(T).FullName}' has an empty static PackageName; "
                + "cannot build the package-name identifier required by PQS active().");
        }

        return $"{descriptor.PackageName}:{descriptor.Identifier.ModuleName}:{descriptor.Identifier.EntityName}";
    }

    [LoggerMessage(Level = LogLevel.Debug, Message = "Querying active contracts for type {DamlTypeId}")]
    private static partial void LogQueryStart(ILogger logger, string damlTypeId);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Found {Count} active contracts for {DamlTypeId}")]
    private static partial void LogQueryResult(ILogger logger, int count, string damlTypeId);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Query for {DamlTypeId}: {Result}")]
    private static partial void LogQueryOneResult(ILogger logger, string result, string damlTypeId);

    [LoggerMessage(Level = LogLevel.Warning,
        Message = "Type {DamlTypeId} not registered in PQS — returning empty result. " +
                  "This may indicate the type has never been instantiated or PQS has not indexed it yet.")]
    private static partial void LogTypeNotFound(ILogger logger, string damlTypeId);

    [LoggerMessage(Level = LogLevel.Error, Message = "PQS query failed for type {DamlTypeId}")]
    private static partial void LogQueryError(ILogger logger, Exception ex, string damlTypeId);
}

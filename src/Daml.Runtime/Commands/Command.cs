// Copyright 2026 Peaceful Studio OÜ
// SPDX-License-Identifier: Apache-2.0

using Daml.Runtime.Contracts;
using Daml.Runtime.Data;

namespace Daml.Runtime.Commands;

internal interface IAddressedByPackageName
{
    ICommand AddressedByPackageName();
}

/// <summary>
/// Base interface for all ledger commands.
/// </summary>
/// <remarks>
/// Commands are written, never read back. Before a command is rebuilt for a retry after an unknown outcome,
/// look its <see cref="CommandsSubmission.CommandId"/> up on the completion stream.
/// </remarks>
public interface ICommand
{
    /// <summary>
    /// Gets the command type name for debugging/logging.
    /// </summary>
    string CommandType { get; }
}

/// <summary>
/// Command to create a new contract.
/// </summary>
/// <param name="TemplateId">The template identifier.</param>
/// <param name="CreateArguments">The template arguments.</param>
public sealed record CreateCommand(
    Identifier TemplateId,
    DamlRecord CreateArguments) : ICommand, IAddressedByPackageName
{
    private readonly Identifier _templateId = CommandMembers.Required(TemplateId, nameof(TemplateId));
    private readonly DamlRecord _createArguments = CommandMembers.Required(CreateArguments, nameof(CreateArguments));
    private readonly string? _packageName;

    /// <summary>The <c>TemplateId</c> this command was built with (never null).</summary>
    public Identifier TemplateId
    {
        get => _templateId;
        init => _templateId = CommandMembers.Required(value, nameof(TemplateId));
    }

    /// <summary>The <c>CreateArguments</c> this command was built with (never null).</summary>
    public DamlRecord CreateArguments
    {
        get => _createArguments;
        init => _createArguments = CommandMembers.Required(value, nameof(CreateArguments));
    }

    /// <inheritdoc />
    public string CommandType => "Create";

    /// <summary>
    /// The name of the package that defines <see cref="TemplateId"/>. A submission puts the
    /// template on the wire as <c>#&lt;package-name&gt;:Module:Entity</c> when this is set, so the
    /// participant resolves the version it has vetted. Set by <see cref="For{T}"/>; <see langword="null"/> on a command
    /// built by hand, which goes on the wire as <see cref="TemplateId"/> is.
    /// </summary>
    /// <exception cref="ArgumentException">
    /// The value is whitespace, or already carries the <c>#</c> by-package-name prefix.
    /// </exception>
    public string? PackageName
    {
        get => _packageName;
        init => _packageName = CommandMembers.AddressablePackageName(value, nameof(PackageName));
    }

    ICommand IAddressedByPackageName.AddressedByPackageName() =>
        PackageName is null ? this : this with { TemplateId = TemplateId.AddressedByPackageName(PackageName) };

    /// <summary>
    /// Creates a CreateCommand for the specified template.
    /// </summary>
    public static CreateCommand For<T>(T template) where T : ITemplate =>
        new(T.TemplateId, template.ToRecord()) { PackageName = T.PackageName };
}

/// <summary>
/// Command to exercise a choice on a contract.
/// </summary>
/// <param name="TemplateId">
/// The identifier carried in the ledger API's <c>template_id</c> field. Per
/// Canton 3.x semantics this slot also carries the *interface* id when the
/// choice being exercised is an interface choice — see the ledger-API
/// <c>commands.proto</c> note: "To exercise a choice on an interface, specify
/// the interface identifier in the template_id field."
/// </param>
/// <param name="ContractId">The contract ID to exercise on.</param>
/// <param name="Choice">The choice name.</param>
/// <param name="ChoiceArgument">The choice arguments.</param>
public sealed record ExerciseCommand(
    Identifier TemplateId,
    ContractId ContractId,
    ChoiceName Choice,
    DamlValue ChoiceArgument) : ICommand, IAddressedByPackageName
{
    private readonly Identifier _templateId = CommandMembers.Required(TemplateId, nameof(TemplateId));
    private readonly ContractId _contractId = CommandMembers.Required(ContractId, nameof(ContractId));
    private readonly ChoiceName _choice = CommandMembers.Required(Choice, nameof(Choice));
    private readonly DamlValue _choiceArgument = CommandMembers.Required(ChoiceArgument, nameof(ChoiceArgument));
    private readonly string? _packageName;

    /// <summary>The <c>TemplateId</c> this command was built with (never null).</summary>
    public Identifier TemplateId
    {
        get => _templateId;
        init => _templateId = CommandMembers.Required(value, nameof(TemplateId));
    }

    /// <summary>The <c>ContractId</c> this command was built with (never null).</summary>
    public ContractId ContractId
    {
        get => _contractId;
        init => _contractId = CommandMembers.Required(value, nameof(ContractId));
    }

    /// <summary>The <c>Choice</c> this command was built with (never null).</summary>
    public ChoiceName Choice
    {
        get => _choice;
        init => _choice = CommandMembers.Required(value, nameof(Choice));
    }

    /// <summary>The <c>ChoiceArgument</c> this command was built with (never null).</summary>
    public DamlValue ChoiceArgument
    {
        get => _choiceArgument;
        init => _choiceArgument = CommandMembers.Required(value, nameof(ChoiceArgument));
    }

    /// <inheritdoc />
    public string CommandType => "Exercise";

    /// <summary>
    /// The name of the package that defines the template <see cref="TemplateId"/> names, which a
    /// result projection compares in place of the package id so an exercise that ran on an upgraded
    /// version of the package still resolves, and which a submission puts on the wire as
    /// <c>#&lt;package-name&gt;:Module:Entity</c>. Set by <see cref="For{TOwner}"/> for a template; <see langword="null"/>
    /// for an interface, which is not upgradeable and so is always addressed by its exact package id,
    /// and on a command built by hand, which a projection then matches on the exact package id.
    /// </summary>
    /// <exception cref="ArgumentException">
    /// The value is whitespace, or already carries the <c>#</c> by-package-name prefix.
    /// </exception>
    public string? PackageName
    {
        get => _packageName;
        init => _packageName = CommandMembers.AddressablePackageName(value, nameof(PackageName));
    }

    ICommand IAddressedByPackageName.AddressedByPackageName() =>
        PackageName is null ? this : this with { TemplateId = TemplateId.AddressedByPackageName(PackageName) };

    /// <summary>
    /// Creates an ExerciseCommand for a specific contract and choice. Works uniformly for
    /// a concrete template or a Daml interface marker: the identifier that travels on the
    /// wire — a template id or an interface id — comes from
    /// <typeparamref name="TOwner"/>'s own <see cref="IDamlType.DamlTypeId"/>, matching the
    /// ledger API's <c>template_id</c> field, which also accepts interface ids for
    /// interface choices.
    /// </summary>
    /// <typeparam name="TOwner">The choice owner: a concrete template or interface marker.</typeparam>
    public static ExerciseCommand For<TOwner>(
        ContractId<TOwner> contractId,
        ChoiceName choice,
        DamlValue argument) where TOwner : IDamlType
    {
        ArgumentNullException.ThrowIfNull(contractId);
        var owner = TOwner.DamlTypeId;
        return new(owner.Identifier, contractId, choice, argument)
        {
            PackageName = owner.Kind == DamlTypeKind.Template ? owner.PackageName : null,
        };
    }

    /// <summary>
    /// Creates an ExerciseCommand for a specific contract from a choice descriptor, taking
    /// the choice name from <paramref name="choice"/> and encoding <paramref name="argument"/>
    /// through its <see cref="Choice{TOwner, TArg, TResult}.ArgumentEncoder"/>. Generic code
    /// reaches the descriptor through a facet such as <see cref="IArchivable{TSelf}"/>:
    /// <c>ExerciseCommand.For(contractId, T.ChoiceArchive, DamlUnit.Instance)</c>.
    /// </summary>
    /// <typeparam name="TOwner">The choice owner: a concrete template or interface marker.</typeparam>
    /// <typeparam name="TArg">The choice argument type.</typeparam>
    /// <typeparam name="TResult">The choice result type.</typeparam>
    public static ExerciseCommand For<TOwner, TArg, TResult>(
        ContractId<TOwner> contractId,
        Choice<TOwner, TArg, TResult> choice,
        TArg argument) where TOwner : IDamlType
    {
        ArgumentNullException.ThrowIfNull(choice);
        return For(contractId, choice.Name, choice.ArgumentEncoder(argument));
    }
}

/// <summary>
/// Command to exercise a choice on a contract identified by its key.
/// </summary>
/// <param name="TemplateId">The template identifier.</param>
/// <param name="ContractKey">The contract key.</param>
/// <param name="Choice">The choice name.</param>
/// <param name="ChoiceArgument">The choice arguments.</param>
public sealed record ExerciseByKeyCommand(
    Identifier TemplateId,
    DamlValue ContractKey,
    ChoiceName Choice,
    DamlValue ChoiceArgument) : ICommand, IAddressedByPackageName
{
    private readonly Identifier _templateId = CommandMembers.Required(TemplateId, nameof(TemplateId));
    private readonly DamlValue _contractKey = CommandMembers.Required(ContractKey, nameof(ContractKey));
    private readonly ChoiceName _choice = CommandMembers.Required(Choice, nameof(Choice));
    private readonly DamlValue _choiceArgument = CommandMembers.Required(ChoiceArgument, nameof(ChoiceArgument));
    private readonly string? _packageName;

    /// <summary>The <c>TemplateId</c> this command was built with (never null).</summary>
    public Identifier TemplateId
    {
        get => _templateId;
        init => _templateId = CommandMembers.Required(value, nameof(TemplateId));
    }

    /// <summary>The <c>ContractKey</c> this command was built with (never null).</summary>
    public DamlValue ContractKey
    {
        get => _contractKey;
        init => _contractKey = CommandMembers.Required(value, nameof(ContractKey));
    }

    /// <summary>The <c>Choice</c> this command was built with (never null).</summary>
    public ChoiceName Choice
    {
        get => _choice;
        init => _choice = CommandMembers.Required(value, nameof(Choice));
    }

    /// <summary>The <c>ChoiceArgument</c> this command was built with (never null).</summary>
    public DamlValue ChoiceArgument
    {
        get => _choiceArgument;
        init => _choiceArgument = CommandMembers.Required(value, nameof(ChoiceArgument));
    }

    /// <inheritdoc />
    public string CommandType => "ExerciseByKey";

    /// <summary>
    /// The name of the package that defines <see cref="TemplateId"/>. A submission puts the
    /// template on the wire as <c>#&lt;package-name&gt;:Module:Entity</c> when this is set. Set by the
    /// generated <c>&lt;Choice&gt;ByKeyCommand</c> builders; <see langword="null"/> on a command built
    /// by hand, which goes on the wire as <see cref="TemplateId"/> is.
    /// </summary>
    /// <exception cref="ArgumentException">
    /// The value is whitespace, or already carries the <c>#</c> by-package-name prefix.
    /// </exception>
    public string? PackageName
    {
        get => _packageName;
        init => _packageName = CommandMembers.AddressablePackageName(value, nameof(PackageName));
    }

    ICommand IAddressedByPackageName.AddressedByPackageName() =>
        PackageName is null ? this : this with { TemplateId = TemplateId.AddressedByPackageName(PackageName) };
}

/// <summary>
/// Command to create a contract and immediately exercise a choice on it.
/// </summary>
/// <param name="TemplateId">The template identifier.</param>
/// <param name="CreateArguments">The template arguments.</param>
/// <param name="Choice">The choice name.</param>
/// <param name="ChoiceArgument">The choice arguments.</param>
public sealed record CreateAndExerciseCommand(
    Identifier TemplateId,
    DamlRecord CreateArguments,
    ChoiceName Choice,
    DamlValue ChoiceArgument) : ICommand, IAddressedByPackageName
{
    private readonly Identifier _templateId = CommandMembers.Required(TemplateId, nameof(TemplateId));
    private readonly DamlRecord _createArguments = CommandMembers.Required(CreateArguments, nameof(CreateArguments));
    private readonly ChoiceName _choice = CommandMembers.Required(Choice, nameof(Choice));
    private readonly DamlValue _choiceArgument = CommandMembers.Required(ChoiceArgument, nameof(ChoiceArgument));
    private readonly string? _packageName;

    /// <summary>The <c>TemplateId</c> this command was built with (never null).</summary>
    public Identifier TemplateId
    {
        get => _templateId;
        init => _templateId = CommandMembers.Required(value, nameof(TemplateId));
    }

    /// <summary>The <c>CreateArguments</c> this command was built with (never null).</summary>
    public DamlRecord CreateArguments
    {
        get => _createArguments;
        init => _createArguments = CommandMembers.Required(value, nameof(CreateArguments));
    }

    /// <summary>The <c>Choice</c> this command was built with (never null).</summary>
    public ChoiceName Choice
    {
        get => _choice;
        init => _choice = CommandMembers.Required(value, nameof(Choice));
    }

    /// <summary>The <c>ChoiceArgument</c> this command was built with (never null).</summary>
    public DamlValue ChoiceArgument
    {
        get => _choiceArgument;
        init => _choiceArgument = CommandMembers.Required(value, nameof(ChoiceArgument));
    }

    /// <inheritdoc />
    public string CommandType => "CreateAndExercise";

    /// <summary>
    /// The name of the package that defines <see cref="TemplateId"/>. A submission puts the
    /// template on the wire as <c>#&lt;package-name&gt;:Module:Entity</c> when this is set. Set by
    /// <see cref="For{T}"/>; <see langword="null"/> on a command built by hand, which goes on the
    /// wire as <see cref="TemplateId"/> is.
    /// </summary>
    /// <exception cref="ArgumentException">
    /// The value is whitespace, or already carries the <c>#</c> by-package-name prefix.
    /// </exception>
    public string? PackageName
    {
        get => _packageName;
        init => _packageName = CommandMembers.AddressablePackageName(value, nameof(PackageName));
    }

    ICommand IAddressedByPackageName.AddressedByPackageName() =>
        PackageName is null ? this : this with { TemplateId = TemplateId.AddressedByPackageName(PackageName) };

    /// <summary>
    /// Creates a CreateAndExerciseCommand for the specified template.
    /// </summary>
    public static CreateAndExerciseCommand For<T>(
        T template,
        ChoiceName choice,
        DamlValue argument) where T : ITemplate =>
        new(T.TemplateId, template.ToRecord(), choice, argument) { PackageName = T.PackageName };
}

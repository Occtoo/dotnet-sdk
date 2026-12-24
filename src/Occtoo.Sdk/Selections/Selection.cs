using CSharpFunctionalExtensions;
using Occtoo.Events;
using Vogen;

namespace Occtoo.Selections;

/// <summary>A selection's name: not blank, at most 256 characters.</summary>
[ValueObject<string>(toPrimitiveCasting: CastOperator.Explicit, fromPrimitiveCasting: CastOperator.None)]
public readonly partial struct SelectionName
{
    /// <summary>Converts a string through the same validation as <see cref="From"/>.</summary>
    /// <exception cref="ValueObjectValidationException">The value is invalid.</exception>
    public static implicit operator SelectionName(string value) => From(value);

    private static Validation Validate(string input) =>
        !string.IsNullOrWhiteSpace(input) && input.Length <= 256
            ? Validation.Ok
            : Validation.Invalid("A selection name must be 1 to 256 characters and not blank.");
}

/// <summary>
/// A named, reusable description of what to read from a card definition.
/// <c>Revision</c> starts at 1 and goes up by one each time the content
/// changes; a new name alone leaves it as it is.
/// </summary>
public sealed record Selection(
    SelectionId Id,
    string Name,
    int Revision,
    SelectionContent Content,
    ETag ETag,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt);

/// <summary>
/// A new selection. Its id is a lowercase letter, then letters and digits, up
/// to 256 characters, and can't change later.
/// </summary>
public sealed record CreateSelection(SelectionId Id, SelectionName Name, SelectionContent Content);

/// <summary>
/// The name and the whole content a selection gets. With the <c>ETag</c> of
/// the selection it was based on, a change someone else made since is a
/// <see cref="ConflictError"/>; without one the last write wins.
/// </summary>
public sealed record UpdateSelection(SelectionName Name, SelectionContent Content, Maybe<ETag> ETag = default);

/// <summary>
/// Narrows and pages a selection listing. Keep the same filters when
/// following a cursor.
/// </summary>
public sealed record SelectionListQuery
{
    /// <summary>Case-insensitive substring of the name.</summary>
    public Maybe<string> Name { get; init; } = Maybe<string>.None;

    /// <summary>Lower bound on creation time.</summary>
    public Maybe<DateTimeOffset> CreatedFrom { get; init; } = Maybe<DateTimeOffset>.None;

    /// <summary>Upper bound on creation time.</summary>
    public Maybe<DateTimeOffset> CreatedTo { get; init; } = Maybe<DateTimeOffset>.None;

    /// <summary>Lower bound on last modification time.</summary>
    public Maybe<DateTimeOffset> UpdatedFrom { get; init; } = Maybe<DateTimeOffset>.None;

    /// <summary>Upper bound on last modification time.</summary>
    public Maybe<DateTimeOffset> UpdatedTo { get; init; } = Maybe<DateTimeOffset>.None;

    /// <summary>Where to read and how much.</summary>
    public PageRequest Page { get; init; } = new();
}

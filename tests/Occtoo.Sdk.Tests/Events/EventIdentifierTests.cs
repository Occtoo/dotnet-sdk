using Occtoo.Events;
using Shouldly;
using Vogen;
using Xunit;

namespace Occtoo.Sdk.Tests.Events;

public class EventIdentifierTests
{
    // A dot segment would be resolved away and send the request to another route.
    [Theory]
    [InlineData(".")]
    [InlineData("..")]
    public void Ids_used_in_a_path_reject_dot_segments(string input)
    {
        Should.Throw<ValueObjectValidationException>(() => CardDefinitionId.From(input));
        Should.Throw<ValueObjectValidationException>(() => SegmentId.From(input));
        Should.Throw<ValueObjectValidationException>(() => DestinationId.From(input));
        Should.Throw<ValueObjectValidationException>(() => EndpointId.From(input));
    }
}

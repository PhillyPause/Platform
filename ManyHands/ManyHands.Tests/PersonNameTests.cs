using FluentAssertions;
using ManyHands.Core;

namespace ManyHands.Tests;

/// <summary>
/// The name an email greets someone by: put right when it was typed all in one
/// case, and left alone when its owner clearly meant it.
/// </summary>
public sealed class PersonNameTests
{
    [Theory]
    [InlineData("maya okafor", "Maya Okafor")]
    [InlineData("MAYA OKAFOR", "Maya Okafor")]
    [InlineData("maya", "Maya")]
    [InlineData("Maya okafor", "Maya Okafor")]
    [InlineData("Maya OKAFOR", "Maya Okafor")]
    [InlineData("  maya   okafor ", "Maya Okafor")]
    [InlineData("mary-ann smith-jones", "Mary-Ann Smith-Jones")]
    [InlineData("sean o'brien", "Sean O'Brien")]
    [InlineData("SEAN O’BRIEN", "Sean O’Brien")]
    [InlineData("sa'ad khan", "Sa'ad Khan")]
    [InlineData("ronald mcdonald", "Ronald McDonald")]
    [InlineData("vincent van gogh", "Vincent van Gogh")]
    [InlineData("MARIA DE LA CRUZ", "Maria de la Cruz")]
    [InlineData("minh le", "Minh Le")]
    [InlineData("john smith iii", "John Smith III")]
    [InlineData("j. r. ewing", "J. R. Ewing")]
    [InlineData("josé ángel", "José Ángel")]
    [InlineData("JO SMITH", "Jo Smith")]
    [InlineData("jsmith42", "Jsmith42")]
    public void A_name_typed_in_one_case_is_put_right(string typed, string proper) =>
        PersonName.Proper(typed).Should().Be(proper);

    [Theory]
    [InlineData("Maya Okafor")]
    [InlineData("DeShawn McKay")]
    [InlineData("Ludwig van Beethoven")]
    [InlineData("JD Vance")]
    [InlineData("AJ Smith")]
    [InlineData("JD")]
    [InlineData("김민준")]
    [InlineData("")]
    public void A_name_its_owner_meant_is_left_alone(string typed) =>
        PersonName.Proper(typed).Should().Be(typed);
}

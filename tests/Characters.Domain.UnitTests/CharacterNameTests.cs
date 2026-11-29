using ELifeRPG.Characters.Domain;
using ELifeRPG.Characters.Domain.Exceptions;
using Xunit;

namespace ELifeRPG.Characters.Domain.UnitTests;

public class CharacterNameTests
{
    [Theory]
    [InlineData("Max", "Mustermann")]
    [InlineData("jürgen", "Müller-Lüdenscheidt")]
    [InlineData("ZOË", "O'Brien")]
    [InlineData("Jo", "Li Wu")]
    public void Create_KeepsValuesExactlyAsSent(string first, string last)
    {
        var name = CharacterName.Create(first, last);

        Assert.Equal(first, name.First);
        Assert.Equal(last, name.Last);
    }

    [Theory]
    [InlineData(CharacterName.FirstMinLength)]
    [InlineData(CharacterName.FirstMaxLength)]
    public void Create_AcceptsFirstNameLengthBoundaries(int length)
        => Assert.Equal(length, CharacterName.Create(new string('a', length), "Mustermann").First.Length);

    [Theory]
    [InlineData(CharacterName.LastMinLength)]
    [InlineData(CharacterName.LastMaxLength)]
    public void Create_AcceptsLastNameLengthBoundaries(int length)
        => Assert.Equal(length, CharacterName.Create("Max", new string('a', length)).Last.Length);

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(" Max")]
    [InlineData("Max ")]
    [InlineData("\tMax")]
    [InlineData("M")]
    [InlineData("abcdefghijklmnopqrstuvwxyzabcde")]
    public void Create_RejectsInvalidFirstName(string? first)
        => Assert.Throws<InvalidCharacterNameException>(() => CharacterName.Create(first, "Mustermann"));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(" Mustermann")]
    [InlineData("Mustermann ")]
    [InlineData("Li")]
    [InlineData("abcdefghijklmnopqrstuvwxyzabcde")]
    public void Create_RejectsInvalidLastName(string? last)
        => Assert.Throws<InvalidCharacterNameException>(() => CharacterName.Create("Max", last));
}

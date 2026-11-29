using ELifeRPG.Characters.Domain;
using ELifeRPG.Characters.Domain.Exceptions;
using Xunit;

namespace ELifeRPG.Characters.Domain.UnitTests;

public class CharacterAppearanceTests
{
    [Theory]
    [InlineData("white", "white_02")]
    [InlineData("White", "Head-02")]
    [InlineData("hautton_ä", "{EAF0}x")]
    public void Create_KeepsIdsExactlyAsSent(string skinTone, string head)
    {
        var appearance = CharacterAppearance.Create(skinTone, head);

        Assert.Equal(skinTone, appearance.SkinTone);
        Assert.Equal(head, appearance.Head);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(CharacterAppearance.MaxLength)]
    public void Create_AcceptsLengthBoundaries(int length)
    {
        var id = new string('a', length);

        var appearance = CharacterAppearance.Create(id, id);

        Assert.Equal(id, appearance.SkinTone);
        Assert.Equal(id, appearance.Head);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Create_RejectsMissingSkinTone(string? skinTone)
        => Assert.Throws<InvalidCharacterAppearanceException>(() => CharacterAppearance.Create(skinTone, "white_02"));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Create_RejectsMissingHead(string? head)
        => Assert.Throws<InvalidCharacterAppearanceException>(() => CharacterAppearance.Create("white", head));

    [Fact]
    public void Create_RejectsOverLengthIds()
    {
        var tooLong = new string('a', CharacterAppearance.MaxLength + 1);

        Assert.Throws<InvalidCharacterAppearanceException>(() => CharacterAppearance.Create(tooLong, "white_02"));
        Assert.Throws<InvalidCharacterAppearanceException>(() => CharacterAppearance.Create("white", tooLong));
    }
}

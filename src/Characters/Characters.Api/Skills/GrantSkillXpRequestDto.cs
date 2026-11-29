using ELifeRPG.Shared.Kernel;
using ELifeRPG.Characters.Domain.Skills;

namespace ELifeRPG.Characters.Api.Skills;

public sealed record GrantSkillXpRequestDto
{
    [WireEnum(typeof(SkillType))]
    public required string Skill { get; init; }

    public required long Amount { get; init; }

    public GrantSkillXpCommand ToCommand(Guid characterId) => new(new CharacterId(characterId), Skill, Amount);
}

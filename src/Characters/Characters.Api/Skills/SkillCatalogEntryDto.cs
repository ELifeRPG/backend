using ELifeRPG.Shared.Kernel;
using ELifeRPG.Characters.Domain.Skills;

namespace ELifeRPG.Characters.Api.Skills;

public sealed record SkillCatalogEntryDto
{
    [WireEnum(typeof(SkillType))]
    public required string Skill { get; init; }

    [WireEnum(typeof(SkillCategory))]

    public required string Category { get; init; }

    public required string DisplayName { get; init; }

    public static SkillCatalogEntryDto Create(SkillType skill, SkillCatalogEntry entry) => new()
    {
        Skill = skill.ToString(),
        Category = entry.Category.ToString(),
        DisplayName = entry.DisplayName,
    };
}

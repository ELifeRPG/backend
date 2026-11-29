namespace ELifeRPG.Shared.Kernel;

/// <summary>
/// Marks a string DTO property that carries the name of a member of <see cref="EnumType"/>, so the OpenAPI
/// document lists the allowed values and generated clients get a typed enum. Enums cross the wire as their
/// member names (see <see cref="WireEnum"/>), not through a JsonStringEnumConverter, so without this the
/// document could only say "string".
/// </summary>
[AttributeUsage(AttributeTargets.Property)]
public sealed class WireEnumAttribute : Attribute
{
    public WireEnumAttribute(Type enumType)
    {
        if (!enumType.IsEnum)
        {
            throw new ArgumentException($"{enumType.Name} is not an enum.", nameof(enumType));
        }

        EnumType = enumType;
    }

    public Type EnumType { get; }
}

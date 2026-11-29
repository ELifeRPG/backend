using System.Text.Json.Nodes;
using ELifeRPG.Shared.Kernel;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;

namespace ELifeRPG.Api.OpenApi;

/// <summary>
/// Lists the allowed values of a string property marked <see cref="WireEnumAttribute"/>: the enum's member
/// names, which is what the endpoints write and what <see cref="WireEnum.TryParse{TEnum}"/> accepts (it also
/// accepts other letter cases). Kiota turns the list into a typed enum on the generated client.
/// </summary>
internal sealed class WireEnumSchemaTransformer : IOpenApiSchemaTransformer
{
    public Task TransformAsync(OpenApiSchema schema, OpenApiSchemaTransformerContext context, CancellationToken cancellationToken)
    {
        var attribute = context.JsonPropertyInfo?.AttributeProvider?
            .GetCustomAttributes(typeof(WireEnumAttribute), inherit: false)
            .OfType<WireEnumAttribute>()
            .SingleOrDefault();
        if (attribute is not null)
        {
            schema.Enum = [.. Enum.GetNames(attribute.EnumType).Select(name => (JsonNode)JsonValue.Create(name))];
        }

        return Task.CompletedTask;
    }
}

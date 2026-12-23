using System.Text.Json.Nodes;
using Microsoft.OpenApi;

namespace Talabat.RestaurantOwner.API.Extensions;

/// <summary>
/// Gives every int/float schema its OpenAPI <c>type</c>. ASP.NET Core describes numbers as "number or string" (the web
/// JSON defaults read numbers from strings); written as OpenAPI 3.0 that leaves only a <c>pattern</c>, and a generated
/// client would type ids as strings. Same visitor as the Customer and Delivery hosts: it cannot live in
/// <c>Talabat.Api.Shared</c>, which may not take package references (it needs Microsoft.OpenApi).
/// </summary>
internal sealed class NumericSchemaTypeOpenApiVisitor : OpenApiVisitorBase
{
    public override void Visit(IOpenApiSchema schema)
    {
        if (schema is OpenApiSchema mutableSchema)
        {
            switch (mutableSchema.Format)
            {
                case "int32":
                case "int64":
                    ApplyNumericType(mutableSchema, JsonSchemaType.Integer);
                    break;
                case "float":
                case "double":
                case "decimal":
                    ApplyNumericType(mutableSchema, JsonSchemaType.Number);
                    break;
            }
        }

        base.Visit(schema);
    }

    private static void ApplyNumericType(OpenApiSchema schema, JsonSchemaType type)
    {
        var isNullable = schema.Type?.HasFlag(JsonSchemaType.Null) == true;
        schema.Type = type;

        if (isNullable)
        {
            schema.Extensions ??= new Dictionary<string, IOpenApiExtension>();
            schema.Extensions[OpenApiConstants.NullableExtension] = new JsonNodeExtension(JsonValue.Create(true)!);
        }
    }
}

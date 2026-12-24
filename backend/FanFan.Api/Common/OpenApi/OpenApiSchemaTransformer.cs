using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Reflection;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;

namespace FanFan.Api.Common;

internal static class OpenApiSchemaTransformer
{
    private static readonly NullabilityInfoContext Nullability = new();

    internal static Task TransformSchemasAsync(
        OpenApiSchema schema,
        OpenApiSchemaTransformerContext context,
        CancellationToken cancellationToken
    )
    {
        var clrType = context.JsonTypeInfo.Type;

        if (clrType.IsEnum && schema.Enum is { Count: > 0 })
        {
            schema.Type = JsonSchemaType.String;
        }
        else if (clrType == typeof(DateTimeOffset) || clrType == typeof(DateTimeOffset?))
        {
            schema.Type =
                clrType == typeof(DateTimeOffset?)
                    ? JsonSchemaType.String | JsonSchemaType.Null
                    : JsonSchemaType.String;
            schema.Format = "date-time";
        }
        else if (clrType == typeof(int) || clrType == typeof(int?))
        {
            schema.Type =
                clrType == typeof(int?)
                    ? JsonSchemaType.Integer | JsonSchemaType.Null
                    : JsonSchemaType.Integer;
            schema.Pattern = null;
        }
        else if (typeof(IInputModel).IsAssignableFrom(clrType))
        {
            TransformInputModelSchema(schema, clrType);
        }

        return Task.CompletedTask;
    }

    private static void TransformInputModelSchema(OpenApiSchema schema, Type clrType)
    {
        schema.AdditionalPropertiesAllowed = false;
        schema.AdditionalProperties = null;

        if (schema.Properties is null)
        {
            return;
        }

        foreach (var prop in clrType.GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            var jsonName = FanFanJson.PropertyName(prop.Name);

            if (
                prop.PropertyType.IsGenericType
                && prop.PropertyType.GetGenericTypeDefinition() == typeof(PatchField<>)
            )
            {
                schema.Required?.Remove(jsonName);

                var innerType = prop.PropertyType.GetGenericArguments()[0];
                var underlying = Nullable.GetUnderlyingType(innerType) ?? innerType;
                var info = Nullability.Create(prop);
                var isNullable =
                    Nullable.GetUnderlyingType(innerType) is not null
                    || (
                        info.GenericTypeArguments.Length == 1
                        && info.GenericTypeArguments[0].ReadState == NullabilityState.Nullable
                    );

                schema.Properties[jsonName] = BuildPropertySchema(underlying, prop, isNullable);
                continue;
            }

            if (
                schema.Properties.TryGetValue(jsonName, out var propSchema)
                && propSchema is OpenApiSchema mutableProp
            )
            {
                ApplyValidationMetadata(mutableProp, prop);
            }
        }
    }

    private static OpenApiSchema BuildPropertySchema(
        Type underlying,
        PropertyInfo prop,
        bool isNullable
    )
    {
        var baseType = underlying switch
        {
            _ when underlying == typeof(bool) => JsonSchemaType.Boolean,
            _ when underlying == typeof(int) || underlying == typeof(long) =>
                JsonSchemaType.Integer,
            _ when underlying == typeof(double)
                    || underlying == typeof(float)
                    || underlying == typeof(decimal) => JsonSchemaType.Number,
            _ => JsonSchemaType.String,
        };

        var result = new OpenApiSchema
        {
            Type = isNullable ? baseType | JsonSchemaType.Null : baseType,
            Format =
                underlying == typeof(DateTimeOffset) || underlying == typeof(DateTime) ? "date-time"
                : underlying == typeof(int) ? "int32"
                : null,
        };

        if (underlying == typeof(Guid))
        {
            result.Format = "uuid";
        }

        ApplyValidationMetadata(result, prop);
        return result;
    }

    private static void ApplyValidationMetadata(OpenApiSchema target, PropertyInfo prop)
    {
        if (
            prop.GetCustomAttribute<StrictEmailAddressAttribute>() is not null
            || prop.GetCustomAttribute<EmailAddressAttribute>() is not null
        )
        {
            target.Format = "email";
        }

        if (prop.GetCustomAttribute<RangeAttribute>() is { } range)
        {
            target.Minimum = Convert.ToString(range.Minimum, CultureInfo.InvariantCulture);
            target.Maximum = Convert.ToString(range.Maximum, CultureInfo.InvariantCulture);
        }

        if (prop.GetCustomAttribute<MinLengthAttribute>() is { } minLen)
        {
            if (target.Type is { } schemaType && schemaType.HasFlag(JsonSchemaType.Array))
            {
                target.MinItems = minLen.Length;
            }
            else
            {
                target.MinLength = minLen.Length;
            }
        }

        if (prop.GetCustomAttribute<MaxLengthAttribute>() is { } maxLen)
        {
            if (target.Type is { } schemaType && schemaType.HasFlag(JsonSchemaType.Array))
            {
                target.MaxItems = maxLen.Length;
            }
            else
            {
                target.MaxLength = maxLen.Length;
            }
        }

        if (prop.GetCustomAttribute<StringLengthAttribute>() is { } strLen)
        {
            if (strLen.MinimumLength > 0)
            {
                target.MinLength = strLen.MinimumLength;
            }

            target.MaxLength = strLen.MaximumLength;
        }

        if (prop.GetCustomAttribute<RuneLengthAttribute>() is { } runeLen)
        {
            if (runeLen.MinimumLength > 0)
            {
                target.MinLength = runeLen.MinimumLength;
            }

            target.MaxLength = runeLen.MaximumLength;
        }

        if (prop.GetCustomAttribute<RegularExpressionAttribute>() is { } regex)
        {
            target.Pattern = regex.Pattern;
        }
    }
}

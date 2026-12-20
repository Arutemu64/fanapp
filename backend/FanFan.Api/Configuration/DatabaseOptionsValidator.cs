using Microsoft.Extensions.Options;

namespace FanFan.Api.Configuration;

internal sealed class DatabaseOptionsValidator : IValidateOptions<DatabaseOptions>
{
    public ValidateOptionsResult Validate(string? name, DatabaseOptions dbOptions)
    {
        var failures = new List<string>();
        if (string.IsNullOrWhiteSpace(dbOptions.Password))
        {
            failures.Add("Database:Password is required.");
        }

        if (string.IsNullOrWhiteSpace(dbOptions.Name))
        {
            failures.Add("Database:Name is required.");
        }

        if (dbOptions.Port is < 1 or > 65535)
        {
            failures.Add("Invalid Database:Port.");
        }

        if (dbOptions.PoolSize <= 0)
        {
            failures.Add("Database:PoolSize must be positive.");
        }

        if (
            dbOptions.MaxOverflow < 0
            || (long)dbOptions.PoolSize + dbOptions.MaxOverflow > int.MaxValue
        )
        {
            failures.Add(
                "Database:MaxOverflow must be non-negative and the total pool size must fit in an Int32."
            );
        }

        return failures.Count == 0
            ? ValidateOptionsResult.Success
            : ValidateOptionsResult.Fail(failures);
    }
}

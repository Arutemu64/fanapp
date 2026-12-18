using FanFan.Api.Configuration;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace FanFan.Api.Data;

public sealed class FanFanDbContextDesignFactory : IDesignTimeDbContextFactory<FanFanDbContext>
{
    public FanFanDbContext CreateDbContext(string[] args)
    {
        var dbOptions = new DatabaseOptions
        {
            Name = "fanfan_dotnet",
            Password = "design-time-placeholder",
        };
        var builder = new DbContextOptionsBuilder<FanFanDbContext>();
        builder.UseNpgsql(dbOptions.BuildConnectionString());
        return new FanFanDbContext(builder.Options);
    }
}

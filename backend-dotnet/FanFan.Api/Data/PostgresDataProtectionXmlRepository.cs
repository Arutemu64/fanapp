using System.Xml.Linq;
using Microsoft.AspNetCore.DataProtection.Repositories;
using Microsoft.EntityFrameworkCore;

namespace FanFan.Api.Data;

/// <summary>
/// Persists ASP.NET Core Data Protection keys in PostgreSQL so OAuth flow cookies survive
/// container restarts and read-only filesystems without volume mounts.
/// </summary>
public sealed class PostgresDataProtectionXmlRepository(IServiceScopeFactory scopes)
    : IXmlRepository
{
    public IReadOnlyCollection<XElement> GetAllElements()
    {
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<FanFanDbContext>();
        return db
            .DataProtectionKeys.AsNoTracking()
            .OrderBy(k => k.Id)
            .Select(k => k.Xml)
            .ToList()
            .Select(XElement.Parse)
            .ToArray();
    }

    public void StoreElement(XElement element, string friendlyName)
    {
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<FanFanDbContext>();
        db.DataProtectionKeys.Add(
            new DataProtectionKeyEntity
            {
                FriendlyName = friendlyName,
                Xml = element.ToString(SaveOptions.DisableFormatting),
            }
        );
        db.SaveChanges();
    }
}

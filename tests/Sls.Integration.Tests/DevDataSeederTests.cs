using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Sls.Application.Security;
using Sls.Domain;
using Sls.Infrastructure;

namespace Sls.Integration.Tests;

/// <summary>
/// Its own database: the seeder adds its sample data only when no lender exists, which other tests' lenders
/// would otherwise make depend on the order tests run in.
/// </summary>
[CollectionDefinition(Name)]
public sealed class EmptyDatabaseCollection : ICollectionFixture<DatabaseFixture>
{
    public const string Name = "Empty database";
}

[Collection(EmptyDatabaseCollection.Name)]
public class DevDataSeederTests(DatabaseFixture fixture)
{
    [Fact]
    public async Task Second_admin_is_added_once_and_can_grant_the_developer_permissions()
    {
        const string developer = @"TEST\developer";
        await fixture.AsUser(AppUser.SystemUserId, async db =>
        {
            await DevDataSeeder.SeedAsync(db, developer);
            await DevDataSeeder.SeedAsync(db, developer); // seeding again adds nothing
        });

        var (adminId, developerId) = await fixture.AsUser(AppUser.SystemUserId, async (_, db) =>
        {
            var admins = await db.AppUsers.AsNoTracking().Where(u => u.AdLogin == DevDataSeeder.SecondAdminLogin).ToListAsync();
            var admin = Assert.Single(admins);
            Assert.True(admin.IsAdmin);
            var dev = await db.AppUsers.AsNoTracking().SingleAsync(u => u.AdLogin == developer);
            return (admin.UserId, dev.UserId);
        });

        var grant = new Dictionary<FieldKey, string> { [new(nameof(Lender), nameof(Lender.LenderName))] = AccessLevels.Update };
        await fixture.AsUser(adminId, async (sp, _) =>
        {
            await sp.GetRequiredService<UserAdminService>().SaveUserPermissionsAsync(developerId, grant);
            return 0;
        });

        var saved = await fixture.AsUser(AppUser.SystemUserId, (sp, _) => sp.GetRequiredService<UserAdminService>().GetUserPermissionsAsync(developerId));
        Assert.Equal(AccessLevels.Update, saved[new(nameof(Lender), nameof(Lender.LenderName))]);
    }
}

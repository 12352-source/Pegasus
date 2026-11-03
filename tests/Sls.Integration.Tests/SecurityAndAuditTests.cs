using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Sls.Application.Security;
using Sls.Domain;

namespace Sls.Integration.Tests;

[Collection(DatabaseCollection.Name)]
public class SecurityAndAuditTests(DatabaseFixture fixture)
{
    private const int System = AppUser.SystemUserId;

    private async Task<int> AddUserAsync(bool isAdmin = false, params (string Entity, string Field, string Access)[] grants)
    {
        var login = $"test-{Guid.NewGuid():N}@example.test";
        return await fixture.AsUser(System, async (_, db) =>
        {
            var user = new AppUser { AdLogin = login, DisplayName = login, IsAdmin = isAdmin };
            user.FieldPermissions.AddRange(grants.Select(g => new UserFieldPermission { EntityName = g.Entity, FieldName = g.Field, Access = g.Access }));
            db.AppUsers.Add(user);
            await db.SaveChangesAsync();
            return user.UserId;
        });
    }

    private Task<int> AddLenderAsync() => fixture.AsUser(System, async (_, db) =>
    {
        var lender = new Lender { LenderCode = Guid.NewGuid().ToString("N")[..10], LenderName = "Original name" };
        db.Lenders.Add(lender);
        await db.SaveChangesAsync();
        return lender.LenderId;
    });

    private Task RenameLenderAsync(int userId, int lenderId, string name) => fixture.AsUser(userId, async db =>
    {
        var lender = await db.Lenders.SingleAsync(l => l.LenderId == lenderId);
        lender.LenderName = name;
        await db.SaveChangesAsync();
    });

    private Task<Lender> GetLenderAsync(int lenderId) =>
        fixture.AsUser(System, (_, db) => db.Lenders.AsNoTracking().SingleAsync(l => l.LenderId == lenderId));

    private Task<List<AuditLog>> AuditFor(string table, string key) =>
        fixture.AsUser(System, (_, db) => db.AuditLogs.AsNoTracking()
            .Where(a => a.TableName == table && a.RecordKey == key).OrderBy(a => a.AuditLogId).ToListAsync());

    [Fact]
    public async Task Update_without_permission_is_refused_and_nothing_is_saved()
    {
        var lenderId = await AddLenderAsync();
        var userId = await AddUserAsync(false, (nameof(Lender), nameof(Lender.LenderName), AccessLevels.Inquiry));

        var ex = await Assert.ThrowsAsync<FieldPermissionException>(() => RenameLenderAsync(userId, lenderId, "Changed"));

        Assert.Contains("Lender › Lender Name", ex.Message);
        Assert.Equal("Original name", (await GetLenderAsync(lenderId)).LenderName);
        Assert.DoesNotContain(await AuditFor("Lenders", lenderId.ToString()), a => a.Action == AuditActions.Update);
    }

    [Fact]
    public async Task Update_with_permission_is_stamped_and_audited()
    {
        var lenderId = await AddLenderAsync();
        var userId = await AddUserAsync(false, (nameof(Lender), nameof(Lender.LenderName), AccessLevels.Update));

        await RenameLenderAsync(userId, lenderId, "New name");

        var lender = await GetLenderAsync(lenderId);
        Assert.Equal("New name", lender.LenderName);
        Assert.Equal(userId, lender.UpdatedByUserId);
        Assert.Equal(System, lender.CreatedByUserId);

        var audit = await AuditFor("Lenders", lenderId.ToString());
        Assert.Equal(AuditActions.Insert, audit[0].Action);
        Assert.Contains(audit, a => a.Action == AuditActions.Insert && a.FieldName == nameof(Lender.LenderName) && a.NewValue == "Original name");
        var change = Assert.Single(audit, a => a.Action == AuditActions.Update);
        Assert.Equal((nameof(Lender.LenderName), "Original name", "New name", userId),
                     (change.FieldName, change.OldValue, change.NewValue, change.UserId));
    }

    [Fact]
    public async Task Sensitive_values_are_masked_in_the_audit_log()
    {
        var personId = await fixture.AsUser(System, async (_, db) =>
        {
            // A number well above what the account-number sequence hands out during the tests.
            var accountNumber = AccountNumbers.FromCounter(Random.Shared.Next(900_000_000, 999_999_999));
            var person = new Person { AccountNumber = accountNumber, FirstName = "Test", LastName = "Person", Ssn = [1, 2, 3] };
            db.People.Add(person);
            await db.SaveChangesAsync();
            person.Ssn = [4, 5, 6];
            await db.SaveChangesAsync();
            return person.PersonId;
        });

        var audit = await AuditFor("People", personId.ToString());
        var change = Assert.Single(audit, a => a.FieldName == nameof(Person.Ssn) && a.Action == AuditActions.Update);
        Assert.Equal(("***", "***"), (change.OldValue, change.NewValue));
        var insert = Assert.Single(audit, a => a.FieldName == nameof(Person.Ssn) && a.Action == AuditActions.Insert);
        Assert.Equal("***", insert.NewValue);
    }

    [Fact]
    public async Task Creating_records_needs_create_permission()
    {
        var userId = await AddUserAsync(false, (nameof(Lender), nameof(Lender.LenderName), AccessLevels.Update));
        await Assert.ThrowsAsync<FieldPermissionException>(() => fixture.AsUser(userId, async db =>
        {
            db.Lenders.Add(new Lender { LenderCode = "NOPE", LenderName = "Not allowed" });
            await db.SaveChangesAsync();
        }));
    }

    [Fact]
    public async Task Only_admins_can_manage_users()
    {
        var userId = await AddUserAsync(isAdmin: false);
        await Assert.ThrowsAsync<FieldPermissionException>(() =>
            fixture.AsUser(userId, (sp, _) => sp.GetRequiredService<UserAdminService>().AddUserAsync("x@example.test", "X", false)));
    }

    [Fact]
    public async Task Admins_cannot_change_their_own_permissions_but_can_change_others()
    {
        var adminId = await AddUserAsync(isAdmin: true);
        var otherId = await AddUserAsync(isAdmin: false);
        var grant = new Dictionary<FieldKey, string> { [new(nameof(Loan), nameof(Loan.PrincipalBalance))] = AccessLevels.Update };

        var ex = await Assert.ThrowsAsync<FieldPermissionException>(() =>
            fixture.AsUser(adminId, (sp, _) => Save(sp, adminId, grant)));
        Assert.Contains("your own permissions", ex.Message);

        await fixture.AsUser(adminId, (sp, _) => Save(sp, otherId, grant));
        var saved = await fixture.AsUser(System, (sp, _) => sp.GetRequiredService<UserAdminService>().GetUserPermissionsAsync(otherId));
        Assert.Equal(AccessLevels.Update, saved[new(nameof(Loan), nameof(Loan.PrincipalBalance))]);

        static async Task<int> Save(IServiceProvider sp, int userId, Dictionary<FieldKey, string> access)
        {
            await sp.GetRequiredService<UserAdminService>().SaveUserPermissionsAsync(userId, access);
            return 0;
        }
    }

    [Fact]
    public async Task A_template_and_a_user_can_hold_every_field()
    {
        var adminId = await AddUserAsync(isAdmin: true);
        var otherId = await AddUserAsync(isAdmin: false);
        var everything = FieldCatalog.Entities.SelectMany(e => e.Fields)
            .ToDictionary(f => new FieldKey(f.Entity, f.Field), f => f.MaxAccess);

        await fixture.AsUser(adminId, async (sp, _) =>
        {
            var admin = sp.GetRequiredService<UserAdminService>();
            await admin.SaveTemplateAsync(null, "Everything " + Guid.NewGuid().ToString("N")[..8], null, everything);
            await admin.SaveUserPermissionsAsync(otherId, everything);
            return 0;
        });
    }

    [Fact]
    public async Task Inactive_users_have_no_access()
    {
        var userId = await AddUserAsync(false, (nameof(Lender), nameof(Lender.LenderName), AccessLevels.Update));
        await fixture.AsUser(System, db => db.AppUsers.Where(u => u.UserId == userId).ExecuteUpdateAsync(s => s.SetProperty(u => u.IsActive, false)));
        var lenderId = await AddLenderAsync();

        await Assert.ThrowsAsync<FieldPermissionException>(() => RenameLenderAsync(userId, lenderId, "Changed"));
    }
}

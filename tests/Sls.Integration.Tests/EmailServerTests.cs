using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Sls.Application.Editing;
using Sls.Application.Mail;
using Sls.Application.Security;
using Sls.Domain;

namespace Sls.Integration.Tests;

/// <summary>
/// The Email Server Settings page's service (docs/02-data-model.md "EmailServerSetting"). The table has one row, so the tests
/// share it: each starts by saving the settings it needs.
/// </summary>
[Collection(DatabaseCollection.Name)]
public class EmailServerTests(DatabaseFixture fixture)
{
    private const int System = AppUser.SystemUserId;

    private Task<int> AddUserAsync(bool admin) => fixture.AsUser(System, async (_, db) =>
    {
        var user = new AppUser { AdLogin = $"mail-{Guid.NewGuid():N}@example.test", DisplayName = "Mail test", IsAdmin = admin };
        db.AppUsers.Add(user);
        await db.SaveChangesAsync();
        return user.UserId;
    });

    private Task<T> As<T>(int userId, Func<EmailServerService, Task<T>> action) =>
        fixture.AsUser(userId, (sp, _) => action(sp.GetRequiredService<EmailServerService>()));

    private Task As(int userId, Func<EmailServerService, Task> action) =>
        fixture.AsUser(userId, async (sp, _) => { await action(sp.GetRequiredService<EmailServerService>()); return 0; });

    private static EmailServerEdit Edit(string? password = null, bool clear = false, bool active = true, string host = "localhost", int port = 1, byte[]? rowVersion = null) =>
        new(host, port, UseTls: false, "mailer", null, "servicing@example.test", "Servicing", null, active, password, clear, rowVersion);

    [Fact]
    public async Task Only_administrators_can_see_or_change_the_server()
    {
        var staff = await AddUserAsync(admin: false);
        await Assert.ThrowsAsync<FieldPermissionException>(() => As(staff, s => s.GetAsync()));
        await Assert.ThrowsAsync<FieldPermissionException>(() => As(staff, s => s.SaveAsync(Edit())));
        await Assert.ThrowsAsync<FieldPermissionException>(() => As(staff, s => s.SendTestAsync("a@example.test")));
    }

    [Fact]
    public async Task The_password_is_stored_encrypted_and_never_comes_back()
    {
        var admin = await AddUserAsync(admin: true);
        await As(admin, s => s.SaveAsync(Edit("Sup3r-secret-pw")));

        var view = (await As(admin, s => s.GetAsync()))!;
        Assert.True(view.HasStoredPassword);
        Assert.DoesNotContain("Sup3r", view.ToString());
        var row = await fixture.AsUser(System, (_, db) => db.EmailServerSettings.AsNoTracking().SingleAsync());
        Assert.DoesNotContain("Sup3r", Encoding.UTF8.GetString(row.PasswordEncrypted!)); // encrypted, not the text

        // Saving without a password keeps the one on file; removing it clears it.
        await As(admin, s => s.SaveAsync(Edit(rowVersion: view.RowVersion)));
        Assert.True((await As(admin, s => s.GetAsync()))!.HasStoredPassword);
        var again = (await As(admin, s => s.GetAsync()))!;
        await As(admin, s => s.SaveAsync(Edit(clear: true, rowVersion: again.RowVersion)));
        Assert.False((await As(admin, s => s.GetAsync()))!.HasStoredPassword);
    }

    [Fact]
    public async Task Bad_settings_are_refused_with_the_reasons()
    {
        var admin = await AddUserAsync(admin: true);
        var ex = await Assert.ThrowsAsync<ValidationException>(() => As(admin, s => s.SaveAsync(
            new EmailServerEdit("", 0, true, null, "bad name!", "not-an-address", null, "also bad", true, "pw", ClearPassword: true, null))));
        Assert.Equal(6, ex.Problems.Count); // address, port, from, reply-to, password name, password and remove together
    }

    [Fact]
    public async Task Email_without_TLS_is_refused_except_to_this_computer()
    {
        var admin = await AddUserAsync(admin: true);
        var ex = await Assert.ThrowsAsync<ValidationException>(() => As(admin, s => s.SaveAsync(Edit(host: "smtp.example.test"))));
        Assert.Contains("secure connection", Assert.Single(ex.Problems));

        await As(admin, s => s.SaveAsync(Edit(host: "localhost")));
        await As(admin, s => s.SaveAsync(Edit(host: "127.0.0.1")));
        var view = (await As(admin, s => s.GetAsync()))!;
        await As(admin, s => s.SaveAsync(new EmailServerEdit("smtp.example.test", 587, UseTls: true, "mailer", null, "servicing@example.test", "Servicing", null, true, null, false, view.RowVersion)));
    }

    [Fact]
    public async Task A_send_that_fails_says_why_and_never_shows_the_password()
    {
        var admin = await AddUserAsync(admin: true);
        await As(admin, s => s.SaveAsync(Edit("Sup3r-secret-pw", port: 1)));

        var failed = await As(admin, s => s.SendTestAsync("someone@example.test"));
        Assert.False(failed.Sent);
        Assert.DoesNotContain("Sup3r", failed.Problem);

        var view = (await As(admin, s => s.GetAsync()))!;
        await As(admin, s => s.SaveAsync(Edit(active: false, rowVersion: view.RowVersion)));
        var off = await As(admin, s => s.SendTestAsync("someone@example.test"));
        Assert.Contains("turned off", off.Problem);

        var badAddress = await As(admin, s => s.SendTestAsync("nope"));
        Assert.Contains("valid email address", badAddress.Problem);
    }
}

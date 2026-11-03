using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Sls.Domain;

namespace Sls.Infrastructure.Configurations;

public class AppUserConfiguration : IEntityTypeConfiguration<AppUser>
{
    private static readonly DateTime SeedDate = new(2026, 10, 30, 0, 0, 0, DateTimeKind.Utc);

    public void Configure(EntityTypeBuilder<AppUser> b)
    {
        b.HasKey(u => u.UserId);
        b.HasIndex(u => u.AdObjectId).IsUnique().HasFilter("[AdObjectId] IS NOT NULL");
        b.Property(u => u.AdLogin).HasMaxLength(100);
        b.HasIndex(u => u.AdLogin).IsUnique();
        b.Property(u => u.DisplayName).HasMaxLength(100);

        // SYSTEM owns rows written by scheduled jobs and the loan load API. It exists in every
        // environment, so it is part of the migration (unlike the dev seed data).
        b.HasData(new AppUser
        {
            UserId = AppUser.SystemUserId,
            AdLogin = "SYSTEM",
            DisplayName = "System (jobs and loan loads)",
            IsActive = true,
            IsAdmin = false,
            CreatedAtUtc = SeedDate,
            CreatedByUserId = AppUser.SystemUserId,
            UpdatedAtUtc = SeedDate,
            UpdatedByUserId = AppUser.SystemUserId,
        });
    }
}

public class UserFieldPermissionConfiguration : IEntityTypeConfiguration<UserFieldPermission>
{
    public void Configure(EntityTypeBuilder<UserFieldPermission> b)
    {
        b.HasKey(p => new { p.UserId, p.EntityName, p.FieldName });
        b.HasOne(p => p.User).WithMany(u => u.FieldPermissions).HasForeignKey(p => p.UserId);
        b.Property(p => p.EntityName).Code(50);
        b.Property(p => p.FieldName).Code(50);
        b.Property(p => p.Access).Code(1, fixedLength: true);
        b.CheckIn(nameof(UserFieldPermission.Access), AccessLevels.All);
    }
}

public class PermissionTemplateConfiguration : IEntityTypeConfiguration<PermissionTemplate>
{
    public void Configure(EntityTypeBuilder<PermissionTemplate> b)
    {
        b.HasKey(t => t.PermissionTemplateId);
        b.Property(t => t.Name).HasMaxLength(50);
        b.HasIndex(t => t.Name).IsUnique();
        b.Property(t => t.Description).HasMaxLength(200);
    }
}

public class PermissionTemplateFieldConfiguration : IEntityTypeConfiguration<PermissionTemplateField>
{
    public void Configure(EntityTypeBuilder<PermissionTemplateField> b)
    {
        b.HasKey(f => new { f.PermissionTemplateId, f.EntityName, f.FieldName });
        b.HasOne(f => f.Template).WithMany(t => t.Fields).HasForeignKey(f => f.PermissionTemplateId);
        b.Property(f => f.EntityName).Code(50);
        b.Property(f => f.FieldName).Code(50);
        b.Property(f => f.Access).Code(1, fixedLength: true);
        b.CheckIn(nameof(PermissionTemplateField.Access), AccessLevels.All);
    }
}

public class AuditLogConfiguration : IEntityTypeConfiguration<AuditLog>
{
    public void Configure(EntityTypeBuilder<AuditLog> b)
    {
        b.ToTable("AuditLog");
        b.HasKey(a => a.AuditLogId);
        b.Property(a => a.TableName).Code(50);
        // Composite keys are joined with "|": a permission row's is id|entity|field, up to 112 characters.
        b.Property(a => a.RecordKey).Code(200);
        b.Property(a => a.FieldName).Code(50);
        b.Property(a => a.Action).Code(1, fixedLength: true);
        b.CheckIn(nameof(AuditLog.Action), AuditActions.All);
        b.HasIndex(a => new { a.TableName, a.RecordKey });
        b.HasIndex(a => a.OccurredAtUtc);
    }
}

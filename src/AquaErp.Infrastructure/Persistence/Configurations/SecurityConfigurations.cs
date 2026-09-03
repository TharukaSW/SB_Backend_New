using AquaErp.Domain.Entities.Security;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace AquaErp.Infrastructure.Persistence.Configurations;

public sealed class SystemModuleConfiguration : IEntityTypeConfiguration<SystemModule>
{
    public void Configure(EntityTypeBuilder<SystemModule> b)
    {
        b.ToTable("SystemModules");
        b.HasIndex(x => x.Code).IsUnique();
        b.Property(x => x.Code).HasMaxLength(40);
        b.Property(x => x.Name).HasMaxLength(100);
        b.Property(x => x.Icon).HasMaxLength(60);
    }
}

public sealed class SystemFormConfiguration : IEntityTypeConfiguration<SystemForm>
{
    public void Configure(EntityTypeBuilder<SystemForm> b)
    {
        b.ToTable("SystemForms");
        b.HasIndex(x => x.Code).IsUnique();
        b.HasIndex(x => x.Route);
        b.Property(x => x.Code).HasMaxLength(60);
        b.Property(x => x.Name).HasMaxLength(120);
        b.Property(x => x.Route).HasMaxLength(200);
        b.Property(x => x.Icon).HasMaxLength(60);

        b.HasOne(x => x.Module).WithMany(x => x.Forms)
            .HasForeignKey(x => x.ModuleId).OnDelete(DeleteBehavior.Restrict);
    }
}

public sealed class UserGroupConfiguration : IEntityTypeConfiguration<UserGroup>
{
    public void Configure(EntityTypeBuilder<UserGroup> b)
    {
        b.ToTable("UserGroups");
        b.HasIndex(x => x.Code).IsUnique();
        b.Property(x => x.Code).HasMaxLength(40);
        b.Property(x => x.Name).HasMaxLength(100);
        b.Property(x => x.Description).HasMaxLength(400);
    }
}

public sealed class GroupFormPrivilegeConfiguration : IEntityTypeConfiguration<GroupFormPrivilege>
{
    public void Configure(EntityTypeBuilder<GroupFormPrivilege> b)
    {
        b.ToTable("GroupFormPrivileges");
        // One privilege row per group per form. The unique index is what lets the save be an upsert.
        b.HasIndex(x => new { x.UserGroupId, x.FormId }).IsUnique();

        b.HasOne(x => x.UserGroup).WithMany(x => x.Privileges)
            .HasForeignKey(x => x.UserGroupId).OnDelete(DeleteBehavior.Cascade);
        b.HasOne(x => x.Form).WithMany(x => x.GroupPrivileges)
            .HasForeignKey(x => x.FormId).OnDelete(DeleteBehavior.Cascade);
    }
}

public sealed class UserFormPrivilegeConfiguration : IEntityTypeConfiguration<UserFormPrivilege>
{
    public void Configure(EntityTypeBuilder<UserFormPrivilege> b)
    {
        b.ToTable("UserFormPrivileges");
        b.HasIndex(x => new { x.UserId, x.FormId }).IsUnique();

        b.HasOne(x => x.User).WithMany(x => x.Privileges)
            .HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        b.HasOne(x => x.Form).WithMany(x => x.UserPrivileges)
            .HasForeignKey(x => x.FormId).OnDelete(DeleteBehavior.Cascade);
    }
}

public sealed class UserConfiguration : IEntityTypeConfiguration<User>
{
    public void Configure(EntityTypeBuilder<User> b)
    {
        b.ToTable("Users");
        b.HasIndex(x => x.Username).IsUnique().HasFilter("[IsDeleted] = 0");
        b.HasIndex(x => x.UserCode).IsUnique().HasFilter("[IsDeleted] = 0");
        b.Property(x => x.UserCode).HasMaxLength(30);
        b.Property(x => x.Username).HasMaxLength(60);
        b.Property(x => x.FullName).HasMaxLength(150);
        b.Property(x => x.Email).HasMaxLength(150);
        b.Property(x => x.Phone).HasMaxLength(30);
        b.Property(x => x.PasswordHash).HasMaxLength(200);

        b.HasOne(x => x.UserGroup).WithMany(x => x.Users)
            .HasForeignKey(x => x.UserGroupId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.Employee).WithMany()
            .HasForeignKey(x => x.EmployeeId).OnDelete(DeleteBehavior.SetNull);
    }
}

public sealed class RefreshTokenConfiguration : IEntityTypeConfiguration<RefreshToken>
{
    public void Configure(EntityTypeBuilder<RefreshToken> b)
    {
        b.ToTable("RefreshTokens");
        b.HasIndex(x => x.Token);
        b.Property(x => x.Token).HasMaxLength(200);
        b.Property(x => x.ReplacedByToken).HasMaxLength(200);
        b.Property(x => x.CreatedByIp).HasMaxLength(60);
        b.Ignore(x => x.IsActive);

        b.HasOne(x => x.User).WithMany(x => x.RefreshTokens)
            .HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
    }
}

public sealed class ActivityLogConfiguration : IEntityTypeConfiguration<ActivityLog>
{
    public void Configure(EntityTypeBuilder<ActivityLog> b)
    {
        b.ToTable("ActivityLogs");
        b.HasIndex(x => x.CreatedOn);
        b.HasIndex(x => new { x.EntityName, x.EntityId });
        b.Property(x => x.Action).HasMaxLength(100);
        b.Property(x => x.EntityName).HasMaxLength(80);
        b.Property(x => x.DocumentNo).HasMaxLength(40);
        b.Property(x => x.Details).HasMaxLength(2000);
        b.Property(x => x.IpAddress).HasMaxLength(60);
        b.Property(x => x.Username).HasMaxLength(60);

        b.HasOne(x => x.User).WithMany()
            .HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.SetNull);
    }
}

public sealed class ApprovalLevelConfiguration : IEntityTypeConfiguration<ApprovalLevel>
{
    public void Configure(EntityTypeBuilder<ApprovalLevel> b)
    {
        b.ToTable("ApprovalLevels");
        b.HasIndex(x => x.Code).IsUnique();
        b.Property(x => x.Code).HasMaxLength(40);
        b.Property(x => x.Name).HasMaxLength(100);
        b.Property(x => x.Description).HasMaxLength(400);
    }
}

public sealed class TransactionApprovalSetupConfiguration : IEntityTypeConfiguration<TransactionApprovalSetup>
{
    public void Configure(EntityTypeBuilder<TransactionApprovalSetup> b)
    {
        b.ToTable("TransactionApprovalSetups");
        // A level may appear only once in a chain, but a chain may hold many levels.
        b.HasIndex(x => new { x.TransactionType, x.ApprovalLevelId }).IsUnique();
        b.HasIndex(x => new { x.TransactionType, x.SeqNo });

        b.HasOne(x => x.ApprovalLevel).WithMany(x => x.TransactionSetups)
            .HasForeignKey(x => x.ApprovalLevelId).OnDelete(DeleteBehavior.Cascade);
    }
}

public sealed class UserApprovalLevelConfiguration : IEntityTypeConfiguration<UserApprovalLevel>
{
    public void Configure(EntityTypeBuilder<UserApprovalLevel> b)
    {
        b.ToTable("UserApprovalLevels");
        b.HasIndex(x => new { x.UserId, x.TransactionType, x.ApprovalLevelId }).IsUnique();

        b.HasOne(x => x.User).WithMany(x => x.ApprovalLevels)
            .HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        b.HasOne(x => x.ApprovalLevel).WithMany(x => x.UserAssignments)
            .HasForeignKey(x => x.ApprovalLevelId).OnDelete(DeleteBehavior.Cascade);
    }
}

public sealed class ApprovalLogConfiguration : IEntityTypeConfiguration<ApprovalLog>
{
    public void Configure(EntityTypeBuilder<ApprovalLog> b)
    {
        b.ToTable("ApprovalLogs");
        // The approvals inbox filters on type plus document, and on outstanding steps.
        b.HasIndex(x => new { x.TransactionType, x.DocumentId });
        b.HasIndex(x => new { x.Action, x.ApprovalLevelId });
        b.Property(x => x.DocumentNo).HasMaxLength(40);
        b.Property(x => x.Remarks).HasMaxLength(500);

        b.HasOne(x => x.ApprovalLevel).WithMany()
            .HasForeignKey(x => x.ApprovalLevelId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.ActionedByUser).WithMany()
            .HasForeignKey(x => x.ActionedByUserId).OnDelete(DeleteBehavior.SetNull);
    }
}

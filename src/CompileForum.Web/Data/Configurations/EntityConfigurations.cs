using CompileForum.Web.Data.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace CompileForum.Web.Data.Configurations;

/// <summary>欄位長度集中在這裡，輸入模型的 [StringLength] 使用同一組常數（SEC-IN-02）</summary>
public static class FieldLengths
{
    public const int UserName = 50;
    public const int DisplayName = 50;
    public const int Honorific = 20;
    public const int MemberNo = 20;
    public const int Email = 256;
    public const int ClassInfo = 40;
    public const int GroupName = 100;
    public const int Subject = 500;
    public const int SutraNo = 10;
    public const int PostContent = 50_000;
    public const int FileName = 255;
    public const int RelativePath = 300;
    public const int IpAddress = 45;
    public const int AuditAction = 50;
    public const int AuditDetail = 1000;
}

public sealed class AppUserConfiguration : IEntityTypeConfiguration<AppUser>
{
    public void Configure(EntityTypeBuilder<AppUser> builder)
    {
        builder.ToTable("Users");
        builder.Property(u => u.UserName).HasMaxLength(FieldLengths.UserName);
        builder.Property(u => u.NormalizedUserName).HasMaxLength(FieldLengths.UserName);
        builder.Property(u => u.DisplayName).HasMaxLength(FieldLengths.DisplayName);
        builder.Property(u => u.Honorific).HasMaxLength(FieldLengths.Honorific);
        builder.Property(u => u.MemberNo).HasMaxLength(FieldLengths.MemberNo);
        builder.Property(u => u.Email2).HasMaxLength(FieldLengths.Email);
        builder.Property(u => u.ClassName).HasMaxLength(FieldLengths.ClassInfo);
        builder.Property(u => u.Teacher).HasMaxLength(FieldLengths.ClassInfo);
        builder.Property(u => u.ClassTime).HasMaxLength(FieldLengths.ClassInfo);
        builder.Property(u => u.ClassRoom).HasMaxLength(FieldLengths.ClassInfo);
        builder.Property(u => u.Role).HasConversion<byte>();
        builder.Ignore(u => u.PhoneNumber);
        builder.Ignore(u => u.PhoneNumberConfirmed);
        builder.Ignore(u => u.NameWithHonorific);
        builder.HasIndex(u => u.DisplayName);
    }
}

public sealed class GroupConfiguration : IEntityTypeConfiguration<Group>
{
    public void Configure(EntityTypeBuilder<Group> builder)
    {
        builder.Property(g => g.Name).HasMaxLength(FieldLengths.GroupName);
        builder.HasOne(g => g.ParentGroup).WithMany().HasForeignKey(g => g.ParentGroupId).OnDelete(DeleteBehavior.NoAction);
        builder.HasOne(g => g.Leader).WithMany().HasForeignKey(g => g.LeaderId).OnDelete(DeleteBehavior.NoAction);
        builder.HasOne(g => g.DeputyLeader).WithMany().HasForeignKey(g => g.DeputyLeaderId).OnDelete(DeleteBehavior.NoAction);
    }
}

public sealed class GroupMemberConfiguration : IEntityTypeConfiguration<GroupMember>
{
    public void Configure(EntityTypeBuilder<GroupMember> builder)
    {
        builder.HasKey(m => new { m.GroupId, m.UserId });
        builder.HasOne(m => m.Group).WithMany(g => g.Members).HasForeignKey(m => m.GroupId).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne(m => m.User).WithMany(u => u.Memberships).HasForeignKey(m => m.UserId).OnDelete(DeleteBehavior.Cascade);
        builder.HasIndex(m => m.UserId);
    }
}

public sealed class TopicConfiguration : IEntityTypeConfiguration<Topic>
{
    public void Configure(EntityTypeBuilder<Topic> builder)
    {
        builder.Property(t => t.Subject).HasMaxLength(FieldLengths.Subject);
        builder.Property(t => t.SutraNo).HasMaxLength(FieldLengths.SutraNo).IsUnicode(false);
        builder.HasOne(t => t.Group).WithMany().HasForeignKey(t => t.GroupId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne(t => t.CreatedBy).WithMany().HasForeignKey(t => t.CreatedById).OnDelete(DeleteBehavior.NoAction);
        builder.HasOne(t => t.LastReplyBy).WithMany().HasForeignKey(t => t.LastReplyById).OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<AppUser>().WithMany().HasForeignKey(t => t.DeletedById).OnDelete(DeleteBehavior.NoAction);
        builder.HasQueryFilter(t => !t.IsDeleted);
        builder.HasIndex(t => new { t.GroupId, t.IsDeleted, t.LastPostAt });
        builder.HasIndex(t => new { t.GroupId, t.SutraNo, t.VolumeNo });
        builder.HasIndex(t => t.DeletedAt).HasFilter("[IsDeleted] = 1");
    }
}

public sealed class PostConfiguration : IEntityTypeConfiguration<Post>
{
    public void Configure(EntityTypeBuilder<Post> builder)
    {
        builder.HasOne(p => p.Topic).WithMany(t => t.Posts).HasForeignKey(p => p.TopicId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne(p => p.Author).WithMany().HasForeignKey(p => p.AuthorId).OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<AppUser>().WithMany().HasForeignKey(p => p.DeletedById).OnDelete(DeleteBehavior.NoAction);
        builder.HasQueryFilter(p => !p.IsDeleted);
        builder.HasIndex(p => new { p.TopicId, p.CreatedAt, p.Id });
        builder.HasIndex(p => p.DeletedAt).HasFilter("[IsDeleted] = 1");
    }
}

public sealed class AttachmentConfiguration : IEntityTypeConfiguration<Attachment>
{
    public void Configure(EntityTypeBuilder<Attachment> builder)
    {
        builder.Property(a => a.OriginalFileName).HasMaxLength(FieldLengths.FileName);
        builder.Property(a => a.RelativePath).HasMaxLength(FieldLengths.RelativePath);
        builder.HasOne(a => a.Post).WithMany(p => p.Attachments).HasForeignKey(a => a.PostId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne(a => a.UploadedBy).WithMany().HasForeignKey(a => a.UploadedById).OnDelete(DeleteBehavior.NoAction);
        builder.HasIndex(a => a.PostId);
        builder.HasIndex(a => a.UploadedAt).HasFilter("[PostId] IS NULL");
    }
}

public sealed class TopicReadConfiguration : IEntityTypeConfiguration<TopicRead>
{
    public void Configure(EntityTypeBuilder<TopicRead> builder)
    {
        builder.HasKey(r => new { r.UserId, r.TopicId });
        builder.HasOne<Topic>().WithMany().HasForeignKey(r => r.TopicId).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne<AppUser>().WithMany().HasForeignKey(r => r.UserId).OnDelete(DeleteBehavior.Cascade);
    }
}

public sealed class LoginLogConfiguration : IEntityTypeConfiguration<LoginLog>
{
    public void Configure(EntityTypeBuilder<LoginLog> builder)
    {
        builder.Property(l => l.IpAddress).HasMaxLength(FieldLengths.IpAddress).IsUnicode(false);
        builder.HasOne<AppUser>().WithMany().HasForeignKey(l => l.UserId).OnDelete(DeleteBehavior.Cascade);
        builder.HasIndex(l => new { l.UserId, l.LoginAt });
    }
}

public sealed class AuditLogConfiguration : IEntityTypeConfiguration<AuditLog>
{
    public void Configure(EntityTypeBuilder<AuditLog> builder)
    {
        builder.Property(a => a.IpAddress).HasMaxLength(FieldLengths.IpAddress).IsUnicode(false);
        builder.Property(a => a.Action).HasMaxLength(FieldLengths.AuditAction).IsUnicode(false);
        builder.Property(a => a.TargetType).HasMaxLength(FieldLengths.AuditAction).IsUnicode(false);
        builder.Property(a => a.Detail).HasMaxLength(FieldLengths.AuditDetail);
        builder.HasIndex(a => a.OccurredAt);
        builder.HasIndex(a => new { a.ActorId, a.OccurredAt });
    }
}

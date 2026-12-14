using Microsoft.EntityFrameworkCore;
using XBrace.Station.Models.Entities;
using XBrace.Station.Security;

namespace XBrace.Station.EntityFrameworkCore;

public abstract class StationDbContext(DbContextOptions options) : DbContext(options)
{
    public DbSet<AppUser> WorkstationUsers => Set<AppUser>();
    public DbSet<OpcNodeGroupEntity> OpcNodeGroups => Set<OpcNodeGroupEntity>();
    public DbSet<OpcNodeEntity> OpcNodes => Set<OpcNodeEntity>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);
        modelBuilder.Entity<AppUser>().Property(user => user.NormalizedUsername)
            .UseCollation("utf8mb4_bin");

        // ==================== OpcNodeGroup 表配置 ====================
        modelBuilder.Entity<OpcNodeGroupEntity>(entity =>
        {
            entity.ToTable("OpcNodeGroup");

            entity.HasKey(e => e.Id);
            entity.Property(e => e.Id)
                .ValueGeneratedOnAdd();

            // 分组名称唯一，避免出现同名分组
            entity.HasIndex(e => e.Name)
                .IsUnique()
                .HasDatabaseName("UX_OpcNodeGroup_Name");

            entity.Property(e => e.Name).HasMaxLength(64).IsRequired();
            entity.Property(e => e.Description).HasMaxLength(256);

            entity.Property(e => e.CreatedAt)
                .HasColumnType("timestamp")
                .HasDefaultValueSql("CURRENT_TIMESTAMP");
        });

        // ==================== OpcNode 表配置 ====================
        modelBuilder.Entity<OpcNodeEntity>(entity =>
        {
            entity.ToTable("OpcNode");

            entity.HasKey(e => e.Id);
            entity.Property(e => e.Id)
                .ValueGeneratedOnAdd();

            // NodeId 为订阅唯一键
            entity.HasIndex(e => e.NodeId)
                .IsUnique()
                .HasDatabaseName("UX_OpcNode_NodeId");
            entity.HasIndex(e => e.GroupId).HasDatabaseName("IX_OpcNode_GroupId");

            entity.Property(e => e.NodeId).HasMaxLength(256).IsRequired();
            entity.Property(e => e.Description).HasMaxLength(256);

            entity.Property(e => e.CreatedAt)
                .HasColumnType("timestamp")
                .HasDefaultValueSql("CURRENT_TIMESTAMP");
            entity.Property(e => e.UpdatedAt)
                .HasColumnType("timestamp")
                .HasDefaultValueSql("CURRENT_TIMESTAMP");

            // 分组删除时由应用层先把 GroupId 置空，这里仅做 SetNull 兜底
            entity.HasOne<OpcNodeGroupEntity>()
                .WithMany()
                .HasForeignKey(e => e.GroupId)
                .OnDelete(DeleteBehavior.SetNull);
        });
    }
}

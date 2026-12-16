using Microsoft.EntityFrameworkCore;
using Station.Models.Entities;
using Station.Security;

namespace Station.EntityFrameworkCore;

public abstract class StationDbContext(DbContextOptions options) : DbContext(options)
{
    public virtual long CurrentStationId => 0;
    public DbSet<UserStationRole> StationRoles => Set<UserStationRole>();
    public DbSet<AppUser> WorkstationUsers => Set<AppUser>();
    public DbSet<OpcNodeGroupEntity> OpcNodeGroups => Set<OpcNodeGroupEntity>();
    public DbSet<OpcNodeEntity> OpcNodes => Set<OpcNodeEntity>();

    public override Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken ct = default)
    {
        foreach (var entry in ChangeTracker.Entries().Where(e => e.State == EntityState.Added &&
            e.Metadata.FindProperty("StationId") != null && e.Entity is not UserStationRole))
            entry.Property("StationId").CurrentValue = CurrentStationId;
        return base.SaveChangesAsync(acceptAllChangesOnSuccess, ct);
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);
        modelBuilder.Entity<AppUser>().Property(user => user.NormalizedUsername)
            .UseCollation("utf8mb4_bin");

        // ==================== OpcNodeGroup 表配置 ====================
        modelBuilder.Entity<OpcNodeGroupEntity>(entity =>
        {
            entity.ToTable("opc_node_group");
            entity.HasQueryFilter(e => e.StationId == CurrentStationId);

            entity.HasKey(e => e.Id);
            entity.Property(e => e.Id)
                .ValueGeneratedOnAdd();

            // 同站分组名称唯一
            entity.HasIndex(e => new { e.StationId, e.Name })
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
            entity.ToTable("opc_node");
            entity.HasQueryFilter(e => e.StationId == CurrentStationId);

            entity.HasKey(e => e.Id);
            entity.Property(e => e.Id)
                .ValueGeneratedOnAdd();

            // NodeId 为订阅唯一键
            entity.HasIndex(e => new { e.StationId, e.NodeId })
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
        Station.Database.ColumnNaming.Apply(modelBuilder);
    }
}

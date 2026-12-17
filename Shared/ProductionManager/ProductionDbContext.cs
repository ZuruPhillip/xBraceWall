using Microsoft.EntityFrameworkCore;
using ProductionManager.Entities;

namespace ProductionManager;

/// <summary>
/// 当前环境生产数据的映射。库结构由 Database/Sql 下的脚本自动或手工建立，
/// 这里的配置必须与 02_production_schema.sql 保持一致。
/// </summary>
public class ProductionDbContext(DbContextOptions<ProductionDbContext> options) : DbContext(options)
{
    /// <summary>本程序要求的 SchemaInfo.Version。</summary>
    public const int SchemaVersion = 1;

    public DbSet<ProductionItemRevision> Revisions => Set<ProductionItemRevision>();
    public DbSet<ProcessTaskDispatch> Dispatches => Set<ProcessTaskDispatch>();
    public DbSet<ProductionOrder> Orders => Set<ProductionOrder>();
    public DbSet<ProductionOrderItem> OrderItems => Set<ProductionOrderItem>();
    public DbSet<ProductionProject> Projects => Set<ProductionProject>();
    public DbSet<ImportBatch> ImportBatches => Set<ImportBatch>();
    public DbSet<ProductionWall> Walls => Set<ProductionWall>();
    public DbSet<WallVersion> WallVersions => Set<WallVersion>();
    public DbSet<WallSlice> WallSlices => Set<WallSlice>();
    public DbSet<MouldBatch> MouldBatches => Set<MouldBatch>();
    public DbSet<MouldBatchSlice> MouldBatchSlices => Set<MouldBatchSlice>();
    public DbSet<ProcessStep> ProcessSteps => Set<ProcessStep>();
    public DbSet<ProcessTask> ProcessTasks => Set<ProcessTask>();
    public DbSet<SchemaInfo> SchemaInfos => Set<SchemaInfo>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);
        modelBuilder.Entity<ProductionItemRevision>().HasIndex(r => new { r.ProductionOrderItemId, r.RevisionNo }).IsUnique();
        modelBuilder.Entity<ProcessTaskDispatch>().HasIndex(d => d.RequestId).IsUnique();
        modelBuilder.Entity<ProcessTaskDispatch>().HasIndex(d => new { d.ProcessTaskId,d.RequestedAt,d.Id });
        modelBuilder.Entity<ProductionOrderItem>().HasIndex(i => new { i.ProductionOrderId,i.SortOrder,i.Id });
        modelBuilder.Entity<ProcessTask>().HasIndex(t => new { t.ProcessCode,t.Status,t.StationId,t.OrderItemId });
        modelBuilder.Entity<ProductionOrder>().HasIndex(o => o.OrderNo).IsUnique();
        modelBuilder.Entity<ProductionOrder>().HasIndex(o => o.ImportBatchId).IsUnique();
        modelBuilder.Entity<ProductionOrder>().HasIndex(o => new { o.SourceSystem, o.ExternalOrderId }).IsUnique();
        modelBuilder.Entity<ProductionOrderItem>().HasIndex(i => i.WallVersionId).IsUnique();
        modelBuilder.Entity<ProductionOrderItem>().HasIndex(i => new { i.ProductionOrderId, i.ExternalItemId }).IsUnique();

        modelBuilder.Entity<ProductionProject>()
            .HasIndex(project => project.Code).IsUnique().HasDatabaseName("UX_Project_Code");

        modelBuilder.Entity<ImportBatch>(entity =>
        {
            entity.HasIndex(batch => batch.ProjectId).HasDatabaseName("IX_ImportBatch_ProjectId");
            entity.HasOne<ProductionProject>().WithMany()
                .HasForeignKey(batch => batch.ProjectId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<ProductionWall>(entity =>
        {
            entity.HasIndex(wall => new { wall.ProjectId, wall.WallCode })
                .IsUnique().HasDatabaseName("UX_Wall_ProjectId_WallCode");
            entity.HasOne(wall => wall.Project).WithMany()
                .HasForeignKey(wall => wall.ProjectId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<WallVersion>(entity =>
        {
            entity.HasIndex(version => new { version.WallId, version.VersionNo })
                .IsUnique().HasDatabaseName("UX_WallVersion_WallId_VersionNo");
            entity.HasIndex(version => new { version.WallId, version.ContentHash })
                .IsUnique().HasDatabaseName("UX_WallVersion_WallId_ContentHash");
            entity.Property(version => version.ContentHash).IsFixedLength();
            entity.Property(version => version.BimJson).HasColumnType("MEDIUMTEXT");
            entity.HasOne(version => version.Wall).WithMany()
                .HasForeignKey(version => version.WallId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<WallSlice>(entity =>
        {
            entity.HasIndex(slice => new { slice.WallVersionId, slice.SliceCode })
                .IsUnique().HasDatabaseName("UX_WallSlice_WallVersionId_SliceCode");
            entity.HasIndex(slice => new { slice.Status, slice.SpecKey })
                .HasDatabaseName("IX_WallSlice_Status_SpecKey");
            entity.Property(slice => slice.SliceJson).HasColumnType("json");
            entity.HasOne(slice => slice.WallVersion).WithMany(version => version.Slices)
                .HasForeignKey(slice => slice.WallVersionId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<MouldBatch>()
            .HasIndex(batch => batch.BatchCode).IsUnique().HasDatabaseName("UX_MouldBatch_BatchCode");

        modelBuilder.Entity<MouldBatchSlice>(entity =>
        {
            entity.HasIndex(item => item.WallSliceId)
                .IsUnique().HasDatabaseName("UX_MouldBatchSlice_WallSliceId");
            entity.HasIndex(item => item.MouldBatchId).HasDatabaseName("IX_MouldBatchSlice_MouldBatchId");
            entity.HasOne<MouldBatch>().WithMany()
                .HasForeignKey(item => item.MouldBatchId).OnDelete(DeleteBehavior.Cascade);
            entity.HasOne<WallSlice>().WithMany()
                .HasForeignKey(item => item.WallSliceId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<ProcessStep>(entity =>
        {
            entity.HasKey(step => step.Code);
            entity.Property(step => step.Code).ValueGeneratedNever();
            entity.HasData(
                Step(ProcessCode.Batching, ProcessLine.Aac, 1, FlowUnit.MouldBatch),
                Step(ProcessCode.Demould, ProcessLine.Aac, 2, FlowUnit.MouldBatch),
                Step(ProcessCode.Curing, ProcessLine.Aac, 3, FlowUnit.MouldBatch),
                Step(ProcessCode.Cutting, ProcessLine.Aac, 4, FlowUnit.MouldBatch),
                Step(ProcessCode.Splice, ProcessLine.Wall, 5, FlowUnit.Wall),
                Step(ProcessCode.Flip, ProcessLine.Wall, 6, FlowUnit.Wall),
                Step(ProcessCode.Cnc, ProcessLine.Wall, 7, FlowUnit.Wall),
                Step(ProcessCode.Glue, ProcessLine.Wall, 8, FlowUnit.Wall));
        });

        modelBuilder.Entity<ProcessTask>(entity =>
        {
            entity.HasIndex(task => new { task.ProcessCode, task.MouldBatchId })
                .IsUnique().HasDatabaseName("UX_ProcessTask_ProcessCode_MouldBatchId");
            entity.HasIndex(task => new { task.ProcessCode, task.WallVersionId })
                .IsUnique().HasDatabaseName("UX_ProcessTask_ProcessCode_WallVersionId");
            entity.HasIndex(task => new { task.ProcessCode, task.Status })
                .HasDatabaseName("IX_ProcessTask_ProcessCode_Status");
            entity.ToTable("process_task", t => t.HasCheckConstraint("CK_ProcessTask_Unit",
                "(`mould_batch_id` IS NULL) <> (`wall_version_id` IS NULL)"));
            entity.HasOne<ProcessStep>().WithMany().HasForeignKey(t => t.ProcessCode).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(task => task.MouldBatch).WithMany()
                .HasForeignKey(task => task.MouldBatchId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(task => task.WallVersion).WithMany()
                .HasForeignKey(task => task.WallVersionId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<SchemaInfo>(entity =>
        {
            entity.Property(info => info.Id).ValueGeneratedNever();
            entity.HasData(new SchemaInfo { Id = 1, Version = SchemaVersion });
        });
        Station.Database.ColumnNaming.Apply(modelBuilder);
    }

    private static ProcessStep Step(ProcessCode code, ProcessLine line, int sequence, FlowUnit unit) =>
        new() { Code = code, Name = code.ToString(), Line = line, Sequence = sequence, Unit = unit };
}

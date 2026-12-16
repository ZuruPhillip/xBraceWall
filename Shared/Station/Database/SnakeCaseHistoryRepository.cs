using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Microsoft.EntityFrameworkCore.Migrations;
using Pomelo.EntityFrameworkCore.MySql.Migrations.Internal;

namespace Station.Database;

// Pomelo exposes the provider-specific history implementation in its Internal namespace.
#pragma warning disable EF1001
public sealed class SnakeCaseHistoryRepository(HistoryRepositoryDependencies dependencies) : MySqlHistoryRepository(dependencies)
{
    protected override void ConfigureTable(EntityTypeBuilder<HistoryRow> history)
    {
        base.ConfigureTable(history);
        history.Property(r=>r.MigrationId).HasColumnName("migration_id");
        history.Property(r=>r.ProductVersion).HasColumnName("product_version");
    }
}
#pragma warning restore EF1001

using Station.Database;
using Xunit;

namespace Station.Tests;

public sealed class MigrationManifestTests
{
    private static readonly string[] Scripts = typeof(UnifiedDatabase).Assembly.GetManifestResourceNames()
        .Where(name => name.StartsWith("Unified.", StringComparison.Ordinal)).ToArray();

    private const string DeployedChecksum = "E8593A56540CBA6E3E7C61961930332E4ECF60535C42FFE40950F211CD6E2FAF";

    [Fact]
    public void AcceptsVerifiedPendingWallEditOnDevelopmentOnly() =>
        UnifiedDatabase.ValidatePendingWallEdit("Dcw_Dev", 1, DeployedChecksum, true);

    [Theory]
    [InlineData("Dcw_Dev", 2, DeployedChecksum, true)]
    [InlineData("Dcw_Dev", 1, "different", true)]
    [InlineData("Dcw_Dev", 1, DeployedChecksum, false)]
    [InlineData("Dcw_Test", 1, DeployedChecksum, true)]
    [InlineData("Dcw_Pro", 1, DeployedChecksum, true)]
    public void RejectsUnverifiedPendingWallEdit(string database, int version, string checksum, bool succeeded)
    {
        var error = Assert.Throws<InvalidOperationException>(() =>
            UnifiedDatabase.ValidatePendingWallEdit(database, version, checksum, succeeded));
        Assert.Contains("pending_wall_edit_1", error.Message);
    }

    [Fact]
    public void AcceptsPackagedMigrationHistoryAndKnownUpgrades()
    {
        Assert.Contains("Unified.003_production.sql", Scripts);
        Assert.NotEmpty(Scripts);
        var history = Scripts.Concat(Scripts.Select(script => "v2." + script))
            .Concat(new[] { "legacy_data", "column_upgrade", "production_task_revisions_1", "wall_mom_models_1" });
        UnifiedDatabase.ValidateMigrationManifest("Dcw_Dev", Scripts, history);
    }

    [Fact]
    public void IdentifiesAllUnsupportedMigrationsWithoutAllowingStartup()
    {
        var exception = Assert.Throws<InvalidOperationException>(() =>
            UnifiedDatabase.ValidateMigrationManifest("Dcw_Dev", Scripts,
                new[] { "v2.Unified.003_production.sql", "future_upgrade_2", "future_upgrade_1" }));
        Assert.Contains("Dcw_Dev", exception.Message);
        Assert.Contains("future_upgrade_1, future_upgrade_2", exception.Message);
        Assert.DoesNotContain("v2.Unified.003_production.sql", exception.Message);
    }

    [Fact]
    public void RejectsUnknownModuleEvenIfNamedLikeExistingMigration()
    {
        Assert.Throws<InvalidOperationException>(() =>
            UnifiedDatabase.ValidateMigrationManifest("Dcw_Test", Scripts,
                new[] { "v2.Unified.009_unknown.sql" }));
    }
}

using System.Data;
using Microsoft.EntityFrameworkCore;
using MySqlConnector;

namespace ProductionManager.Services;

internal static class ProductionTransaction
{
    // Each retry uses fresh tracked entities and repeats the complete database-only operation.
    public static async Task<T> RunAsync<T>(IDbContextFactory<ProductionDbContext> factory, Func<ProductionDbContext, Task<T>> operation)
    {
        for (int attempt = 1; ; attempt++)
        {
            try
            {
                await using var db = await factory.CreateDbContextAsync();
                await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
                var result = await operation(db);
                await db.SaveChangesAsync();
                await transaction.CommitAsync();
                return result;
            }
            catch (Exception ex) when (attempt < 4 && ex.GetBaseException() is MySqlException { Number: 1205 or 1213 })
            {
                await Task.Delay(Random.Shared.Next(10, 50) * attempt);
            }
        }
    }
}

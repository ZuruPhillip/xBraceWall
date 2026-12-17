using Microsoft.EntityFrameworkCore;

namespace ProductionManager.Services;

// The MySQL session lock spans the equipment call. A disconnected client leaves a pending
// ledger entry but releases the lock, so reconciliation can distinguish it from a live writer.
public sealed class DispatchLease : IAsyncDisposable
{
    private readonly ProductionDbContext db;
    private readonly string name;
    internal bool HasServerLock { get; private set; }
    private DispatchLease(ProductionDbContext db,long taskId)
    { this.db=db;name=$"dcw:{db.Database.GetDbConnection().Database}:dispatch:{taskId}"; }
    internal static async Task<DispatchLease> Acquire(IDbContextFactory<ProductionDbContext> factory,long id)
    {
        var db=await factory.CreateDbContextAsync();
        var lease=new DispatchLease(db,id);
        try
        {
            if(db.Database.IsMySql())
            {
                await db.Database.OpenConnectionAsync();
                if(await lease.Command("GET_LOCK(@name,0)")!=1)throw new InvalidOperationException("该任务正在执行设备通信或核实，请稍后重试。");
                lease.HasServerLock=true;
            }
            return lease;
        }
        catch {await db.DisposeAsync();throw;}
    }
    private async Task<int> Command(string expression)
    {
        using var cmd=db.Database.GetDbConnection().CreateCommand();
        cmd.CommandText="SELECT "+expression;
        var p=cmd.CreateParameter();p.ParameterName="@name";p.Value=name;cmd.Parameters.Add(p);
        return Convert.ToInt32(await cmd.ExecuteScalarAsync());
    }
    public async ValueTask DisposeAsync()
    {
        try{if(HasServerLock)await Command("RELEASE_LOCK(@name)");}
        finally{await db.DisposeAsync();}
    }
}

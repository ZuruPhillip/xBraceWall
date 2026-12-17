using CncStation.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Station.Wpf.Bim;

namespace CncStation.Services.Application;

internal sealed class CncTaskCheck(IDbContextFactory<CncDbContext> factory,IPipelineService pipeline):IStationTaskCheck
{
    public async Task<string> CheckAsync(long versionId)
    {
        await using var db=await factory.CreateDbContextAsync();
        var id=await db.Walls.Where(w=>w.CentralVersionId==versionId).Select(w=>w.Id).SingleAsync();
        var result=await pipeline.ExecutePipelineAsync(id);
        return result.FinalStage+" "+string.Join("\n",result.Errors.Select(e=>e.ErrorMessage));
    }
}
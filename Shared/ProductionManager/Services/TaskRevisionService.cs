using System.Security.Cryptography;
using System.Text;
using BimWallData;
using BimWallData.VersionMappers;
using Microsoft.EntityFrameworkCore;
using Newtonsoft.Json.Linq;
using ProductionManager.Entities;
using Station.Security;

namespace ProductionManager.Services;

public interface IRevisionModelBuilder
{
    string BuildRevisionModel(string json);
}

public sealed record TaskDocument(long TaskId, long VersionId, long? RevisionId, string WallCode, string Json,string Project);
public sealed class TaskRevisionService(IDbContextFactory<ProductionDbContext> factory, IProductionActor actor)
{
    private IQueryable<ProcessTask> Own(ProductionDbContext db) =>
        from t in db.ProcessTasks join i in db.OrderItems on t.OrderItemId equals i.Id
        join o in db.Orders on i.ProductionOrderId equals o.Id
        where o.ProductionLineId == actor.LineId && t.ProcessCode == actor.Process && t.StationId == actor.StationId
            && actor.StationId != null && t.Status == ProcessTaskStatus.InProgress && t.WallVersionId == i.WallVersionId
        select t;

    private async Task<ProcessTask> TaskAsync(ProductionDbContext db,long id) =>
        await Own(db).SingleOrDefaultAsync(t => t.Id == id) ?? throw new InvalidOperationException("仅可操作当前工站已领取的墙体任务。");

    private async Task<TaskDocument> Document(ProductionDbContext db, ProcessTask task)
    {
        var v = await db.WallVersions.Where(v => v.Id == task.WallVersionId)
            .Select(v => new {v.Id,v.Wall.WallCode,Project=v.Wall.Project.Code, Json = task.EffectiveRevisionId == null ? v.BimJson :
                db.Revisions.Where(r => r.Id == task.EffectiveRevisionId && r.ProductionOrderItemId == task.OrderItemId).Select(r => r.BimJson).Single()}).SingleAsync();
        return new(task.Id,v.Id,task.EffectiveRevisionId,v.WallCode,v.Json,v.Project);
    }
    public async Task<TaskDocument> OpenAsync(long taskId)
    {
        await actor.RequireAsync(Permission.EditWall);
        await using var db = await factory.CreateDbContextAsync();
        return await Document(db,await TaskAsync(db,taskId));
    }

    private static async Task<ProcessTaskDispatch?> Reviewed(ProductionDbContext db, ProcessTask t)
    {
        var last = await db.Dispatches.Where(d => d.ProcessTaskId == t.Id).OrderByDescending(d => d.Id).FirstOrDefaultAsync();
        if(t.PhysicalReviewRequired)throw new InvalidOperationException("实物尺寸待核实，请先登记现场实测及返工结果。");
        if (t.LegacyReviewRequired || last is { VerifiedAt:null } || last?.Status == DispatchStatus.Requested)
            throw new InvalidOperationException("请先在现场停机、核实实物及已执行进度，再登记核实结果。正在发送的请求不能核销。");
        return last;
    }

    public Task<DispatchLease> AcquireDispatchLeaseAsync(long taskId)=>DispatchLease.Acquire(factory,taskId);
    public async Task VerifyStoppedAsync(long taskId,long? expectedDispatch,string evidence)
    {
        await actor.RequireAsync(Permission.Control);
        await using var lease=await AcquireDispatchLeaseAsync(taskId);
        await ProductionTransaction.RunAsync(factory,async db =>
    {
        await actor.RequireAsync(Permission.Control);
        if (string.IsNullOrWhiteSpace(evidence) || evidence.Trim().Length > 1024) throw new ArgumentException("请输入现场停机及已执行位置的核实记录（最多 1024 字）。");
        var t = await TaskAsync(db,taskId);
        var last = await db.Dispatches.Where(d => d.ProcessTaskId == t.Id).OrderByDescending(d => d.Id).FirstOrDefaultAsync();
        if (last?.Id != expectedDispatch || last?.Status == DispatchStatus.Requested && !lease.HasServerLock)
            throw new InvalidOperationException("下发状态已变化或设备仍在通信，请重新核对。");
        if (last != null && last.VerifiedAt == null)
        {
            if(last.Status==DispatchStatus.Requested) last.Status=DispatchStatus.Unknown;
            last.VerifiedBy = actor.OperatorId; last.VerifiedAt = DateTime.UtcNow; last.Verification = evidence.Trim();
        }
        if (t.LegacyReviewRequired || t.PhysicalReviewRequired)
        {
            t.PhysicalReviewRequired=false; t.LegacyReviewRequired=false; t.LegacyVerification=evidence.Trim(); t.LegacyVerifiedBy=actor.OperatorId; t.LegacyVerifiedAt=DateTime.UtcNow;
        }
        return true;
        });
    }
    public async Task<long?> LastDispatchAsync(long taskId)
    {
        await actor.RequireAsync(Permission.Control);
        await using var db = await factory.CreateDbContextAsync();
        await TaskAsync(db,taskId);
        return await db.Dispatches.Where(d => d.ProcessTaskId==taskId).OrderByDescending(d=>d.Id).Select(d=>(long?)d.Id).FirstOrDefaultAsync();
    }
    public async Task<long> ApplyAsync(TaskDocument original,string json,string reason, IRevisionModelBuilder? builder = null)
    {
        long result=await ProductionTransaction.RunAsync(factory,async db =>
    {
        await actor.RequireAsync(Permission.EditWall);
        if (string.IsNullOrWhiteSpace(reason) || reason.Trim().Length>1024) throw new ArgumentException("请输入修正原因（最多 1024 字）。");
        var t=await TaskAsync(db,original.TaskId);
        var item=await db.OrderItems.SingleAsync(i=>i.Id==t.OrderItemId);
        if (t.WallVersionId!=original.VersionId || t.EffectiveRevisionId!=original.RevisionId || item.CurrentRevisionId!=original.RevisionId)
            throw new InvalidOperationException("生产版本已变化，请重新打开任务。");
        await Reviewed(db,t);
        var current=await Document(db,t);
        var before=JObject.Parse(current.Json.TrimStart('\uFEFF')); var after=JObject.Parse(json);
        _=BimScene.Build(json);
        if (JToken.DeepEquals(before,after)) throw new InvalidOperationException("没有修改。");
        foreach (var key in new[]{"id","project","projectNumber","floor","schema"})
            if (!JToken.DeepEquals(before[key],after[key])) throw new InvalidOperationException($"不能更改任务标识字段 {key}。");
        foreach(var key in new[]{"coreThickness","coreHeight","aacWallElevation","aacSlices"})
            if(!JToken.DeepEquals(before[key],after[key]))
            {
                t.PhysicalReviewRequired=true;t.PhysicalReviewReason=$"{key} · {reason.Trim()}";
                if(t.PhysicalReviewReason.Length>1024)t.PhysicalReviewReason=t.PhysicalReviewReason[..1024];
                return 0L;
            }
        var revision=new ProductionItemRevision { ProductionOrderItemId=item.Id, RevisionNo=1+(await db.Revisions.Where(r=>r.ProductionOrderItemId==item.Id).MaxAsync(r=>(int?)r.RevisionNo)??0),
            ParentRevisionId=item.CurrentRevisionId,SourceProcessTaskId=t.Id,StationId=t.StationId!.Value,OperatorId=actor.OperatorId!.Value,
            Reason=reason.Trim(),SchemaVersion=BimDataVersionResolver.ResolveVersion(json),BimJson=json,
            ContentHash=Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(json))).ToLowerInvariant(),CreatedAt=DateTime.UtcNow };
        // Only cache the revision model. CNC precheck and dispatch authorization remain mandatory.
        revision.MomJson = builder?.BuildRevisionModel(json);
        db.Add(revision); await db.SaveChangesAsync();
        item.CurrentRevisionId=t.EffectiveRevisionId=revision.Id; item.UpdatedAt=revision.CreatedAt;
        if ((int)t.ProcessCode <= (int)ProcessCode.Cnc && db.Database.IsMySql())
        {
            await db.Database.ExecuteSqlInterpolatedAsync($"DELETE i FROM cnc_plc_instruction i JOIN cnc_wall c ON c.id=i.wall_id WHERE c.central_version_id={t.WallVersionId}");
            await db.Database.ExecuteSqlInterpolatedAsync($"UPDATE cnc_wall SET effective_revision_id={revision.Id},bim_json_data={json},mom_json_data=NULL,pipeline_stage=0 WHERE central_version_id={t.WallVersionId}");
        }
        return revision.Id;
        });
        if(result==0)throw new InvalidOperationException("修正涉及既有实物尺寸，任务已暂停流转。请由项目侧核对并登记现场实测结果。");
        return result;
    }

    public Task<long> BeginDispatchAsync(long taskId,long version,long? revision,string requestId,int? resumeIndex) =>
        ProductionTransaction.RunAsync(factory,async db => {
            await actor.RequireAsync(Permission.PlcSend);
            var t=await TaskAsync(db,taskId);
            var last=await Reviewed(db,t);
            if ((last!=null || t.LegacyVerifiedAt!=null) && resumeIndex is null)
                throw new InvalidOperationException("请按现场核实结果显式指定本次起始指令。");
            if(t.WallVersionId!=version || t.EffectiveRevisionId!=revision) throw new InvalidOperationException("生产修订已变化，请重新生成指令。");
            var d=new ProcessTaskDispatch {ProcessTaskId=t.Id,RevisionId=revision,RequestId=requestId,StationId=t.StationId!.Value,OperatorId=actor.OperatorId!.Value,
                RequestedAt=DateTime.UtcNow,StartInstruction=resumeIndex??1};
            db.Add(d);await db.SaveChangesAsync();return d.Id;
        });
    public async Task FinishDispatchAsync(long id,bool confirmed)
    {
        await using var db=await factory.CreateDbContextAsync();
        if(await db.Dispatches.Where(d=>d.Id==id && d.StationId==actor.StationId && d.OperatorId==actor.OperatorId && d.Status==DispatchStatus.Requested)
            .ExecuteUpdateAsync(u=>u.SetProperty(d=>d.Status,confirmed?DispatchStatus.Confirmed:DispatchStatus.Unknown)
                .SetProperty(d=>d.ConfirmedAt,confirmed?(DateTime?)DateTime.UtcNow:null))!=1)
            throw new InvalidOperationException("下发状态异常，须现场核实。");
    }
}

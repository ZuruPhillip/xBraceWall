using Station.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Station.Security;

public sealed class WorkstationAuthorization(WorkstationSession session, IDbContextFactory<StationDbContext> factory,
    ILogger<WorkstationAuthorization> logger)
{
    public CancellationToken SessionCancellation => session.Cancellation;

    public async Task<WorkstationIdentity> RequireAsync(Permission permission)
    {
        var current = session.Current;
        if (current == null) throw new UnauthorizedAccessException("Sign in to continue.");

        await using var db = await factory.CreateDbContextAsync();
        var stored = await db.StationRoles.AsNoTracking()
            .Where(r => r.UserId == current.Id && r.StationId == db.CurrentStationId)
            .Select(r => new { r.User.Enabled, r.Role, r.User.SessionVersion, r.User.MustChangePassword })
            .SingleOrDefaultAsync();

        var activeStation = !db.Database.IsMySql() || await db.Database.SqlQuery<long>(
            $"SELECT s.id AS Value FROM station s JOIN production_line l ON l.id=s.production_line_id WHERE s.id={db.CurrentStationId} AND s.enabled AND l.enabled").AnyAsync();
        if (!activeStation || session.Current != current || stored == null || !stored.Enabled || stored.MustChangePassword
            || stored.Role != current.Role || stored.SessionVersion != current.SessionVersion)
        {
            session.Invalidate();
            throw new UnauthorizedAccessException("Your session has expired. Sign in again.");
        }

        if (!WorkstationAccess.Allows(current.Role, permission))
        {
            logger.LogWarning("Permission denied: {Permission}, UserId={UserId}, Username={Username}",
                permission, current.Id, current.Username);
            throw new UnauthorizedAccessException("Your role does not allow this operation.");
        }

        logger.LogInformation("Operation authorized: {Permission}, UserId={UserId}, Username={Username}",
            permission, current.Id, current.Username);
        return current;
    }
}

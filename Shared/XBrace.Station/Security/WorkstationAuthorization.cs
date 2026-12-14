using XBrace.Station.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace XBrace.Station.Security;

public sealed class WorkstationAuthorization(WorkstationSession session, IDbContextFactory<StationDbContext> factory,
    ILogger<WorkstationAuthorization> logger)
{
    public CancellationToken SessionCancellation => session.Cancellation;

    public async Task<WorkstationIdentity> RequireAsync(Permission permission)
    {
        var current = session.Current;
        if (current == null) throw new UnauthorizedAccessException("Sign in to continue.");

        await using var db = await factory.CreateDbContextAsync();
        var stored = await db.Set<AppUser>().AsNoTracking()
            .Where(user => user.Id == current.Id)
            .Select(user => new { user.Enabled, user.Role, user.SessionVersion, user.MustChangePassword })
            .SingleOrDefaultAsync();

        if (session.Current != current || stored == null || !stored.Enabled || stored.MustChangePassword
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

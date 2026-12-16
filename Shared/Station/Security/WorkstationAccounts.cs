using Station.EntityFrameworkCore;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using MySqlConnector;

namespace Station.Security;

public sealed record AccountSummary(long Id, string Username, string DisplayName, WorkstationRole Role, bool Enabled);

public sealed class AccountInputException(string message) : Exception(message);

public sealed class WorkstationAccounts(IDbContextFactory<StationDbContext> factory,
    IPasswordHasher<AppUser> hasher, TimeProvider clock, ILogger<WorkstationAccounts> logger)
{
    public async Task<WorkstationIdentity?> AuthenticateAsync(string username, string password)
    {
        if (username.Length > 64 || password.Length is 0 or > 256) return null;
        var normalized = Normalize(username);
        for (var attempt = 0; attempt < 5; attempt++)
        {
            await using var db = await factory.CreateDbContextAsync();
            if (db.Database.IsMySql() && !await db.Database.SqlQuery<long>(
                $"SELECT s.id AS Value FROM station s JOIN production_line l ON l.id=s.production_line_id WHERE s.id={db.CurrentStationId} AND s.enabled AND l.enabled").AnyAsync())
                return null;
            var user = await db.WorkstationUsers.SingleOrDefaultAsync(item => item.NormalizedUsername == normalized);
            if (user != null) user.Role = await db.StationRoles.Where(r => r.UserId == user.Id && r.StationId == db.CurrentStationId)
                .Select(r => r.Role).SingleOrDefaultAsync();
            var now = clock.GetUtcNow().UtcDateTime;
            if (user == null || !user.Enabled || user.LockedUntilUtc > now || !Enum.IsDefined(user.Role))
            {
                logger.LogWarning("Workstation sign-in rejected: UserId={UserId}", user?.Id);
                return null;
            }

            var verified = hasher.VerifyHashedPassword(user, user.PasswordHash, password);
            if (verified == PasswordVerificationResult.Failed)
            {
                user.FailedAttempts = user.LockedUntilUtc.HasValue ? 1 : user.FailedAttempts + 1;
                user.LockedUntilUtc = user.FailedAttempts >= 5 ? now.AddMinutes(15) : null;
            }
            else
            {
                ClearFailures(user);
                if (verified == PasswordVerificationResult.SuccessRehashNeeded)
                    user.PasswordHash = hasher.HashPassword(user, password);
            }

            user.Revision++;
            try
            {
                await db.SaveChangesAsync();
                if (verified != PasswordVerificationResult.Failed)
                {
                    logger.LogInformation("Workstation credentials verified: UserId={UserId}, Username={Username}",
                        user.Id, user.Username);
                    return user.Identity();
                }

                logger.LogWarning("Workstation sign-in rejected: UserId={UserId}", user.Id);
                return null;
            }
            catch (DbUpdateConcurrencyException)
            {
                // Re-read the password and lockout state after a concurrent login or account change.
            }
        }

        throw new AccountInputException("Auth_AccountChanged");
    }

    public async Task<WorkstationIdentity> ChangePasswordAsync(WorkstationIdentity identity, string password)
    {
        ValidatePassword(password);
        await using var db = await factory.CreateDbContextAsync();
        var user = await db.WorkstationUsers.FindAsync(identity.Id);
        if (user != null) user.Role = await db.StationRoles.Where(r => r.UserId == user.Id && r.StationId == db.CurrentStationId)
            .Select(r => r.Role).SingleOrDefaultAsync();
        if (user == null || !user.Enabled || user.SessionVersion != identity.SessionVersion
            || user.Role != identity.Role)
            throw new AccountInputException("Auth_AccountChanged");

        if (hasher.VerifyHashedPassword(user, user.PasswordHash, password) != PasswordVerificationResult.Failed)
            throw new AccountInputException("Auth_PasswordReuse");

        SetPassword(user, password, mustChange: false);
        await SaveAccountAsync(db);
        logger.LogInformation("Workstation password changed: UserId={UserId}, Username={Username}",
            user.Id, user.Username);
        return user.Identity();
    }

    public Task BootstrapAsync(string username, string password) =>
        WithAccountLockAsync(async db =>
        {
            if (await db.WorkstationUsers.AnyAsync())
                throw new AccountInputException("Auth_BootstrapExists");

            var user = NewAccount(username, username, WorkstationRole.Administrator, password);
            db.StationRoles.Add(new UserStationRole { User = user, StationId = db.CurrentStationId, Role = user.Role });
            await SaveAccountAsync(db);
            logger.LogInformation("Initial workstation administrator created: UserId={UserId}, Username={Username}",
                user.Id, user.Username);
        });

    public async Task VerifySchemaAsync()
    {
        await using var db = await factory.CreateDbContextAsync();
        await db.WorkstationUsers.Select(user => user.Id).Take(1).ToListAsync();
        var guard = await db.Database.SqlQueryRaw<int>(
            "SELECT Id AS Value FROM workstation_account_guard WHERE Id = 1").ToListAsync();
        if (guard.Count != 1) throw new InvalidOperationException("Workstation account guard row is missing.");
    }

    public async Task<List<AccountSummary>> ListAsync(WorkstationIdentity actor)
    {
        await using var db = await factory.CreateDbContextAsync();
        await RequireAdministratorAsync(db, actor);
        return await db.StationRoles.AsNoTracking().Where(r => r.StationId == db.CurrentStationId).OrderBy(r => r.User.Username)
            .Select(r => new AccountSummary(r.UserId, r.User.Username, r.User.DisplayName, r.Role, r.User.Enabled))
            .ToListAsync();
    }

    public Task CreateAsync(WorkstationIdentity actor, string username, string displayName,
        WorkstationRole role, string password) => WithAccountLockAsync(async db =>
    {
        await RequireAdministratorAsync(db, actor);
        var user = NewAccount(username, displayName, role, password);
        db.StationRoles.Add(new UserStationRole { User = user, StationId = db.CurrentStationId, Role = user.Role });
        await SaveAccountAsync(db);
        LogAccountChange(actor, user, "Create");
    });

    public Task UpdateAsync(WorkstationIdentity actor, long id, WorkstationRole role, bool enabled)
    {
        ValidateRole(role);
        return WithAccountLockAsync(async db =>
        {
            await RequireAdministratorAsync(db, actor);
            var user = await FindAsync(db, id);
            var grant = await db.StationRoles.SingleAsync(r => r.StationId == db.CurrentStationId && r.UserId == id);
            if (grant.Role == role && user.Enabled == enabled) return;

            if (user.Enabled && await db.StationRoles.AnyAsync(r => r.UserId == id && r.Role == WorkstationRole.Administrator
                && (!enabled || (r.StationId == db.CurrentStationId && role != WorkstationRole.Administrator))
                && !db.StationRoles.Any(other => other.StationId == r.StationId && other.UserId != id && other.User.Enabled
                    && other.Role == WorkstationRole.Administrator)))
                throw new AccountInputException("Auth_LastAdmin");

            grant.Role = role;
            user.Enabled = enabled;
            user.SessionVersion++;
            user.Revision++;
            await SaveAccountAsync(db);
            LogAccountChange(actor, user, "Update");
        });
    }

    public Task SetStationRoleAsync(WorkstationIdentity actor, long userId, string code, WorkstationRole? role) =>
        WithAccountLockAsync(async db =>
        {
            await RequireAdministratorAsync(db, actor);
            var target = await db.Database.SqlQuery<long>($"SELECT id AS Value FROM station WHERE station_code={code} AND enabled").SingleAsync();
            if (!await db.StationRoles.AnyAsync(r => r.UserId == actor.Id && r.StationId == target && r.Role == WorkstationRole.Administrator))
                throw new UnauthorizedAccessException("需要目标工站管理员权限。");
            var user = await db.WorkstationUsers.SingleAsync(u => u.Id == userId);
            var grant = await db.StationRoles.FindAsync(userId, target);
            if (role.HasValue) ValidateRole(role.Value);
            if (grant?.Role == role) return;
            if (grant?.Role == WorkstationRole.Administrator && user.Enabled &&
                !await db.StationRoles.AnyAsync(r => r.StationId == target && r.UserId != userId &&
                    r.User.Enabled && r.Role == WorkstationRole.Administrator))
                throw new AccountInputException("Auth_LastAdmin");
            if (grant == null) db.StationRoles.Add(new() { UserId = userId, StationId = target, Role = role!.Value });
            else if (role.HasValue) grant.Role = role.Value;
            else db.StationRoles.Remove(grant);
            user.Revision++;
            user.SessionVersion++;
            await SaveAccountAsync(db);
        });

    public Task ResetAsync(WorkstationIdentity actor, long id, string password)
    {
        ValidatePassword(password);
        return WithAccountLockAsync(async db =>
        {
            await RequireAdministratorAsync(db, actor);
            var user = await FindAsync(db, id);
            SetPassword(user, password, mustChange: true);
            await SaveAccountAsync(db);
            LogAccountChange(actor, user, "ResetPassword");
        });
    }

    private async Task WithAccountLockAsync(Func<StationDbContext, Task> change)
    {
        await using var strategyContext = await factory.CreateDbContextAsync();
        await strategyContext.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            await using var db = await factory.CreateDbContextAsync();
            await using var transaction = await db.Database.BeginTransactionAsync();
            // The shared InnoDB row serializes administrator changes across workstation instances.
            var guard = await db.Database.SqlQueryRaw<int>(
                "SELECT Id AS Value FROM workstation_account_guard WHERE Id = 1 FOR UPDATE").ToListAsync();
            if (guard.Count != 1) throw new InvalidOperationException("Workstation account guard row is missing.");
            await change(db);
            await transaction.CommitAsync();
        });
    }

    private static async Task RequireAdministratorAsync(StationDbContext db, WorkstationIdentity actor)
    {
        if (!await db.StationRoles.AnyAsync(r => r.UserId == actor.Id && r.User.Enabled && r.StationId == db.CurrentStationId
            && r.Role == WorkstationRole.Administrator && r.User.SessionVersion == actor.SessionVersion
            && !r.User.MustChangePassword))
            throw new UnauthorizedAccessException("Administrator access is required.");
    }

    private AppUser NewAccount(string username, string displayName, WorkstationRole role, string password)
    {
        username = username.Trim();
        displayName = displayName.Trim();
        if (username.Length is 0 or > 64 || Normalize(username).Length > 64
            || username.Any(character => char.IsWhiteSpace(character) || char.IsControl(character))
            || displayName.Length is 0 or > 128)
            throw new AccountInputException("Auth_AccountInput");

        ValidatePassword(password);
        ValidateRole(role);
        var user = new AppUser
        {
            Username = username,
            NormalizedUsername = Normalize(username),
            DisplayName = displayName,
            Role = role
        };
        SetPassword(user, password, mustChange: true);
        return user;
    }

    private void SetPassword(AppUser user, string password, bool mustChange)
    {
        user.PasswordHash = hasher.HashPassword(user, password);
        user.MustChangePassword = mustChange;
        user.SessionVersion++;
        user.Revision++;
        ClearFailures(user);
    }

    private static void ClearFailures(AppUser user)
    {
        user.FailedAttempts = 0;
        user.LockedUntilUtc = null;
    }

    private static string Normalize(string username) => username.Trim().ToUpperInvariant();

    private static void ValidatePassword(string password)
    {
        if (password.Length is < 6 or > 256 || string.IsNullOrWhiteSpace(password))
            throw new AccountInputException("Auth_PasswordLength");
    }

    private static void ValidateRole(WorkstationRole role)
    {
        if (!Enum.IsDefined(role)) throw new AccountInputException("Auth_AccountInput");
    }

    private static async Task<AppUser> FindAsync(StationDbContext db, long id) =>
        await db.StationRoles.Where(r => r.StationId == db.CurrentStationId && r.UserId == id).Select(r => r.User).SingleOrDefaultAsync() ?? throw new AccountInputException("Auth_AccountChanged");

    private static async Task SaveAccountAsync(StationDbContext db)
    {
        try
        {
            await db.SaveChangesAsync();
        }
        catch (DbUpdateConcurrencyException)
        {
            throw new AccountInputException("Auth_AccountChanged");
        }
        catch (DbUpdateException ex) when (ex.GetBaseException() is MySqlException { Number: 1062 })
        {
            throw new AccountInputException("Auth_DuplicateUsername");
        }
    }

    private void LogAccountChange(WorkstationIdentity actor, AppUser user, string action) =>
        logger.LogInformation("Workstation account changed: {Action}, ActorId={ActorId}, Actor={Actor}, TargetId={TargetId}, Target={Target}",
            action, actor.Id, actor.Username, user.Id, user.Username);
}

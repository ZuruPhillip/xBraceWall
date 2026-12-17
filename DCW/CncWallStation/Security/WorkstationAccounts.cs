using CncWallStation.EntityFrameworkCore;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using MySqlConnector;

namespace CncWallStation.Security;

public sealed record AccountSummary(long Id, string Username, string DisplayName, WorkstationRole Role, bool Enabled);

public sealed class AccountInputException(string message) : Exception(message);

public sealed class WorkstationAccounts(IDbContextFactory<AppDbContext> factory,
    IPasswordHasher<AppUser> hasher, TimeProvider clock, ILogger<WorkstationAccounts> logger)
{
    internal async Task<WorkstationIdentity?> AuthenticateAsync(string username, string password)
    {
        if (username.Length > 64 || password.Length is 0 or > 256) return null;
        var normalized = Normalize(username);
        for (var attempt = 0; attempt < 5; attempt++)
        {
            await using var db = await factory.CreateDbContextAsync();
            var user = await db.WorkstationUsers.SingleOrDefaultAsync(item => item.NormalizedUsername == normalized);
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

    internal async Task<WorkstationIdentity> ChangePasswordAsync(WorkstationIdentity identity, string password)
    {
        ValidatePassword(password);
        await using var db = await factory.CreateDbContextAsync();
        var user = await db.WorkstationUsers.FindAsync(identity.Id);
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

    internal async Task InitializeEmptyUserTableAsync()
    {
        await using var check = await factory.CreateDbContextAsync();
        if (await check.WorkstationUsers.AnyAsync()) return;

        await WithAccountLockAsync(async db =>
        {
            // Another workstation or an explicit bootstrap may already have created an account.
            if (await db.WorkstationUsers.AnyAsync()) return;
            db.WorkstationUsers.Add(new AppUser
            {
                Username = "admin", NormalizedUsername = "ADMIN", DisplayName = "admin",
                Role = WorkstationRole.Administrator, Enabled = true, MustChangePassword = true,
                SessionVersion = 1, Revision = 1,
                PasswordHash = "AQAAAAIAAYagAAAAEPbBUuz7rRnNWDMPg4863TAmo7poiFbgekcNZzWk2dYdU2qbDnhco21ESPFieoqNVA=="
            });
            await SaveAccountAsync(db);
            logger.LogInformation("Initialized first administrator in empty workstation user table");
        });
    }

    internal Task BootstrapAsync(string username, string password) =>
        WithAccountLockAsync(async db =>
        {
            if (await db.WorkstationUsers.AnyAsync(user => user.Role == WorkstationRole.Administrator))
                throw new AccountInputException("Auth_BootstrapExists");

            var user = NewAccount(username, username, WorkstationRole.Administrator, password);
            db.WorkstationUsers.Add(user);
            await SaveAccountAsync(db);
            logger.LogInformation("Initial workstation administrator created: UserId={UserId}, Username={Username}",
                user.Id, user.Username);
        });

    internal async Task VerifySchemaAsync()
    {
        await using var db = await factory.CreateDbContextAsync();
        await db.WorkstationUsers.Select(user => user.Id).Take(1).ToListAsync();
        var guard = await db.Database.SqlQueryRaw<int>(
            "SELECT Id AS Value FROM WorkstationAccountGuard WHERE Id = 1").ToListAsync();
        if (guard.Count != 1) throw new InvalidOperationException("Workstation account guard row is missing.");
    }

    internal async Task<List<AccountSummary>> ListAsync(WorkstationIdentity actor)
    {
        await using var db = await factory.CreateDbContextAsync();
        await RequireAdministratorAsync(db, actor);
        return await db.WorkstationUsers.AsNoTracking().OrderBy(user => user.Username)
            .Select(user => new AccountSummary(user.Id, user.Username, user.DisplayName, user.Role, user.Enabled))
            .ToListAsync();
    }

    internal Task CreateAsync(WorkstationIdentity actor, string username, string displayName,
        WorkstationRole role, string password) => WithAccountLockAsync(async db =>
    {
        await RequireAdministratorAsync(db, actor);
        var user = NewAccount(username, displayName, role, password);
        db.WorkstationUsers.Add(user);
        await SaveAccountAsync(db);
        LogAccountChange(actor, user, "Create");
    });

    internal Task UpdateAsync(WorkstationIdentity actor, long id, WorkstationRole role, bool enabled)
    {
        ValidateRole(role);
        return WithAccountLockAsync(async db =>
        {
            await RequireAdministratorAsync(db, actor);
            var user = await FindAsync(db, id);
            if (user.Role == role && user.Enabled == enabled) return;

            if (user.Enabled && user.Role == WorkstationRole.Administrator
                && (!enabled || role != WorkstationRole.Administrator)
                && !await db.WorkstationUsers.AnyAsync(other => other.Id != id && other.Enabled
                    && other.Role == WorkstationRole.Administrator))
                throw new AccountInputException("Auth_LastAdmin");

            user.Role = role;
            user.Enabled = enabled;
            user.SessionVersion++;
            user.Revision++;
            await SaveAccountAsync(db);
            LogAccountChange(actor, user, "Update");
        });
    }

    internal Task ResetAsync(WorkstationIdentity actor, long id, string password)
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

    private async Task WithAccountLockAsync(Func<AppDbContext, Task> change)
    {
        await using var strategyContext = await factory.CreateDbContextAsync();
        await strategyContext.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            await using var db = await factory.CreateDbContextAsync();
            await using var transaction = await db.Database.BeginTransactionAsync();
            // The shared InnoDB row serializes administrator changes across workstation instances.
            var guard = await db.Database.SqlQueryRaw<int>(
                "SELECT Id AS Value FROM WorkstationAccountGuard WHERE Id = 1 FOR UPDATE").ToListAsync();
            if (guard.Count != 1) throw new InvalidOperationException("Workstation account guard row is missing.");
            await change(db);
            await transaction.CommitAsync();
        });
    }

    private static async Task RequireAdministratorAsync(AppDbContext db, WorkstationIdentity actor)
    {
        if (!await db.WorkstationUsers.AnyAsync(user => user.Id == actor.Id && user.Enabled
            && user.Role == WorkstationRole.Administrator && user.SessionVersion == actor.SessionVersion
            && !user.MustChangePassword))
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

    private static async Task<AppUser> FindAsync(AppDbContext db, long id) =>
        await db.WorkstationUsers.FindAsync(id) ?? throw new AccountInputException("Auth_AccountChanged");

    private static async Task SaveAccountAsync(AppDbContext db)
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

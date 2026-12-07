namespace CncWallStation.Security;

public enum WorkstationRole
{
    Administrator = 1,
    Engineer = 2,
    Operator = 3,
    ReadOnly = 4
}

[Flags]
public enum Permission
{
    Walls = 1 << 0,
    Preview = 1 << 1,
    EditWall = 1 << 2,
    Precheck = 1 << 3,
    ViewPlc = 1 << 4,
    Control = 1 << 5,
    ViewExceptions = 1 << 6,
    ViewReports = 1 << 7,
    Configure = 1 << 8,
    ManageUsers = 1 << 9,
    AuditWall = 1 << 10,
    PlcDraft = 1 << 11,
    PlcSend = 1 << 12,
    RegisterException = 1 << 13,
    ResolveException = 1 << 14,
    DeleteWallPermanently = 1 << 15,
    ExportReports = 1 << 16
}

public static class WorkstationAccess
{
    private static readonly Permission AllPermissions = Enum.GetValues<Permission>()
        .Aggregate((all, next) => all | next);
    public static bool Allows(WorkstationRole role, Permission permission)
    {
        Permission granted = role switch
        {
            WorkstationRole.Administrator => AllPermissions,
            WorkstationRole.Engineer => Permission.Walls | Permission.Preview | Permission.EditWall
                | Permission.Precheck | Permission.ViewPlc | Permission.ViewExceptions | Permission.ViewReports
                | Permission.AuditWall | Permission.PlcDraft | Permission.ResolveException | Permission.ExportReports,
            WorkstationRole.Operator => Permission.Walls | Permission.ViewPlc | Permission.Control
                | Permission.ViewExceptions | Permission.PlcSend | Permission.RegisterException,
            WorkstationRole.ReadOnly => Permission.Walls | Permission.Preview | Permission.ViewReports,
            _ => 0
        };
        return permission != 0 && (granted & permission) == permission;
    }
}

public sealed record WorkstationIdentity(long Id, string Username, string DisplayName, WorkstationRole Role,
    long SessionVersion, bool MustChangePassword);

public sealed class WorkstationSession : IDisposable
{
    private readonly CancellationTokenSource _lifetime = new();

    public WorkstationSession() => Cancellation = _lifetime.Token;

    internal CancellationToken Cancellation { get; }
    public WorkstationIdentity? Current { get; private set; }
    public event EventHandler? Invalidated;

    internal void Start(WorkstationIdentity identity)
    {
        if (Current != null || Cancellation.IsCancellationRequested)
            throw new InvalidOperationException("A workstation session can only be started once.");
        if (identity.MustChangePassword)
            throw new InvalidOperationException("Complete the password change before signing in.");

        Current = identity;
    }

    public bool Allows(Permission permission) =>
        Current is { } user && WorkstationAccess.Allows(user.Role, permission);

    internal void End()
    {
        Current = null;
        _lifetime.Cancel();
    }

    public void Dispose()
    {
        End();
        _lifetime.Dispose();
    }

    internal void Invalidate()
    {
        if (Current == null) return;
        End();
        Invalidated?.Invoke(this, EventArgs.Empty);
    }
}

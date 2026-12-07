using CncWallStation.Views;

namespace CncWallStation.Security;

internal sealed record WorkstationPage(string Key, string MenuKey, string TabKey, Type PageType, Permission Permission);

internal static class PageRegistry
{
    internal static IReadOnlyList<WorkstationPage> Pages { get; } =
    [
        Entry<WallListPage>("WallList", Permission.Walls),
        Entry<ManualWallCreatePage>("ManualWallCreate", Permission.EditWall),
        Entry<BimDataRenderPage>("BimRender", Permission.Preview),
        Entry<MomDataRenderPage>("MomRender", Permission.Preview),
        Entry<JsonEditPage>("JsonEditor", Permission.EditWall),
        Entry<DataCheckPage>("DataCheck", Permission.Precheck),
        Entry<PlcDataPage>("PlcData", Permission.ViewPlc),
        Entry<ControllerPage>("Controller", Permission.Control),
        Entry<ExceptionReportPage>("ExceptionReport", Permission.ViewExceptions),
        Entry<ReportPage>("Report", Permission.ViewReports),
        Entry<OpcNodeConfigPage>("OpcNodeConfig", Permission.Configure),
        Entry<SettingPage>("Settings", Permission.Configure),
        Entry<UserManagementPage>("Users", Permission.ManageUsers)
    ];

    private static WorkstationPage Entry<TPage>(string resourceSuffix, Permission permission) =>
        new(typeof(TPage).Name, $"Menu_{resourceSuffix}", $"TabHeader_{resourceSuffix}", typeof(TPage), permission);
}

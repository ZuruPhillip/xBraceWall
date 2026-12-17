using ProductionManager.Services;
using Station.Wpf.ViewModels;

namespace Station.Wpf.Bim;

public interface IWallModelActions
{
    Task ConvertAsync(BimWallRow row);
    Task OpenMomAsync(BimWallRow row, MainPageViewModel tabs);
}

using CncWallStation.Features;

namespace CncWallStation.Plcs.Handlers
{
    /// <summary>
    /// 钢柱侧板槽（PocketType.SteelColumnSidePocket）。
    /// 加工轨迹与开关盒一致，故复用 BoxHandler 的指令生成逻辑，
    /// 仅在与 BoxHandler 分离分组、独立命名。
    /// </summary>
    public static class SteelSidePocketHandler
    {
        public static void HandleBatch(List<Pocket> pockets, PlcConvertContext ctx)
        {
            if (pockets.Count == 0) return;

            foreach (var pocket in pockets)
            {
                Handle(pocket, ctx);
            }
        }

        public static void Handle(Pocket pocket, PlcConvertContext ctx)
        {
            BoxHandler.Handle(pocket, ctx);
        }
    }
}

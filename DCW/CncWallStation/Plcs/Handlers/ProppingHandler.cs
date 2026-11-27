using CncWallStation.Features;
using CncWallStation.Features.Props;

namespace CncWallStation.Plcs.Handlers
{
    /// <summary>
    /// 斜撑固定槽（PocketType.Propping）。
    /// 加工轨迹与开关盒一致（T8F10，包围盒下刀），故复用 BoxHandler 的指令生成逻辑，
    /// 仅在与 BoxHandler 分离分组、独立命名。
    /// </summary>
    public static class ProppingHandler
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

        /// <summary>
        /// 旧版 Propping 特征（多边形组合槽）。
        /// BIM 映射已停止生成该特征，此处仅兼容历史 MOM 数据。
        /// </summary>
        public static void Handle(Propping propping, PlcConvertContext ctx)
        {
            ProppingHandlerOld.Handle(propping, ctx);
        }
    }
}

using BimWallData.Public;
using CncWallStation.Consts;
using CncWallStation.Features;
using CncWallStation.Features.Grooves;
using CncWallStation.MomWallData;
using Infrastructure.Maths;

namespace CncWallStation.VersionMappers
{
    /// <summary>
    /// 定位孔 / 边模槽 特征转换（BimWallMapper V000 / V001 / V002 共用）
    /// </summary>
    internal static class EdgeFeatureConverter
    {
        /// <summary>
        /// 定位孔：在 MomWall 的 Front 面逐个生成圆孔（Φ25、深 80、非通孔），
        /// 孔心直接取 JSON 点的 (X, Y)。
        /// </summary>
        /// <param name="pn">定位孔产品号（用于特征 ID 前缀，可为空）</param>
        /// <param name="points">定位孔坐标点（X 沿墙长、Y 为面内另一坐标）</param>
        /// <param name="wall">目标 MomWall</param>
        public static void AddPositioningHoles(
            string? pn, List<PointXyzDto>? points, MomWall wall)
        {
            if (wall == null || points == null || points.Count == 0)
                return;

            float radius = WallConstants.PositioningHoleDiameter / 2f;

            for (int i = 0; i < points.Count; i++)
            {
                var point = points[i];
                if (point == null) continue;
                if (!IsFinite(point.X) || !IsFinite(point.Y)) continue;

                string id = string.IsNullOrWhiteSpace(pn)
                    ? $"PositioningHole-{i:D2}"
                    : $"PositioningHole-{pn}-{i:D2}";

                wall.Features.Add(Hole.CreateRound(
                    id: id,
                    side: MachineSide.Front,
                    center: new Vec2((float)point.X, (float)point.Y),
                    radius: radius,
                    depth: WallConstants.PositioningHoleDepth,
                    throughHole: false,
                    description: "定位孔"));
            }
        }

        /// <summary>
        /// 边模槽：存在边模（isOutsideWall）时，沿墙体轮廓在背面（Bottom）四周开槽，
        /// 槽宽 80、槽深 40；中心线相对轮廓内缩 40mm（外沿与轮廓齐平），
        /// 起终点不做延伸：水平边（上/下轮廓）X 起终点与墙的 X 起终点一致，
        /// 竖直边（左/右轮廓）Y 起终点与墙的 Y 起终点一致。
        /// </summary>
        /// <param name="isOutsideWall">是否存在边模（外墙标识）</param>
        /// <param name="wall">目标 MomWall</param>
        public static void AddEdgeMoldGrooves(bool isOutsideWall, MomWall wall)
        {
            if (!isOutsideWall || wall == null)
                return;

            var outline = wall.Outline;
            if (outline == null || outline.Count < 3)
                return;

            float inset = WallConstants.EdgeMoldGrooveInset;

            // 绕向判定：面积为正（逆时针）时，内法向为边的左法向
            float sign = SignedArea(outline) >= 0f ? 1f : -1f;

            int index = 0;
            for (int i = 0; i < outline.Count; i++)
            {
                var p0 = outline[i];
                var p1 = outline[(i + 1) % outline.Count];

                var edge = p1 - p0;
                float length = edge.Length();

                // 退化边（闭合重复点 / 过短边）跳过，避免生成非法槽
                if (length <= 2f * inset)
                    continue;

                var dir = edge.Normalize();
                var inward = new Vec2(-dir.Y, dir.X) * sign;   // 内法向
                var offset = inward * inset;

                // 仅做内缩，不沿边方向延伸：槽起终点与墙体轮廓起终点对齐
                var start = p0 + offset;
                var end = p1 + offset;

                // 轴对齐边按坐标升序固定起终点，保证水平槽 X 从墙起点到终点、
                // 竖直槽 Y 从墙起点到终点
                if (MathF.Abs(dir.X) >= MathF.Abs(dir.Y))
                {
                    if (start.X > end.X) (start, end) = (end, start);
                }
                else
                {
                    if (start.Y > end.Y) (start, end) = (end, start);
                }

                wall.Features.Add(new Groove(
                    id: $"EdgeMold-{index:D2}",
                    side: MachineSide.Bottom,
                    startPt: start,
                    endPt: end,
                    width: WallConstants.EdgeMoldGrooveWidth,
                    depth: WallConstants.EdgeMoldGrooveDepth,
                    grooveType: GrooveType.EdgeMold,
                    description: "边模槽"));

                index++;
            }
        }

        /// <summary>轮廓有向面积（鞋带公式），用于判定绕向</summary>
        private static float SignedArea(List<Vec2> polygon)
        {
            float area = 0f;

            for (int i = 0; i < polygon.Count; i++)
            {
                var a = polygon[i];
                var b = polygon[(i + 1) % polygon.Count];
                area += a.Cross(b);
            }

            return area * 0.5f;
        }

        private static bool IsFinite(double value) => !double.IsNaN(value) && !double.IsInfinity(value);
    }
}

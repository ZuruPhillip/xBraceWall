using BimWallData.Public;
using BimWallData.V000;
using ProductionManager.ManualWall;
using ProductionManager.ManualWall.Versions;
using Newtonsoft.Json;

namespace ProductionManager.ManualWall
{
    /// <summary>
    /// BimWallJson（V000）→ <see cref="ManualWallConfig"/> 反解器，用于「手动创建」页面的编辑回填。
    ///
    /// 说明：反解是有损推断 —— 钢筋只能按「方向 + 加工面 + 等差坐标」还原阵列参数，
    /// 无法完全还原的钢筋会以单根形式回填（数量=1）。
    /// </summary>
    public static class BimWallJsonParser
    {
        /// <summary>
        /// 解析 BimWallJson 为手动创建配置。解析失败时抛出 <see cref="InvalidOperationException"/>。
        /// </summary>
        public static ManualWallConfig Parse(string json)
        {
            if (string.IsNullOrWhiteSpace(json))
                throw new InvalidOperationException("BimJson 内容为空");

            BimWallDtoV000? dto;
            try
            {
                dto = JsonConvert.DeserializeObject<BimWallDtoV000>(json);
            }
            catch (Exception ex)
            {
                throw new InvalidOperationException($"BimJson 解析失败：{ex.Message}", ex);
            }

            if (dto == null)
                throw new InvalidOperationException("BimJson 解析结果为空");

            var config = new ManualWallConfig
            {
                WallId = dto.Id ?? string.Empty,
                Thickness = dto.CoreThickness,
                WallType = WallTypeExtensions.FromJsonValue(dto.WallType),
                IsOutsideWall = dto.IsOutsideWall
            };

            ResolveSize(dto, config);
            ResolveColumns(dto, config);
            ResolveBendingKeys(dto, config);
            ResolveTopPlate(dto, config);
            ResolvePositioningHoles(dto, config);
            ResolveMep(dto, config);
            ResolveRebars(dto, config);

            return config;
        }

        // ══════════════════════════════════════════════════════════
        //  解析子过程
        // ══════════════════════════════════════════════════════════

        private static void ResolveSize(BimWallDtoV000 dto, ManualWallConfig config) =>
            ManualWallFeatureReaders.ReadSize(config, dto.CoreHeight, dto.AacWallElevation?.Contour);

        private static void ResolveColumns(BimWallDtoV000 dto, ManualWallConfig config)
        {
            if (dto.SteelFrameColumns == null)
                return;

            foreach (var column in dto.SteelFrameColumns)
            {
                if (column?.StartPoint == null || column.EndPoint == null)
                    continue;

                config.Columns.Add(new ManualColumnConfig
                {
                    StartX = column.StartPoint.X,
                    StartZ = column.StartPoint.Z,
                    EndX = column.EndPoint.X,
                    EndZ = column.EndPoint.Z
                });
            }
        }

        private static void ResolveBendingKeys(BimWallDtoV000 dto, ManualWallConfig config)
        {
            var points = dto.BendingKeys?.Points;
            if (points == null || points.Count == 0)
                return;

            config.BottomKeyY = config.ReflectThroughThickness(points[0].Y);
            config.BottomKeyXs = points.Select(p => p.X).ToList();
        }

        private static void ResolveTopPlate(BimWallDtoV000 dto, ManualWallConfig config)
        {
            if (dto.TopPlate == null || dto.TopPlate.Count == 0)
                return;

            var studsPoints = dto.TopPlate
                .Where(p => p?.Studs?.Points != null)
                .SelectMany(p => p!.Studs!.Points!)
                .ToList();

            if (studsPoints.Count > 0)
            {
                config.TopKeyY = config.ReflectThroughThickness(studsPoints[0].GetYOrDefault(WallConstants.StudEdgeDistance));
                config.TopKeyXs = studsPoints.Select(p => p.X).ToList();
            }

            var bracingXs = dto.TopPlate
                .Where(p => p?.BracingCutouts != null)
                .SelectMany(p => p!.BracingCutouts!)
                .Where(c => c?.Points != null)
                .SelectMany(c => c!.Points!)
                .Select(p => p.X)
                .ToList();

            if (bracingXs.Count > 0)
                config.BracingXs = bracingXs;
        }

        private static void ResolvePositioningHoles(BimWallDtoV000 dto, ManualWallConfig config)
        {
            var points = dto.PositioningHoles?.Points;
            if (points == null || points.Count == 0)
                return;

            config.PositioningHoles = points
                .Where(p => p != null)
                .Select(p => new ManualPositioningHoleConfig { X = p.X, Y = config.ReflectThroughThickness(p.Y) })
                .ToList();
        }

        private static void ResolveMep(BimWallDtoV000 dto, ManualWallConfig config)
        {
            if (dto.MepDevices is { Count: > 0 })
            {
                config.MepDevices = dto.MepDevices
                    .Where(d => d?.Position != null)
                    .Select(d => new ManualMepDeviceConfig
                    {
                        FrontFace = d!.FrontFace,
                        X = d.Position!.X,
                        Y = d.Position.Y
                    })
                    .ToList();
            }

            if (dto.MepCables is { Count: > 0 })
            {
                config.MepCables = dto.MepCables
                    .Where(c => c?.Points != null)
                    .Select(c => new ManualMepCableConfig
                    {
                        Points = c!.Points!
                            .Where(p => p?.Position != null)
                            .Select(p => new ManualMepCablePointConfig
                            {
                                FrontFace = p!.FrontFace,
                                X = p.Position!.X,
                                Y = p.Position.Y,
                                Type = p.Type ?? string.Empty
                            })
                            .ToList()
                    })
                    .Where(c => c.Points.Count > 0)
                    .ToList();
            }
        }

        private static void ResolveRebars(BimWallDtoV000 dto, ManualWallConfig config)
        {
            var rods = dto.Rebars?.Rods;
            if (rods == null || rods.Count == 0)
                return;

            ManualWallFeatureReaders.ReadRebarGroups(
                config,
                rods.Select(r => (
                    Start: (PointXyzDto?)r?.StartPoint,
                    End: (PointXyzDto?)r?.EndPoint)));
        }
    }
}

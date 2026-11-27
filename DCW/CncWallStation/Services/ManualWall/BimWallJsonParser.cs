using BimWallData.V000;
using CncWallStation.Models.Enums;
using Newtonsoft.Json;

namespace CncWallStation.Services.ManualWall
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

        private static void ResolveSize(BimWallDtoV000 dto, ManualWallConfig config)
        {
            config.Height = dto.CoreHeight > 0f ? dto.CoreHeight : 0f;

            var contour = dto.AacWallElevation?.Contour;
            if (contour == null || contour.Count == 0)
                return;

            var minX = contour.Min(p => p.X);
            var maxX = contour.Max(p => p.X);
            var minY = contour.Min(p => p.Y);
            var maxY = contour.Max(p => p.Y);

            config.Length = maxX - minX;

            if (config.Height <= 0f)
                config.Height = maxY - minY;
        }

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

            config.BottomKeyY = points[0].Y;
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
                config.TopKeyY = studsPoints[0].Y;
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
                .Select(p => new ManualPositioningHoleConfig { X = p.X, Y = p.Y })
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

            var faceThreshold = config.Thickness / 2f;

            var parsed = new List<ParsedRod>();
            foreach (var rod in rods)
            {
                if (rod?.StartPoint == null || rod.EndPoint == null)
                    continue;

                var dx = MathF.Abs(rod.EndPoint.X - rod.StartPoint.X);
                var dz = MathF.Abs(rod.EndPoint.Z - rod.StartPoint.Z);

                RebarDirection direction;
                if (dz <= ManualWallDefaults.CoordinateTolerance && dx > ManualWallDefaults.CoordinateTolerance)
                    direction = RebarDirection.Horizontal;
                else if (dx <= ManualWallDefaults.CoordinateTolerance && dz > ManualWallDefaults.CoordinateTolerance)
                    direction = RebarDirection.Vertical;
                else
                    continue; // 斜向钢筋无法还原，忽略

                var avgY = (rod.StartPoint.Y + rod.EndPoint.Y) / 2f;

                parsed.Add(new ParsedRod
                {
                    Direction = direction,
                    Face = avgY >= faceThreshold ? RebarFace.Top : RebarFace.Bottom,
                    StartX = MathF.Min(rod.StartPoint.X, rod.EndPoint.X),
                    EndX = MathF.Max(rod.StartPoint.X, rod.EndPoint.X),
                    StartZ = MathF.Min(rod.StartPoint.Z, rod.EndPoint.Z),
                    EndZ = MathF.Max(rod.StartPoint.Z, rod.EndPoint.Z),
                    FixedX = rod.StartPoint.X,
                    FixedZ = rod.StartPoint.Z
                });
            }

            foreach (var group in parsed.GroupBy(r => (r.Direction, r.Face)))
            {
                var items = group.ToList();
                config.RebarGroups.AddRange(InferGroups(items));
            }
        }

        /// <summary>
        /// 尝试把同方向、同加工面的钢筋合并为「阵列组」；无法构成等差数列时逐根回填。
        /// </summary>
        private static IEnumerable<ManualRebarGroupConfig> InferGroups(List<ParsedRod> rods)
        {
            var result = new List<ManualRebarGroupConfig>();

            var ordered = rods
                .OrderBy(r => r.StartX)
                .ThenBy(r => r.StartZ)
                .ToList();

            if (ordered.Count == 1)
            {
                result.Add(BuildSingle(ordered[0]));
                return result;
            }

            // 逐根比较「平移向量」：所有相邻钢筋的位移必须一致，且钢筋长度相同，
            // 才能判定为同一阵列组（支持沿 X 或沿 Z 两个方向的阵列）。
            bool uniform = true;
            float deltaX = 0f;
            float deltaZ = 0f;

            for (int i = 1; i < ordered.Count; i++)
            {
                var prev = ordered[i - 1];
                var curr = ordered[i];

                var curDeltaX = curr.StartX - prev.StartX;
                var curDeltaZ = curr.StartZ - prev.StartZ;

                // 长度必须一致
                if (MathF.Abs((curr.EndX - curr.StartX) - (prev.EndX - prev.StartX))
                    > ManualWallDefaults.CoordinateTolerance
                    || MathF.Abs((curr.EndZ - curr.StartZ) - (prev.EndZ - prev.StartZ))
                    > ManualWallDefaults.CoordinateTolerance)
                {
                    uniform = false;
                    break;
                }

                if (i == 1)
                {
                    deltaX = curDeltaX;
                    deltaZ = curDeltaZ;
                }
                else
                {
                    if (MathF.Abs(curDeltaX - deltaX) > ManualWallDefaults.CoordinateTolerance
                        || MathF.Abs(curDeltaZ - deltaZ) > ManualWallDefaults.CoordinateTolerance)
                    {
                        uniform = false;
                        break;
                    }
                }
            }

            // 必须有实际位移（不能全部重合在同一位置）
            var hasOffset = MathF.Abs(deltaX) > ManualWallDefaults.CoordinateTolerance
                            || MathF.Abs(deltaZ) > ManualWallDefaults.CoordinateTolerance;

            if (!uniform || !hasOffset)
            {
                foreach (var rod in ordered)
                    result.Add(BuildSingle(rod));
                return result;
            }

            var arrayDirection = MathF.Abs(deltaX) > ManualWallDefaults.CoordinateTolerance
                ? RebarArrayDirection.X
                : RebarArrayDirection.Z;
            var spacing = arrayDirection == RebarArrayDirection.X ? deltaX : deltaZ;

            var first = ordered[0];
            result.Add(new ManualRebarGroupConfig
            {
                Direction = first.Direction,
                Face = first.Face,
                X1 = first.StartX,
                X2 = first.EndX,
                FixedZ = first.FixedZ,
                Z1 = first.StartZ,
                Z2 = first.EndZ,
                FixedX = first.FixedX,
                ArrayDirection = arrayDirection,
                ArraySpacing = spacing,
                ArrayCount = ordered.Count
            });

            return result;
        }

        private static ManualRebarGroupConfig BuildSingle(ParsedRod rod) => new()
        {
            Direction = rod.Direction,
            Face = rod.Face,
            X1 = rod.StartX,
            X2 = rod.EndX,
            FixedZ = rod.FixedZ,
            Z1 = rod.StartZ,
            Z2 = rod.EndZ,
            FixedX = rod.FixedX,
            ArrayDirection = RebarArrayDirection.None,
            ArrayCount = 1
        };

        private sealed class ParsedRod
        {
            public RebarDirection Direction { get; set; }
            public RebarFace Face { get; set; }
            public float StartX { get; set; }
            public float EndX { get; set; }
            public float StartZ { get; set; }
            public float EndZ { get; set; }
            public float FixedX { get; set; }
            public float FixedZ { get; set; }
        }
    }
}

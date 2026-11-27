using BimWallData.Public;
using BimWallData.V000;
using CncWallStation.Models.Enums;
using Newtonsoft.Json;
using Newtonsoft.Json.Serialization;

namespace CncWallStation.Services.ManualWall
{
    /// <summary>
    /// 「手动创建」页面的 BimWallJson（V000）生成器。
    ///
    /// 坐标系说明（与 BimWallMapperV000 保持一致）：
    ///   • X  = 沿墙长方向
    ///   • Y  = 沿墙厚方向（钢柱/BendingKey/剪力钉/钢筋均使用该轴）
    ///   • Z  = 沿墙高方向
    ///   • aacWallElevation.contour 使用 (X=墙长, Y=墙高) 的立面坐标。
    /// </summary>
    public static class BimWallJsonBuilder
    {
        private static readonly JsonSerializerSettings SerializerSettings = new()
        {
            Formatting = Formatting.Indented,
            NullValueHandling = NullValueHandling.Ignore,
            ContractResolver = new CamelCasePropertyNamesContractResolver()
        };

        /// <summary>
        /// 生成 BimWallJson 字符串（含自检，配置非法时抛出异常）。
        /// </summary>
        public static string Build(ManualWallConfig config)
        {
            var dto = BuildDto(config);
            return JsonConvert.SerializeObject(dto, SerializerSettings);
        }

        /// <summary>
        /// 生成 BimWallDtoV000 对象（含自检）。
        /// </summary>
        public static BimWallDtoV000 BuildDto(ManualWallConfig config)
        {
            ArgumentNullException.ThrowIfNull(config);

            var errors = Validate(config);
            if (errors.Count > 0)
                throw new InvalidOperationException(string.Join("；", errors));

            var wallId = config.WallId.Trim();
            var thickness = config.Thickness;
            var contour = BuildContour(config);
            var columnY = MathF.Max(0f, thickness - ManualWallDefaults.ColumnYOffset);

            var dto = new BimWallDtoV000
            {
                Schema = ManualWallDefaults.SchemaUrl,
                Id = wallId,
                Pn = ManualWallDefaults.WallPn,
                WallType = config.WallType.ToJsonValue(),
                IsOutsideWall = config.IsOutsideWall,
                PositioningHoles = BuildPositioningHoles(config),
                MepCables = BuildMepCables(config),
                MepDevices = BuildMepDevices(config),
                AacDensity = ManualWallDefaults.AacDensity,
                CoreHeight = config.Height,
                CoreThickness = thickness,
                AacWallElevation = new BimAacWallElevationDtoV000 { Contour = contour },
                AacSlices = new List<BimAacSliceDtoV000>
                {
                    new()
                    {
                        Id = $"{wallId}_s0",
                        SliceColumn = 0,
                        Contour = BuildContour(config)
                    }
                },
                SteelFrameColumns = BuildColumns(config, columnY),
                BendingKeys = BuildBendingKeys(config),
                TopPlate = BuildTopPlate(config),
                Rebars = BuildRebars(config)
            };

            // 与转换器共用同一套强校验规则（id/schema/轮廓/板厚）
            dto.Validate();

            return dto;
        }

        /// <summary>
        /// 校验配置是否可生成合法 BimWallJson，返回错误信息列表（为空表示通过）。
        /// </summary>
        public static List<string> Validate(ManualWallConfig config)
        {
            var errors = new List<string>();

            if (config == null)
            {
                errors.Add("配置不能为空");
                return errors;
            }

            if (string.IsNullOrWhiteSpace(config.WallId))
                errors.Add("墙体ID不能为空");

            if (config.Length <= 0f)
                errors.Add("墙长必须大于 0");

            if (config.Height <= 0f)
                errors.Add("墙高（宽）必须大于 0");

            if (config.Thickness < 100f)
                errors.Add("板厚必须大于等于 100mm");

            // ── 钢柱 ──────────────────────────────────────────────
            for (int i = 0; i < config.Columns.Count; i++)
            {
                var col = config.Columns[i];
                if (col == null || !IsFinite(col.StartX) || !IsFinite(col.StartZ)
                    || !IsFinite(col.EndX) || !IsFinite(col.EndZ))
                {
                    errors.Add($"钢柱第 {i + 1} 行的坐标不合法");
                    continue;
                }

                if (MathF.Abs(col.EndZ - col.StartZ) <= ManualWallDefaults.CoordinateTolerance)
                    errors.Add($"钢柱第 {i + 1} 行的起点与终点高度相同，无法形成中心线");
            }

            if (config.WallType == WallType.XBraceWall)
            {
                var validColumns = config.Columns
                    .Where(c => c != null && IsFinite(c.StartX))
                    .ToList();

                if (validColumns.Count < 2)
                    errors.Add("X-Brace Wall 至少需要 2 根钢柱来确定斜撑端点");

                var distinctXs = validColumns
                    .Select(c => c.StartX)
                    .Distinct()
                    .Count();
                if (validColumns.Count >= 2 && distinctXs < 2)
                    errors.Add("X-Brace Wall 的钢柱中心 X 不能全部相同");
            }

            // ── 底部 BendingKey ───────────────────────────────────
            foreach (var x in config.BottomKeyXs)
            {
                if (!IsFinite(x) || x < 0f || x > config.Length)
                    errors.Add($"底部 BendingKey 的 X 坐标 {x} 超出墙体范围 [0, {config.Length}]");
            }

            if (config.BottomKeyXs.Count > 0 && (config.BottomKeyY < 0f || config.BottomKeyY > config.Thickness))
                errors.Add($"底部 BendingKey 的 Y 坐标需在 [0, {config.Thickness}] 范围内（Y 为墙厚方向）");

            // ── 顶部 BendingKey（剪力钉）─────────────────────────
            foreach (var x in config.TopKeyXs)
            {
                if (!IsFinite(x) || x < 0f || x > config.Length)
                    errors.Add($"顶部 BendingKey 的 X 坐标 {x} 超出墙体范围 [0, {config.Length}]");
            }

            if (config.TopKeyXs.Count > 0 && (config.TopKeyY < 0f || config.TopKeyY > config.Thickness))
                errors.Add($"顶部 BendingKey 的 Y 坐标需在 [0, {config.Thickness}] 范围内（Y 为墙厚方向）");

            // ── 斜撑 ──────────────────────────────────────────────
            foreach (var x in config.BracingXs)
            {
                if (!IsFinite(x) || x < 0f || x > config.Length)
                    errors.Add($"斜撑 X 坐标 {x} 超出墙体范围 [0, {config.Length}]");
            }

            // ── 定位孔 ────────────────────────────────────────────
            for (int i = 0; i < config.PositioningHoles.Count; i++)
            {
                var hole = config.PositioningHoles[i];
                if (hole == null || !IsFinite(hole.X) || !IsFinite(hole.Y))
                {
                    errors.Add($"定位孔第 {i + 1} 行的坐标不合法");
                    continue;
                }

                if (hole.X < 0f || hole.X > config.Length)
                    errors.Add($"定位孔第 {i + 1} 行的 X 坐标 {hole.X} 超出墙体范围 [0, {config.Length}]");

                if (hole.Y < 0f || hole.Y > config.Thickness)
                    errors.Add($"定位孔第 {i + 1} 行的 Y 坐标 {hole.Y} 需在 [0, {config.Thickness}] 范围内（Y 为墙厚方向）");
            }

            // ── MEP 设备 ──────────────────────────────────────────
            for (int i = 0; i < config.MepDevices.Count; i++)
            {
                var device = config.MepDevices[i];
                if (device == null || !IsFinite(device.X) || !IsFinite(device.Y))
                {
                    errors.Add($"MEP 设备第 {i + 1} 行的坐标不合法");
                    continue;
                }

                if (device.X < 0f || device.X > config.Length)
                    errors.Add($"MEP 设备第 {i + 1} 行的 X 坐标 {device.X} 超出墙体范围 [0, {config.Length}]");

                if (device.Y < 0f || device.Y > config.Height)
                    errors.Add($"MEP 设备第 {i + 1} 行的 Y 坐标 {device.Y} 超出墙体范围 [0, {config.Height}]");
            }

            // ── MEP 电缆 ──────────────────────────────────────────
            for (int i = 0; i < config.MepCables.Count; i++)
            {
                var cable = config.MepCables[i];
                var label = $"MEP 电缆第 {i + 1} 条";

                if (cable?.Points == null || cable.Points.Count < 2)
                {
                    errors.Add($"{label}至少需要 2 个路径节点");
                    continue;
                }

                var faces = new HashSet<bool>();

                for (int j = 0; j < cable.Points.Count; j++)
                {
                    var point = cable.Points[j];
                    if (point == null || !IsFinite(point.X) || !IsFinite(point.Y))
                    {
                        errors.Add($"{label}的第 {j + 1} 个节点坐标不合法");
                        continue;
                    }

                    faces.Add(point.FrontFace);

                    if (point.X < 0f || point.X > config.Length)
                        errors.Add($"{label}的第 {j + 1} 个节点 X 坐标 {point.X} 超出墙体范围 [0, {config.Length}]");

                    if (point.Y < 0f || point.Y > config.Height)
                        errors.Add($"{label}的第 {j + 1} 个节点 Y 坐标 {point.Y} 超出墙体范围 [0, {config.Height}]");

                    var type = (point.Type ?? string.Empty).Trim().ToLowerInvariant();
                    if (type is ManualWallDefaults.MepPointTypeWaffleBox or ManualWallDefaults.MepPointTypeDevice)
                    {
                        if (j > 0 && j < cable.Points.Count - 1)
                            errors.Add($"{label}的第 {j + 1} 个节点为 {point.Type}，只能作为首节点或末节点");
                    }
                }

                // 转换器只读取首节点的加工面，加工面不一致时提示用户统一
                if (faces.Count > 1)
                    errors.Add($"{label}的所有节点加工面必须一致");
            }

            // ── 钢筋 ──────────────────────────────────────────────
            for (int i = 0; i < config.RebarGroups.Count; i++)
            {
                var group = config.RebarGroups[i];
                var label = $"钢筋第 {i + 1} 组";
                if (group == null)
                {
                    errors.Add($"{label}数据为空");
                    continue;
                }

                if (group.ArrayCount < 1)
                    errors.Add($"{label}的阵列数量必须不小于 1");

                if (group.Direction == RebarDirection.Horizontal)
                {
                    if (!IsFinite(group.X1) || !IsFinite(group.X2) || !IsFinite(group.FixedZ))
                    {
                        errors.Add($"{label}的坐标不合法");
                        continue;
                    }

                    if (MathF.Abs(group.X2 - group.X1) <= ManualWallDefaults.CoordinateTolerance)
                        errors.Add($"{label}（横向）的起点与终点 X 不能相同");
                }
                else
                {
                    if (!IsFinite(group.Z1) || !IsFinite(group.Z2) || !IsFinite(group.FixedX))
                    {
                        errors.Add($"{label}的坐标不合法");
                        continue;
                    }

                    if (MathF.Abs(group.Z2 - group.Z1) <= ManualWallDefaults.CoordinateTolerance)
                        errors.Add($"{label}（纵向）的起点与终点 Z 不能相同");
                }
            }

            return errors;
        }

        // ══════════════════════════════════════════════════════════
        //  构件构造
        // ══════════════════════════════════════════════════════════

        private static List<PointXyDto> BuildContour(ManualWallConfig config) => new()
        {
            new PointXyDto { X = 0f, Y = 0f },
            new PointXyDto { X = 0f, Y = config.Height },
            new PointXyDto { X = config.Length, Y = config.Height },
            new PointXyDto { X = config.Length, Y = 0f }
        };

        private static List<BimSteelFrameColumnDtoV000>? BuildColumns(ManualWallConfig config, float columnY)
        {
            if (config.Columns.Count == 0)
                return null;

            var columns = new List<BimSteelFrameColumnDtoV000>(config.Columns.Count);

            foreach (var col in config.Columns)
            {
                if (col == null) continue;

                columns.Add(new BimSteelFrameColumnDtoV000
                {
                    Pn = ManualWallDefaults.ColumnPn,
                    StartPoint = new PointXyzDto { X = col.StartX, Y = columnY, Z = col.StartZ },
                    EndPoint = new PointXyzDto { X = col.EndX, Y = columnY, Z = col.EndZ },
                    Height = MathF.Abs(col.EndZ - col.StartZ),
                    ProfileSize = ManualWallDefaults.ColumnProfileSize,
                    ProfileThickness = ManualWallDefaults.ColumnProfileThickness,
                    Rotation = 0f,
                    LeftRightSide = ResolveLeftRightSide(col.StartX, config.Length),
                    FrontBackSide = 1,
                    BaseBracket = new BimBaseBracketDtoV000 { Pn = ManualWallDefaults.BaseBracketPn },
                    TopBracket = new BimTopBracketDtoV000 { Pn = ManualWallDefaults.TopBracketPn },
                    XpsPn = string.Empty
                });
            }

            return columns.Count == 0 ? null : columns;
        }

        /// <summary>按 X 判断钢柱左右侧（1=左，2=中，3=右），与转换器阈值保持一致</summary>
        private static int ResolveLeftRightSide(float x, float wallLength)
        {
            if (x < ManualWallDefaults.ColumnEdgeThreshold)
                return 1;

            if (x > wallLength - ManualWallDefaults.ColumnEdgeThreshold)
                return 3;

            return 2;
        }

        private static BimBendingKeyDtoV000? BuildBendingKeys(ManualWallConfig config)
        {
            if (config.BottomKeyXs.Count == 0)
                return null;

            return new BimBendingKeyDtoV000
            {
                Pn = ManualWallDefaults.BendingKeyPn,
                Points = config.BottomKeyXs
                    .Select(x => new PointXyDto { X = x, Y = config.BottomKeyY })
                    .ToList()
            };
        }

        private static List<BimTopPlateDtoV000>? BuildTopPlate(ManualWallConfig config)
        {
            var topPlateWidth = ManualWallDefaults.GetTopPlateWidth(config.Thickness);

            var studsPoints = config.TopKeyXs
                .Select(x => new PointXyzDto { X = x, Y = config.TopKeyY, Z = config.Height })
                .ToList();

            var cutoutPoints = config.BracingXs
                .Select(x => new PointXyzDto
                {
                    X = x,
                    Y = MathF.Max(0f, config.Thickness - topPlateWidth),
                    Z = config.Height
                })
                .ToList();

            var topPlate = new BimTopPlateDtoV000
            {
                Pn = ManualWallDefaults.TopPlatePn,
                StartPoint = new PointXyzDto { X = 0f, Y = config.Thickness - topPlateWidth, Z = config.Height },
                EndPoint = new PointXyzDto { X = config.Length, Y = config.Thickness - topPlateWidth, Z = config.Height },
                Position = new PointXyzDto { X = 0f, Y = config.Thickness, Z = config.Height },
                Width = topPlateWidth,
                ProfileThickness = ManualWallDefaults.TopPlateProfileThickness
            };

            if (studsPoints.Count > 0)
            {
                topPlate.Studs = new BimStudDtoV000
                {
                    Pn = ManualWallDefaults.StudsPn,
                    HoleDiameter = ManualWallDefaults.StudHoleDiameter,
                    Points = studsPoints
                };
            }

            if (cutoutPoints.Count > 0)
            {
                topPlate.BracingCutouts = new List<BimBracingCutoutDtoV000>
                {
                    new()
                    {
                        Pn = ManualWallDefaults.BracingCutoutPn,
                        Points = cutoutPoints
                    }
                };
            }

            return new List<BimTopPlateDtoV000> { topPlate };
        }

        private static BimRebarDtoV000? BuildRebars(ManualWallConfig config)
        {
            var rods = new List<BimRodDtoV000>();

            foreach (var group in config.RebarGroups)
            {
                if (group == null) continue;
                rods.AddRange(ExpandRebarGroup(group, config.Thickness));
            }

            if (rods.Count == 0)
                return null;

            return new BimRebarDtoV000
            {
                Pn = ManualWallDefaults.RebarPn,
                Diameter = ManualWallDefaults.RebarDiameter,
                HorizontalDepth = ManualWallDefaults.RebarHorizontalDepth,
                VerticalDepth = ManualWallDefaults.RebarVerticalDepth,
                Rods = rods
            };
        }

        /// <summary>按阵列方向展开一组钢筋为多根 rod</summary>
        private static IEnumerable<BimRodDtoV000> ExpandRebarGroup(
            ManualRebarGroupConfig group, float thickness)
        {
            var count = Math.Max(1, group.ArrayCount);
            var spacing = IsFinite(group.ArraySpacing) ? group.ArraySpacing : 0f;
            if (count > 1 && MathF.Abs(spacing) <= ManualWallDefaults.CoordinateTolerance)
                count = 1;

            var y = ManualWallDefaults.GetRebarY(thickness, group.Face == RebarFace.Top);

            for (int i = 0; i < count; i++)
            {
                float offset = i * spacing;

                float offsetX = group.ArrayDirection == RebarArrayDirection.X ? offset : 0f;
                float offsetZ = group.ArrayDirection == RebarArrayDirection.Z ? offset : 0f;

                PointXyzDto start;
                PointXyzDto end;

                if (group.Direction == RebarDirection.Horizontal)
                {
                    start = new PointXyzDto { X = group.X1 + offsetX, Y = y, Z = group.FixedZ + offsetZ };
                    end = new PointXyzDto { X = group.X2 + offsetX, Y = y, Z = group.FixedZ + offsetZ };
                }
                else
                {
                    start = new PointXyzDto { X = group.FixedX + offsetX, Y = y, Z = group.Z1 + offsetZ };
                    end = new PointXyzDto { X = group.FixedX + offsetX, Y = y, Z = group.Z2 + offsetZ };
                }

                yield return new BimRodDtoV000
                {
                    StartPoint = start,
                    EndPoint = end,
                    StartThreading = false,
                    EndThreading = false
                };
            }
        }

        /// <summary>定位孔：无数据时返回 null（JSON 中省略），有数据时聚合为一个对象</summary>
        private static BimPositioningHoleDtoV000? BuildPositioningHoles(ManualWallConfig config)
        {
            var points = config.PositioningHoles
                .Where(p => p != null)
                .Select(p => new PointXyzDto { X = p.X, Y = p.Y, Z = 0f })
                .ToList();

            if (points.Count == 0)
                return null;

            return new BimPositioningHoleDtoV000
            {
                Pn = ManualWallDefaults.PositioningHolePn,
                HoleDiameter = ManualWallDefaults.PositioningHoleDiameter,
                Points = points
            };
        }

        /// <summary>MEP 设备：PN 固定取默认值，无数据时返回 null</summary>
        private static List<BimMepDeviceDtoV000>? BuildMepDevices(ManualWallConfig config)
        {
            var devices = config.MepDevices
                .Where(d => d != null)
                .Select(d => new BimMepDeviceDtoV000
                {
                    Pn = ManualWallDefaults.MepDevicePn,
                    FrontFace = d.FrontFace,
                    Position = new PointXyDto { X = d.X, Y = d.Y }
                })
                .ToList();

            return devices.Count == 0 ? null : devices;
        }

        /// <summary>MEP 电缆：PN 固定取默认值，无数据时返回 null</summary>
        private static List<BimMepCableDtoV000>? BuildMepCables(ManualWallConfig config)
        {
            var cables = new List<BimMepCableDtoV000>();

            foreach (var cable in config.MepCables)
            {
                if (cable?.Points == null)
                    continue;

                var points = cable.Points
                    .Where(p => p != null)
                    .Select(p => new BimMepCablePointXyDto
                    {
                        FrontFace = p.FrontFace,
                        Position = new PointXyDto { X = p.X, Y = p.Y },
                        Type = string.IsNullOrWhiteSpace(p.Type) ? null : p.Type.Trim()
                    })
                    .ToList();

                if (points.Count == 0)
                    continue;

                cables.Add(new BimMepCableDtoV000
                {
                    Pn = ManualWallDefaults.MepCablePn,
                    Points = points,
                    Hash = ComputeMepCableHash(points)
                });
            }

            return cables.Count == 0 ? null : cables;
        }

        /// <summary>
        /// 按节点坐标计算 FNV-1a 稳定哈希。
        /// 转换器在 Pn 为空时用 Hash 作为特征 ID，固定 Pn 后该值仅用于保证
        /// 同形状电缆每次生成结果一致（预览/保存/反解幂等）。
        /// </summary>
        private static long ComputeMepCableHash(List<BimMepCablePointXyDto> points)
        {
            const ulong offsetBasis = 14695981039346656037UL;
            const ulong prime = 1099511628211UL;

            var hash = offsetBasis;

            foreach (var point in points)
            {
                unchecked
                {
                    hash = (hash ^ (uint)BitConverter.SingleToInt32Bits(point.Position?.X ?? 0f)) * prime;
                    hash = (hash ^ (uint)BitConverter.SingleToInt32Bits(point.Position?.Y ?? 0f)) * prime;
                    hash = (hash ^ (uint)(point.FrontFace ? 1 : 0)) * prime;
                }
            }

            return (long)(hash & long.MaxValue);
        }

        private static bool IsFinite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
    }
}

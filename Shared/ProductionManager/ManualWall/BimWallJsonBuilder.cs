using BimWallData.Public;
using BimWallData.V000;
using ProductionManager.ManualWall;
using ProductionManager.ManualWall.Versions;
using Newtonsoft.Json;
using Newtonsoft.Json.Serialization;

namespace ProductionManager.ManualWall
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
        /// V000 为全功能版本，使用完整能力矩阵校验。
        /// </summary>
        public static List<string> Validate(ManualWallConfig config) =>
            ManualWallValidator.Validate(config, BimWallEditorCapabilities.V000);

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
                    .Select(x => new PointXyDto { X = x, Y = config.ReflectThroughThickness(config.BottomKeyY) })
                    .ToList()
            };
        }

        private static List<BimTopPlateDtoV000>? BuildTopPlate(ManualWallConfig config)
        {
            var topPlateWidth = ManualWallDefaults.GetTopPlateWidth(config.Thickness);

            var studsPoints = config.TopKeyXs
                .Select(x => new PointXyzDto { X = x, Y = config.ReflectThroughThickness(config.TopKeyY), Z = config.Height })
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
                .Select(p => new PointXyzDto { X = p.X, Y = config.ReflectThroughThickness(p.Y), Z = 0f })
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

        private static bool IsFinite(float value) => ManualWallValidator.IsFinite(value);
    }
}

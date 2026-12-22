using BimWallData.Public;

namespace ProductionManager.ManualWall.Versions
{
    /// <summary>
    /// 各版本 BimJson 反解为 <see cref="ManualWallConfig"/> 的共用特征解析。
    ///
    /// 版本差异（V000 steelFrameColumns vs V001/V002 columnAssemblies 等）由各
    /// 编辑器把 DTO 投影成元组后调用这些方法，保证钢筋阵列推断、尺寸推导等
    /// 有损还原逻辑只有一份实现，避免三个版本行为漂移。
    /// </summary>
    public static class ManualWallFeatureReaders
    {
        /// <summary>
        /// 推导墙长/墙高：优先 coreHeight，轮廓仅用于补齐缺失值。
        /// </summary>
        public static void ReadSize(
            ManualWallConfig config,
            float coreHeight,
            IEnumerable<PointXyDto>? contour)
        {
            config.Height = coreHeight > 0f ? coreHeight : 0f;

            var points = contour?.Where(p => p != null).ToList();
            if (points == null || points.Count == 0)
                return;

            var minX = points.Min(p => p!.X);
            var maxX = points.Max(p => p!.X);
            var minY = points.Min(p => p!.Y);
            var maxY = points.Max(p => p!.Y);

            config.MinX = minX;
            config.MinZ = minY;
            config.Length = maxX - minX;

            // 轮廓是转换器的加工权威，优先采用其高度，保证「读入 → 写回」尺寸幂等
            var contourHeight = maxY - minY;
            if (contourHeight > 0f)
                config.Height = contourHeight;
        }

        /// <summary>
        /// 反解钢柱（V001/V002 结构：origin + height）。钢柱中心线竖直，起止 X 相同。
        /// </summary>
        public static void ReadColumns(
            ManualWallConfig config,
            IEnumerable<(PointXyzDto? Origin, float Height)>? columns)
        {
            if (columns == null)
                return;

            foreach (var (origin, height) in columns)
            {
                if (origin == null)
                    continue;

                var columnHeight = height > 0f ? height : config.Height;

                config.Columns.Add(new ManualColumnConfig
                {
                    StartX = origin.X,
                    StartZ = origin.Z,
                    EndX = origin.X,
                    EndZ = origin.Z + columnHeight
                });
            }
        }

        /// <summary>
        /// 反解底部剪力钉（V000 bendingKeys / V001·V002 shearKeys：共用 Y + X 列表）。
        /// </summary>
        public static void ReadShearKeys(ManualWallConfig config, IEnumerable<PointXyzDto?>? points)
        {
            var list = points?.Where(p => p != null).Select(p => p!).ToList();
            if (list == null || list.Count == 0)
                return;

            config.BottomKeyY = config.ReflectThroughThickness(list[0].Y);
            config.BottomKeyXs = list.Select(p => p.X).ToList();
        }

        /// <summary>反解顶部剪力钉（topPlate[].studs.points：共用 Y + X 列表）</summary>
        public static void ReadStuds(ManualWallConfig config, IEnumerable<PointXyzDto?>? points)
        {
            var list = points?.Where(p => p != null).Select(p => p!).ToList();
            if (list == null || list.Count == 0)
                return;

            config.TopKeyY = config.ReflectThroughThickness(list[0].GetYOrDefault(WallConstants.StudEdgeDistance));
            config.TopKeyXs = list.Select(p => p.X).ToList();
        }

        /// <summary>反解定位孔（points xyz，Z 固定写 0）</summary>
        public static void ReadPositioningHoles(ManualWallConfig config, IEnumerable<PointXyzDto?>? points)
        {
            var list = points?.Where(p => p != null).Select(p => p!).ToList();
            if (list == null || list.Count == 0)
                return;

            config.PositioningHoles = list
                .Select(p => new ManualPositioningHoleConfig { X = p.X, Y = config.ReflectThroughThickness(p.Y) })
                .ToList();
        }

        /// <summary>反解 MEP 设备（加工面 + 位置）</summary>
        public static void ReadMepDevices(
            ManualWallConfig config,
            IEnumerable<(bool FrontFace, float X, float Y)>? devices)
        {
            if (devices == null)
                return;

            config.MepDevices = devices
                .Select(d => new ManualMepDeviceConfig { FrontFace = d.FrontFace, X = d.X, Y = d.Y })
                .ToList();
        }

        /// <summary>反解 MEP 电缆（每条电缆的节点序列）</summary>
        public static void ReadMepCables(
            ManualWallConfig config,
            IEnumerable<IReadOnlyList<(bool FrontFace, float X, float Y, string? Type)>>? cables)
        {
            if (cables == null)
                return;

            var result = new List<ManualMepCableConfig>();

            foreach (var points in cables)
            {
                if (points == null || points.Count == 0)
                    continue;

                result.Add(new ManualMepCableConfig
                {
                    Points = points
                        .Select(p => new ManualMepCablePointConfig
                        {
                            FrontFace = p.FrontFace,
                            X = p.X,
                            Y = p.Y,
                            Type = p.Type ?? string.Empty
                        })
                        .ToList()
                });
            }

            config.MepCables = result;
        }

        /// <summary>
        /// 反解钢筋：按「方向 + 加工面」分组并尝试还原等差阵列，无法还原时逐根回填。
        /// </summary>
        public static void ReadRebarGroups(
            ManualWallConfig config,
            IEnumerable<(PointXyzDto? Start, PointXyzDto? End)>? rods)
        {
            if (rods == null)
                return;

            var faceThreshold = config.Thickness / 2f;

            var parsed = new List<ParsedRod>();
            foreach (var (start, end) in rods)
            {
                if (start == null || end == null)
                    continue;

                var dx = MathF.Abs(end.X - start.X);
                var dz = MathF.Abs(end.Z - start.Z);

                RebarDirection direction;
                if (dz <= ManualWallDefaults.CoordinateTolerance && dx > ManualWallDefaults.CoordinateTolerance)
                    direction = RebarDirection.Horizontal;
                else if (dx <= ManualWallDefaults.CoordinateTolerance && dz > ManualWallDefaults.CoordinateTolerance)
                    direction = RebarDirection.Vertical;
                else
                    continue; // 斜向钢筋无法还原，忽略

                var avgY = (start.Y + end.Y) / 2f;

                parsed.Add(new ParsedRod
                {
                    Direction = direction,
                    Face = avgY >= faceThreshold ? RebarFace.Top : RebarFace.Bottom,
                    StartX = MathF.Min(start.X, end.X),
                    EndX = MathF.Max(start.X, end.X),
                    StartZ = MathF.Min(start.Z, end.Z),
                    EndZ = MathF.Max(start.Z, end.Z),
                    FixedX = start.X,
                    FixedZ = start.Z
                });
            }

            foreach (var group in parsed.GroupBy(r => (r.Direction, r.Face)))
            {
                config.RebarGroups.AddRange(InferGroups(group.ToList()));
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

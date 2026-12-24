using ProductionManager.ManualWall;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace ProductionManager.ManualWall.Versions
{
    /// <summary>
    /// 在原 BimJson（<see cref="JObject"/>）上做「定向补丁」的写入工具。
    ///
    /// 与 <see cref="BimWallJsonBuilder"/> 的全量重建不同，这里只替换表单可映射的
    /// 节点，其余字段（faceFinishes / xps / openingHoles / waffleSlabLinks /
    /// proppingConnectors / ferruleHoles 等）原样保留，避免编辑导入墙体后丢数据。
    /// </summary>
    public static class BimWallJsonPatchWriter
    {
        // ══════════════════════════════════════════════════════════
        //  基础工具
        // ══════════════════════════════════════════════════════════

        /// <summary>解析原始 JSON；格式非法时抛 <see cref="InvalidOperationException"/>。</summary>
        public static JObject Parse(string? json)
        {
            if (string.IsNullOrWhiteSpace(json))
                throw new InvalidOperationException("原始 BimJson 为空，无法写回");

            try
            {
                return JObject.Parse(json);
            }
            catch (JsonException ex)
            {
                throw new InvalidOperationException($"原始 BimJson 解析失败：{ex.Message}", ex);
            }
        }

        /// <summary>读取字符串属性（不存在时返回 null）</summary>
        public static string? ReadString(JToken? node, string name) =>
            node is JObject obj && obj[name] is JValue { Value: not null } value
                ? value.Value?.ToString()
                : null;

        /// <summary>读取数值属性（不存在或非法时返回 null）</summary>
        public static float? ReadFloat(JToken? node, string name)
        {
            if (node is not JObject obj || obj[name] is not JValue value)
                return null;

            return value.Type switch
            {
                JTokenType.Float => value.Value<float>(),
                JTokenType.Integer => value.Value<long>(),
                _ => null
            };
        }

        /// <summary>数组项取对象副本；索引不足时创建新对象（用于保留未映射字段）</summary>
        public static JObject CloneOrCreate(JArray? array, int index)
        {
            if (array != null && index < array.Count && array[index] is JObject existing)
                return (JObject)existing.DeepClone();

            return new JObject();
        }

        // ══════════════════════════════════════════════════════════
        //  通用字段
        // ══════════════════════════════════════════════════════════

        /// <summary>
        /// 写入三版本共有的顶层字段：id / coreThickness / coreHeight / wallType / isOutsideWall，
        /// 并在墙长或墙高变化时重建 aacWallElevation.contour（保留原最小 X/Y 基点）。
        /// </summary>
        public static void WriteCommon(JObject root, ManualWallConfig config)
        {
            root["id"] = config.WallId.Trim();
            root["coreThickness"] = config.Thickness;
            root["coreHeight"] = config.Height;
            root["wallType"] = config.WallType.ToJsonValue();
            root["isOutsideWall"] = config.IsOutsideWall;

            WriteContour(root, config);
        }

        /// <summary>
        /// 仅在墙长/墙高实际变化时重建矩形轮廓，避免把原始基点整体平移。
        /// </summary>
        private static void WriteContour(JObject root, ManualWallConfig config)
        {
            var elevation = root["aacWallElevation"] as JObject;
            if (elevation == null)
            {
                elevation = new JObject();
                root["aacWallElevation"] = elevation;
            }

            var contour = elevation["contour"] as JArray;
            if (contour == null || contour.Count == 0)
            {
                elevation["contour"] = BuildRectangle(0f, 0f, config.Length, config.Height);
                return;
            }

            var points = contour
                .OfType<JObject>()
                .Select(p => (X: ReadFloat(p, "x") ?? 0f, Y: ReadFloat(p, "y") ?? 0f))
                .ToList();

            if (points.Count == 0)
            {
                elevation["contour"] = BuildRectangle(0f, 0f, config.Length, config.Height);
                return;
            }

            var minX = points.Min(p => p.X);
            var maxX = points.Max(p => p.X);
            var minY = points.Min(p => p.Y);
            var maxY = points.Max(p => p.Y);

            var sizeUnchanged =
                MathF.Abs((maxX - minX) - config.Length) <= ManualWallDefaults.CoordinateTolerance
                && MathF.Abs((maxY - minY) - config.Height) <= ManualWallDefaults.CoordinateTolerance;

            if (sizeUnchanged)
                return;

            elevation["contour"] = BuildRectangle(minX, minY, config.Length, config.Height);
        }

        private static JArray BuildRectangle(float minX, float minY, float length, float height) => new(
            new JObject { ["x"] = minX, ["y"] = minY },
            new JObject { ["x"] = minX, ["y"] = minY + height },
            new JObject { ["x"] = minX + length, ["y"] = minY + height },
            new JObject { ["x"] = minX + length, ["y"] = minY });

        // ══════════════════════════════════════════════════════════
        //  V001 / V002 共有特征
        // ══════════════════════════════════════════════════════════

        /// <summary>写入钢柱：V001/V002 结构为 pn / height / origin(xyz)</summary>
        public static void WriteColumns(JObject root, ManualWallConfig config)
        {
            var oldArray = root["columnAssemblies"] as JArray;

            if (config.Columns.Count == 0)
            {
                root.Remove("columnAssemblies");
                return;
            }

            // Y 为墙厚方向：沿用原值，避免同一面墙体每次保存后钢柱深度漂移
            var defaultY = MathF.Max(0f, config.Thickness - ManualWallDefaults.ColumnYOffset);
            var oldY = ReadFloat(oldArray?.FirstOrDefault()?["origin"], "y");
            if (oldY.HasValue)
                defaultY = oldY.Value;

            var result = new JArray();

            for (int i = 0; i < config.Columns.Count; i++)
            {
                var column = config.Columns[i];
                var item = CloneOrCreate(oldArray, i);

                var height = MathF.Abs(column.EndZ - column.StartZ);
                if (height <= ManualWallDefaults.CoordinateTolerance)
                    height = config.Height;

                item["pn"] = ReadString(item, "pn") ?? ManualWallDefaults.ColumnPn;
                item["height"] = height;
                item["origin"] = new JObject
                {
                    ["x"] = column.StartX,
                    ["y"] = defaultY,
                    ["z"] = column.StartZ
                };

                result.Add(item);
            }

            root["columnAssemblies"] = result;
        }

        /// <summary>写入底部剪力钉：V001/V002 使用 shearKeys.points（xyz）</summary>
        public static void WriteShearKeys(JObject root, ManualWallConfig config)
        {
            if (config.BottomKeyXs.Count == 0)
            {
                root.Remove("shearKeys");
                return;
            }

            var node = root["shearKeys"] as JObject ?? new JObject();
            node["pn"] = ReadString(node, "pn") ?? ManualWallDefaults.BendingKeyPn;
            node["points"] = new JArray(
                config.BottomKeyXs.Select(x => (JToken)new JObject
                {
                    ["x"] = x,
                    ["y"] = config.ReflectThroughThickness(config.BottomKeyY),
                    ["z"] = 0f
                }));

            root["shearKeys"] = node;
        }

        /// <summary>写入顶部剪力钉：topPlate[0].studs.points（xyz）</summary>
        public static void WriteStuds(JObject root, ManualWallConfig config)
        {
            var plates = root["topPlate"] as JArray;
            var plate = plates != null && plates.Count > 0 ? plates[0] as JObject : null;

            if (config.TopKeyXs.Count == 0)
            {
                // 无顶部剪力钉时移除节点，避免转换器按旧数据生成腰孔
                if (plate != null)
                {
                    plate.Remove("studs");
                    root["topPlate"] = plates;
                }

                return;
            }

            if (plates == null)
            {
                plates = new JArray();
                root["topPlate"] = plates;
            }

            if (plate == null)
            {
                plate = new JObject { ["pn"] = ManualWallDefaults.TopPlatePn };
                plates.Insert(0, plate);
            }

            var studs = plate["studs"] as JObject ?? new JObject();
            studs["pn"] = ReadString(studs, "pn") ?? ManualWallDefaults.StudsPn;
            studs["holeDiameter"] = ReadFloat(studs, "holeDiameter") ?? ManualWallDefaults.StudHoleDiameter;
            studs["points"] = new JArray(
                config.TopKeyXs.Select(x => (JToken)new JObject
                {
                    ["x"] = x,
                    ["y"] = config.ReflectThroughThickness(config.TopKeyY),
                    ["z"] = config.Height
                }));

            plate["studs"] = studs;
            root["topPlate"] = plates;
        }

        /// <summary>写入钢筋：rebars.rods，沿用原 pn / 直径 / 槽深等非表单字段</summary>
        public static void WriteRebars(JObject root, ManualWallConfig config)
        {
            if (config.RebarGroups.Count == 0)
            {
                root.Remove("rebars");
                return;
            }

            var rebars = root["rebars"] as JObject ?? new JObject();
            rebars["pn"] = ReadString(rebars, "pn") ?? ManualWallDefaults.RebarPn;
            rebars["diameter"] = ReadFloat(rebars, "diameter") ?? ManualWallDefaults.RebarDiameter;
            rebars["horizontalDepth"] =
                ReadFloat(rebars, "horizontalDepth") ?? ManualWallDefaults.RebarHorizontalDepth;
            rebars["verticalDepth"] =
                ReadFloat(rebars, "verticalDepth") ?? ManualWallDefaults.RebarVerticalDepth;

            var rods = new JArray();

            foreach (var group in config.RebarGroups)
            {
                if (group == null)
                    continue;

                foreach (var (start, end) in ExpandRebarGroup(group, config.Thickness))
                {
                    rods.Add(new JObject
                    {
                        ["startPoint"] = new JObject
                        {
                            ["x"] = start.X,
                            ["y"] = start.Y,
                            ["z"] = start.Z
                        },
                        ["endPoint"] = new JObject
                        {
                            ["x"] = end.X,
                            ["y"] = end.Y,
                            ["z"] = end.Z
                        },
                        ["startThreading"] = false,
                        ["endThreading"] = false
                    });
                }
            }

            rebars["rods"] = rods;
            root["rebars"] = rebars;
        }

        /// <summary>写入定位孔：positioningHoles.points（xyz，Z 固定 0）</summary>
        public static void WritePositioningHoles(JObject root, ManualWallConfig config)
        {
            if (config.PositioningHoles.Count == 0)
            {
                root.Remove("positioningHoles");
                return;
            }

            var node = root["positioningHoles"] as JObject ?? new JObject();
            node["pn"] = ReadString(node, "pn") ?? ManualWallDefaults.PositioningHolePn;
            node["holeDiameter"] =
                ReadFloat(node, "holeDiameter") ?? ManualWallDefaults.PositioningHoleDiameter;
            node["points"] = new JArray(
                config.PositioningHoles.Select(p => (JToken)new JObject
                {
                    ["x"] = p.X,
                    ["y"] = config.ReflectThroughThickness(p.Y),
                    ["z"] = 0f
                }));

            root["positioningHoles"] = node;
        }

        // ══════════════════════════════════════════════════════════
        //  V001 专属：MEP
        // ══════════════════════════════════════════════════════════

        /// <summary>V001 MEP 设备：pn / frontFace / position(xy，y 为墙高方向)</summary>
        public static void WriteMepDevicesV001(JObject root, ManualWallConfig config)
        {
            var oldArray = root["mepDevices"] as JArray;

            if (config.MepDevices.Count == 0)
            {
                root.Remove("mepDevices");
                return;
            }

            var result = new JArray();

            for (int i = 0; i < config.MepDevices.Count; i++)
            {
                var device = config.MepDevices[i];
                var item = CloneOrCreate(oldArray, i);

                item["pn"] = ReadString(item, "pn") ?? ManualWallDefaults.MepDevicePn;
                item["frontFace"] = device.FrontFace;
                item["position"] = new JObject { ["x"] = device.X, ["y"] = device.Y };

                result.Add(item);
            }

            root["mepDevices"] = result;
        }

        /// <summary>V001 MEP 电缆：pn / points[frontFace, position(xy), type]</summary>
        public static void WriteMepCablesV001(JObject root, ManualWallConfig config)
        {
            var oldArray = root["mepCables"] as JArray;

            if (config.MepCables.Count == 0)
            {
                root.Remove("mepCables");
                return;
            }

            var result = new JArray();

            for (int i = 0; i < config.MepCables.Count; i++)
            {
                var cable = config.MepCables[i];
                if (cable?.Points == null || cable.Points.Count == 0)
                    continue;

                var item = CloneOrCreate(oldArray, i);
                item["pn"] = ReadString(item, "pn") ?? ManualWallDefaults.MepCablePn;
                item["points"] = new JArray(
                    cable.Points.Select(p => (JToken)new JObject
                    {
                        ["frontFace"] = p.FrontFace,
                        ["position"] = new JObject { ["x"] = p.X, ["y"] = p.Y },
                        ["type"] = string.IsNullOrWhiteSpace(p.Type) ? null : p.Type.Trim()
                    }));

                result.Add(item);
            }

            if (result.Count == 0)
                root.Remove("mepCables");
            else
                root["mepCables"] = result;
        }

        // ══════════════════════════════════════════════════════════
        //  V002 专属：MEP（设备 position 为 xyz，线槽写 mepCableCutouts）
        // ══════════════════════════════════════════════════════════

        /// <summary>
        /// V002 MEP 设备：position(xyz)。
        /// 说明：BimWallMapperV002 以 position.Z 作为立面高度，并以 Z 判断加工面；
        /// 这里写入 y=墙厚标记（供后续扩展）、z=墙高，保证槽位落点正确。
        /// </summary>
        public static void WriteMepDevicesV002(JObject root, ManualWallConfig config)
        {
            var oldArray = root["mepDevices"] as JArray;

            if (config.MepDevices.Count == 0)
            {
                root.Remove("mepDevices");
                return;
            }

            var result = new JArray();

            for (int i = 0; i < config.MepDevices.Count; i++)
            {
                var device = config.MepDevices[i];
                var item = CloneOrCreate(oldArray, i);

                item["pn"] = ReadString(item, "pn") ?? ManualWallDefaults.MepDevicePn;
                item.Remove("frontFace");
                item["position"] = new JObject
                {
                    ["x"] = device.X,
                    ["y"] = device.FrontFace ? config.Thickness : 0f,
                    ["z"] = device.Y
                };

                result.Add(item);
            }

            root["mepDevices"] = result;
        }

        /// <summary>
        /// V002 MEP 管线：写 mepCableCutouts（每条电缆一个 cutout，sn 为序号）。
        /// 槽宽/槽深沿用原 cutout 值，缺省取 WallConstants 默认值。
        /// </summary>
        public static void WriteMepCableCutoutsV002(JObject root, ManualWallConfig config)
        {
            var oldArray = root["mepCableCutouts"] as JArray;

            if (config.MepCables.Count == 0)
            {
                root.Remove("mepCableCutouts");
                return;
            }

            var result = new JArray();

            for (int i = 0; i < config.MepCables.Count; i++)
            {
                var cable = config.MepCables[i];
                if (cable?.Points == null || cable.Points.Count == 0)
                    continue;

                var item = CloneOrCreate(oldArray, i);
                item["sn"] = i;
                item["width"] = ReadFloat(item, "width") ?? WallConstants.MepCableSlotWidth;
                item["depth"] = ReadFloat(item, "depth") ?? WallConstants.MepCableSlotDepth;
                item["points"] = new JArray(
                    cable.Points.Select((p, index) => (JToken)new JObject
                    {
                        ["frontFace"] = p.FrontFace,
                        ["position"] = new JObject { ["x"] = p.X, ["y"] = p.Y },
                        ["sn"] = index,
                        ["type"] = string.IsNullOrWhiteSpace(p.Type) ? null : p.Type.Trim()
                    }));

                result.Add(item);
            }

            if (result.Count == 0)
                root.Remove("mepCableCutouts");
            else
                root["mepCableCutouts"] = result;
        }

        // ══════════════════════════════════════════════════════════
        //  V000 专属：steelFrameColumns / bendingKeys / topPlate
        // ══════════════════════════════════════════════════════════

        /// <summary>
        /// 写入 V000 钢柱：steelFrameColumns（startPoint/endPoint + 结构参数）。
        /// 已有钢柱沿用原 Y 深度、左右侧、型材参数，避免重算导致加工偏移。
        /// </summary>
        public static void WriteColumnsV000(JObject root, ManualWallConfig config)
        {
            var oldArray = root["steelFrameColumns"] as JArray;

            if (config.Columns.Count == 0)
            {
                root.Remove("steelFrameColumns");
                return;
            }

            var result = new JArray();

            for (int i = 0; i < config.Columns.Count; i++)
            {
                var column = config.Columns[i];
                var item = CloneOrCreate(oldArray, i);
                var oldStart = item["startPoint"] as JObject;

                var columnY = ReadFloat(oldStart, "y")
                              ?? MathF.Max(0f, config.Thickness - ManualWallDefaults.ColumnYOffset);

                var height = MathF.Abs(column.EndZ - column.StartZ);
                if (height <= ManualWallDefaults.CoordinateTolerance)
                    height = config.Height;

                item["pn"] = ReadString(item, "pn") ?? ManualWallDefaults.ColumnPn;
                item["startPoint"] = new JObject
                {
                    ["x"] = column.StartX,
                    ["y"] = columnY,
                    ["z"] = column.StartZ
                };
                item["endPoint"] = new JObject
                {
                    ["x"] = column.EndX,
                    ["y"] = columnY,
                    ["z"] = column.EndZ
                };
                item["height"] = height;

                if (item["profileSize"] == null)
                    item["profileSize"] = ManualWallDefaults.ColumnProfileSize;
                if (item["profileThickness"] == null)
                    item["profileThickness"] = ManualWallDefaults.ColumnProfileThickness;
                if (item["rotation"] == null)
                    item["rotation"] = 0f;
                item["leftRightSide"] = ResolveLeftRightSide(column.StartX - config.MinX, config.Length);
                if (item["frontBackSide"] == null)
                    item["frontBackSide"] = 1;
                if (item["baseBracket"] == null)
                    item["baseBracket"] = new JObject { ["pn"] = ManualWallDefaults.BaseBracketPn };
                if (item["topBracket"] == null)
                    item["topBracket"] = new JObject { ["pn"] = ManualWallDefaults.TopBracketPn };
                if (item["xpsPn"] == null)
                    item["xpsPn"] = string.Empty;

                result.Add(item);
            }

            root["steelFrameColumns"] = result;
        }

        /// <summary>写入 V000 底部折弯键：bendingKeys.points（xy）</summary>
        public static void WriteBendingKeysV000(JObject root, ManualWallConfig config)
        {
            if (config.BottomKeyXs.Count == 0)
            {
                root.Remove("bendingKeys");
                return;
            }

            var node = root["bendingKeys"] as JObject ?? new JObject();
            node["pn"] = ReadString(node, "pn") ?? ManualWallDefaults.BendingKeyPn;
            node["points"] = new JArray(
                config.BottomKeyXs.Select(x => (JToken)new JObject
                {
                    ["x"] = x,
                    ["y"] = config.ReflectThroughThickness(config.BottomKeyY)
                }));

            root["bendingKeys"] = node;
        }

        /// <summary>
        /// 写入 V000 顶板内的顶部剪力钉与斜撑切割点：
        /// topPlate[0].studs.points 与 topPlate[0].bracingCutouts[0].points。
        /// </summary>
        public static void WriteTopPlateV000(JObject root, ManualWallConfig config)
        {
            var plates = root["topPlate"] as JArray;
            var plate = plates != null && plates.Count > 0 ? plates[0] as JObject : null;

            if (config.TopKeyXs.Count == 0 && config.BracingXs.Count == 0)
            {
                if (plate != null)
                {
                    plate.Remove("studs");
                    plate.Remove("bracingCutouts");
                    root["topPlate"] = plates;
                }

                return;
            }

            var topPlateWidth = ManualWallDefaults.GetTopPlateWidth(config.Thickness);

            if (plates == null)
            {
                plates = new JArray();
                root["topPlate"] = plates;
            }

            if (plate == null)
            {
                plate = new JObject();
                plates.Insert(0, plate);
            }

            if (plate["pn"] == null)
                plate["pn"] = ManualWallDefaults.TopPlatePn;
            if (plate["width"] == null)
                plate["width"] = topPlateWidth;
            if (plate["profileThickness"] == null)
                plate["profileThickness"] = ManualWallDefaults.TopPlateProfileThickness;
            if (plate["startPoint"] == null)
            {
                plate["startPoint"] = new JObject
                {
                    ["x"] = 0f,
                    ["y"] = config.Thickness - topPlateWidth,
                    ["z"] = config.Height
                };
            }
            if (plate["endPoint"] == null)
            {
                plate["endPoint"] = new JObject
                {
                    ["x"] = config.Length,
                    ["y"] = config.Thickness - topPlateWidth,
                    ["z"] = config.Height
                };
            }
            if (plate["position"] == null)
            {
                plate["position"] = new JObject
                {
                    ["x"] = 0f,
                    ["y"] = config.Thickness,
                    ["z"] = config.Height
                };
            }

            if (config.TopKeyXs.Count > 0)
            {
                var studs = plate["studs"] as JObject ?? new JObject();
                studs["pn"] = ReadString(studs, "pn") ?? ManualWallDefaults.StudsPn;
                studs["holeDiameter"] = ReadFloat(studs, "holeDiameter") ?? ManualWallDefaults.StudHoleDiameter;
                studs["points"] = new JArray(
                    config.TopKeyXs.Select(x => (JToken)new JObject
                    {
                        ["x"] = x,
                        ["y"] = config.ReflectThroughThickness(config.TopKeyY),
                        ["z"] = config.Height
                    }));

                plate["studs"] = studs;
            }
            else
            {
                plate.Remove("studs");
            }

            if (config.BracingXs.Count > 0)
            {
                var cutouts = plate["bracingCutouts"] as JArray;
                var cutout = cutouts != null && cutouts.Count > 0 && cutouts[0] is JObject existing
                    ? (JObject)existing.DeepClone()
                    : new JObject();

                cutout["pn"] = ReadString(cutout, "pn") ?? ManualWallDefaults.BracingCutoutPn;
                cutout["points"] = new JArray(
                    config.BracingXs.Select(x => (JToken)new JObject
                    {
                        ["x"] = x,
                        ["y"] = MathF.Max(0f, config.Thickness - topPlateWidth),
                        ["z"] = config.Height
                    }));

                plate["bracingCutouts"] = new JArray(cutout);
            }
            else
            {
                plate.Remove("bracingCutouts");
            }

            root["topPlate"] = plates;
        }

        /// <summary>按 X 判断钢柱左右侧（1=左，2=中，3=右）</summary>
        private static int ResolveLeftRightSide(float x, float wallLength)
        {
            if (x < ManualWallDefaults.ColumnEdgeThreshold)
                return 1;

            if (x > wallLength - ManualWallDefaults.ColumnEdgeThreshold)
                return 3;

            return 2;
        }

        // ══════════════════════════════════════════════════════════
        //  钢筋阵列展开（与 BimWallJsonBuilder.ExpandRebarGroup 等价）
        // ══════════════════════════════════════════════════════════

        private static IEnumerable<(PointXyzDtoPoint Start, PointXyzDtoPoint End)> ExpandRebarGroup(
            ManualRebarGroupConfig group, float thickness)
        {
            var count = Math.Max(1, group.ArrayCount);
            var spacing = ManualWallValidator.IsFinite(group.ArraySpacing) ? group.ArraySpacing : 0f;
            if (count > 1 && MathF.Abs(spacing) <= ManualWallDefaults.CoordinateTolerance)
                count = 1;

            var y = ManualWallDefaults.GetRebarY(thickness, group.Face == RebarFace.Top);

            for (int i = 0; i < count; i++)
            {
                var offset = i * spacing;

                var offsetX = group.ArrayDirection == RebarArrayDirection.X ? offset : 0f;
                var offsetZ = group.ArrayDirection == RebarArrayDirection.Z ? offset : 0f;

                if (group.Direction == RebarDirection.Horizontal)
                {
                    yield return (
                        new PointXyzDtoPoint(group.X1 + offsetX, y, group.FixedZ + offsetZ),
                        new PointXyzDtoPoint(group.X2 + offsetX, y, group.FixedZ + offsetZ));
                }
                else
                {
                    yield return (
                        new PointXyzDtoPoint(group.FixedX + offsetX, y, group.Z1 + offsetZ),
                        new PointXyzDtoPoint(group.FixedX + offsetX, y, group.Z2 + offsetZ));
                }
            }
        }

        /// <summary>补丁写入用的轻量坐标结构（避免依赖 BimWallData DTO）</summary>
        private readonly record struct PointXyzDtoPoint(float X, float Y, float Z);
    }
}

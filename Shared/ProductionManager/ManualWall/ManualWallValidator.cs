using Station.Localization;
using ProductionManager.ManualWall;
using ProductionManager.ManualWall.Versions;

namespace ProductionManager.ManualWall
{
    /// <summary>
    /// 与 BimJson 版本无关的表单校验规则。
    ///
    /// 版本相关的差异（如 V001/V002 无钢柱起止点、无斜撑位置）通过
    /// <see cref="BimWallEditorCapabilities"/> 控制，避免把 V000 专属规则
    /// 套用到其他版本导致合法数据无法保存。
    ///
    /// 返回的文案统一取自 Strings.resx（键名前缀 Manual_Val_），以便多语言切换。
    /// </summary>
    public static class ManualWallValidator
    {
        /// <summary>读取并格式化本地化校验文案</summary>
        private static string L(string key, params object?[] args)
            => string.Format(LocalizationService.Instance[key], args);

        /// <summary>
        /// 校验配置是否可生成合法 BimWallJson，返回错误信息列表（为空表示通过）。
        /// </summary>
        /// <param name="config">表单配置</param>
        /// <param name="capabilities">版本能力；为空时按 V000 全量校验</param>
        public static List<string> Validate(
            ManualWallConfig? config,
            BimWallEditorCapabilities? capabilities = null, ManualWallConfig? imported = null)
        {
            capabilities ??= BimWallEditorCapabilities.V000;

            var errors = new List<string>();

            if (config == null)
            {
                errors.Add(L("Manual_Val_ConfigEmpty"));
                return errors;
            }

            if (string.IsNullOrWhiteSpace(config.WallId))
                errors.Add(L("Manual_Val_WallIdRequired"));

            if (config.Length <= 0f)
                errors.Add(L("Manual_Val_LengthPositive"));

            if (config.Height <= 0f)
                errors.Add(L("Manual_Val_HeightPositive"));

            if (config.Thickness < 100f)
                errors.Add(L("Manual_Val_ThicknessMin"));

            // ── 钢柱 ──────────────────────────────────────────────
            if (capabilities.EditColumns)
            {
                for (int i = 0; i < config.Columns.Count; i++)
                {
                    var col = config.Columns[i];
                    if (col == null || !IsFinite(col.StartX) || !IsFinite(col.StartZ)
                        || !IsFinite(col.EndX) || !IsFinite(col.EndZ))
                    {
                        errors.Add(L("Manual_Val_ColumnCoordInvalid", i + 1));
                        continue;
                    }

                    // 仅 V000 使用起止点结构，其余版本由 origin + height 表达
                    if (capabilities.EditColumnStartEndZ
                        && MathF.Abs(col.EndZ - col.StartZ) <= ManualWallDefaults.CoordinateTolerance)
                    {
                        errors.Add(L("Manual_Val_ColumnZeroHeight", i + 1));
                    }
                }
            }

            if (config.WallType == WallType.XBraceWall)
            {
                var validColumns = config.Columns
                    .Where(c => c != null && IsFinite(c.StartX))
                    .ToList();

                if (validColumns.Count < 2)
                    errors.Add(L("Manual_Val_XBraceNeedColumns"));

                var distinctXs = validColumns
                    .Select(c => c.StartX)
                    .Distinct()
                    .Count();
                if (validColumns.Count >= 2 && distinctXs < 2)
                    errors.Add(L("Manual_Val_XBraceSameX"));
            }

            // ── 底部 BendingKey / 剪力钉 ──────────────────────────
            if (capabilities.EditBottomKeys)
            {
                foreach (var x in config.BottomKeyXs)
                {
                    if (!IsFinite(x) || x < config.Bounds.MinX || x > config.Bounds.MaxX)
                        errors.Add(L("Manual_Val_BottomKeyXOutOfRange", x, config.Length));
                }

                if (config.BottomKeyXs.Count > 0 && (config.BottomKeyY < 0f || config.BottomKeyY > config.Thickness))
                    errors.Add(L("Manual_Val_BottomKeyYOutOfRange", config.Thickness));
            }

            // ── 顶部 BendingKey（剪力钉）─────────────────────────
            if (capabilities.EditTopKeys)
            {
                foreach (var x in config.TopKeyXs)
                {
                    if (!IsFinite(x) || x < config.Bounds.MinX || x > config.Bounds.MaxX)
                        errors.Add(L("Manual_Val_TopKeyXOutOfRange", x, config.Length));
                }

                if (config.TopKeyXs.Count > 0 && (config.TopKeyY < 0f || config.TopKeyY > config.Thickness))
                    errors.Add(L("Manual_Val_TopKeyYOutOfRange", config.Thickness));
            }

            // ── 斜撑 ──────────────────────────────────────────────
            if (capabilities.EditBracing)
            {
                foreach (var x in config.BracingXs)
                {
                    if (!IsFinite(x) || x < config.Bounds.MinX || x > config.Bounds.MaxX)
                        errors.Add(L("Manual_Val_BracingXOutOfRange", x, config.Length));
                }
            }

            // ── 定位孔 ────────────────────────────────────────────
            if (capabilities.EditPositioningHoles)
            {
                for (int i = 0; i < config.PositioningHoles.Count; i++)
                {
                    var hole = config.PositioningHoles[i];
                    if (hole == null || !IsFinite(hole.X) || !IsFinite(hole.Y))
                    {
                        errors.Add(L("Manual_Val_HoleCoordInvalid", i + 1));
                        continue;
                    }

                    if (hole.X < config.Bounds.MinX || hole.X > config.Bounds.MaxX)
                        errors.Add(L("Manual_Val_HoleXOutOfRange", i + 1, hole.X, config.Length));

                    if (hole.Y < 0f || hole.Y > config.Thickness)
                        errors.Add(L("Manual_Val_HoleYOutOfRange", i + 1, hole.Y, config.Thickness));
                }
            }

            // ── MEP 设备 ──────────────────────────────────────────
            if (capabilities.EditMepDevices)
            {
                for (int i = 0; i < config.MepDevices.Count; i++)
                {
                    var device = config.MepDevices[i];
                    if (device == null || !IsFinite(device.X) || !IsFinite(device.Y))
                    {
                        errors.Add(L("Manual_Val_MepDeviceCoordInvalid", i + 1));
                        continue;
                    }

                    if (device.X < config.Bounds.MinX || device.X > config.Bounds.MaxX)
                        errors.Add(L("Manual_Val_MepDeviceXOutOfRange", i + 1, device.X, config.Length));

                    if (device.Y < config.Bounds.MinZ || device.Y > config.Bounds.MaxZ)
                        errors.Add(L("Manual_Val_MepDeviceYOutOfRange", i + 1, device.Y, config.Height));
                }
            }

            // ── MEP 电缆 ──────────────────────────────────────────
            if (capabilities.EditMepCables)
            {
                for (int i = 0; i < config.MepCables.Count; i++)
                {
                    var cable = config.MepCables[i];
                    var label = L("Manual_Val_MepCableLabel", i + 1);

                    if (cable?.Points == null || cable.Points.Count < 2)
                    {
                        errors.Add(L("Manual_Val_MepCableNeedPoints", label));
                        continue;
                    }

                    var faces = new HashSet<bool>();

                    for (int j = 0; j < cable.Points.Count; j++)
                    {
                        var point = cable.Points[j];
                        if (point == null || !IsFinite(point.X) || !IsFinite(point.Y))
                        {
                            errors.Add(L("Manual_Val_MepCablePointCoordInvalid", label, j + 1));
                            continue;
                        }

                        faces.Add(point.FrontFace);

                        if (point.X < config.Bounds.MinX || point.X > config.Bounds.MaxX)
                            errors.Add(L("Manual_Val_MepCablePointXOutOfRange", label, j + 1, point.X, config.Length));

                        if (point.Y < config.Bounds.MinZ || point.Y > config.Bounds.MaxZ)
                            errors.Add(L("Manual_Val_MepCablePointYOutOfRange", label, j + 1, point.Y, config.Height));

                        var type = (point.Type ?? string.Empty).Trim().ToLowerInvariant();
                        if (type is ManualWallDefaults.MepPointTypeWaffleBox or ManualWallDefaults.MepPointTypeDevice)
                        {
                            if (j > 0 && j < cable.Points.Count - 1)
                                errors.Add(L("Manual_Val_MepCablePointEndOnly", label, j + 1, point.Type));
                        }
                    }

                    // 转换器只读取首节点的加工面，加工面不一致时提示用户统一
                    if (faces.Count > 1)
                        errors.Add(L("Manual_Val_MepCableFaceMismatch", label));
                }
            }

            // ── 钢筋 ──────────────────────────────────────────────
            if (capabilities.EditRebars)
            {
                for (int i = 0; i < config.RebarGroups.Count; i++)
                {
                    var group = config.RebarGroups[i];
                    var label = L("Manual_Val_RebarGroupLabel", i + 1);
                    if (group == null)
                    {
                        errors.Add(L("Manual_Val_RebarGroupEmpty", label));
                        continue;
                    }

                    if (group.ArrayCount < 1)
                        errors.Add(L("Manual_Val_RebarArrayCount", label));

                    if (group.Direction == RebarDirection.Horizontal)
                    {
                        if (!IsFinite(group.X1) || !IsFinite(group.X2) || !IsFinite(group.FixedZ))
                        {
                            errors.Add(L("Manual_Val_RebarCoordInvalid", label));
                            continue;
                        }

                        if (MathF.Abs(group.X2 - group.X1) <= ManualWallDefaults.CoordinateTolerance)
                            errors.Add(L("Manual_Val_RebarHorizontalSameX", label));
                    }
                    else
                    {
                        if (!IsFinite(group.Z1) || !IsFinite(group.Z2) || !IsFinite(group.FixedX))
                        {
                            errors.Add(L("Manual_Val_RebarCoordInvalid", label));
                            continue;
                        }

                        if (MathF.Abs(group.Z2 - group.Z1) <= ManualWallDefaults.CoordinateTolerance)
                            errors.Add(L("Manual_Val_RebarVerticalSameZ", label));
                    }
                }
            }

            // Imported frame columns can straddle the AAC outline. Allow an existing overhang
            // only while the same endpoint remains in place and its overhang does not grow.
            bool ColumnPointAllowed(float x, float z, float? oldX, float? oldZ)
            {
                if (config.Bounds.Contains(x, z)) return true;
                if (imported == null || x != oldX || z != oldZ) return false;
                var before = imported.Bounds;
                var after = config.Bounds;
                return Math.Max(after.MinX - x, 0) <= Math.Max(before.MinX - x, 0)
                    && Math.Max(x - after.MaxX, 0) <= Math.Max(x - before.MaxX, 0)
                    && Math.Max(after.MinZ - z, 0) <= Math.Max(before.MinZ - z, 0)
                    && Math.Max(z - after.MaxZ, 0) <= Math.Max(z - before.MaxZ, 0);
            }
            for (int index = 0; index < config.Columns.Count; index++)
            {
                var column = config.Columns[index];
                var existing = imported?.Columns.ElementAtOrDefault(index);
                if (column != null && (!ColumnPointAllowed(column.StartX, column.StartZ, existing?.StartX, existing?.StartZ)
                    || !ColumnPointAllowed(column.EndX, column.EndZ, existing?.EndX, existing?.EndZ)))
                    errors.Add(L("Coord_Bounds"));
            }
            foreach (var rod in config.RebarGroups)
            {
                if (rod == null) continue;
                var span = (rod.ArrayCount - 1) * rod.ArraySpacing;
                var dx = rod.ArrayDirection == RebarArrayDirection.X ? span : 0;
                var dz = rod.ArrayDirection == RebarArrayDirection.Z ? span : 0;
                bool Inside(float x, float z) => config.Bounds.Contains(x, z) && config.Bounds.Contains(x + dx, z + dz);
                if (rod.ArrayCount < 1 || !(rod.Direction == RebarDirection.Horizontal
                    ? Inside(rod.X1, rod.FixedZ) && Inside(rod.X2, rod.FixedZ)
                    : Inside(rod.FixedX, rod.Z1) && Inside(rod.FixedX, rod.Z2)))
                    errors.Add(L("Coord_Bounds"));
            }
            return errors;
        }

        /// <summary>判断 float 是否有限值（非 NaN / Infinity）</summary>
        public static bool IsFinite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
    }
}

using ProductionManager.ManualWall;
using BimWallData.V000;
using CncStation.Models.Dtos;
using CncStation.Models.Entities;
using CncStation.Models.Enums;

namespace CncStation.Services.DataCheck
{
    /// <summary>
    /// V000 版本数据校验器
    /// 校验 BimWallDtoV000 的所有特征类别以及 MomWall 的结构完整性
    /// （Mom 侧校验与评分逻辑由 <see cref="DataCheckValidatorBase"/> 统一提供）
    /// </summary>
    public class DataCheckValidatorV000 : DataCheckValidatorBase
    {
        public override string SupportedVersion => "0.0.0";

        // ==================== BimData 校验 ====================

        public override Task<List<FeatureCategoryResult>> ValidateBimDataAsync(string bimJsonData, string wallId)
        {
            var results = new List<FeatureCategoryResult>();

            var (deserialized, failure) = DeserializeBimOrFail<BimWallDtoV000>(bimJsonData);
            if (failure != null)
            {
                results.Add(failure);
                return Task.FromResult(results);
            }

            var dto = deserialized!;

            // ── 基础字段校验 ──
            results.Add(ValidateBaseFields(dto, wallId));

            // ── 墙体类型校验 ──
            results.Add(ValidateWallType(dto, wallId));

            // ── 墙体轮廓校验 ──
            results.Add(ValidateAacWallElevation(dto, wallId));

            // ── 芯层厚度校验 ──
            results.Add(ValidateCoreThickness(dto, wallId));

            // ── 钢框架柱校验 ──
            results.Add(ValidateSteelFrameColumns(dto, wallId));

            // ── 钢筋校验 ──
            results.Add(ValidateRebars(dto, wallId));

            // ── 顶板校验 ──
            results.Add(ValidateTopPlate(dto, wallId));

            // ── 折弯键校验 ──
            results.Add(ValidateBendingKeys(dto, wallId));

            // ── MEP电缆校验 ──
            results.Add(ValidateMepCables(dto, wallId));

            // ── MEP设备校验 ──
            results.Add(ValidateMepDevices(dto, wallId));

            // ── 开洞校验 ──
            results.Add(ValidateOpeningHoles(dto, wallId));

            // ── AAC切片校验 ──
            results.Add(ValidateAacSlices(dto, wallId));

            // ── 定位孔校验 ──
            results.Add(ValidatePositioningHoles(dto, wallId));

            return Task.FromResult(results);
        }

        // ==================== BimData 各特征校验方法 ====================

        private FeatureCategoryResult ValidateBaseFields(BimWallDtoV000 dto, string wallId)
        {
            var errors = new List<ValidationErrorEntity>();
            int checkCount = 3; // Id, Schema, Pn

            if (string.IsNullOrWhiteSpace(dto.Id))
                errors.Add(CreateBimError(wallId, "baseFields", "BIM_ID_EMPTY", "墙体Id不能为空", "Wall Id is required", ErrorSeverity.Critical));

            if (string.IsNullOrWhiteSpace(dto.Schema))
                errors.Add(CreateBimError(wallId, "baseFields", "BIM_SCHEMA_EMPTY", "Schema字段不能为空", "Schema field is required", ErrorSeverity.Error));

            if (string.IsNullOrWhiteSpace(dto.Pn))
                errors.Add(CreateBimError(wallId, "baseFields", "BIM_PN_EMPTY", "项目号Pn不能为空", "Project number Pn is required", ErrorSeverity.Warning));

            return BuildFeatureResult("baseFields", checkCount, errors);
        }

        private FeatureCategoryResult ValidateWallType(BimWallDtoV000 dto, string wallId)
        {
            var errors = new List<ValidationErrorEntity>();
            int checkCount = 1;

            if (string.IsNullOrWhiteSpace(dto.WallType))
            {
                errors.Add(CreateBimError(wallId, "wallType", "BIM_WALL_TYPE_EMPTY",
                    "墙体类型WallType不能为空", "Wall type is required", ErrorSeverity.Warning));
            }
            else if (!IsKnownWallType(dto.WallType))
            {
                errors.Add(CreateBimError(wallId, "wallType", "BIM_WALL_TYPE_UNKNOWN",
                    $"墙体类型无法识别（当前“{dto.WallType}”）",
                    $"Unknown wall type (current \"{dto.WallType}\")",
                    ErrorSeverity.Warning));
            }

            return BuildFeatureResult("wallType", checkCount, errors);
        }

        private FeatureCategoryResult ValidateAacWallElevation(BimWallDtoV000 dto, string wallId)
        {
            var errors = new List<ValidationErrorEntity>();
            int checkCount = 3;

            if (dto.AacWallElevation == null)
            {
                errors.Add(CreateBimError(wallId, "aacWallElevation", "BIM_ELEVATION_NULL",
                    "AacWallElevation 不能为空", "AacWallElevation is required", ErrorSeverity.Critical));
            }
            else
            {
                var contour = dto.AacWallElevation.Contour;
                if (contour == null || contour.Count < 3)
                {
                    errors.Add(CreateBimError(wallId, "aacWallElevation", "BIM_ELEVATION_CONTOUR_INVALID",
                        $"轮廓点数不足（需要≥3，当前{contour?.Count ?? 0}）",
                        $"Contour point count insufficient (need ≥3, current {contour?.Count ?? 0})",
                        ErrorSeverity.Critical));
                }
            }

            if (dto.CoreHeight <= 0)
                errors.Add(CreateBimError(wallId, "aacWallElevation", "BIM_CORE_HEIGHT_INVALID",
                    $"芯层高度无效（当前{dto.CoreHeight}），需大于0",
                    $"Core height invalid ({dto.CoreHeight}), must be greater than 0",
                    ErrorSeverity.Error));

            return BuildFeatureResult("aacWallElevation", checkCount, errors);
        }

        private FeatureCategoryResult ValidateCoreThickness(BimWallDtoV000 dto, string wallId)
        {
            var errors = new List<ValidationErrorEntity>();
            int checkCount = 1;

            if (dto.CoreThickness < 100)
                errors.Add(CreateBimError(wallId, "coreThickness", "BIM_THICKNESS_TOO_SMALL",
                    $"芯层厚度过小（当前{dto.CoreThickness}mm，需≥100mm）",
                    $"Core thickness too small (current {dto.CoreThickness}mm, need ≥100mm)",
                    ErrorSeverity.Error));

            return BuildFeatureResult("coreThickness", checkCount, errors);
        }

        private FeatureCategoryResult ValidateSteelFrameColumns(BimWallDtoV000 dto, string wallId)
        {
            var errors = new List<ValidationErrorEntity>();
            int checkCount = 1;
            var columns = new List<(int No, float? X)>();

            if (dto.SteelFrameColumns == null || dto.SteelFrameColumns.Count == 0)
            {
                errors.Add(CreateBimError(wallId, "steelFrameColumns", "BIM_STEEL_COLUMNS_EMPTY",
                    "钢框架柱列表为空，墙体缺少结构支撑定义",
                    "Steel frame columns list is empty, wall missing structural support definition",
                    ErrorSeverity.Warning));
            }
            else
            {
                checkCount = dto.SteelFrameColumns.Count;
                for (int i = 0; i < dto.SteelFrameColumns.Count; i++)
                {
                    var col = dto.SteelFrameColumns[i];
                    if (col == null) continue;

                    if (string.IsNullOrWhiteSpace(col.Pn))
                        errors.Add(CreateBimError(wallId, "steelFrameColumns", "BIM_STEEL_COL_PN_EMPTY",
                            $"第{i + 1}个钢柱Pn为空", $"Steel column #{i + 1} Pn is empty", ErrorSeverity.Error));

                    // 立柱中心线 X（V000 取 StartPoint.X）及原始序号
                    columns.Add((i + 1, col.StartPoint?.X));
                }

                // 立柱中心线 X 必须落在墙体轮廓范围内（minX < X < maxX）
                var xBounds = TryGetContourXBounds(dto.AacWallElevation?.Contour);
                AppendColumnXRangeErrors(errors, columns, xBounds, "steelFrameColumns", wallId);

                // 左右立柱中心线间距校验（≥400mm；X-BraceWall 需 1800~4300mm）
                AppendColumnSpacingErrors(errors, columns.Select(c => c.X).ToList(), dto.WallType, "steelFrameColumns", wallId);
            }

            return BuildFeatureResult("steelFrameColumns", checkCount, errors);
        }

        /// <summary>
        /// 钢筋校验：Rebars 为可选特征，允许为空。
        /// 为空属于合法数据，不产生任何异常，也不扣分。
        /// </summary>
        private FeatureCategoryResult ValidateRebars(BimWallDtoV000 dto, string wallId)
        {
            var errors = new List<ValidationErrorEntity>();
            int checkCount = 1;

            // 允许 dto.Rebars == null：钢筋非必填，无需校验

            return BuildFeatureResult("rebars", checkCount, errors);
        }

        private FeatureCategoryResult ValidateTopPlate(BimWallDtoV000 dto, string wallId)
        {
            var errors = new List<ValidationErrorEntity>();
            int checkCount = 1;

            if (dto.TopPlate == null || dto.TopPlate.Count == 0)
            {
                errors.Add(CreateBimError(wallId, "topPlate", "BIM_TOP_PLATE_EMPTY",
                    "顶板数据为空", "Top plate data is empty", ErrorSeverity.Warning));
            }
            else
            {
                checkCount = dto.TopPlate.Count;
            }

            return BuildFeatureResult("topPlate", checkCount, errors);
        }

        private FeatureCategoryResult ValidateBendingKeys(BimWallDtoV000 dto, string wallId)
        {
            var errors = new List<ValidationErrorEntity>();
            int checkCount = 1;

            if (dto.BendingKeys == null)
            {
                errors.Add(CreateBimError(wallId, "bendingKeys", "BIM_BENDING_KEYS_NULL",
                    "折弯键数据为空", "Bending keys data is null", ErrorSeverity.Info));
            }

            return BuildFeatureResult("bendingKeys", checkCount, errors);
        }

        private FeatureCategoryResult ValidateMepCables(BimWallDtoV000 dto, string wallId)
        {
            var errors = new List<ValidationErrorEntity>();
            int checkCount = 1;

            if (dto.MepCables != null)
            {
                checkCount = dto.MepCables.Count;
                for (int i = 0; i < dto.MepCables.Count; i++)
                {
                    var cable = dto.MepCables[i];
                    if (string.IsNullOrWhiteSpace(cable.Pn))
                        errors.Add(CreateBimError(wallId, "mepCables", "BIM_MEP_CABLE_PN_EMPTY",
                            $"第{i + 1}个MEP电缆Pn为空", $"MEP cable #{i + 1} Pn is empty", ErrorSeverity.Error));
                }
            }

            return BuildFeatureResult("mepCables", checkCount, errors);
        }

        private FeatureCategoryResult ValidateMepDevices(BimWallDtoV000 dto, string wallId)
        {
            var errors = new List<ValidationErrorEntity>();
            int checkCount = 1;

            if (dto.MepDevices != null)
            {
                checkCount = dto.MepDevices.Count;
                for (int i = 0; i < dto.MepDevices.Count; i++)
                {
                    var device = dto.MepDevices[i];
                    if (string.IsNullOrWhiteSpace(device.Pn))
                        errors.Add(CreateBimError(wallId, "mepDevices", "BIM_MEP_DEVICE_PN_EMPTY",
                            $"第{i + 1}个MEP设备Pn为空", $"MEP device #{i + 1} Pn is empty", ErrorSeverity.Error));
                }
            }

            return BuildFeatureResult("mepDevices", checkCount, errors);
        }

        private FeatureCategoryResult ValidateOpeningHoles(BimWallDtoV000 dto, string wallId)
        {
            var errors = new List<ValidationErrorEntity>();
            int checkCount = 1;

            if (dto.OpeningHoles != null)
            {
                checkCount = dto.OpeningHoles.Count;
                for (int i = 0; i < dto.OpeningHoles.Count; i++)
                {
                    var hole = dto.OpeningHoles[i];
                    if (string.IsNullOrWhiteSpace(hole.Uuid))
                        errors.Add(CreateBimError(wallId, "openingHoles", "BIM_OPENING_HOLE_UUID_EMPTY",
                            $"第{i + 1}个窗户Uuid为空", $"Opening hole #{i + 1} Uuid is empty", ErrorSeverity.Warning));
                }
            }

            return BuildFeatureResult("openingHoles", checkCount, errors);
        }

        private FeatureCategoryResult ValidateAacSlices(BimWallDtoV000 dto, string wallId)
        {
            var errors = new List<ValidationErrorEntity>();
            int checkCount = 1;

            if (dto.AacSlices == null || dto.AacSlices.Count == 0)
            {
                errors.Add(CreateBimError(wallId, "aacSlices", "BIM_AAC_SLICES_EMPTY",
                    "AAC砖数据为空", "AAC slices data is empty", ErrorSeverity.Warning));
            }
            else
            {
                checkCount = dto.AacSlices.Count;
            }

            return BuildFeatureResult("aacSlices", checkCount, errors);
        }

        private FeatureCategoryResult ValidatePositioningHoles(BimWallDtoV000 dto, string wallId)
        {
            var errors = new List<ValidationErrorEntity>();
            int checkCount = 1;

            if (dto.PositioningHoles == null)
            {
                errors.Add(CreateBimError(wallId, "positioningHoles", "BIM_POSITIONING_HOLES_NULL",
                    "定位孔数据为空", "Positioning holes data is null", ErrorSeverity.Info));
            }
            else
            {
                checkCount = 3; // Pn, Points, HoleDiameter

                if (string.IsNullOrWhiteSpace(dto.PositioningHoles.Pn))
                    errors.Add(CreateBimError(wallId, "positioningHoles", "BIM_POSITIONING_PN_EMPTY",
                        "定位孔Pn为空", "Positioning holes Pn is empty", ErrorSeverity.Warning));

                if (dto.PositioningHoles.Points == null || dto.PositioningHoles.Points.Count == 0)
                    errors.Add(CreateBimError(wallId, "positioningHoles", "BIM_POSITIONING_POINTS_EMPTY",
                        "定位孔点位为空", "Positioning holes points is empty", ErrorSeverity.Warning));

                if (dto.PositioningHoles.HoleDiameter <= 0)
                    errors.Add(CreateBimError(wallId, "positioningHoles", "BIM_POSITIONING_DIAMETER_INVALID",
                        $"定位孔直径无效（{dto.PositioningHoles.HoleDiameter}mm）",
                        $"Positioning hole diameter invalid ({dto.PositioningHoles.HoleDiameter}mm)",
                        ErrorSeverity.Warning));
            }

            return BuildFeatureResult("positioningHoles", checkCount, errors);
        }
    }
}

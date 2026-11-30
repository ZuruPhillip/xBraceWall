using BimWallData.Public;
using CncWallStation.Models.Dtos;
using CncWallStation.Models.Entities;
using CncWallStation.Models.Enums;
using CncWallStation.MomWallData;
using Newtonsoft.Json;

namespace CncWallStation.Services.DataCheck
{
    /// <summary>
    /// 版本化数据校验器基类
    /// 承载所有版本共用的能力：类别名称映射、Mom 侧校验、错误构造、评分、立柱间距规则。
    /// 各版本子类只需实现 <see cref="SupportedVersion"/> 与 <see cref="ValidateBimDataAsync"/>。
    /// </summary>
    public abstract class DataCheckValidatorBase : IDataCheckValidator
    {
        // ==================== 立柱间距阈值 ====================

        /// <summary>任意墙体左右立柱中心线最小间距（mm）</summary>
        protected const float MinColumnSpacingMm = 400f;

        /// <summary>X-Brace 墙体左右立柱中心线间距下限（mm）</summary>
        protected const float XBraceMinColumnSpacingMm = 1800f;

        /// <summary>X-Brace 墙体左右立柱中心线最大间距（mm）</summary>
        protected const float XBraceMaxColumnSpacingMm = 4300f;

        /// <summary>X-Brace 墙体在 BimJson 中的 wallType 取值</summary>
        protected const string XBraceWallTypeName = "CrossBraceWall";

        /// <summary>立柱中心线 X 坐标越界错误码</summary>
        protected const string ColumnXRangeErrorCode = "BIM_COLUMN_X_OUT_OF_RANGE";

        /// <summary>
        /// 校验器构造错误时的 GroupId 占位值：校验器无状态、不接触数据库，
        /// 真实值由 DataCheckService 在落库前通过 BindToCheckRecord 回填。
        /// 注意不能用 null —— ValidationErrorEntity 构造器会直接抛 ArgumentNullException。
        /// </summary>
        protected const string UnboundGroupId = "";

        // ==================== 特征类别中文名映射 ====================

        protected static readonly Dictionary<string, string> FeatureNameCnMap = new()
        {
            { "aacWallElevation", "墙体轮廓" },
            { "steelFrameColumns", "钢框架柱" },
            { "columnAssemblies", "钢柱组件" },
            { "rebars", "钢筋" },
            { "topPlate", "顶板" },
            { "bendingKeys", "折弯键" },
            { "shearKeys", "剪力键" },
            { "mepCables", "MEP电缆" },
            { "mepDevices", "MEP设备" },
            { "mepCableCutouts", "MEP线槽" },
            { "openingHoles", "窗户" },
            { "tensionTie", "拉紧钢筋" },
            { "xps", "XPS保温" },
            { "faceFinishes", "面板装饰" },
            { "proppingConnectors", "斜撑连接件" },
            { "waffleSlabLinks", "华夫板链接" },
            { "aacSlices", "AAC砖" },
            { "coreThickness", "砖块厚度" },
            { "wallType", "墙体类型" },
            { "positioningHoles", "定位孔" },
            { "baseFields", "基础字段" },
            { "WallGeometry", "墙体几何" },
            { "BasicProperties", "基础属性" },
            { "Features", "特征" },
            { "Transform", "变换" },
            { "MomJson", "MomJSON解析" }
        };

        // ==================== 特征类别英文名映射 ====================

        protected static readonly Dictionary<string, string> FeatureNameEnMap = new()
        {
            { "aacWallElevation", "Wall Elevation" },
            { "steelFrameColumns", "Steel Frame Columns" },
            { "columnAssemblies", "Column Assemblies" },
            { "rebars", "Rebars" },
            { "topPlate", "Top Plate" },
            { "bendingKeys", "Bending Keys" },
            { "shearKeys", "Shear Keys" },
            { "mepCables", "MEP Cables" },
            { "mepDevices", "MEP Devices" },
            { "mepCableCutouts", "MEP Cable Cutouts" },
            { "openingHoles", "Openings" },
            { "tensionTie", "Tension Tie" },
            { "xps", "XPS Insulation" },
            { "faceFinishes", "Face Finishes" },
            { "proppingConnectors", "Propping Connectors" },
            { "waffleSlabLinks", "Waffle Slab Links" },
            { "aacSlices", "AAC Blocks" },
            { "coreThickness", "Core Thickness" },
            { "wallType", "Wall Type" },
            { "positioningHoles", "Positioning Holes" },
            { "baseFields", "Base Fields" },
            { "WallGeometry", "Wall Geometry" },
            { "BasicProperties", "Basic Properties" },
            { "Features", "Features" },
            { "Transform", "Transform" },
            { "MomJson", "Mom JSON Parsing" }
        };

        // ==================== 接口实现 ====================

        public abstract string SupportedVersion { get; }

        public abstract Task<List<FeatureCategoryResult>> ValidateBimDataAsync(string bimJsonData, string wallId);

        /// <summary>
        /// MomData 校验（固定结构，所有版本共用）
        /// </summary>
        public Task<List<FeatureCategoryResult>> ValidateMomDataAsync(string momJsonData, string wallId)
        {
            var results = new List<FeatureCategoryResult>();

            MomWall? momWall = null;
            try
            {
                momWall = System.Text.Json.JsonSerializer.Deserialize<MomWall>(
                    momJsonData, SharedJsonOptions.Instance);

                if (momWall != null)
                {
                    foreach (var f in momWall.Features)
                        f.RestoreFaceFromInitialSide();
                }
            }
            catch (Exception ex)
            {
                results.Add(BuildMomJsonFailure(
                    errorCode: "MOM_DESERIALIZE_FAILED",
                    messageCn: $"MomJson 反序列化失败: {ex.Message}",
                    messageEn: $"MomJson deserialization failed: {ex.Message}"));
                return Task.FromResult(results);
            }

            if (momWall == null)
            {
                results.Add(BuildMomJsonFailure(
                    errorCode: "MOM_DESERIALIZE_NULL",
                    messageCn: "MomJson 反序列化结果为 null",
                    messageEn: "MomJson deserialization result is null"));
                return Task.FromResult(results);
            }

            // ── 墙体几何校验 ──
            results.Add(ValidateWallGeometry(momWall, wallId));

            // ── 基本属性校验 ──
            results.Add(ValidateBasicProperties(momWall, wallId));

            // ── 特征校验 ──
            results.Add(ValidateFeatures(momWall, wallId));

            // ── 空间变换校验（Transform 由 BimWallMapper 生成，这里仅检查基本合理性） ──
            results.Add(ValidateTransform(momWall, wallId));

            return Task.FromResult(results);
        }

        // ==================== Bim 反序列化统一处理 ====================

        /// <summary>
        /// 反序列化 BimJson：失败或结果为 null 时返回可直接使用的失败类别结果。
        /// </summary>
        protected static (T? Dto, FeatureCategoryResult? Failure) DeserializeBimOrFail<T>(string bimJsonData)
            where T : class
        {
            T? dto;
            try
            {
                dto = JsonConvert.DeserializeObject<T>(bimJsonData);
            }
            catch (Exception ex)
            {
                return (null, BuildBimJsonFailure(
                    errorCode: "BIM_DESERIALIZE_FAILED",
                    messageCn: $"BimJson 反序列化失败: {ex.Message}",
                    messageEn: $"BimJson deserialization failed: {ex.Message}"));
            }

            if (dto == null)
            {
                return (null, BuildBimJsonFailure(
                    errorCode: "BIM_DESERIALIZE_NULL",
                    messageCn: "BimJson 反序列化结果为 null",
                    messageEn: "BimJson deserialization result is null"));
            }

            return (dto, null);
        }

        private static FeatureCategoryResult BuildBimJsonFailure(
            string errorCode, string messageCn, string messageEn)
        {
            return new FeatureCategoryResult
            {
                CategoryName = "baseFields",
                CategoryNameCn = "基础字段",
                CategoryNameEn = "Base Fields",
                CheckItemCount = 1,
                CriticalCount = 1,
                Score = 0,
                Errors = new List<ValidationErrorEntity>
                {
                    new(
                        wallId: null,
                        groupId: UnboundGroupId,
                        pipelineStage: PipelineStage.ValidatingBim,
                        errorMessage: messageCn,
                        errorCode: errorCode,
                        severity: ErrorSeverity.Critical,
                        errorCategory: ErrorCategory.Bim,
                        featureCategory: "baseFields",
                        errorMessageEn: messageEn,
                        dataCheckGroupId: null)
                }
            };
        }

        private static FeatureCategoryResult BuildMomJsonFailure(
            string errorCode, string messageCn, string messageEn)
        {
            return new FeatureCategoryResult
            {
                CategoryName = "MomJson",
                CategoryNameCn = "MomJSON解析",
                CategoryNameEn = "Mom JSON Parsing",
                CheckItemCount = 1,
                CriticalCount = 1,
                Score = 0,
                Errors = new List<ValidationErrorEntity>
                {
                    new(
                        wallId: null,
                        groupId: UnboundGroupId,
                        pipelineStage: PipelineStage.ValidatingMom,
                        errorMessage: messageCn,
                        errorCode: errorCode,
                        severity: ErrorSeverity.Critical,
                        errorCategory: ErrorCategory.Mom,
                        featureCategory: "MomJson",
                        errorMessageEn: messageEn,
                        dataCheckGroupId: null)
                }
            };
        }

        // ==================== 立柱间距规则 ====================

        /// <summary>
        /// 追加左右立柱中心线间距校验：
        /// ① 任意墙体：最左/最右柱间距必须 ≥ 400mm；
        /// ② X-Brace 墙体：间距必须落在 1800~4300mm。
        /// 有效柱数不足 2 根时跳过（数量问题由各版本“列表为空”检查覆盖）。
        /// </summary>
        protected static void AppendColumnSpacingErrors(
            List<ValidationErrorEntity> errors,
            IReadOnlyList<float?> columnCenterXs,
            string? wallType,
            string featureCategory,
            string wallId)
        {
            if (columnCenterXs == null)
                return;

            int validCount = 0;
            float minX = float.MaxValue;
            float maxX = float.MinValue;

            foreach (var x in columnCenterXs)
            {
                if (!x.HasValue)
                    continue;

                validCount++;
                if (x.Value < minX) minX = x.Value;
                if (x.Value > maxX) maxX = x.Value;
            }

            if (validCount < 2)
                return;

            float spacing = maxX - minX;

            // ① 通用下界：柱中心线过近（几何重叠）
            if (spacing < MinColumnSpacingMm)
            {
                errors.Add(CreateBimError(wallId, featureCategory, "BIM_COLUMN_SPACING_TOO_SMALL",
                    $"左右立柱中心线间距过小（当前{spacing:F1}mm，需≥{MinColumnSpacingMm:F0}mm）",
                    $"Column centerline spacing too small (current {spacing:F1}mm, need ≥{MinColumnSpacingMm:F0}mm)",
                    ErrorSeverity.Error));

                // 已判定过小，不再重复判 X-Brace 范围，避免重复扣分
                return;
            }

            // ② X-Brace 墙体：间距必须落在 1800~4300mm
            if (IsXbraceWall(wallType) &&
                (spacing < XBraceMinColumnSpacingMm || spacing > XBraceMaxColumnSpacingMm))
            {
                errors.Add(CreateBimError(wallId, featureCategory, "BIM_COLUMN_SPACING_OUT_OF_XBRACE_RANGE",
                    $"X-Brace 墙体左右立柱中心线间距超出允许范围（当前{spacing:F1}mm，需在{XBraceMinColumnSpacingMm:F0}~{XBraceMaxColumnSpacingMm:F0}mm）",
                    $"X-Brace wall column centerline spacing out of range (current {spacing:F1}mm, allowed {XBraceMinColumnSpacingMm:F0}-{XBraceMaxColumnSpacingMm:F0}mm)",
                    ErrorSeverity.Error));
            }
        }

        // ==================== 立柱 X 坐标范围规则 ====================

        /// <summary>
        /// 解析墙体轮廓的 X 方向包围盒。
        /// 轮廓为 null、有效点数不足 3 个或 X 跨度非正时返回 null（调用方跳过校验，
        /// 轮廓本身的问题已由 BIM_ELEVATION_CONTOUR_INVALID 覆盖）。
        /// </summary>
        protected static (float MinX, float MaxX)? TryGetContourXBounds(IEnumerable<PointXyDto>? contour)
        {
            if (contour == null)
                return null;

            int validCount = 0;
            float minX = float.MaxValue;
            float maxX = float.MinValue;

            foreach (var point in contour)
            {
                if (point == null || !float.IsFinite(point.X))
                    continue;

                validCount++;
                if (point.X < minX) minX = point.X;
                if (point.X > maxX) maxX = point.X;
            }

            if (validCount < 3 || maxX <= minX)
                return null;

            return (minX, maxX);
        }

        /// <summary>
        /// 追加立柱中心线 X 坐标范围校验：要求 minX &lt; X &lt; maxX（开区间）。
        /// 每根越界立柱产生一条 Critical；柱序号使用原始列表下标 + 1，
        /// 坐标缺失或非有限的立柱直接跳过（由必填校验负责）。
        /// </summary>
        protected static void AppendColumnXRangeErrors(
            List<ValidationErrorEntity> errors,
            IReadOnlyList<(int No, float? X)> columns,
            (float MinX, float MaxX)? bounds,
            string featureCategory,
            string wallId)
        {
            if (errors == null || columns == null || bounds is not { } range)
                return;

            if (range.MaxX <= range.MinX)
                return;

            foreach (var (no, x) in columns)
            {
                if (!x.HasValue || !float.IsFinite(x.Value))
                    continue;

                // 开区间：等于任一边界同样视为越界
                if (x.Value <= range.MinX || x.Value >= range.MaxX)
                {
                    errors.Add(CreateBimError(wallId, featureCategory, ColumnXRangeErrorCode,
                        $"第{no}根立柱中心线X坐标({x.Value:F1}mm)超出墙体范围({range.MinX:F1}~{range.MaxX:F1}mm)",
                        $"Column #{no} centerline X ({x.Value:F1}mm) is out of wall range ({range.MinX:F1}-{range.MaxX:F1}mm)",
                        ErrorSeverity.Critical));
                }
            }
        }

        /// <summary>
        /// 是否 X-Brace 墙体（与 BimWallMapper 保持一致的显式比较，
        /// 不使用 WallTypeExtensions.FromJsonValue 的“未知即 X-Brace”回落逻辑）。
        /// </summary>
        protected static bool IsXbraceWall(string? wallType)
            => string.Equals(wallType?.Trim(), XBraceWallTypeName, StringComparison.OrdinalIgnoreCase);

        /// <summary>
        /// wallType 是否为可识别的取值（大小写不敏感，兼容带空格写法）
        /// </summary>
        protected static bool IsKnownWallType(string? wallType)
        {
            if (string.IsNullOrWhiteSpace(wallType))
                return false;

            var normalized = wallType.Trim();
            return normalized.Equals("CrossBraceWall", StringComparison.OrdinalIgnoreCase)
                || normalized.Equals("AACWall", StringComparison.OrdinalIgnoreCase)
                || normalized.Equals("AAC Wall", StringComparison.OrdinalIgnoreCase)
                || normalized.Equals("PonyWall", StringComparison.OrdinalIgnoreCase)
                || normalized.Equals("Pony Wall", StringComparison.OrdinalIgnoreCase);
        }

        // ==================== MomData 各特征校验方法 ====================

        private FeatureCategoryResult ValidateWallGeometry(MomWall momWall, string wallId)
        {
            var errors = new List<ValidationErrorEntity>();
            int checkCount = 3;

            if (momWall.Outline == null || momWall.Outline.Count < 3)
                errors.Add(CreateMomError(wallId, "WallGeometry", "MOM_OUTLINE_INVALID",
                    $"轮廓点数不足（需要≥3，当前{momWall.Outline?.Count ?? 0}）",
                    $"Outline point count insufficient (need ≥3, current {momWall.Outline?.Count ?? 0})",
                    ErrorSeverity.Critical));

            if (momWall.Thickness <= 0)
                errors.Add(CreateMomError(wallId, "WallGeometry", "MOM_THICKNESS_INVALID",
                    $"墙体厚度无效（当前{momWall.Thickness}mm）",
                    $"Wall thickness invalid ({momWall.Thickness}mm)",
                    ErrorSeverity.Error));

            if (momWall.Length <= 0 || momWall.Width <= 0)
                errors.Add(CreateMomError(wallId, "WallGeometry", "MOM_DIMENSION_INVALID",
                    $"墙体尺寸无效（长{momWall.Length}×宽{momWall.Width}mm）",
                    $"Wall dimension invalid (L{momWall.Length}×W{momWall.Width}mm)",
                    ErrorSeverity.Error));

            return BuildFeatureResult("WallGeometry", checkCount, errors);
        }

        private FeatureCategoryResult ValidateBasicProperties(MomWall momWall, string wallId)
        {
            var errors = new List<ValidationErrorEntity>();
            int checkCount = 2;

            if (string.IsNullOrWhiteSpace(momWall.Id))
                errors.Add(CreateMomError(wallId, "BasicProperties", "MOM_ID_EMPTY",
                    "MomWall.Id为空", "MomWall.Id is empty", ErrorSeverity.Critical));

            if (string.IsNullOrWhiteSpace(momWall.Material))
                errors.Add(CreateMomError(wallId, "BasicProperties", "MOM_MATERIAL_EMPTY",
                    "MomWall.Material为空", "MomWall.Material is empty", ErrorSeverity.Warning));

            return BuildFeatureResult("BasicProperties", checkCount, errors);
        }

        private FeatureCategoryResult ValidateFeatures(MomWall momWall, string wallId)
        {
            var errors = new List<ValidationErrorEntity>();
            int checkCount = 1 + (momWall.Features?.Count ?? 0);

            if (momWall.Features != null)
            {
                foreach (var feature in momWall.Features)
                {
                    if (string.IsNullOrWhiteSpace(feature.Id))
                        errors.Add(CreateMomError(wallId, "Features", "MOM_FEATURE_ID_EMPTY",
                            "加工特征Id为空", "Feature Id is empty", ErrorSeverity.Error));

                    if (feature.Depth <= 0)
                        errors.Add(CreateMomError(wallId, "Features", "MOM_FEATURE_DEPTH_INVALID",
                            $"加工特征[{feature.Id}]深度无效（{feature.Depth}mm）",
                            $"Feature [{feature.Id}] depth invalid ({feature.Depth}mm)",
                            ErrorSeverity.Warning));
                }
            }

            return BuildFeatureResult("Features", Math.Max(checkCount, 1), errors);
        }

        private FeatureCategoryResult ValidateTransform(MomWall momWall, string wallId)
        {
            var errors = new List<ValidationErrorEntity>();
            int checkCount = 1;

            var trans = momWall.Transform?.Translation;
            // Transform 基础合理性校验：位置分量应在合理范围内（墙面尺寸通常 2-15m）
            if (Math.Abs(trans?.X ?? 0) > 50000 ||
                Math.Abs(trans?.Y ?? 0) > 50000 ||
                Math.Abs(trans?.Z ?? 0) > 50000)
            {
                errors.Add(CreateMomError(wallId, "Transform", "MOM_TRANSFORM_SUSPICIOUS",
                    "空间变换位置分量值异常（超出50000mm），请确认数据正确性",
                    "Transform position component suspicious ( > 50000mm ), please verify",
                    ErrorSeverity.Warning));
            }

            return BuildFeatureResult("Transform", checkCount, errors);
        }

        // ==================== 辅助方法 ====================

        protected static ValidationErrorEntity CreateBimError(
            string wallId, string featureCategory, string errorCode,
            string messageCn, string messageEn, ErrorSeverity severity)
        {
            return new ValidationErrorEntity(
                wallId: null,
                groupId: UnboundGroupId,
                pipelineStage: PipelineStage.ValidatingBim,
                errorMessage: messageCn,
                errorCode: errorCode,
                severity: severity,
                errorCategory: ErrorCategory.Bim,
                featureCategory: featureCategory,
                errorMessageEn: messageEn,
                dataCheckGroupId: null);
        }

        protected static ValidationErrorEntity CreateMomError(
            string wallId, string featureCategory, string errorCode,
            string messageCn, string messageEn, ErrorSeverity severity)
        {
            return new ValidationErrorEntity(
                wallId: null,
                groupId: UnboundGroupId,
                pipelineStage: PipelineStage.ValidatingMom,
                errorMessage: messageCn,
                errorCode: errorCode,
                severity: severity,
                errorCategory: ErrorCategory.Mom,
                featureCategory: featureCategory,
                errorMessageEn: messageEn,
                dataCheckGroupId: null);
        }

        protected static FeatureCategoryResult BuildFeatureResult(
            string categoryName, int checkCount, List<ValidationErrorEntity> errors)
        {
            return new FeatureCategoryResult
            {
                CategoryName = categoryName,
                CategoryNameCn = FeatureNameCnMap.TryGetValue(categoryName, out var cn) ? cn : categoryName,
                CategoryNameEn = FeatureNameEnMap.TryGetValue(categoryName, out var en) ? en : categoryName,
                CheckItemCount = checkCount,
                CriticalCount = errors.Count(e => e.Severity == ErrorSeverity.Critical),
                ErrorCount = errors.Count(e => e.Severity == ErrorSeverity.Error),
                WarningCount = errors.Count(e => e.Severity == ErrorSeverity.Warning),
                InfoCount = errors.Count(e => e.Severity == ErrorSeverity.Info),
                Score = CalculateScore(errors),
                Errors = errors
            };
        }

        /// <summary>
        /// 依据类别标识获取显示名称（供 UI 分组头等仅有字符串标识的场景使用）
        /// </summary>
        public static string GetCategoryDisplayName(string? categoryName, bool english)
        {
            if (string.IsNullOrEmpty(categoryName))
                return string.Empty;

            var map = english ? FeatureNameEnMap : FeatureNameCnMap;
            return map.TryGetValue(categoryName, out var name) ? name : categoryName;
        }

        /// <summary>
        /// 加权评分：Score = max(0, 100 - Σ(severity×weight))
        /// 权重：Critical 40 / Error 15 / Warning 5 / Info 0（提示类不扣分）
        /// </summary>
        public static double CalculateScore(List<ValidationErrorEntity> errors)
        {
            if (errors.Count == 0) return 100;

            double penalty = errors.Sum(e => e.Severity switch
            {
                ErrorSeverity.Critical => 40,
                ErrorSeverity.Error => 15,
                ErrorSeverity.Warning => 5,
                ErrorSeverity.Info => 1,
                _ => 0
            });

            return Math.Max(0, 100 - penalty);
        }
    }
}

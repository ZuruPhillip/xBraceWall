using CncWallStation.Security;
using System.Diagnostics;
using ClosedXML.Excel;
using CncWallStation.Localization;
using CncWallStation.Models;
using CncWallStation.Models.Dtos;
using Microsoft.Extensions.Logging;

namespace CncWallStation.Services.Application
{
    /// <summary>
    /// 报表 Excel 导出服务（ClosedXML）
    /// - 工作表 1：项目汇总（项目 × 九状态 + 完成数 + 完成率）
    /// - 工作表 2：状态分布汇总
    /// 注意：该类型不以 AppService 结尾，需在 App.xaml.cs 手工注册
    /// </summary>
    public class ReportExportService
    {
        private readonly WorkstationAuthorization _authorization;
        private readonly ILogger<ReportExportService> _logger;

        public ReportExportService(WorkstationAuthorization authorization, ILogger<ReportExportService> logger)
        {
            _logger = logger;
            _authorization = authorization;
        }

        /// <summary>
        /// 导出报表到指定路径
        /// </summary>
        public async Task ExportAsync(ReportOverviewDto overview, string filePath, CancellationToken cancellationToken = default)
        {
            await _authorization.RequireAsync(Permission.ExportReports);
            await Task.Run(() => Export(overview, filePath), cancellationToken);
        }

        private void Export(ReportOverviewDto overview, string filePath)
        {
            var stopwatch = Stopwatch.StartNew();

            using var workbook = new XLWorkbook();

            BuildProjectSheet(workbook, overview);
            BuildStatusSheet(workbook, overview);

            workbook.SaveAs(filePath);

            stopwatch.Stop();
            _logger.LogInformation("报表已导出: 文件={File}, 项目数={Count}, 耗时={Elapsed}ms",
                filePath, overview.ProjectCount, stopwatch.ElapsedMilliseconds);
        }

        /// <summary>工作表 1：项目汇总</summary>
        private static void BuildProjectSheet(XLWorkbook workbook, ReportOverviewDto overview)
        {
            var sheet = workbook.Worksheets.Add(SafeSheetName(L("Report_ExcelSheet_Projects")));

            var headers = new List<string> { L("Report_Grid_Project"), L("Report_Grid_Total") };
            headers.AddRange(ReportStatusCatalog.AllStatuses.Select(s => StatusName(s)));
            headers.Add(L("Report_Grid_Completed"));
            headers.Add(L("Report_Grid_Rate"));

            for (int i = 0; i < headers.Count; i++)
            {
                sheet.Cell(1, i + 1).Value = headers[i];
            }

            int row = 2;
            foreach (var project in overview.Projects)
            {
                var col = 1;
                sheet.Cell(row, col++).Value = string.IsNullOrWhiteSpace(project.ProjectName)
                    ? L("Report_UnnamedProject")
                    : project.ProjectName;
                sheet.Cell(row, col++).Value = project.TotalCount;

                foreach (var status in ReportStatusCatalog.AllStatuses)
                {
                    sheet.Cell(row, col++).Value = project.GetStatusCount(status);
                }

                sheet.Cell(row, col++).Value = project.CompletedCount;

                var rateCell = sheet.Cell(row, col);
                rateCell.Value = project.CompletionRate;
                rateCell.Style.NumberFormat.Format = "0.0\"%\"";

                row++;
            }

            // 合计行
            if (overview.ProjectCount > 0)
            {
                var col = 1;
                sheet.Cell(row, col++).Value = L("Report_Excel_TotalRow");
                sheet.Cell(row, col++).Value = overview.TotalWallCount;

                foreach (var status in ReportStatusCatalog.AllStatuses)
                {
                    sheet.Cell(row, col++).Value = overview.GetStatusTotal(status);
                }

                sheet.Cell(row, col++).Value = overview.CompletedWallCount;

                var rateCell = sheet.Cell(row, col);
                rateCell.Value = overview.OverallCompletionRate;
                rateCell.Style.NumberFormat.Format = "0.0\"%\"";

                sheet.Range(row, 1, row, headers.Count).Style.Font.Bold = true;
                sheet.Range(row, 1, row, headers.Count).Style.Fill.BackgroundColor = XLColor.FromHtml("#F0F7FF");
            }

            StyleHeader(sheet, headers.Count);

            var lastRow = Math.Max(row, 2);
            sheet.Range(1, 1, lastRow, headers.Count).SetAutoFilter();
            sheet.SheetView.FreezeRows(1);
            sheet.Columns().AdjustToContents();
            sheet.Column(1).Width = Math.Min(Math.Max(sheet.Column(1).Width, 18), 46);
        }

        /// <summary>工作表 2：状态分布汇总</summary>
        private static void BuildStatusSheet(XLWorkbook workbook, ReportOverviewDto overview)
        {
            var sheet = workbook.Worksheets.Add(SafeSheetName(L("Report_ExcelSheet_Status")));

            var headers = new[] { L("Report_Excel_Status"), L("Report_Excel_Count"), L("Report_Excel_Ratio") };
            for (int i = 0; i < headers.Length; i++)
            {
                sheet.Cell(1, i + 1).Value = headers[i];
            }

            var total = overview.TotalWallCount;
            int row = 2;

            foreach (var status in ReportStatusCatalog.AllStatuses)
            {
                var count = overview.GetStatusTotal(status);
                sheet.Cell(row, 1).Value = StatusName(status);
                sheet.Cell(row, 2).Value = count;

                var ratioCell = sheet.Cell(row, 3);
                ratioCell.Value = total <= 0 ? 0d : Math.Round(count * 100d / total, 1, MidpointRounding.AwayFromZero);
                ratioCell.Style.NumberFormat.Format = "0.0\"%\"";

                row++;
            }

            sheet.Cell(row, 1).Value = L("Report_Excel_TotalRow");
            sheet.Cell(row, 2).Value = total;
            var totalRatioCell = sheet.Cell(row, 3);
            totalRatioCell.Value = total <= 0 ? "0.0%" : "100.0%";
            totalRatioCell.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Right;

            sheet.Range(row, 1, row, headers.Length).Style.Font.Bold = true;
            sheet.Range(row, 1, row, headers.Length).Style.Fill.BackgroundColor = XLColor.FromHtml("#F0F7FF");

            StyleHeader(sheet, headers.Length);
            sheet.SheetView.FreezeRows(1);
            sheet.Columns().AdjustToContents();
            sheet.Column(1).Width = Math.Max(sheet.Column(1).Width, 16);
        }

        /// <summary>表头统一样式</summary>
        private static void StyleHeader(IXLWorksheet sheet, int columnCount)
        {
            var header = sheet.Range(1, 1, 1, columnCount);
            header.Style.Font.Bold = true;
            header.Style.Fill.BackgroundColor = XLColor.FromHtml("#FAFAFA");
            header.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
            header.Style.Alignment.Vertical = XLAlignmentVerticalValues.Center;
            header.Style.Border.BottomBorder = XLBorderStyleValues.Thin;
            header.Style.Border.BottomBorderColor = XLColor.FromHtml("#E0E0E0");
        }

        /// <summary>状态名称（随当前语言）</summary>
        private static string StatusName(int status)
        {
            var processStatus = (ProcessStatus)status;
            return LocalizationService.Instance.CurrentLanguage.StartsWith("en")
                ? processStatus.ToDisplayTextEn()
                : processStatus.ToDisplayText();
        }

        private static string L(string key) => LocalizationService.Instance[key];

        /// <summary>工作表名非法字符清理（Excel 限制 31 字符且禁止 : \ / ? * [ ]）</summary>
        private static string SafeSheetName(string name)
        {
            foreach (var invalid in new[] { ':', '\\', '/', '?', '*', '[', ']' })
            {
                name = name.Replace(invalid, '_');
            }

            return name.Length > 31 ? name[..31] : name;
        }
    }
}

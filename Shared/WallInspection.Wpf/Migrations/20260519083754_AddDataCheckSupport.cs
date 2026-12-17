using System;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CncStation.Migrations
{
    /// <inheritdoc />
    public partial class AddDataCheckSupport : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // ==================== ValidationError ALTER ====================

            // WallId 改为可空
            migrationBuilder.AlterColumn<long>(
                name: "WallId",
                table: "validation_error",
                type: "bigint",
                nullable: true,
                oldClrType: typeof(long),
                oldType: "bigint");

            // 新增列
            migrationBuilder.AddColumn<string>(
                name: "DataCheckGroupId",
                table: "validation_error",
                type: "varchar(64)",
                maxLength: 64,
                nullable: true)
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<int>(
                name: "Severity",
                table: "validation_error",
                type: "int",
                nullable: false,
                defaultValue: 2);

            migrationBuilder.AddColumn<int>(
                name: "ErrorCategory",
                table: "validation_error",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<string>(
                name: "FeatureCategory",
                table: "validation_error",
                type: "varchar(128)",
                maxLength: 128,
                nullable: true)
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<string>(
                name: "ErrorMessageEn",
                table: "validation_error",
                type: "text",
                nullable: true)
                .Annotation("MySql:CharSet", "utf8mb4");

            // 新增索引
            migrationBuilder.CreateIndex(
                name: "IX_ValidationError_DataCheckGroupId",
                table: "validation_error",
                column: "DataCheckGroupId");

            // ==================== 创建 DataCheckRecord 表 ====================

            migrationBuilder.CreateTable(
                name: "data_check_record",
                columns: table => new
                {
                    Id = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: false)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    WallId = table.Column<long>(type: "bigint", nullable: false),
                    Version = table.Column<string>(type: "varchar(32)", maxLength: 32, nullable: false)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    BimScore = table.Column<double>(type: "double", nullable: false),
                    MomScore = table.Column<double>(type: "double", nullable: false),
                    ErrorCount = table.Column<int>(type: "int", nullable: false),
                    CriticalCount = table.Column<int>(type: "int", nullable: false),
                    Operator = table.Column<string>(type: "varchar(128)", maxLength: 128, nullable: false)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    CheckTime = table.Column<DateTime>(type: "timestamp", nullable: false,
                        defaultValueSql: "CURRENT_TIMESTAMP"),
                    DurationMs = table.Column<long>(type: "bigint", nullable: false),
                    Result = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DataCheckRecord", x => x.Id);
                    table.ForeignKey(
                        name: "FK_DataCheckRecord_Wall_WallId",
                        column: x => x.WallId,
                        principalTable: "wall",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                })
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateIndex(
                name: "IX_DataCheckRecord_CheckTime",
                table: "data_check_record",
                column: "CheckTime");

            migrationBuilder.CreateIndex(
                name: "IX_DataCheckRecord_WallId",
                table: "data_check_record",
                column: "WallId");

            // DataCheckRecord → ValidationError 级联外键
            migrationBuilder.AddForeignKey(
                name: "FK_ValidationError_DataCheckRecord_DataCheckGroupId",
                table: "validation_error",
                column: "DataCheckGroupId",
                principalTable: "data_check_record",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_ValidationError_DataCheckRecord_DataCheckGroupId",
                table: "validation_error");

            migrationBuilder.DropTable(name: "data_check_record");

            migrationBuilder.DropIndex(
                name: "IX_ValidationError_DataCheckGroupId",
                table: "validation_error");

            migrationBuilder.DropColumn(name: "ErrorMessageEn", table: "validation_error");
            migrationBuilder.DropColumn(name: "FeatureCategory", table: "validation_error");
            migrationBuilder.DropColumn(name: "ErrorCategory", table: "validation_error");
            migrationBuilder.DropColumn(name: "Severity", table: "validation_error");
            migrationBuilder.DropColumn(name: "DataCheckGroupId", table: "validation_error");

            migrationBuilder.AlterColumn<long>(
                name: "WallId",
                table: "validation_error",
                type: "bigint",
                nullable: false,
                defaultValue: 0L,
                oldClrType: typeof(long),
                oldType: "bigint",
                oldNullable: true);
        }
    }
}

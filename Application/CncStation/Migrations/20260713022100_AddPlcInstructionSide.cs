using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CncStation.Migrations
{
    /// <inheritdoc />
    public partial class AddPlcInstructionSide : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // 仅添加 Side 列到 PlcInstruction 表
            // 注意：如果 PlcInstruction 表不存在（全新数据库），其他迁移会创建它
            // 此迁移仅处理 Side 列的增量变更
            migrationBuilder.AddColumn<int>(
                name: "Side",
                table: "plc_instruction",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.CreateIndex(
                name: "IX_PlcInstruction_WallId_Side",
                table: "plc_instruction",
                columns: new[] { "WallId", "Side" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_PlcInstruction_WallId_Side",
                table: "plc_instruction");

            migrationBuilder.DropColumn(
                name: "Side",
                table: "plc_instruction");
        }
    }
}

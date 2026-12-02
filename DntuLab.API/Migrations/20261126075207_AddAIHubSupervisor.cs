using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace DntuLab.API.Migrations
{
    /// <inheritdoc />
    public partial class AddAIHubSupervisor : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_NguoiDung_VaiTro",
                table: "NguoiDung");

            migrationBuilder.AlterColumn<string>(
                name: "VaiTroNhan",
                table: "ThongBao",
                type: "varchar(30)",
                maxLength: 30,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "varchar(5)",
                oldMaxLength: 5);

            migrationBuilder.AlterColumn<string>(
                name: "VaiTro",
                table: "NguoiDung",
                type: "varchar(30)",
                maxLength: 30,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "varchar(5)",
                oldMaxLength: 5);

            migrationBuilder.CreateTable(
                name: "NhatKyTrucAIHub",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    NguoiDungId = table.Column<int>(type: "integer", nullable: false),
                    ThoiGianCheckIn = table.Column<DateTime>(type: "timestamp(0) without time zone", nullable: false),
                    ThoiGianCheckOut = table.Column<DateTime>(type: "timestamp(0) without time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_NhatKyTrucAIHub", x => x.Id);
                    table.CheckConstraint("CK_NhatKyTrucAIHub_Gio", "\"ThoiGianCheckOut\" IS NULL OR \"ThoiGianCheckOut\" >= \"ThoiGianCheckIn\"");
                    table.ForeignKey(
                        name: "FK_NhatKyTrucAIHub_NguoiDung_NguoiDungId",
                        column: x => x.NguoiDungId,
                        principalTable: "NguoiDung",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.AddCheckConstraint(
                name: "CK_NguoiDung_VaiTro",
                table: "NguoiDung",
                sql: "\"VaiTro\" IN ('GV', 'KTV', 'QL', 'AIHUB_SUPERVISOR')");

            migrationBuilder.CreateIndex(
                name: "IX_NhatKyTrucAIHub_NguoiDungId",
                table: "NhatKyTrucAIHub",
                column: "NguoiDungId");

            migrationBuilder.CreateIndex(
                name: "UX_NhatKyTrucAIHub_DangMo",
                table: "NhatKyTrucAIHub",
                column: "NguoiDungId",
                unique: true,
                filter: "\"ThoiGianCheckOut\" IS NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "NhatKyTrucAIHub");

            migrationBuilder.DropCheckConstraint(
                name: "CK_NguoiDung_VaiTro",
                table: "NguoiDung");

            migrationBuilder.AlterColumn<string>(
                name: "VaiTroNhan",
                table: "ThongBao",
                type: "varchar(5)",
                maxLength: 5,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "varchar(30)",
                oldMaxLength: 30);

            migrationBuilder.AlterColumn<string>(
                name: "VaiTro",
                table: "NguoiDung",
                type: "varchar(5)",
                maxLength: 5,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "varchar(30)",
                oldMaxLength: 30);

            migrationBuilder.AddCheckConstraint(
                name: "CK_NguoiDung_VaiTro",
                table: "NguoiDung",
                sql: "\"VaiTro\" IN ('GV', 'KTV', 'QL')");
        }
    }
}

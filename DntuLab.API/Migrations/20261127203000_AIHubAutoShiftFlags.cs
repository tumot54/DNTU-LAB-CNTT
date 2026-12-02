using DntuLab.Api.Data;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable
namespace DntuLab.Api.Migrations;

[DbContext(typeof(LabDbContext))]
[Migration("20261127203000_AIHubAutoShiftFlags")]
public partial class AIHubAutoShiftFlags : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<bool>(name: "CheckInTuDong", table: "NhatKyTrucAIHub", type: "boolean", nullable: false, defaultValue: false);
        migrationBuilder.AddColumn<bool>(name: "CheckOutTuDong", table: "NhatKyTrucAIHub", type: "boolean", nullable: false, defaultValue: false);
    }
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(name: "CheckInTuDong", table: "NhatKyTrucAIHub");
        migrationBuilder.DropColumn(name: "CheckOutTuDong", table: "NhatKyTrucAIHub");
    }
}

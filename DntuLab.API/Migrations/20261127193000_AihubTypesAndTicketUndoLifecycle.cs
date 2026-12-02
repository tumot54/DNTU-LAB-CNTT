using DntuLab.Api.Data;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace DntuLab.Api.Migrations;

[DbContext(typeof(LabDbContext))]
[Migration("20261127193000_AihubTypesAndTicketUndoLifecycle")]
public partial class AihubTypesAndTicketUndoLifecycle : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropCheckConstraint(name: "CK_ThietBi_Loai", table: "ThietBi");
        migrationBuilder.AddCheckConstraint(name: "CK_ThietBi_Loai", table: "ThietBi", sql: "\"Loai\" IN ('PC', 'TV', 'WIFI', 'TUSAC', 'KIT', 'AIHUB')");
        migrationBuilder.AddColumn<bool>(name: "DaSuDungQuyenHoanTac", table: "TicketSuCo", type: "boolean", nullable: false, defaultValue: false);
        migrationBuilder.Sql("UPDATE \"TicketSuCo\" AS t SET \"DaSuDungQuyenHoanTac\" = d.\"DaSuDungQuyenHoanTac\" FROM \"ThietBi\" AS d WHERE d.\"Id\" = t.\"ThietBiId\"");
        migrationBuilder.DropColumn(name: "DaSuDungQuyenHoanTac", table: "ThietBi");
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(name: "DaSuDungQuyenHoanTac", table: "TicketSuCo");
        migrationBuilder.AddColumn<bool>(name: "DaSuDungQuyenHoanTac", table: "ThietBi", type: "boolean", nullable: false, defaultValue: false);
        migrationBuilder.DropCheckConstraint(name: "CK_ThietBi_Loai", table: "ThietBi");
        migrationBuilder.AddCheckConstraint(name: "CK_ThietBi_Loai", table: "ThietBi", sql: "\"Loai\" IN ('PC', 'TV', 'WIFI', 'TUSAC', 'KIT')");
    }
}

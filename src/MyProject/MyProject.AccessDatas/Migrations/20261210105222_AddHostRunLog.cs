using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MyProject.AccessDatas.Migrations;

/// <inheritdoc />
public partial class _20261210105222_AddHostRunLog : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "HostRunLog",
            columns: table => new
            {
                Id = table.Column<int>(type: "INTEGER", nullable: false)
                    .Annotation("Sqlite:Autoincrement", true),
                MachineName = table.Column<string>(type: "TEXT", maxLength: 100, nullable: false),
                ProcessId = table.Column<int>(type: "INTEGER", nullable: false),
                StartedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                StoppedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_HostRunLog", x => x.Id);
            });

        migrationBuilder.CreateIndex(
            name: "IX_HostRunLog_StartedAtUtc",
            table: "HostRunLog",
            column: "StartedAtUtc");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "HostRunLog");
    }
}

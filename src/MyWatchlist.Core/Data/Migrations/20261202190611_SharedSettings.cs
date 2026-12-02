using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MyWatchlist.Data.Migrations;

/// <inheritdoc />
public partial class _20261202190611_SharedSettings : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "SharedSettings",
            columns: table => new
            {
                Key = table.Column<string>(type: "TEXT", maxLength: 100, nullable: false),
                Value = table.Column<string>(type: "TEXT", maxLength: 2000, nullable: false),
                UpdatedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                Seq = table.Column<long>(type: "INTEGER", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_SharedSettings", x => x.Key);
            });

        migrationBuilder.CreateIndex(
            name: "IX_SharedSettings_Seq",
            table: "SharedSettings",
            column: "Seq");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "SharedSettings");
    }
}

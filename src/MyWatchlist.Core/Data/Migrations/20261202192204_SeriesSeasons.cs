using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MyWatchlist.Data.Migrations;

/// <inheritdoc />
public partial class _20261202192204_SeriesSeasons : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<int>(
            name: "LatestSeason",
            table: "Titles",
            type: "INTEGER",
            nullable: true);

        migrationBuilder.AddColumn<DateTime>(
            name: "LatestSeasonStartUtc",
            table: "Titles",
            type: "TEXT",
            nullable: true);

        migrationBuilder.AddColumn<DateTime>(
            name: "SeasonsCheckedAtUtc",
            table: "Titles",
            type: "TEXT",
            nullable: true);

        migrationBuilder.AddColumn<int>(
            name: "SeenSeasons",
            table: "Titles",
            type: "INTEGER",
            nullable: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "LatestSeason",
            table: "Titles");

        migrationBuilder.DropColumn(
            name: "LatestSeasonStartUtc",
            table: "Titles");

        migrationBuilder.DropColumn(
            name: "SeasonsCheckedAtUtc",
            table: "Titles");

        migrationBuilder.DropColumn(
            name: "SeenSeasons",
            table: "Titles");
    }
}

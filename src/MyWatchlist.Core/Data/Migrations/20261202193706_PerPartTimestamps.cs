using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MyWatchlist.Data.Migrations;

/// <inheritdoc />
public partial class _20261202193706_PerPartTimestamps : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<DateTime>(
            name: "RatingUpdatedAtUtc",
            table: "Titles",
            type: "TEXT",
            nullable: true);

        migrationBuilder.AddColumn<DateTime>(
            name: "SeenUpdatedAtUtc",
            table: "Titles",
            type: "TEXT",
            nullable: true);

        migrationBuilder.AddColumn<DateTime>(
            name: "WatchlistUpdatedAtUtc",
            table: "Titles",
            type: "TEXT",
            nullable: true);

        // Until now one timestamp covered all parts: start every part from it.
        migrationBuilder.Sql("""
            UPDATE Titles
            SET WatchlistUpdatedAtUtc = PersonalUpdatedAtUtc,
                SeenUpdatedAtUtc = PersonalUpdatedAtUtc,
                RatingUpdatedAtUtc = PersonalUpdatedAtUtc
            WHERE PersonalUpdatedAtUtc IS NOT NULL;
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "RatingUpdatedAtUtc",
            table: "Titles");

        migrationBuilder.DropColumn(
            name: "SeenUpdatedAtUtc",
            table: "Titles");

        migrationBuilder.DropColumn(
            name: "WatchlistUpdatedAtUtc",
            table: "Titles");
    }
}

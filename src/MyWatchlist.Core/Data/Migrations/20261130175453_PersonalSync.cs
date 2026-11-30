using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MyWatchlist.Data.Migrations
{
    /// <inheritdoc />
    public partial class PersonalSync : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<long>(
                name: "PersonalSeq",
                table: "Titles",
                type: "INTEGER",
                nullable: false,
                defaultValue: 0L);

            migrationBuilder.AddColumn<DateTime>(
                name: "PersonalUpdatedAtUtc",
                table: "Titles",
                type: "TEXT",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_Titles_PersonalSeq",
                table: "Titles",
                column: "PersonalSeq");

            migrationBuilder.CreateIndex(
                name: "IX_Titles_UpdatedAtUtc",
                table: "Titles",
                column: "UpdatedAtUtc");

            // Existing watchlist / seen / rating entries become syncable data.
            migrationBuilder.Sql("""
                UPDATE Titles
                SET PersonalUpdatedAtUtc = COALESCE(SeenAtUtc, UpdatedAtUtc),
                    PersonalSeq = 1
                WHERE OnWatchlist = 1 OR SeenAtUtc IS NOT NULL OR MyRating IS NOT NULL;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Titles_PersonalSeq",
                table: "Titles");

            migrationBuilder.DropIndex(
                name: "IX_Titles_UpdatedAtUtc",
                table: "Titles");

            migrationBuilder.DropColumn(
                name: "PersonalSeq",
                table: "Titles");

            migrationBuilder.DropColumn(
                name: "PersonalUpdatedAtUtc",
                table: "Titles");
        }
    }
}

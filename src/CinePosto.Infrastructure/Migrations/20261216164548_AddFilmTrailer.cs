using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CinePosto.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddFilmTrailer : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "TrailerCheckedAtUtc",
                table: "films",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "TrailerKey",
                table: "films",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "TrailerLanguage",
                table: "films",
                type: "TEXT",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "TrailerCheckedAtUtc",
                table: "films");

            migrationBuilder.DropColumn(
                name: "TrailerKey",
                table: "films");

            migrationBuilder.DropColumn(
                name: "TrailerLanguage",
                table: "films");
        }
    }
}

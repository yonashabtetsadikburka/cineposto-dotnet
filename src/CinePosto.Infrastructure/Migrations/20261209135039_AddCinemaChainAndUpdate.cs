using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CinePosto.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddCinemaChainAndUpdate : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Chain",
                table: "cinemas",
                type: "TEXT",
                maxLength: 50,
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "ShowingsUpdatedAtUtc",
                table: "cinemas",
                type: "TEXT",
                nullable: true);

            // The cinemas already stored get their chain now, with the values of CinemaCatalog, rather than at their
            // next scrape. A new cinema gets it from the catalog when it is first stored.
            migrationBuilder.Sql("UPDATE cinemas SET Chain = 'uci' WHERE Slug = 'uci-perugia';");
            migrationBuilder.Sql("UPDATE cinemas SET Chain = 'the-space' WHERE Slug IN ('the-space-corciano', 'the-space-terni');");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "Chain",
                table: "cinemas");

            migrationBuilder.DropColumn(
                name: "ShowingsUpdatedAtUtc",
                table: "cinemas");
        }
    }
}

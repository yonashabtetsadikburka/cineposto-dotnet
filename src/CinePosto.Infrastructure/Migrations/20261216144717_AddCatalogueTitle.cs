using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CinePosto.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddCatalogueTitle : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "CatalogueTitle",
                table: "films",
                type: "TEXT",
                nullable: true);

            // The lookups made before had no title: they are forgotten, so that the next run of the scraper makes them
            // again. A backdrop that came from a cinema has no date and stays.
            migrationBuilder.Sql("UPDATE films SET Backdrop = NULL, BackdropFetchedAtUtc = NULL, CataloguePoster = NULL WHERE BackdropFetchedAtUtc IS NOT NULL;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "CatalogueTitle",
                table: "films");
        }
    }
}

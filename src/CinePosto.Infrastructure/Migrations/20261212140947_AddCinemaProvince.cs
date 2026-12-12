using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CinePosto.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddCinemaProvince : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Province",
                table: "cinemas",
                type: "TEXT",
                maxLength: 100,
                nullable: true);

            // The cinemas already stored get their province now, with the values of CinemaCatalog, rather than at their
            // next scrape.
            migrationBuilder.Sql("UPDATE cinemas SET Province = 'Perugia' WHERE Slug IN ('clarici-foligno', 'uci-perugia', 'the-space-corciano');");
            migrationBuilder.Sql("UPDATE cinemas SET Province = 'Terni' WHERE Slug = 'the-space-terni';");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "Province",
                table: "cinemas");
        }
    }
}

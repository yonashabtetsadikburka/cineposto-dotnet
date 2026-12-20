using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CinePosto.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddTmdbIdAndFilmAliases : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "TmdbId",
                table: "films",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "film_aliases",
                columns: table => new
                {
                    TitleKey = table.Column<string>(type: "TEXT", maxLength: 300, nullable: false),
                    FilmId = table.Column<int>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_film_aliases", x => x.TitleKey);
                    table.ForeignKey(
                        name: "FK_film_aliases_films_FilmId",
                        column: x => x.FilmId,
                        principalTable: "films",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_films_TmdbId",
                table: "films",
                column: "TmdbId");

            migrationBuilder.CreateIndex(
                name: "IX_film_aliases_FilmId",
                table: "film_aliases",
                column: "FilmId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "film_aliases");

            migrationBuilder.DropIndex(
                name: "IX_films_TmdbId",
                table: "films");

            migrationBuilder.DropColumn(
                name: "TmdbId",
                table: "films");
        }
    }
}

using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Supermercado.Api.Datos.Migraciones
{
    /// <inheritdoc />
    public partial class CodigosBalanza : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "CodigoBalanza",
                table: "productos",
                type: "character varying(6)",
                maxLength: 6,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "BalanzaDecimalesPeso",
                table: "datos_negocio",
                type: "integer",
                nullable: false,
                defaultValue: 3);

            migrationBuilder.AddColumn<int>(
                name: "BalanzaDigitosCodigo",
                table: "datos_negocio",
                type: "integer",
                nullable: false,
                defaultValue: 5);

            migrationBuilder.AddColumn<int>(
                name: "BalanzaDigitosPeso",
                table: "datos_negocio",
                type: "integer",
                nullable: false,
                defaultValue: 5);

            migrationBuilder.AddColumn<string>(
                name: "BalanzaPrefijo",
                table: "datos_negocio",
                type: "character varying(3)",
                maxLength: 3,
                nullable: false,
                defaultValue: "2");

            migrationBuilder.CreateIndex(
                name: "IX_productos_CodigoBalanza",
                table: "productos",
                column: "CodigoBalanza",
                unique: true,
                filter: "\"CodigoBalanza\" IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_productos_CodigoBalanza",
                table: "productos");

            migrationBuilder.DropColumn(
                name: "CodigoBalanza",
                table: "productos");

            migrationBuilder.DropColumn(
                name: "BalanzaDecimalesPeso",
                table: "datos_negocio");

            migrationBuilder.DropColumn(
                name: "BalanzaDigitosCodigo",
                table: "datos_negocio");

            migrationBuilder.DropColumn(
                name: "BalanzaDigitosPeso",
                table: "datos_negocio");

            migrationBuilder.DropColumn(
                name: "BalanzaPrefijo",
                table: "datos_negocio");
        }
    }
}

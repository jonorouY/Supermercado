using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Supermercado.Api.Datos.Migraciones
{
    /// <inheritdoc />
    public partial class NegocioCobraIva : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "CobraIva",
                table: "datos_negocio",
                type: "boolean",
                nullable: false,
                defaultValue: true); // los negocios que ya existen siguen cobrando IVA, como antes
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "CobraIva",
                table: "datos_negocio");
        }
    }
}

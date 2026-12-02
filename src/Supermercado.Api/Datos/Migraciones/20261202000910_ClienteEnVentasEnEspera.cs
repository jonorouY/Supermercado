using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Supermercado.Api.Datos.Migraciones
{
    /// <inheritdoc />
    public partial class ClienteEnVentasEnEspera : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "ClienteId",
                table: "ventas_en_espera",
                type: "integer",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_ventas_en_espera_ClienteId",
                table: "ventas_en_espera",
                column: "ClienteId");

            migrationBuilder.AddForeignKey(
                name: "FK_ventas_en_espera_clientes_ClienteId",
                table: "ventas_en_espera",
                column: "ClienteId",
                principalTable: "clientes",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_ventas_en_espera_clientes_ClienteId",
                table: "ventas_en_espera");

            migrationBuilder.DropIndex(
                name: "IX_ventas_en_espera_ClienteId",
                table: "ventas_en_espera");

            migrationBuilder.DropColumn(
                name: "ClienteId",
                table: "ventas_en_espera");
        }
    }
}

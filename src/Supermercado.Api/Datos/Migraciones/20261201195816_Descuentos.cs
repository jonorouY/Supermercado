using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Supermercado.Api.Datos.Migraciones
{
    /// <inheritdoc />
    public partial class Descuentos : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<decimal>(
                name: "Descuento",
                table: "ventas_detalle",
                type: "numeric(14,2)",
                precision: 14,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<decimal>(
                name: "PorcentajeDescuento",
                table: "ventas_detalle",
                type: "numeric(5,2)",
                precision: 5,
                scale: 2,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "DescuentoAutorizadoPorId",
                table: "ventas",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "DescuentoMaximoCajero",
                table: "datos_negocio",
                type: "numeric(5,2)",
                precision: 5,
                scale: 2,
                nullable: false,
                defaultValue: 10m); // el negocio que ya existía arranca con tope de 10 %

            migrationBuilder.CreateIndex(
                name: "IX_ventas_DescuentoAutorizadoPorId",
                table: "ventas",
                column: "DescuentoAutorizadoPorId");

            migrationBuilder.AddForeignKey(
                name: "FK_ventas_usuarios_DescuentoAutorizadoPorId",
                table: "ventas",
                column: "DescuentoAutorizadoPorId",
                principalTable: "usuarios",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_ventas_usuarios_DescuentoAutorizadoPorId",
                table: "ventas");

            migrationBuilder.DropIndex(
                name: "IX_ventas_DescuentoAutorizadoPorId",
                table: "ventas");

            migrationBuilder.DropColumn(
                name: "Descuento",
                table: "ventas_detalle");

            migrationBuilder.DropColumn(
                name: "PorcentajeDescuento",
                table: "ventas_detalle");

            migrationBuilder.DropColumn(
                name: "DescuentoAutorizadoPorId",
                table: "ventas");

            migrationBuilder.DropColumn(
                name: "DescuentoMaximoCajero",
                table: "datos_negocio");
        }
    }
}

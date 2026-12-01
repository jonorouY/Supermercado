using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Supermercado.Api.Datos.Migraciones
{
    /// <inheritdoc />
    public partial class AnularVentas : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "AnuladaEl",
                table: "ventas",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "AnuladaPorId",
                table: "ventas",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "MotivoAnulacion",
                table: "ventas",
                type: "character varying(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "CantidadAnuladas",
                table: "turnos_caja",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<decimal>(
                name: "TotalAnulado",
                table: "turnos_caja",
                type: "numeric(14,2)",
                precision: 14,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.CreateIndex(
                name: "IX_ventas_AnuladaPorId",
                table: "ventas",
                column: "AnuladaPorId");

            migrationBuilder.AddForeignKey(
                name: "FK_ventas_usuarios_AnuladaPorId",
                table: "ventas",
                column: "AnuladaPorId",
                principalTable: "usuarios",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_ventas_usuarios_AnuladaPorId",
                table: "ventas");

            migrationBuilder.DropIndex(
                name: "IX_ventas_AnuladaPorId",
                table: "ventas");

            migrationBuilder.DropColumn(
                name: "AnuladaEl",
                table: "ventas");

            migrationBuilder.DropColumn(
                name: "AnuladaPorId",
                table: "ventas");

            migrationBuilder.DropColumn(
                name: "MotivoAnulacion",
                table: "ventas");

            migrationBuilder.DropColumn(
                name: "CantidadAnuladas",
                table: "turnos_caja");

            migrationBuilder.DropColumn(
                name: "TotalAnulado",
                table: "turnos_caja");
        }
    }
}

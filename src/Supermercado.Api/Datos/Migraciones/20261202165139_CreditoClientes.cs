using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Supermercado.Api.Datos.Migraciones
{
    /// <inheritdoc />
    public partial class CreditoClientes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "CreditoAutorizadoPorId",
                table: "ventas",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "AbonosEfectivo",
                table: "turnos_caja",
                type: "numeric(14,2)",
                precision: 14,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<decimal>(
                name: "TotalAbonos",
                table: "turnos_caja",
                type: "numeric(14,2)",
                precision: 14,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<decimal>(
                name: "CupoCredito",
                table: "clientes",
                type: "numeric(14,2)",
                precision: 14,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.CreateTable(
                name: "abonos_credito",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    ClienteId = table.Column<int>(type: "integer", nullable: false),
                    Valor = table.Column<decimal>(type: "numeric(14,2)", precision: 14, scale: 2, nullable: false),
                    MetodoPago = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    Nota = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    TurnoId = table.Column<long>(type: "bigint", nullable: false),
                    UsuarioId = table.Column<int>(type: "integer", nullable: false),
                    FechaHora = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_abonos_credito", x => x.Id);
                    table.ForeignKey(
                        name: "FK_abonos_credito_clientes_ClienteId",
                        column: x => x.ClienteId,
                        principalTable: "clientes",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_abonos_credito_turnos_caja_TurnoId",
                        column: x => x.TurnoId,
                        principalTable: "turnos_caja",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_abonos_credito_usuarios_UsuarioId",
                        column: x => x.UsuarioId,
                        principalTable: "usuarios",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ventas_CreditoAutorizadoPorId",
                table: "ventas",
                column: "CreditoAutorizadoPorId");

            migrationBuilder.CreateIndex(
                name: "IX_abonos_credito_ClienteId_FechaHora",
                table: "abonos_credito",
                columns: new[] { "ClienteId", "FechaHora" });

            migrationBuilder.CreateIndex(
                name: "IX_abonos_credito_TurnoId",
                table: "abonos_credito",
                column: "TurnoId");

            migrationBuilder.CreateIndex(
                name: "IX_abonos_credito_UsuarioId",
                table: "abonos_credito",
                column: "UsuarioId");

            migrationBuilder.AddForeignKey(
                name: "FK_ventas_usuarios_CreditoAutorizadoPorId",
                table: "ventas",
                column: "CreditoAutorizadoPorId",
                principalTable: "usuarios",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_ventas_usuarios_CreditoAutorizadoPorId",
                table: "ventas");

            migrationBuilder.DropTable(
                name: "abonos_credito");

            migrationBuilder.DropIndex(
                name: "IX_ventas_CreditoAutorizadoPorId",
                table: "ventas");

            migrationBuilder.DropColumn(
                name: "CreditoAutorizadoPorId",
                table: "ventas");

            migrationBuilder.DropColumn(
                name: "AbonosEfectivo",
                table: "turnos_caja");

            migrationBuilder.DropColumn(
                name: "TotalAbonos",
                table: "turnos_caja");

            migrationBuilder.DropColumn(
                name: "CupoCredito",
                table: "clientes");
        }
    }
}

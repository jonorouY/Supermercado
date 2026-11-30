using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Supermercado.Api.Datos.Migraciones
{
    /// <inheritdoc />
    public partial class UsuariosYTurnos : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<long>(
                name: "TurnoId",
                table: "ventas",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "UsuarioId",
                table: "ventas",
                type: "integer",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "usuarios",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    Nombre = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    NombreUsuario = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    ClaveHash = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    Rol = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    Activo = table.Column<bool>(type: "boolean", nullable: false),
                    DebeCambiarClave = table.Column<bool>(type: "boolean", nullable: false),
                    IntentosFallidos = table.Column<int>(type: "integer", nullable: false),
                    BloqueadoHasta = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    CreadoEl = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    ActualizadoEl = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_usuarios", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "sesiones",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    TokenHash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    UsuarioId = table.Column<int>(type: "integer", nullable: false),
                    NumeroCaja = table.Column<int>(type: "integer", nullable: true),
                    CreadaEl = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    ExpiraEl = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_sesiones", x => x.Id);
                    table.ForeignKey(
                        name: "FK_sesiones_usuarios_UsuarioId",
                        column: x => x.UsuarioId,
                        principalTable: "usuarios",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "turnos_caja",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    NumeroCaja = table.Column<int>(type: "integer", nullable: false),
                    UsuarioId = table.Column<int>(type: "integer", nullable: false),
                    AbiertoEl = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    BaseInicial = table.Column<decimal>(type: "numeric(14,2)", precision: 14, scale: 2, nullable: false),
                    CerradoEl = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    CerradoPorId = table.Column<int>(type: "integer", nullable: true),
                    CantidadVentas = table.Column<int>(type: "integer", nullable: false),
                    TotalVentas = table.Column<decimal>(type: "numeric(14,2)", precision: 14, scale: 2, nullable: false),
                    TotalIva = table.Column<decimal>(type: "numeric(14,2)", precision: 14, scale: 2, nullable: false),
                    VentasEfectivo = table.Column<decimal>(type: "numeric(14,2)", precision: 14, scale: 2, nullable: false),
                    EfectivoEsperado = table.Column<decimal>(type: "numeric(14,2)", precision: 14, scale: 2, nullable: true),
                    EfectivoContado = table.Column<decimal>(type: "numeric(14,2)", precision: 14, scale: 2, nullable: true),
                    Diferencia = table.Column<decimal>(type: "numeric(14,2)", precision: 14, scale: 2, nullable: true),
                    Observaciones = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_turnos_caja", x => x.Id);
                    table.ForeignKey(
                        name: "FK_turnos_caja_usuarios_CerradoPorId",
                        column: x => x.CerradoPorId,
                        principalTable: "usuarios",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_turnos_caja_usuarios_UsuarioId",
                        column: x => x.UsuarioId,
                        principalTable: "usuarios",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ventas_TurnoId",
                table: "ventas",
                column: "TurnoId");

            migrationBuilder.CreateIndex(
                name: "IX_ventas_UsuarioId",
                table: "ventas",
                column: "UsuarioId");

            migrationBuilder.CreateIndex(
                name: "IX_sesiones_ExpiraEl",
                table: "sesiones",
                column: "ExpiraEl");

            migrationBuilder.CreateIndex(
                name: "IX_sesiones_TokenHash",
                table: "sesiones",
                column: "TokenHash",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_sesiones_UsuarioId",
                table: "sesiones",
                column: "UsuarioId");

            migrationBuilder.CreateIndex(
                name: "IX_turnos_caja_abierto_por_caja",
                table: "turnos_caja",
                column: "NumeroCaja",
                unique: true,
                filter: "\"CerradoEl\" IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_turnos_caja_abierto_por_usuario",
                table: "turnos_caja",
                column: "UsuarioId",
                unique: true,
                filter: "\"CerradoEl\" IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_turnos_caja_AbiertoEl",
                table: "turnos_caja",
                column: "AbiertoEl");

            migrationBuilder.CreateIndex(
                name: "IX_turnos_caja_CerradoPorId",
                table: "turnos_caja",
                column: "CerradoPorId");

            migrationBuilder.CreateIndex(
                name: "IX_usuarios_NombreUsuario",
                table: "usuarios",
                column: "NombreUsuario",
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "FK_ventas_turnos_caja_TurnoId",
                table: "ventas",
                column: "TurnoId",
                principalTable: "turnos_caja",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_ventas_usuarios_UsuarioId",
                table: "ventas",
                column: "UsuarioId",
                principalTable: "usuarios",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_ventas_turnos_caja_TurnoId",
                table: "ventas");

            migrationBuilder.DropForeignKey(
                name: "FK_ventas_usuarios_UsuarioId",
                table: "ventas");

            migrationBuilder.DropTable(
                name: "sesiones");

            migrationBuilder.DropTable(
                name: "turnos_caja");

            migrationBuilder.DropTable(
                name: "usuarios");

            migrationBuilder.DropIndex(
                name: "IX_ventas_TurnoId",
                table: "ventas");

            migrationBuilder.DropIndex(
                name: "IX_ventas_UsuarioId",
                table: "ventas");

            migrationBuilder.DropColumn(
                name: "TurnoId",
                table: "ventas");

            migrationBuilder.DropColumn(
                name: "UsuarioId",
                table: "ventas");
        }
    }
}

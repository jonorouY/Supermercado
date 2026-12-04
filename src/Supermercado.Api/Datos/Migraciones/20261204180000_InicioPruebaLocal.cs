using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Supermercado.Api.Datos.Migraciones;

[DbContext(typeof(PosDbContext))]
[Migration("20261204180000_InicioPruebaLocal")]
public sealed class InicioPruebaLocal : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) =>
        migrationBuilder.AddColumn<DateTimeOffset>("inicio_utc", "reloj_licencia", type: "timestamp with time zone", nullable: true);

    protected override void Down(MigrationBuilder migrationBuilder) =>
        migrationBuilder.DropColumn("inicio_utc", "reloj_licencia");
}

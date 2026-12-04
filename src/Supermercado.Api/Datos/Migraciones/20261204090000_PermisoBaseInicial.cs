using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Supermercado.Api.Datos.Migraciones;

[DbContext(typeof(PosDbContext))]
[Migration("20261204090000_PermisoBaseInicial")]
public sealed class PermisoBaseInicial : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        // Los cajeros existentes podían definir la base antes de que existiera este permiso.
        migrationBuilder.Sql("""UPDATE usuarios SET "Permisos" = "Permisos" | 128 WHERE "Rol" = 'Cajero';""");
    }

    protected override void Down(MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql("""UPDATE usuarios SET "Permisos" = "Permisos" & (~128);""");
}

using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Supermercado.Api.Datos.Migraciones;

[DbContext(typeof(PosDbContext))]
[Migration("20261204170000_RelojLicencia")]
public sealed class RelojLicencia : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        CREATE TABLE reloj_licencia (
            id integer PRIMARY KEY CHECK (id = 1),
            ultima_utc timestamptz NOT NULL
        );
        INSERT INTO reloj_licencia (id, ultima_utc)
        SELECT 1, MAX("FechaHora") FROM ventas HAVING COUNT(*) > 0;
        """);

    protected override void Down(MigrationBuilder migrationBuilder) =>
        migrationBuilder.DropTable("reloj_licencia");
}

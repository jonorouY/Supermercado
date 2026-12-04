using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Supermercado.Api.Datos.Migraciones;

[DbContext(typeof(PosDbContext))]
[Migration("20261204160000_ProveedorProducto")]
public sealed class ProveedorProducto : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<int>("ProveedorId", "productos", type: "integer", nullable: true);
        migrationBuilder.CreateIndex("IX_productos_ProveedorId", "productos", "ProveedorId");
        migrationBuilder.AddForeignKey("FK_productos_proveedores_ProveedorId", "productos", "ProveedorId",
            "proveedores", principalColumn: "Id", onDelete: ReferentialAction.SetNull);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropForeignKey("FK_productos_proveedores_ProveedorId", "productos");
        migrationBuilder.DropIndex("IX_productos_ProveedorId", "productos");
        migrationBuilder.DropColumn("ProveedorId", "productos");
    }
}

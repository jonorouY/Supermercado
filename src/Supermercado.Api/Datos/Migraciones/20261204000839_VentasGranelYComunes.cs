using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Supermercado.Api.Datos.Migraciones
{
    /// <inheritdoc />
    public partial class VentasGranelYComunes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<int>(
                name: "ProductoId",
                table: "ventas_detalle",
                type: "integer",
                nullable: true,
                oldClrType: typeof(int),
                oldType: "integer");

            migrationBuilder.AddColumn<bool>(
                name: "EsGranel",
                table: "productos",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.Sql("""UPDATE productos SET "EsGranel" = TRUE WHERE "CodigoBalanza" IS NOT NULL;""");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DO $$
                BEGIN
                    IF EXISTS (SELECT 1 FROM ventas_detalle WHERE "ProductoId" IS NULL) THEN
                        RAISE EXCEPTION 'Hay ventas con productos comunes. Esta versión anterior no puede conservar sus líneas.';
                    END IF;
                END $$;
                """);
            migrationBuilder.DropColumn(
                name: "EsGranel",
                table: "productos");

            migrationBuilder.AlterColumn<int>(
                name: "ProductoId",
                table: "ventas_detalle",
                type: "integer",
                nullable: false,
                oldClrType: typeof(int),
                oldType: "integer",
                oldNullable: true);
        }
    }
}

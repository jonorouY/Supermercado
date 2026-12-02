using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Supermercado.Api.Datos.Migraciones
{
    /// <inheritdoc />
    public partial class SinClaveTemporal : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Ya nadie tiene que cambiar la contraseña al entrar: se quedan con la que les puso el administrador.
            migrationBuilder.Sql("UPDATE usuarios SET \"DebeCambiarClave\" = false;");

        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {

        }
    }
}

using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Supermercado.Api.Datos.Migraciones
{
    /// <summary>
    /// Función sin_tildes: minúsculas y sin tildes (cambia también las mayúsculas con tilde, porque lower() no siempre las convierte), para que "cafe" encuentre "Café".
    /// Usa las mismas letras que Busqueda.Normalizar (no necesita la extensión unaccent).
    /// </summary>
    public partial class BuscarSinTildes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                CREATE OR REPLACE FUNCTION public.sin_tildes(texto text) RETURNS text
                LANGUAGE sql IMMUTABLE STRICT PARALLEL SAFE
                AS $$ SELECT lower(translate(texto,
                    'áàâäãéèêëíìîïóòôöõúùûüñçÁÀÂÄÃÉÈÊËÍÌÎÏÓÒÔÖÕÚÙÛÜÑÇ',
                    'aaaaaeeeeiiiiooooouuuuncaaaaaeeeeiiiiooooouuuunc')) $$;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP FUNCTION IF EXISTS public.sin_tildes(text);");
        }
    }
}

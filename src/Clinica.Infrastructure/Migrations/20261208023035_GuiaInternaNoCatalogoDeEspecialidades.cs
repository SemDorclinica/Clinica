using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Clinica.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class GuiaInternaNoCatalogoDeEspecialidades : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "AceitaCasal",
                table: "Especialidades",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "GuiaInternaPadrao",
                table: "Especialidades",
                type: "character varying(40)",
                maxLength: 40,
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "PedeGuiaInterna",
                table: "Especialidades",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            // Dez/2026 (desenho do casal v2.3, fatia 5): os dois tipos que já pediam a guia
            // interna por CÓDIGO FIXO passam a pedi-la pelo catálogo, com a ginecologia como
            // padrão — nada muda para quem agenda. Só a infertilidade aceita o casal. Os tipos
            // "ES…" criados pela clínica ganham a marca pela tela (Configurações › Especialidades).
            // Linha que ainda não existe é criada pelo EspecialidadeCatalogoService já marcada.
            migrationBuilder.Sql(
                "UPDATE \"Especialidades\" SET \"PedeGuiaInterna\" = TRUE, \"GuiaInternaPadrao\" = 'Ginecologia', \"AceitaCasal\" = TRUE " +
                "WHERE \"Codigo\" = 'Infertilidade';");
            migrationBuilder.Sql(
                "UPDATE \"Especialidades\" SET \"PedeGuiaInterna\" = TRUE, \"GuiaInternaPadrao\" = 'Ginecologia' " +
                "WHERE \"Codigo\" = 'SuplementacaoGestante';");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "AceitaCasal",
                table: "Especialidades");

            migrationBuilder.DropColumn(
                name: "GuiaInternaPadrao",
                table: "Especialidades");

            migrationBuilder.DropColumn(
                name: "PedeGuiaInterna",
                table: "Especialidades");
        }
    }
}

using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Clinica.Infrastructure.Migrations
{
    /// <summary>
    /// A consulta de especialidade no Repasse (homologação do PR 112, dez/2026, pedido do dono: "quando é consulta por
    /// especialidade, não está tendo o seletor da especialidade"): a regra de repasse passa a poder valer para a
    /// consulta de UMA especialidade, pelo código do catálogo. Só ACRESCENTA uma coluna anulável; nada é apagado nem
    /// renomeado, e as regras gravadas ficam com ela nula, que é "qualquer especialidade" (o que elas já eram).
    /// </summary>
    public partial class RegraRepasseEspecialidade : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "EspecialidadeCodigo",
                table: "RegrasRepasse",
                type: "character varying(40)",
                maxLength: 40,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "EspecialidadeCodigo",
                table: "RegrasRepasse");
        }
    }
}

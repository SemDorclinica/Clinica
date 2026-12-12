using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Clinica.Infrastructure.Migrations
{
    /// <summary>
    /// O RASTRO DO HORÁRIO (dez/2026, achados R29-A1 e R21-D1 da homologação da Recepção, rodada 2). A linha de
    /// auditoria passa a saber de QUAL horário ela fala: marcou, remarcou de/para, reabriu, cancelou com o motivo,
    /// falta, chegada desfeita — com quem e quando. O "Abrir o horário" lê por esta coluna.
    ///
    /// SÓ ADITIVA: uma coluna anulável e um índice. As linhas antigas ficam com NULL (o horário delas não aparece
    /// no rastro — elas continuam na auditoria geral, como sempre). Escrita à mão: o <c>dotnet ef</c> não terminou
    /// na máquina de trabalho; o snapshot mudou só nas duas linhas desta coluna.
    /// </summary>
    public partial class RastroDoHorarioNaAuditoria : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "AgendamentoId",
                table: "Auditoria",
                type: "integer",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_Auditoria_AgendamentoId",
                table: "Auditoria",
                column: "AgendamentoId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Auditoria_AgendamentoId",
                table: "Auditoria");

            migrationBuilder.DropColumn(
                name: "AgendamentoId",
                table: "Auditoria");
        }
    }
}

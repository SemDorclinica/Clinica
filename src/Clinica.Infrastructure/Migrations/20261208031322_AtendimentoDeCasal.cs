using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Clinica.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AtendimentoDeCasal : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "CasalTitularAtendimentoId",
                table: "Atendimentos",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "CasalId",
                table: "Agendamentos",
                type: "character varying(40)",
                maxLength: 40,
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "CasalTitular",
                table: "Agendamentos",
                type: "boolean",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_Atendimentos_CasalTitularAtendimentoId",
                table: "Atendimentos",
                column: "CasalTitularAtendimentoId");

            migrationBuilder.CreateIndex(
                name: "IX_Agendamentos_CasalId",
                table: "Agendamentos",
                column: "CasalId");

            migrationBuilder.AddForeignKey(
                name: "FK_Atendimentos_Atendimentos_CasalTitularAtendimentoId",
                table: "Atendimentos",
                column: "CasalTitularAtendimentoId",
                principalTable: "Atendimentos",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Atendimentos_Atendimentos_CasalTitularAtendimentoId",
                table: "Atendimentos");

            migrationBuilder.DropIndex(
                name: "IX_Atendimentos_CasalTitularAtendimentoId",
                table: "Atendimentos");

            migrationBuilder.DropIndex(
                name: "IX_Agendamentos_CasalId",
                table: "Agendamentos");

            migrationBuilder.DropColumn(
                name: "CasalTitularAtendimentoId",
                table: "Atendimentos");

            migrationBuilder.DropColumn(
                name: "CasalId",
                table: "Agendamentos");

            migrationBuilder.DropColumn(
                name: "CasalTitular",
                table: "Agendamentos");
        }
    }
}

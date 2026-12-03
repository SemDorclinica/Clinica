using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Clinica.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class DesfechoDoHorario : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "CanceladoPor",
                table: "Agendamentos",
                type: "character varying(20)",
                maxLength: 20,
                nullable: true);

            // Regra do "Chegou" (dez/2026): a chegada que o balcão não registrou e o sistema carimbou.
            // Falso para tudo o que já existe — é o que as linhas antigas valem: ninguém as marcou.
            migrationBuilder.AddColumn<bool>(
                name: "ChegadaSemRecepcao",
                table: "Agendamentos",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "MotivoCancelamento",
                table: "Agendamentos",
                type: "character varying(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "RemarcadoParaId",
                table: "Agendamentos",
                type: "integer",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_Agendamentos_RemarcadoParaId",
                table: "Agendamentos",
                column: "RemarcadoParaId");

            migrationBuilder.AddForeignKey(
                name: "FK_Agendamentos_Agendamentos_RemarcadoParaId",
                table: "Agendamentos",
                column: "RemarcadoParaId",
                principalTable: "Agendamentos",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Agendamentos_Agendamentos_RemarcadoParaId",
                table: "Agendamentos");

            migrationBuilder.DropIndex(
                name: "IX_Agendamentos_RemarcadoParaId",
                table: "Agendamentos");

            migrationBuilder.DropColumn(
                name: "ChegadaSemRecepcao",
                table: "Agendamentos");

            migrationBuilder.DropColumn(
                name: "CanceladoPor",
                table: "Agendamentos");

            migrationBuilder.DropColumn(
                name: "MotivoCancelamento",
                table: "Agendamentos");

            migrationBuilder.DropColumn(
                name: "RemarcadoParaId",
                table: "Agendamentos");
        }
    }
}

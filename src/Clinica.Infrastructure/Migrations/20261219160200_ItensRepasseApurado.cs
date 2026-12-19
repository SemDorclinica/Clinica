using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Clinica.Infrastructure.Migrations
{
    /// <summary>
    /// D94 (homologação do PR 108, dez/2026): o que cada apuração do Repasse do mês pagou, item a item, com a
    /// chave única entre as linhas vivas — o mesmo pagamento não entra em dois repasses. Só ACRESCENTA uma
    /// tabela; nada é apagado nem renomeado. As apurações já gravadas ficam sem itens e valem pelo período e
    /// pelo dia em que foram gravadas (RepasseService, passo 4). O papel da gestão ganha o acesso pelo
    /// ALTER DEFAULT PRIVILEGES de deploy/gestao/papel-gestao.sql.
    /// </summary>
    public partial class ItensRepasseApurado : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "ItensRepasseApurado",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    RepasseApuradoId = table.Column<int>(type: "integer", nullable: false),
                    AtendimentoId = table.Column<int>(type: "integer", nullable: false),
                    DataAtendimento = table.Column<DateOnly>(type: "date", nullable: false),
                    Chave = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    CodigoFaturamentoId = table.Column<int>(type: "integer", nullable: true),
                    LancamentoFinanceiroId = table.Column<int>(type: "integer", nullable: true),
                    Base = table.Column<decimal>(type: "numeric(14,2)", precision: 14, scale: 2, nullable: false),
                    Valor = table.Column<decimal>(type: "numeric(14,2)", precision: 14, scale: 2, nullable: false),
                    CanceladoEm = table.Column<DateTime>(type: "timestamp without time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ItensRepasseApurado", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ItensRepasseApurado_RepassesApurados_RepasseApuradoId",
                        column: x => x.RepasseApuradoId,
                        principalTable: "RepassesApurados",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ItensRepasseApurado_AtendimentoId",
                table: "ItensRepasseApurado",
                column: "AtendimentoId");

            migrationBuilder.CreateIndex(
                name: "IX_ItensRepasseApurado_Chave",
                table: "ItensRepasseApurado",
                column: "Chave",
                unique: true,
                filter: "\"CanceladoEm\" IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_ItensRepasseApurado_RepasseApuradoId",
                table: "ItensRepasseApurado",
                column: "RepasseApuradoId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ItensRepasseApurado");
        }
    }
}

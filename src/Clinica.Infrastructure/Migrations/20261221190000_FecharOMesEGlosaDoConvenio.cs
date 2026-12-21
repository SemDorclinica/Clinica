using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Clinica.Infrastructure.Migrations
{
    /// <summary>
    /// Contas a pagar/receber, aba Conferir (dez/2026): "Fechar o mês" (a fotografia do fluxo do mês, com reabertura por
    /// motivo) e a glosa do convênio pelo mês de atendimento (a diferença que a clínica aceitou perder). Só ACRESCENTA
    /// duas tabelas; nada é apagado nem renomeado, e nenhum dado atual muda. O papel da gestão ganha o acesso pelo
    /// ALTER DEFAULT PRIVILEGES de deploy/gestao/papel-gestao.sql.
    /// </summary>
    public partial class FecharOMesEGlosaDoConvenio : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "FechamentosDoMes",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    Mes = table.Column<DateOnly>(type: "date", nullable: false),
                    Entrou = table.Column<decimal>(type: "numeric(14,2)", precision: 14, scale: 2, nullable: false),
                    Saiu = table.Column<decimal>(type: "numeric(14,2)", precision: 14, scale: 2, nullable: false),
                    TaxasDoCartao = table.Column<decimal>(type: "numeric(14,2)", precision: 14, scale: 2, nullable: false),
                    Glosas = table.Column<decimal>(type: "numeric(14,2)", precision: 14, scale: 2, nullable: false),
                    AReceber = table.Column<decimal>(type: "numeric(14,2)", precision: 14, scale: 2, nullable: false),
                    Pendencias = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    FechadoEm = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    FechadoPor = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: true),
                    ReabertoEm = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    ReabertoPor = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: true),
                    MotivoReabertura = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_FechamentosDoMes", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "GlosasDoConvenioNoMes",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    ConvenioCodigo = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    Mes = table.Column<DateOnly>(type: "date", nullable: false),
                    Valor = table.Column<decimal>(type: "numeric(14,2)", precision: 14, scale: 2, nullable: false),
                    Motivo = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                    CriadaEm = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    CriadaPor = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: true),
                    DesfeitaEm = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    DesfeitaPor = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_GlosasDoConvenioNoMes", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_FechamentosDoMes_Mes",
                table: "FechamentosDoMes",
                column: "Mes",
                unique: true,
                filter: "\"ReabertoEm\" IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_GlosasDoConvenioNoMes_Mes",
                table: "GlosasDoConvenioNoMes",
                column: "Mes");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "FechamentosDoMes");

            migrationBuilder.DropTable(
                name: "GlosasDoConvenioNoMes");
        }
    }
}

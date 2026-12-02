using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Clinica.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class ConferenciaDeGrd : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "GrdsImportadas",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    ConvenioCodigo = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                    Formato = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    NomeArquivo = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    HashArquivo = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    Lote = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    DataFechamento = table.Column<DateOnly>(type: "date", nullable: true),
                    ValorTotal = table.Column<decimal>(type: "numeric(12,2)", precision: 12, scale: 2, nullable: false),
                    ImportadaEm = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    ImportadaPor = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_GrdsImportadas", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "GuiasDaGrd",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    GrdImportadaId = table.Column<int>(type: "integer", nullable: false),
                    NumeroGuia = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    Senha = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    GuiaPrincipal = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    Carteirinha = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    NomeBeneficiario = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false),
                    DataAtendimento = table.Column<DateOnly>(type: "date", nullable: false),
                    Tipo = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    Valor = table.Column<decimal>(type: "numeric(12,2)", precision: 12, scale: 2, nullable: false),
                    Observacoes = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    CodigoId = table.Column<int>(type: "integer", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_GuiasDaGrd", x => x.Id);
                    table.ForeignKey(
                        name: "FK_GuiasDaGrd_Codigos_CodigoId",
                        column: x => x.CodigoId,
                        principalTable: "Codigos",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_GuiasDaGrd_GrdsImportadas_GrdImportadaId",
                        column: x => x.GrdImportadaId,
                        principalTable: "GrdsImportadas",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_GrdsImportadas_ConvenioCodigo_Lote",
                table: "GrdsImportadas",
                columns: new[] { "ConvenioCodigo", "Lote" });

            migrationBuilder.CreateIndex(
                name: "IX_GrdsImportadas_HashArquivo",
                table: "GrdsImportadas",
                column: "HashArquivo",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_GuiasDaGrd_CodigoId",
                table: "GuiasDaGrd",
                column: "CodigoId");

            migrationBuilder.CreateIndex(
                name: "IX_GuiasDaGrd_GrdImportadaId",
                table: "GuiasDaGrd",
                column: "GrdImportadaId");

            migrationBuilder.CreateIndex(
                name: "IX_GuiasDaGrd_Senha",
                table: "GuiasDaGrd",
                column: "Senha");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "GuiasDaGrd");

            migrationBuilder.DropTable(
                name: "GrdsImportadas");
        }
    }
}

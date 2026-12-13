using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Clinica.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class RecebimentosConvenioDoCentroDeComando : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "RecebimentosConvenio",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    ConvenioCodigo = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    ConvenioNome = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    DataRecebimento = table.Column<DateOnly>(type: "date", nullable: false),
                    Competencia = table.Column<DateOnly>(type: "date", nullable: true),
                    Valor = table.Column<decimal>(type: "numeric(14,2)", precision: 14, scale: 2, nullable: false),
                    Descontos = table.Column<decimal>(type: "numeric(14,2)", precision: 14, scale: 2, nullable: false),
                    ComprovanteReferencia = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: true),
                    ComprovanteArquivoNome = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    ComprovanteArquivo = table.Column<byte[]>(type: "bytea", nullable: true),
                    Observacao = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    Sequencia = table.Column<int>(type: "integer", nullable: false),
                    JustificativaDuplicidade = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    RegistradoEm = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    RegistradoPor = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    CanceladoEm = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    CanceladoPor = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: true),
                    MotivoCancelamento = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_RecebimentosConvenio", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_RecebimentosConvenio_Competencia",
                table: "RecebimentosConvenio",
                column: "Competencia");

            migrationBuilder.CreateIndex(
                name: "IX_RecebimentosConvenio_ConvenioCodigo_DataRecebimento_Valor_S~",
                table: "RecebimentosConvenio",
                columns: new[] { "ConvenioCodigo", "DataRecebimento", "Valor", "Sequencia" },
                unique: true,
                filter: "\"CanceladoEm\" IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_RecebimentosConvenio_DataRecebimento",
                table: "RecebimentosConvenio",
                column: "DataRecebimento");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "RecebimentosConvenio");
        }
    }
}

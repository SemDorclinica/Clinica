using Clinica.Infrastructure;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Clinica.Infrastructure.Migrations
{
    /// <summary>
    /// ⛔ MIGRATION FALSA — só existe no PR de PROVA do workflow "Desktop no banco como produção"
    /// e NUNCA entra na main. Cria um gatilho numa tabela do POSTO (SolicitacoesEnfermagem, criada
    /// como postgres pelo atualizador): como `clinica`, o Postgres responde 42501 e o app não abre.
    /// </summary>
    [DbContext(typeof(ClinicaDbContext))]
    [Migration("20261211070000_ProvaGatilhoNoPosto")]
    public partial class ProvaGatilhoNoPosto : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                CREATE OR REPLACE FUNCTION prova_gatilho_posto() RETURNS trigger LANGUAGE plpgsql AS $$ BEGIN RETURN NULL; END $$;
                CREATE TRIGGER prova_gatilho_posto AFTER INSERT ON "SolicitacoesEnfermagem"
                    FOR EACH STATEMENT EXECUTE FUNCTION prova_gatilho_posto();
                """);
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""DROP TRIGGER IF EXISTS prova_gatilho_posto ON "SolicitacoesEnfermagem"; DROP FUNCTION IF EXISTS prova_gatilho_posto();""");
        }
    }
}

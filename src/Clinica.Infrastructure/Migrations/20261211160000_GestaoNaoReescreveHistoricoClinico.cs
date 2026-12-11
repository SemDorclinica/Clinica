using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Clinica.Infrastructure.Migrations
{
    /// <summary>
    /// REGISTRO CLÍNICO NÃO SE APAGA — também pelo BANCO, para o papel da gestão web (dez/2026, achado X2-A2 da
    /// homologação de 11/12). O <c>deploy/gestao/papel-gestao.sql</c> dava ao papel da gestão UPDATE no histórico
    /// de correções do prontuário (<c>VersoesEvolucao</c>, <c>VersoesAnamnese</c>) e DELETE em anexos, respostas de
    /// avaliação, traços de assinatura, coletas remotas de termo e certificados A1. A regra 1–2 do compromisso de
    /// conformidade ficava dependendo só do código. Aqui o papel perde exatamente isso — nada mais.
    ///
    /// ⚠️ PARTE PROTEGIDA DO BANCO: mexe em privilégio, não em dado nem em coluna. Na produção, só vai junto com o
    /// OK do dono na hora de publicar. Não falha onde o papel não existe (bancos dos testes, máquinas sem a gestão):
    /// procura pelos papéis "clinica-gestao" (produção) e "clinica-gestao-hml" (homologação) e pula o que não
    /// houver. A cascata de chave estrangeira (apagar um paciente cadastrado por engano) continua funcionando,
    /// porque ela roda com o dono da tabela, não com este papel. Down devolve os privilégios de antes.
    /// </summary>
    public partial class GestaoNaoReescreveHistoricoClinico : Migration
    {
        private const string Papeis = "'clinica-gestao', 'clinica-gestao-hml'";

        /// <summary>O SQL do Up — exposto para o teste no Postgres conferir o efeito.</summary>
        public static string SqlDeRevogar => Privilegios("REVOKE", "FROM");

        private static string Privilegios(string verbo, string preposicao) => $$"""
            DO $gestao$
            DECLARE
                papel text;
                regra record;
            BEGIN
                FOR papel IN SELECT rolname FROM pg_roles WHERE rolname IN ({{Papeis}}) LOOP
                    FOR regra IN SELECT * FROM (VALUES
                            ('UPDATE', 'VersoesEvolucao'), ('UPDATE', 'VersoesAnamnese'),
                            ('DELETE', 'AnexosPaciente'), ('DELETE', 'ArquivosAnexoPaciente'),
                            ('DELETE', 'RespostasAvaliacao'), ('DELETE', 'TracosAssinatura'),
                            ('DELETE', 'ColetasRemotasTermo'), ('DELETE', 'CertificadosA1')) AS r(acao, tabela) LOOP
                        IF to_regclass(format('public.%I', regra.tabela)) IS NOT NULL THEN
                            EXECUTE format('{{verbo}} %s ON public.%I {{preposicao}} %I', regra.acao, regra.tabela, papel);
                        END IF;
                    END LOOP;
                END LOOP;
            END $gestao$;
            """;

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            if (ActiveProvider.Contains("Npgsql", StringComparison.OrdinalIgnoreCase))
                migrationBuilder.Sql(SqlDeRevogar);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            if (ActiveProvider.Contains("Npgsql", StringComparison.OrdinalIgnoreCase))
                migrationBuilder.Sql(Privilegios("GRANT", "TO"));
        }
    }
}

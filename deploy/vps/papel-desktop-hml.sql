-- O ACESSO PRÓPRIO DOS APPS DE COMPUTADOR AO BANCO DA HOMOLOGAÇÃO (dez/2026, X2-A1; docs/homologacao.md).
-- Rodar como postgres, DENTRO do banco de homologação, pelo deploy/vps/instalar-desktop-hml.sh:
--   psql -d clinica_posto_hml_AAAAMMDD -v banco=clinica_posto_hml_AAAAMMDD -f papel-desktop-hml.sql
--
-- Por quê: na produção os cinco apps entram como "clinica", que é DONO do banco e das tabelas que as
-- migrations criam; as 14 tabelas do posto são do postgres e o "clinica" só tem nelas o que o posto
-- concede. Na homologação tudo era do postgres e as migrations rodavam como superusuário, então um
-- 42501 ("permission denied") que a produção daria passava liso. Este papel copia a FORMA da produção,
-- medida no catálogo em 12/12/2026 (somente leitura): dono, privilégios no posto e privilégios padrão.
-- A senha NÃO está aqui: o instalar-desktop-hml.sh a gera na VPS e grava só o verificador SCRAM.
-- Pode rodar de novo (inclusive depois de recriar a homologação): cada passo confere antes.
\set ON_ERROR_STOP 1
DO $$ BEGIN
  IF current_database() = 'clinica' OR current_database() !~ '^clinica_posto_hml_[0-9]{8}$' THEN
    RAISE EXCEPTION 'papel-desktop-hml.sql roda só no banco de homologação, não em %', current_database();
  END IF;
  IF NOT EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'clinica-desktop-hml') THEN
    -- Os mesmos atributos do "clinica" da produção: entra, herda, e nada de superusuário.
    CREATE ROLE "clinica-desktop-hml" LOGIN INHERIT NOSUPERUSER NOCREATEDB NOCREATEROLE NOREPLICATION NOBYPASSRLS;
  END IF;
END $$;

-- Dono do banco, como o "clinica" é do dele: é o que dá CREATE no schema public (pg_database_owner) às
-- migrations. Os CONNECT já concedidos ao posto e à gestão de homologação continuam.
ALTER DATABASE :"banco" OWNER TO "clinica-desktop-hml";

-- Dono das tabelas que, na produção, são do "clinica" (todas menos as 14 do posto, que ficam do
-- postgres). ALTER TABLE ... OWNER leva junto as sequências das colunas de identidade. Os GRANTs que o
-- posto e a gestão já têm em cada tabela continuam.
DO $$
DECLARE
  posto text[] := ARRAY['Acompanhamentos','CertificadosA1','ColetasTablet','ConferenciaConsumoProcedimento',
    'ContatosAcompanhamento','EdicoesEnfermagemTablet','EventosSolicitacaoEnfermagem','ModelosEvolucaoEnfermagem',
    'MotivosAcompanhamento','OperacoesAssinaturaTablet','OperacoesClinicasTablet','SessoesTablet',
    'SolicitacoesEnfermagem','ViasAssinadasPaciente'];
  r record;
BEGIN
  FOR r IN SELECT c.relname FROM pg_class c JOIN pg_namespace n ON n.oid = c.relnamespace
           WHERE n.nspname = 'public' AND c.relkind IN ('r','p') AND c.relname <> ALL (posto)
             AND pg_get_userbyid(c.relowner) <> 'clinica-desktop-hml' LOOP
    EXECUTE format('ALTER TABLE public.%I OWNER TO "clinica-desktop-hml"', r.relname);
  END LOOP;
  -- As duas funções que as migrations criam (a produção as tem do "clinica"); as do posto ficam.
  FOR r IN SELECT p.oid::regprocedure AS f FROM pg_proc p JOIN pg_namespace n ON n.oid = p.pronamespace
           WHERE n.nspname = 'public' AND p.proname IN ('clinica_avisar_mudanca','clinica_chat_hora_do_banco') LOOP
    EXECUTE format('ALTER FUNCTION %s OWNER TO "clinica-desktop-hml"', r.f);
  END LOOP;
END $$;

-- Nas tabelas do posto, exatamente o que o "clinica" tem nelas na produção.
GRANT SELECT ON "CertificadosA1", "ColetasTablet", "ConferenciaConsumoProcedimento", "EdicoesEnfermagemTablet",
  "ModelosEvolucaoEnfermagem", "OperacoesAssinaturaTablet", "OperacoesClinicasTablet", "SessoesTablet",
  "ViasAssinadasPaciente" TO "clinica-desktop-hml";
GRANT SELECT, INSERT ON "ContatosAcompanhamento", "EventosSolicitacaoEnfermagem", "MotivosAcompanhamento" TO "clinica-desktop-hml";
GRANT SELECT, INSERT, UPDATE ON "Acompanhamentos", "SolicitacoesEnfermagem" TO "clinica-desktop-hml";
GRANT USAGE, SELECT ON SEQUENCE "Acompanhamentos_Id_seq", "ContatosAcompanhamento_Id_seq",
  "EventosSolicitacaoEnfermagem_Id_seq", "MotivosAcompanhamento_Id_seq", "SolicitacoesEnfermagem_Id_seq" TO "clinica-desktop-hml";

-- Privilégios padrão, como na produção: tabela nova do posto (criada pelo postgres) nasce legível pelos
-- apps; e a gestão de homologação deixa de ganhar tudo do postgres — o que ela tem de tabela nova vem do
-- papel dos apps (papel-gestao.sql com desktop=clinica-desktop-hml), como o "clinica-gestao" na produção.
ALTER DEFAULT PRIVILEGES FOR ROLE postgres IN SCHEMA public GRANT SELECT ON TABLES TO "clinica-desktop-hml";
ALTER DEFAULT PRIVILEGES FOR ROLE postgres IN SCHEMA public REVOKE ALL ON TABLES FROM "clinica-gestao-hml";
ALTER DEFAULT PRIVILEGES FOR ROLE postgres IN SCHEMA public REVOKE ALL ON SEQUENCES FROM "clinica-gestao-hml";

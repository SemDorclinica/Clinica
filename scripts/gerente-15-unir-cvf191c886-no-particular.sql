-- #15 · Unir o convênio personalizado "Particular" (CVf191c886) ao Particular oficial.
-- NÃO é migration do EF de propósito: migration roda sozinha na publicação, e a produção só muda
-- com o OK do Lucas. Rode em HOMOLOGAÇÃO; a de produção entra no pacote de aprovação.
-- Não apaga nada: troca o código em 3 tabelas e desativa o cadastro antigo. Idempotente.
-- Uso: psql -v modo=dry -f ...   (só conta)   |   psql -v modo=aplicar -f ...   (grava)
-- Volta: o log "_uniao_cvf191c886" guarda id e tabela; o bloco DESFAZER no fim usa ele.
-- ATENÇÃO: sintaxe ainda NÃO executada em Postgres.
\set ON_ERROR_STOP on

\echo '== Cadastros: o antigo e o oficial (comparar) =='
SELECT "Codigo","Nome","Familia","Ativo","GeraGuia" FROM "Convenios"
 WHERE "Codigo" IN ('CVf191c886','Particular');

\echo '== ANTES: linhas com o código antigo =='
SELECT 'Pacientes' t, count(*) FROM "Pacientes" WHERE "ConvenioCodigo"='CVf191c886'
UNION ALL SELECT 'Autorizacoes', count(*) FROM "Autorizacoes" WHERE "ConvenioCodigo"='CVf191c886'
UNION ALL SELECT 'Lancamentos', count(*) FROM "Lancamentos" WHERE "ConvenioCodigo"='CVf191c886'
UNION ALL SELECT 'Particular oficial (pacientes)', count(*) FROM "Pacientes" WHERE "ConvenioCodigo"='Particular';

\if :{?modo} \else \set modo dry \endif
SELECT (:'modo' = 'aplicar') AS aplicar \gset
\if :aplicar
BEGIN;
DO $$ BEGIN
  IF NOT EXISTS (SELECT 1 FROM "Convenios" WHERE "Codigo"='Particular') THEN
    RAISE EXCEPTION 'Particular oficial não existe; abra o catálogo de convênios uma vez e repita';
  END IF;
END $$;
CREATE TABLE IF NOT EXISTS "_uniao_cvf191c886"(tabela text, id text, feito_em timestamptz default now());
INSERT INTO "_uniao_cvf191c886"(tabela,id) SELECT 'Pacientes',"Id"::text FROM "Pacientes" WHERE "ConvenioCodigo"='CVf191c886';
INSERT INTO "_uniao_cvf191c886"(tabela,id) SELECT 'Autorizacoes',"Id"::text FROM "Autorizacoes" WHERE "ConvenioCodigo"='CVf191c886';
INSERT INTO "_uniao_cvf191c886"(tabela,id) SELECT 'Lancamentos',"Id"::text FROM "Lancamentos" WHERE "ConvenioCodigo"='CVf191c886';
UPDATE "Pacientes"    SET "ConvenioCodigo"='Particular' WHERE "ConvenioCodigo"='CVf191c886';
UPDATE "Autorizacoes" SET "ConvenioCodigo"='Particular' WHERE "ConvenioCodigo"='CVf191c886';
UPDATE "Lancamentos"  SET "ConvenioCodigo"='Particular' WHERE "ConvenioCodigo"='CVf191c886';
UPDATE "Convenios"    SET "Ativo"=false WHERE "Codigo"='CVf191c886';
COMMIT;
\echo '== DEPOIS =='
SELECT 'Pacientes' t, count(*) FROM "Pacientes" WHERE "ConvenioCodigo"='CVf191c886'
UNION ALL SELECT 'Particular oficial (pacientes)', count(*) FROM "Pacientes" WHERE "ConvenioCodigo"='Particular';
\else
\echo '(dry-run: nada foi gravado)'
\endif

-- DESFAZER (manual):
-- UPDATE "Pacientes" p SET "ConvenioCodigo"='CVf191c886' FROM "_uniao_cvf191c886" u WHERE u.tabela='Pacientes' AND p."Id"::text=u.id;
-- idem Autorizacoes e Lancamentos; UPDATE "Convenios" SET "Ativo"=true WHERE "Codigo"='CVf191c886';

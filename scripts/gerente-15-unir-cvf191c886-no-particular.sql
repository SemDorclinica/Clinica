-- #15 · Conferência da união do convênio personalizado "Particular" (CVf191c886) no Particular oficial.
--
-- ESTE SCRIPT SÓ LÊ. Quem junta é o botão "Juntar com outro convênio", na linha do convênio:
--   menu novo:   Configurações › Convênios e códigos
--   menu antigo: Regras e catálogos TISS › Convênios
-- A regra mora num lugar só, ConvenioCatalogoService.JuntarAsync: muda o que decide o FUTURO (pacientes,
-- autorizações em vigor e a tabela de preço, se o Particular ainda não tiver a dele) e deixa o PASSADO como foi
-- lançado. Até 24/12/2026 este arquivo gravava por conta própria, trocava também os Lancamentos (caixa já
-- lançado) e contava só 3 das tabelas (D34).
--
-- Uso, no banco que vai mudar e só com o OK do Lucas (primeiro na homologação):
--   1. psql -f scripts/gerente-15-unir-cvf191c886-no-particular.sql   e guarde a saída;
--   2. resolva o que aparecer em "Confira antes" e rode de novo;
--   3. junte pela tela;
--   4. rode outra vez. Tem de bater, tabela por tabela:
--        "com_o_antigo" de depois      = "ficam" de antes
--        "com_o_particular" de depois  = "com_o_particular" + "mudam" de antes
\set ON_ERROR_STOP on
\pset null '(vazio)'

-- Somente leitura: o próprio banco recusa qualquer gravação. E uma foto só, para as contas baterem entre si.
BEGIN TRANSACTION ISOLATION LEVEL REPEATABLE READ READ ONLY;

\echo
\echo '== Os dois cadastros =='
SELECT "Codigo", "Nome", "Familia", "Ativo", "GeraGuia" FROM "Convenios"
 WHERE "Codigo" IN ('CVf191c886', 'Particular') ORDER BY "Codigo";

\echo '== O que acontece com cada tabela que guarda o código do convênio =='
-- As tabelas saem do próprio banco. A que não estiver na lista abaixo aparece como NOVA em vez de sumir da conta.
WITH conhecidas(tabela, muda_se, o_que_acontece) AS (VALUES
  ('Pacientes',     'true',
   'MUDA: a ficha passa para o Particular'),
  ('Autorizacoes',  'NOT "Encerrada" AND "DataValidade" >= (now() AT TIME ZONE ''America/Sao_Paulo'')::date',
   'MUDA a que está em vigor; a vencida ou encerrada fica como histórico'),
  ('PrecosConvenio', 'NOT EXISTS (SELECT 1 FROM "PrecosConvenio" d WHERE d."ConvenioCodigo" = ''Particular'' AND d."Ativo")',
   'MUDA se o Particular não tem preço ativo; se tem, vale o dele e o antigo fica'),
  ('RegrasRepasse', 'false', 'FICA: a regra ativa para de alcançar estes pacientes (veja Confira antes)'),
  ('Tributos',      'false', 'FICA: o tributo ativo para de alcançar estes pacientes (veja Confira antes)'),
  ('GlosasDoConvenioNoMes', 'false', 'FICA: a perda aceita continua no convênio antigo (veja Confira antes)'),
  ('Lancamentos',   'false', 'FICA como histórico: caixa já lançado'),
  ('ItensRepasse',  'false', 'FICA como histórico: repasse já fechado'),
  ('LotesTiss',     'false', 'FICA como histórico: lote já gerado'),
  ('TransacoesTiss', 'false', 'FICA como histórico: conversa com a operadora'),
  ('AutorizacoesTiss', 'false', 'FICA como histórico: pedido de autorização feito')
), contagem AS (
  SELECT t.relname::text AS tabela,
         coalesce(k.o_que_acontece, 'NOVA: este script não a conhece; veja o que ela guarda antes de juntar') AS o_que_acontece,
         -- query_to_xml conta numa tabela cujo nome só se sabe agora, sem criar função nem tabela temporária.
         query_to_xml(format(
           'SELECT count(*) FILTER (WHERE x."ConvenioCodigo" = ''CVf191c886'') AS antigo,
                   count(*) FILTER (WHERE x."ConvenioCodigo" = ''CVf191c886'' AND (%s)) AS mudam,
                   count(*) FILTER (WHERE x."ConvenioCodigo" = ''Particular'') AS oficial
              FROM %s x', coalesce(k.muda_se, 'false'), t.oid::regclass), false, false, '') AS n
    FROM pg_attribute a
    JOIN pg_class t ON t.oid = a.attrelid AND t.relkind IN ('r', 'p')
    LEFT JOIN conhecidas k ON k.tabela = t.relname
   WHERE a.attname = 'ConvenioCodigo' AND NOT a.attisdropped AND t.relnamespace = 'public'::regnamespace
), numeros AS (
  SELECT tabela, o_que_acontece,
         (xpath('//antigo/text()',  n))[1]::text::bigint AS antigo,
         (xpath('//mudam/text()',   n))[1]::text::bigint AS mudam,
         (xpath('//oficial/text()', n))[1]::text::bigint AS oficial
    FROM contagem
)
SELECT tabela, antigo AS com_o_antigo, mudam, antigo - mudam AS ficam, oficial AS com_o_particular, o_que_acontece
  FROM numeros
 ORDER BY left(o_que_acontece, 4) = 'NOVA' DESC, left(o_que_acontece, 4) = 'MUDA' DESC, tabela;

-- A tabela das glosas nasceu no PR 112: num banco sem ela, a conta é zero.
SELECT to_regclass('public."GlosasDoConvenioNoMes"') IS NOT NULL AS tem_glosas \gset

\echo '== Confira antes: o que muda para estes pacientes sem o botão avisar =='
WITH pendencias(onde, quantos, o_que_fazer) AS (
  SELECT 'Regra de repasse ativa', count(*),
         'Repasse passa a seguir a regra do Particular. Confira os Valores do repasse de cada profissional'
    FROM "RegrasRepasse" WHERE "ConvenioCodigo" = 'CVf191c886' AND "Ativa"
  UNION ALL
  SELECT 'Tributo ativo', count(*), 'O tributo deixa de incidir. Cadastre-o no Particular, se ainda valer'
    FROM "Tributos" WHERE "ConvenioCodigo" = 'CVf191c886' AND "Ativo"
\if :tem_glosas
  UNION ALL
  SELECT 'Perda aceita em vigor', count(*), 'A perda fica no convênio antigo. Desfaça-a antes, se foi engano'
    FROM "GlosasDoConvenioNoMes" WHERE "ConvenioCodigo" = 'CVf191c886' AND "DesfeitaEm" IS NULL
\endif
  UNION ALL
  SELECT 'Profissional que não atende o antigo', count(*),
         'Passa a atender estes pacientes. Marque o Particular no cadastro dele, se for o caso'
    FROM "Profissionais" WHERE "ConveniosNaoAtendidos" LIKE '%CVf191c886%'
  UNION ALL
  -- Só o NOME da configuração: entre elas há a senha do web service, que nunca se imprime.
  SELECT 'Configuração: ' || "Chave", 1, 'Vale só para o código antigo. Refaça no Particular, se ainda valer'
    FROM "Configuracoes" WHERE "Chave" LIKE '%:CVf191c886' OR "Valor" LIKE '%CVf191c886%'
  UNION ALL
  SELECT 'Guia: o antigo gera e o Particular não', count(*), 'As próximas sessões destes pacientes deixam de gerar guia'
    FROM "Convenios" v
    LEFT JOIN "Convenios" p ON p."Codigo" = 'Particular'
   WHERE v."Codigo" = 'CVf191c886' AND v."GeraGuia" AND NOT coalesce(p."GeraGuia", false)
)
SELECT onde, quantos, o_que_fazer FROM pendencias WHERE quantos > 0 ORDER BY onde;

ROLLBACK;
\echo '(só leitura: nada foi gravado)'

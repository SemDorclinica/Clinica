-- #15 rodada 3: preços da Unimed Padrão e guias de Amil, Petrobras e Unimed Intercâmbio.
-- SÓ HOMOLOGAÇÃO (clinica_posto_hml_*). NUNCA rodar na produção. Pacientes fictícios.
-- Repetível: não duplica (guarda pelo nome do paciente / convênio+tipo). Substitui a semente de Eletro R$ 350.
-- Volta (no fim do arquivo).
BEGIN;
INSERT INTO "PrecosConvenio" ("ConvenioCodigo","Tipo","Valor","Ativo","Observacoes","CriadoEm","CriadoPor")
SELECT 'UnimedPadrao', t, v, true, 'Semente de homologação (#15)', now(), 'raio-x-do-codigo'
FROM (VALUES ('Acupuntura',106.33),('Eletroacupuntura',243.67)) AS x(t,v)
WHERE NOT EXISTS (SELECT 1 FROM "PrecosConvenio" p WHERE p."ConvenioCodigo"='UnimedPadrao' AND p."Tipo"=x.t);

INSERT INTO "Pacientes" ("Nome","Convenio","PossuiApp","Sexo","Categoria","ModalidadePreferida","ConvenioCodigo","SexoAConferir")
SELECT n,c,false,'Feminino','Amarela',m,c,false
FROM (VALUES ('HML Semente Eletro Ficticia','UnimedPadrao','AcupunturaComEletro'),
             ('HML Semente Amil Ficticia','Amil','AcupunturaSimples'),
             ('HML Semente Petrobras Ficticia','Petrobras','AcupunturaSimples'),
             ('HML Semente Intercambio Ficticia','UnimedIntercambio','AcupunturaSimples')) AS v(n,c,m)
WHERE NOT EXISTS (SELECT 1 FROM "Pacientes" p WHERE p."Nome"=v.n);

INSERT INTO "Atendimentos" ("PacienteId","Data","Modalidade","Categoria","ModalidadeCodigo","LancadoEm","LancadoPor","RealizadoEm","Observacoes")
SELECT p."Id", DATE '2026-12-15', m, 'Amarela', m, now(), 'raio-x-do-codigo', now(), 'Semente de homologação (#15)'
FROM "Pacientes" p JOIN (VALUES ('HML Semente Eletro Ficticia','AcupunturaComEletro'),('HML Semente Amil Ficticia','AcupunturaSimples'),
 ('HML Semente Petrobras Ficticia','AcupunturaSimples'),('HML Semente Intercambio Ficticia','AcupunturaSimples')) v(n,m) ON v.n=p."Nome"
WHERE NOT EXISTS (SELECT 1 FROM "Atendimentos" a WHERE a."PacienteId"=p."Id" AND a."Observacoes"='Semente de homologação (#15)');

-- 1º código (acupuntura) de cada sessão
INSERT INTO "Codigos" ("AtendimentoId","Tipo","Ordem","DataPrevistaFaturamento","FormaObtencao","Status","Descricao","Glosa","DataBaixa","NumeroGuiaReal")
SELECT a."Id",'Acupuntura','Primeiro',DATE '2026-12-15','NaoAplica','Baixado','Semente de homologação (#15)','',DATE '2026-12-15','HML-SEED-'||a."Id"
FROM "Atendimentos" a WHERE a."Observacoes"='Semente de homologação (#15)'
AND NOT EXISTS (SELECT 1 FROM "Codigos" c WHERE c."AtendimentoId"=a."Id");
-- 2º código (eletro) obtido e baixado, só na sessão com eletro
INSERT INTO "Codigos" ("AtendimentoId","Tipo","Ordem","DataPrevistaFaturamento","FormaObtencao","Status","Descricao","Glosa","DataBaixa","NumeroGuiaReal","UsuarioBaixa")
SELECT a."Id",'Eletroacupuntura','Segundo',DATE '2026-12-16','Sistema','Baixado','Semente de homologação (#15)','',DATE '2026-12-16','HML-SEED-ELETRO-'||a."Id",'raio-x-do-codigo'
FROM "Atendimentos" a WHERE a."Observacoes"='Semente de homologação (#15)' AND a."ModalidadeCodigo"='AcupunturaComEletro'
AND NOT EXISTS (SELECT 1 FROM "Codigos" c WHERE c."AtendimentoId"=a."Id" AND c."Tipo"='Eletroacupuntura');
COMMIT;
-- Volta: DELETE FROM "Codigos" WHERE "Descricao"='Semente de homologação (#15)';
--        DELETE FROM "Atendimentos" WHERE "Observacoes"='Semente de homologação (#15)';
--        DELETE FROM "Pacientes" WHERE "Nome" LIKE 'HML Semente % Ficticia';
--        DELETE FROM "PrecosConvenio" WHERE "Observacoes"='Semente de homologação (#15)';

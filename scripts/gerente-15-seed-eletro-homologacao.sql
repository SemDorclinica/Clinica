-- #15 F1: preço da Eletroacupuntura nas Unimed (R$ 350,00). SÓ HOMOLOGAÇÃO. NUNCA rodar na produção.
-- Premissa a confirmar com o Lucas: 350,00 é o valor do item eletro (2º código); se for o da sessão
-- inteira, o item eletro vale 243,67 (350,00 - 106,33 da acupuntura). Editável no cadastro de preços.
-- Sintaxe ainda não executada em Postgres. Repetível: não duplica.
INSERT INTO "PrecosConvenio" ("ConvenioCodigo","Tipo","Valor","Ativo","Observacoes","CriadoEm","CriadoPor")
SELECT c, 'Eletroacupuntura', 350.00, true, 'Semente de homologação (#15)', now(), 'raio-x-do-codigo'
FROM (VALUES ('UnimedPadrao'),('UnimedIntercambio')) AS v(c)
WHERE NOT EXISTS (SELECT 1 FROM "PrecosConvenio" p WHERE p."ConvenioCodigo" = v.c AND p."Tipo" = 'Eletroacupuntura');
-- Volta: DELETE FROM "PrecosConvenio" WHERE "Observacoes" = 'Semente de homologação (#15)';

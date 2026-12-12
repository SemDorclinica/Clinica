-- O MÍNIMO DA GESTÃO WEB (dez/2026, X2-D1): roda DEPOIS do papel-gestao.sql, como o dono das tabelas ou
-- o postgres, no banco da clínica. Na homologação, o instalar-gestao-hml.sh troca o nome do papel (sed) e
-- o roda sempre; na PRODUÇÃO ele só roda com o OK do dono (deploy/gestao/producao-privilegio-minimo.sh).
--
-- O papel-gestao.sql dá SELECT, INSERT, UPDATE e DELETE em TODA tabela e depois tira o que é prova
-- (auditoria, raízes clínicas, histórico). Aqui sai o resto do que a gestão não usa:
--   1. DELETE só nas tabelas que o código alcançável pela gestão apaga: Remove/RemoveRange/ExecuteDelete
--      do ClinicaRepositorio, do EntradaNoCrmService e do AdministracaoDoSegundoFator, as coleções que o
--      EF apaga por órfã (ItensModelo, ItensPrescricaoInterna, PontosMapa, ValoresCampoPersonalizado) e
--      os dependentes em cascata delas que o EF pode estar rastreando. A cascata de chave estrangeira do
--      BANCO roda com o dono da tabela, não com este papel: o que só o banco apaga não precisa de DELETE.
--      O teste GestaoPrivilegioMinimoTests confere a lista contra o código (um Remove novo reprova).
--   2. As tabelas do posto que só o tablet e a Assinaturas.Api gravam ficam SÓ LEITURA para a gestão.
--   3. Sessões do tablet: a gestão lê e REVOGA (UPDATE); não cria nem apaga.
-- Tabela que uma migration criar depois nasce com SELECT, INSERT, UPDATE e DELETE (privilégio padrão do
-- papel-gestao.sql): quem a criar decide se ela entra na lista 1 ou ganha um REVOKE aqui.
-- Pode rodar de novo. Desfazer: na homologação, rodar o papel-gestao.sql de novo; na produção, o arquivo
-- de GRANTs que o producao-privilegio-minimo.sh fotografa antes de aplicar.
REVOKE DELETE ON ALL TABLES IN SCHEMA public FROM "clinica-gestao";
GRANT DELETE ON "Agendamentos", "ArquivosResultadoExame", "Atendimentos", "Autorizacoes", "BilhetesEntradaCrm",
  "BloqueiosAgenda", "ChecagensPrescricao", "Codigos", "CodigosRecuperacaoPortal", "Consultas",
  "ConsumosPacote", "ContatosCampanha", "Convenios", "EscutasPosSessao", "Especialidades", "ExigenciasTermo",
  "GuiasTissConsulta", "ItensDocumento", "ItensEstoque", "ItensModelo", "ItensPrescricaoInterna",
  "ListaEspera", "MapasCorporais", "Metas", "Modalidades", "ModelosDocumento", "ModelosEvolucao",
  "MovimentosEstoque", "Orcamentos", "Pacientes", "PacientesFotos", "PacotesCatalogo", "PacotesPaciente",
  "PontosMapa", "PontosProtocolo", "PrecosConvenio", "PrecosParticular", "ProblemasPaciente", "Profissionais",
  "ProtocolosCorporais", "RegrasRepasse", "RepassesApurados", "Salas", "SegundoFatorPortal", "TaxasCartao",
  "Tributos", "Usuarios", "ValoresCampoPersonalizado" TO "clinica-gestao";
REVOKE INSERT, UPDATE, DELETE ON "OperacoesClinicasTablet", "OperacoesAssinaturaTablet", "ColetasTablet",
  "ViasAssinadasPaciente", "EdicoesEnfermagemTablet", "ModelosEvolucaoEnfermagem", "CertificadosA1" FROM "clinica-gestao";
REVOKE INSERT, DELETE ON "SessoesTablet" FROM "clinica-gestao";

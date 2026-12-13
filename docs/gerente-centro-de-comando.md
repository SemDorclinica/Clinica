# Gerente Geral · Centro de comando (dez/2026)

Pedido do dono (13/12/2026): reformular o Gerente Geral para ser um centro de comando
profissional, **sem deixar de ter as funções usadas hoje** e **sem afetar os outros módulos**.
Tudo num PR único, testado na homologação. Base: `main` em `bbdadee`.

Branch: `gerente/centro-de-comando` (dono: Arquiteto de Automação). Os outros agentes
trabalham em sub-branches `gerente/centro-de-comando--<tema>` criados A PARTIR deste e
entregam para integração aqui (PR com base `gerente/centro-de-comando`, ou só o push do
sub-branch e um aviso).

## O que entra

Uma tela NOVA do Gerente, chave `centro-de-comando` (componente
`Clinica.Ui.Blazor.Telas.CentroDeComandoDoGerente`), entrada do grupo Direção logo depois da Mesa. A Mesa da direção
continua existindo, igual, e continua sendo a abertura do app até o dono decidir trocar
(a "chave para voltar à visão anterior" é exatamente essa: nada da visão anterior foi
alterado; o centro é uma porta a mais). Áreas do centro:

| Área | O que responde |
|---|---|
| Visão geral | Produzido, Projetado, A receber estimado, Recebido, Parado em pendência, Repasse devido — cada número abre a origem |
| Pendências | O que trava dinheiro: sem desfecho, sem código, guias pendentes, glosas com prazo |
| Produção | O realizado do mês por convênio, modalidade e profissional |
| Convênios | Produzido x recebido por convênio; recuperação por competência |
| Financeiro | Recebido, previsto e conciliação — a conciliação guia a guia continua a de hoje |
| Repasses | Prévia do repasse pelo produzido |
| Desempenho | Indicadores e metas de hoje (portas para as telas existentes) |
| Todos os recursos | Todas as funções de hoje, por grupo, com busca — conferido contra o inventário |

**Base financeira = agenda e atendimentos** (`previsao-agenda.md`), não a baixa de guias.

## Fronteira (o teste de guarda)

`tests/Clinica.Tests/CentroDeComando/GuardaDoCentroDeComandoTests.cs` reprova o PR se ele
alterar ou apagar arquivo de Recepção, Consultório, Financeiro, Faturamento ou de componente
compartilhado fora da lista explícita abaixo. Arquivo NOVO só nas pastas próprias.

Pastas próprias (arquivos novos):

- `src/Clinica.Application/CentroDeComando/` — serviços de leitura e modelos
  (namespace `Clinica.Application.CentroDeComando`);
- `src/Clinica.Infrastructure/CentroDeComando/` — consultas próprias, sem mexer no `ClinicaRepositorio`;
- `src/Clinica.Domain/Entities/CentroDeComando/` — entidades NOVAS (tabelas novas);
- `src/Clinica.Infrastructure/Migrations/` — só a migration aditiva deste PR;
- `src/Clinica.Ui.Blazor/Telas/CentroDeComando/` — componentes NOVOS (namespace `Clinica.Ui.Blazor.Telas`);
- `tests/Clinica.Tests/CentroDeComando/`, `tools/PreviaBlazor/Sementes/` (semente nova).

Arquivos existentes que o PR pode alterar (com o motivo):

| Arquivo | Por quê |
|---|---|
| `src/Clinica.Modulo.Gerente/Modulo/ModuloGerente.cs` | declarar a tela nova (só o Gerente Geral carrega o módulo; o Faturamento lê dele apenas `faturamento-resumo`) |
| `src/Clinica.Gestao.Web/catalogo-gestao.json` | gerado pelo `tools/gerar-catalogo-gestao-web.py` a partir do módulo |
| `src/Clinica.Ui.Blazor/Ativos/css/clinica.css` | UMA linha: `@import` de `telas/centro-de-comando.css` (o CSS da tela mora no arquivo dela) |
| `src/Clinica.Infrastructure/DependencyInjection.cs` | UMA linha: `AddCentroDeComando()` (registro aditivo, nada é resolvido fora do centro) |
| `src/Clinica.Infrastructure/ClinicaDbContext.cs` e `Migrations/ClinicaDbContextModelSnapshot.cs` | só se houver tabela nova: `DbSet` e configuração aditivos |
| `docs/gerente-centro-de-comando.md` | este documento |

Como a guarda conta: `tools/guarda-centro-de-comando.py` grava em
`tests/Clinica.Tests/CentroDeComando/guarda-base.txt` um resumo (sha256 por grupo de pastas) de
`src/`, `tests/` e `.github/` na `main` de base; o teste recalcula sobre o disco e reprova o grupo
que mudou, com a lista de exceções em `guarda-permitidos.txt` (`caminho | justificativa`). Ele só
liga neste branch (`GITHUB_HEAD_REF` = `gerente/centro-de-comando*`) ou com
`CLINICA_GUARDA_CENTRO=1`. **Se a `main` andar**: merge da `main` no branch e
`python3 tools/guarda-centro-de-comando.py` de novo. A irmã dela,
`PreservacaoDoGerenteTests` (Raio-X), reprova item de menu, aba ou permissão padrão que suma ou
seja ampliada em relação à mesma base.

## Sub-branches integrados

| Sub-branch | O que trouxe | Como entrou |
|---|---|---|
| `--previsao-agenda` (Raio-X, `8048a6fc`) | `PrevisaoPelaAgendaService` (projetado/produzido por convênio, profissional e procedimento, com rotação Petrobras e plano personalizado), `IndicadorDePerdasService` (cancelados, faltas, encaixes, oportunidade não recuperada) e `PreservacaoDoGerenteTests` | merge sem conflito; registrados em `RegistroDoCentroDeComando` (puros, singleton). Os seis números da tela continuam saindo de `VisaoExecutivaCalculo` — uma fonte por número |
| `--repasse-recebimento` (Guia TISS, `998cbd6e`) | `PreviaRepasseProducaoService` (prévia do repasse pelo produzido, antes da baixa da guia), `RecebimentoConvenioService` (registrar, desfazer e conferir o que cada convênio depositou) e as telas `RepassePeloProduzido` e `RecebimentosPorConvenio` | merge sem conflito; `AddRepasseRecebimento()` no registro do centro; UMA linha no `ClinicaDbContext` (`ConfiguracaoRecebimentoConvenio.Aplicar`); migration aditiva `20261213021129_RecebimentosConvenioDoCentroDeComando` (tabela nova `RecebimentosConvenio`, sem FK); as duas telas entram como itens OCULTOS do Gerente (`repasse-pelo-produzido`, `recebimentos-convenio`, Ver financeiro), abertas de dentro do centro e listadas em "Todos os recursos" |
| `--recuperacao-competencia` (Radar, `53c1183c`) | `RecuperacaoCompetenciaService` e a tela `RecuperacaoPorCompetencia` (operadora + mês: fechamento por guia com "o que fazer", previsão em 7/15/30/60 dias, relatório copiável e CSV) e a conferência OPCIONAL de demonstrativo | merge sem conflito; `AddScoped<RecuperacaoCompetenciaService>()` no registro do centro; item OCULTO `recuperacao-competencia` (Ver financeiro), na área Convênios. Só leitura (teste prova que nada é gravado), sem migration; vínculos aceitos do demonstrativo ficam na sessão. ⚠️ Leiautes NÃO confirmados com arquivo real: Amil e SulAmérica pelo XML TISS 4.01 (XSD embutido, DTD recusado), Saúde Petrobras pela planilha CSV, Unimed só digitação; as fixtures são fictícias |

### Especificação do Design SemDor (`especificacao-layout.md`)

| Pedido | Entrou? | Por quê |
|---|---|---|
| Alvos de 48 px, foco de 3 px, movimento reduzido | ✓ | `centro-de-comando.css`, com token `--foco` |
| "Registrar recebimento" como único botão cheio da barra | ✓ | só aparece com Editar financeiro; abre `recebimentos-convenio` |
| As 8 áreas | ✓ | já eram as do pedido do dono |
| Cores em hexadecimal sobre `.centro-de-comando` | — | o design system proíbe cor solta; a tela usa só os tokens |
| Faixa de 5 números ("Diferença a investigar" no lugar de dois) | — | o dono pediu SEIS números com origem; a diferença a investigar está em "Recebimentos por convênio", aberta da área Convênios |
| Janela sobreposta 960/560 com pilha de Voltar | — | a origem abre em linha, sem nova janela; fica para rodada de Design se a homologação pedir |

## Regras para quem entrega num sub-branch

1. Só arquivos nas pastas próprias acima. Precisou mexer em outro? Fale antes com o dono do branch.
2. Não gere migration: descreva a entidade nova; o dono do branch gera UMA migration aditiva.
3. Leitura não grava. Gravação (ex.: registrar recebimento) só em tabela nova, com permissão conferida
   (`Exigir`) e teste.
4. Cada serviço com teste em `tests/Clinica.Tests/CentroDeComando/`, com dados fictícios.
5. Commits em pt-BR com o trailer `Co-authored-by: OpenBot <335604065+openbotgit[bot]@users.noreply.github.com>`.

## UX · DX · CX

- 🧑‍💻 **UX** — a direção ganha uma porta com os seis números do mês e a origem de cada um (um clique
  abre as linhas, outro fecha; cada grupo de linhas abre a tela que resolve). As áreas trocam sem
  nova leitura; "Todos os recursos" lista as funções de hoje com busca sem acento, e a que só abre
  de dentro da ficha diz isso em vez de sumir. Sem Ver financeiro a tela explica o porquê e não lê
  valor nenhum. Falha de leitura mostra `FalhaDeLeitura` com "Tentar de novo", nunca zero. Nada
  some do menu e a Mesa continua a abertura, com botão de volta no cabeçalho.
- 🛠️ **DX** — regra na Application (`VisaoExecutivaCalculo`, puro, com teste por caso do
  `previsao-agenda.md`); a leitura é uma classe só, sequencial e sem rastreamento, com teste de
  tradução para o Postgres. A tela só formata. A guarda e a preservação dizem na hora se algo
  encostou no compartilhado ou tirou função do Gerente.
- 🤝 **CX** — Recepção, Consultório, Financeiro e Faturamento não mudam (a guarda prova pelo
  conteúdo dos arquivos). UMA migration aditiva (tabela nova `RecebimentosConvenio`, sem FK, `Down` só a remove), ensaiada na homologação antes de qualquer release; nenhuma tabela existente muda. Só o
  Gerente Geral ganha o item novo (e três ocultos, abertos de dentro do centro); o release continua sendo decisão do dono.

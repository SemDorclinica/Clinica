# Gerente Geral · Centro de comando (dez/2026)

Pedido do dono (13/12/2026): reformular o Gerente Geral para ser um centro de comando
profissional, **sem deixar de ter as funções usadas hoje** e **sem afetar os outros módulos**.
Tudo num PR único, testado na homologação. Base: `main` em `bbdadee`.

Branch: `gerente/centro-de-comando` (dono: Arquiteto de Automação). Os outros agentes
trabalham em sub-branches `gerente/centro-de-comando--<tema>` criados A PARTIR deste e
entregam para integração aqui (PR com base `gerente/centro-de-comando`, ou só o push do
sub-branch e um aviso).

## O que entra

Uma tela NOVA do Gerente, `centro-de-comando`, primeira entrada da Direção. A Mesa da direção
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
| `src/Clinica.Infrastructure/DependencyInjection.cs` | UMA linha: `AddCentroDeComando()` (registro aditivo, nada é resolvido fora do centro) |
| `src/Clinica.Infrastructure/ClinicaDbContext.cs` e `Migrations/ClinicaDbContextModelSnapshot.cs` | só se houver tabela nova: `DbSet` e configuração aditivos |
| `docs/gerente-centro-de-comando.md` | este documento |

## Regras para quem entrega num sub-branch

1. Só arquivos nas pastas próprias acima. Precisou mexer em outro? Fale antes com o dono do branch.
2. Não gere migration: descreva a entidade nova; o dono do branch gera UMA migration aditiva.
3. Leitura não grava. Gravação (ex.: registrar recebimento) só em tabela nova, com permissão conferida
   (`Exigir`) e teste.
4. Cada serviço com teste em `tests/Clinica.Tests/CentroDeComando/`, com dados fictícios.
5. Commits em pt-BR com o trailer `Co-authored-by: OpenBot <335604065+openbotgit[bot]@users.noreply.github.com>`.

## UX · DX · CX

- **UX** — a direção ganha uma porta com os seis números do mês e a origem de cada um; nada some
  do menu, a Mesa continua a abertura.
- **DX** — peças novas em pastas próprias; o teste de guarda diz na hora se algo encostou no
  compartilhado.
- **CX** — risco zero para Recepção, Consultório, Financeiro e Faturamento (os binários deles não
  mudam de comportamento); a migration é só aditiva.

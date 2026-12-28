# Gerente v2: lacunas de gestão (dez/2026)

Pesquisa rápida (cerca de 15 min) de indicadores e funções de gestão em Salte, Amplimed, Feegow,
iClinic e materiais de referência do setor, comparadas ao que já existe nas telas de Gestão.
Fontes consultadas: blog de Salte (indicadores de gestão de clínica), iClinic e Feegow (indicadores de
desempenho), Amplimed (indicadores e produtividade). Os sites das plataformas não descrevem telas com
detalhe, então "quem tem" vem dos artigos delas.

## Tabela

| Função / indicador | Quem tem (referência) | Temos? | Esforço |
|---|---|---|---|
| Taxa de faltas (no-show) | iClinic, Feegow, Salte (meta comum abaixo de 10%) | Sim: Indicadores (faltas e no-show por profissional) | — |
| Ocupação da agenda | iClinic, Amplimed, Salte | Sim: Indicadores e Agenda > Ocupação | — |
| Orçamento / teto de despesa por categoria (previsto × realizado) | Salte, Amplimed | Sim: Resultado do mês > Teto de gasto | — |
| Produtividade por profissional | Amplimed, iClinic | Sim: Indicadores | — |
| Retenção de pacientes (quem voltou) | Feegow, iClinic (retorno) | **Não** | Médio. Feito agora |
| Abandono de tratamento (sem sessão há X dias) | Feegow (permanência) | **Não** | Médio. Feito agora |
| Ticket médio por atendimento | Salte, iClinic | **Não** | Médio. Feito agora |
| LTV por paciente | Feegow, Salte (conceito geral) | **Não** | Médio. Feito agora (janela de 24 meses) |
| Margem de contribuição por sessão | Salte | Sim: Margem por sessão | — |
| Resultado do mês por categoria | Salte, Amplimed | Sim: Resultado do mês (caixa e competência) | — |
| DRE gerencial: produzido (atendimento × tabela), repasse, despesas, resultado | Salte | Sim, desde esta etapa: bloco Gestão pelo atendimento em Resultado do mês (sem insumo e taxa de convênio, que ficam na Margem por sessão) | Médio. Feito |
| DRE: despesas por categoria (competência) e ponto de equilíbrio em sessões (despesas ÷ margem média por sessão) | Salte | Sim, no mesmo bloco Gestão pelo atendimento; despesas da competência, mesma leitura do Teto de gasto | Baixo. Feito |
| Faltas por convênio (taxa de falta do pagador) | Feegow, Salte | Sim: Indicadores > Atendidos por convênio ganha Faltas e Taxa de falta (mesmo pagador da sessão; cancelamento avisado fica de fora). Sem migration | Baixo. Feito |
| Inadimplência do particular, contas a pagar, aniversariantes | Salte, Amplimed | Já respondidos: Contas a pagar/receber > Em aberto (o filtro Mostrar separa a pagar e a receber) e Mesa (vencidas e a vencer; a Mesa leva a Quem me deve, que desde 21/12/2026 não está no menu), Campanhas / relacionamento | — |
| Contas a pagar dos próximos 7 e 30 dias | Salte | Já respondido: Contas a pagar/receber > Em aberto (Mostrar: só a pagar) tem o Horizonte (7, 15, 30, 60 e 90 dias); o cartão "A pagar a vencer" é o total da janela de hoje até o horizonte, com o vencido fora (o vencido tem o próprio cartão). Não houve código novo | — |
| Ocupação por sala | Amplimed | Sim, desde esta etapa: bloco Ocupação por sala em Indicadores (dias com agenda × jornada × capacidade) | Baixo. Feito |
| Percentual de glosa | iClinic, Salte (meta abaixo de 5%) | Sim: Guias e Glosas | — |
| NFS-e, link de pagamento, agendamento online | Salte | Não (depende de integração externa) | Alto, fora deste escopo |

## UX

A pergunta de cada aba continua sendo uma só. A Saúde dos pacientes responde "quem está voltando e
quem sumiu" na Visão geral, com a mesma barra de mês e prazo que as outras telas usam. O prazo de
abandono é escolhido na própria tela (30, 60, 90 ou 180 dias), com padrão de 60 dias, e a tela diz
o prazo que está em uso. Quem tem horário marcado depois de hoje não entra na lista de abandono.
A lista mostra 10 pacientes, os que saíram há menos tempo, e cada linha leva à ficha.

## DX

A conta mora em `SaudeDosPacientesNaTela` (Application, pura, com teste). A leitura fica em
`SaudeDosPacientesService`, que só usa consultas já existentes do repositório: agendamentos para leitura,
códigos do período, preços do convênio e lançamentos do balcão. Nenhuma tabela nova, nenhuma migration.
Os testes cobrem os casos de borda (base vazia, mês sem preço, sessão futura, horário marcado, prazo
fora da faixa) e a leitura executa contra o SQLite dos testes.

## CX

Os números não dependem de guia, então a clínica vê retenção e ticket no mesmo dia do atendimento. Não
há cálculo escondido: a tela diz de onde vem cada número, que o ticket e o LTV usam o preço da tabela e
que a sessão sem preço fica "a apurar" e não vira zero. O LTV é receita observada em 24 meses, não
projeção, e a tela avisa que quem começou há pouco tem LTV baixo. Nenhum dado sai da clínica.

## Próximos passos

1. Marcar no cadastro de categoria quais despesas são fixas. Hoje o ponto de equilíbrio usa todas as
   despesas do mês, e a tela diz isso.
2. Jornada própria por sala, se a clínica passar a cadastrar (hoje a base usa a jornada padrão da clínica).
3. Na prévia, o repasse ficou quase igual ao produzido porque as sessões de exemplo quase não têm preço
   de tabela. Vale conferir com dados reais antes de tomar decisão sobre o número.

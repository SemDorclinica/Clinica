# Gerente v2: roteiro de homologação (dez/2026)

Roteiro para homologar a Gestão nova com o usuário `hml.gerente.teste`. Para cada aba, o caminho,
um número real da clínica para conferir, o que NÃO pode aparecer e o risco conhecido. Os commits
citados são da branch `agentes/raio-x-do-codigo/gerente-v2` (desde `bc03d39b`); os que ainda não
estão nela são marcados como pendentes.

Regra que atravessa tudo: o número da Gestão sai do ATENDIMENTO e do preço dele. A guia não é base
de valor em nenhuma aba. Os nomes de setor e de aba abaixo são os do `NavegacaoGerenteV2.Mapa`
(`src/Clinica.Desktop.Shell/Modulos/NavegacaoGerenteV2.cs`); a tela de cada aba é a da foto em
`docs/mockups/gerente-v2-etapa-b/`.

## Visão geral

**Mesa** (`Visão geral > Mesa`, commits `860d0954`, `f17ec13b`, `5e26b831`)
- Conferir (21/12/2026): a régua abre em "Previsão de recebimento em {mês}", com particular e convênio e o
  que já entrou. Não há cartão de guias nem alerta de glosa; a pauta diz o setor (Contas a pagar/receber...).
- Número real: some o que entrou no mês e o particular que ainda vence até o fim do mês; some o convênio pelos
  atendimentos × tabela cujo prazo cai neste mês e compare com a régua.
- Não deve aparecer: "baixada", "validado (baixada)", "guia sem receita" ou alerta de prazo de guia.
- Risco: o cartão depende da lista de Pendências; se ela falhar, o cartão mostra falha sozinho.

**Saúde dos pacientes** (`Visão geral > Saúde dos pacientes`, commits `dc115e12`, `d1dee49e`)
- Conferir: a "Retenção" e o "Sem retorno" com um paciente que você sabe que sumiu (confira a data da última sessão na ficha).
- Número real: o "Ticket médio" do mês = receita do atendimento ÷ atendimentos com preço, no mês escolhido;
  confira com um mês fechado. O "LTV por paciente" usa a mesma base.
- Não deve aparecer: "guia" em nenhum número; sessão sem preço fica "a apurar", nunca zero.
- Risco: o LTV lê 24 meses de sessões; numa clínica grande pode demorar. Não medi tempo aqui.

**Indicadores** (`Visão geral > Indicadores`, commits `bc9b4cf4`, faltas por convênio em `68dfe2dc` e
`157309f1`, já nesta branch)
- Ocupação por sala: confira uma sala com a agenda do mês. Coluna "Dias com agenda" tem que bater
  com os dias em que a sala aparece na Agenda. A ocupação é sobre a jornada padrão × capacidade da sala
  (a tela diz isso no subtítulo); sala sem jornada própria usa a da clínica.
- Faltas por convênio: na tabela da aba, conte as faltas de um convênio na agenda do mês e
  compare com a coluna Faltas. A taxa é faltas ÷ (atendidos + faltas); cancelamento avisado não entra.
- Não deve aparecer: traço (—) vira zero em sala ou convênio sem horário fechado.
- Risco: o convênio da falta é o da ficha de hoje, não o da data do horário.

## Contas a pagar/receber, Agenda, Estoque

Sem mudança desta noite de conteúdo; só o contador da barra (ver "Barra do topo"). Homologue como
antes, sem nada novo a conferir. Os setores são `Contas a pagar/receber` (desde 21/12/2026, à tarde, o que
era `Entradas` e `Saídas`), `Agenda` e `Estoque e compras`; `Guias` saiu em 21/12/2026.

## Convênios

**Rentabilidade** (`Convênios > Rentabilidade`, commits `53cb48c1`, `3bc3f2a7`)
- Conferir: o recebido de um convênio no mês é o que foi registrado em Demonstrativos (`Convênios > Demonstrativos`), não a baixa de guia.
- Número real: some o previsto (tabela × atendimentos) de um convênio e compare com a coluna do previsto.
- Não deve aparecer: "baixada" ou "guia recebida" como base do recebido.
- Risco: a leitura do pagamento agora é a mesma da Previsão; se um pagamento foi lançado no mês
  errado, a rentabilidade mostra o mês errado.

## Equipe e repasse

**Repasse do mês** (`Equipe e repasse > Repasse do mês`, commits `de3bf95c`, `f3936125`, `ec93e21c`)
- Conferir: escolha um profissional, conte as sessões realizadas do mês na Agenda e compare com a
  coluna Sessões. A base é a tabela do convênio (eletro incluída) e o particular pelo que entrou.
- Número real: repasse = base × regra; confira a regra em "Regras de repasse".
- Não deve aparecer: a palavra "guia" como base; "Repasses" por guia não existe aqui (segue no Financeiro).
- Risco: "Apurar" grava a saída prevista no caixa; a apuração recusa o mês se alguma sessão já entrou num
  fechamento por guia. Teste Apurar e Cancelar com uma linha só.

**Regras de repasse** (`Equipe e repasse > Regras de repasse`, commits `08ffcb12`, `a153df01`, `92593332`, `c1eba87c`)
- Conferir: a faixa "Sessões sem regra" conta sessões do mês que não têm regra, por médico, convênio
  e tipo. O chip "Cadastrar regra" abre o formulário já preenchido.
- Número real: a contagem da faixa bate com as sessões do profissional sem regra na Agenda.
- Não deve aparecer: valor "por guia"; a regra e o reajuste são por sessão, com o valor que a regra cadastrada define.
- Risco: a regra e o reajuste viraram por sessão só na Gestão; o Financeiro segue por guia e não muda.

## Resultados e projeções

**Resultado do mês / DRE gerencial** (`Resultados e projeções > Resultado do mês`, commits `cbcce5ae`, `6b6ea541`,
`76383ec7`, `19f91337`, `70249086`, variação `718a3488`, `f455d98b`)
- Bloco "Gestão pelo atendimento": "Produzido pelo atendimento (tabela ou balcão)", "(−) Repasse dos profissionais",
  "Margem de contribuição", "(−) Despesas do mês (competência)" com as categorias, "Resultado de gestão" e
  "Ponto de equilíbrio" (sessões para as despesas do mês).
- Conferir: Produzido = soma da tabela dos atendimentos realizados do mês. Escolha uma sessão e veja o preço da tabela.
- Número real: as despesas por categoria batem com o plano de contas do mês (competência, não caixa).
- Variação: as notas "+12% sobre nov" / "−5% sobre nov" / "igual a nov" comparam com o mês anterior;
  troque o mês com o seletor e confira com o mês anterior.
- Não deve aparecer: nota "∞" ou "0%" quando não há base no mês anterior.
- Risco: o ponto de equilíbrio usa TODAS as despesas do mês, porque o cadastro ainda não marca quais são fixas.
  Base negativa no mês anterior não mostra nota (é a regra escolhida). Na prévia o número sai absurdo
  (1153 sessões) porque os dados de exemplo quase não têm preço; não é defeito de dado real.

**Produção pela tabela** (`Resultados e projeções > Produção pela tabela`, commits `ab0c3d91`, `53971b3a`, `5878f613`, `3bc3f2a7`)
- Conferir: a evolução mês a mês mostra repasse e recebido por mês; compare um mês com a Previsão.
- Número real: o produzido de um mês = soma da tabela das sessões desse mês.
- Não deve aparecer: a Produção de guias no setor Resultados e projeções (ela segue no Financeiro).
- Risco: a evolução de 12 meses lê um mês de cada vez; é a tela mais pesada desta noite. Homologue o
  tempo de abertura com a janela de 12 meses.

**Margem por sessão** (`Resultados e projeções > Margem por sessão`, commit `1abbac40`)
- Conferir: a receita e o repasse de cada sessão vêm dos itens do Repasse do mês, sem rateio.
- Número real: some a receita de uma sessão e veja o repasse dela na aba Repasse do mês.
- Não deve aparecer: o rateio por receita lançada (saiu).
- Risco: o tratamento de sessão sem preço na margem não foi medido aqui; confirme com um mês real.

## Administração

**Documentos emitidos** (`Administração > Documentos emitidos`, commits `869da0f2`, `7e116597`, `d1438025`)
- Conferir: Cancelar pede o motivo na tela (caixa da tela, não a caixa do Windows); desistir não grava.
  Tirar do ar também pede confirmação antes de gravar.
- Não deve aparecer: caixa de diálogo do Windows por cima da tela.
- Risco: a assinatura digital e o SafeID não foram tocados (congelados); não homologue assinatura aqui.

## Barra do topo (todas as telas)

Commits `c50d357b`, `a40ca3c7`, `11b12a3e`.
- Conferir: o setor ativo fica em negrito na pílula azul; contadores acima de 99 mostram "99+"; as abas
  rolam de lado em telas estreitas, sem quebrar linha.
- Conferir também a entrada suave das telas (180 ms) e que a navegação e os contadores não mudaram.
- Número real: o contador de Contas a pagar/receber é o número de contas a receber e a pagar vencidas
  (confira na aba Em aberto).
- Não deve aparecer: aba quebrada em duas linhas em 1024 px.

---

## 🧑‍💻 UX · 🛠️ DX · 🤝 CX

- 🧑‍💻 UX: a gerente vê o número no dia do atendimento; o roteiro manda conferir sempre com um número da
  agenda, não com a tela sozinha.
- 🛠️ DX: as contas novas moram em regras puras com teste (`DreGerencialNaTela`, `VariacaoKpi`,
  `IndicadoresNaTela`, `SaudeDosPacientesNaTela`, `SessoesSemRegraNaTela`); o roteiro só aponta onde elas aparecem.
- 🤝 CX: a clínica homologa com dados reais antes do PR para produção; nada de guia entra como base de valor.

## O que não rodou

- A suíte completa só roda no CI do PR (ela leva cerca de 15 minutos aqui e não foi rodada localmente).
- Postgres local só nas famílias que mexemos nesta noite: IndicadoresNaTela, IndicadoresService,
  PrecoPorProfissionalEConvenios e TelasBlazorAbrem de Indicadores (44/44). As demais (DRE, variação,
  Repasse do mês, Resultado do mês) rodaram só no SQLite; não foram provadas no Postgres.
- Fakes Windows-only não foram compilados aqui; o `compilar-sombra` cobre só o C#, não o XAML.
- A faixa de faltas por convênio (`bb114cea`) estava em `gerente-v2-lacunas`, não nesta branch, no momento
  da escrita deste roteiro.

# Gerente v2: a direção (18/12/2026, PR #108)

Este documento faz duas coisas: diz o que a etapa B entregou e propõe para onde a Gestão vai. As
imagens são da prévia (`tools/PreviaBlazor`, dados fictícios). As propostas usam a moldura e o
`clinica.css` do próprio app. Nenhuma imagem é ilustração.

## A regra que manda em tudo daqui para frente

**O dinheiro da gestão sai do ATENDIMENTO e do preço dele, nunca da guia.** A clínica não tem
faturista para dar baixa e conferir guia (decisão da direção, 18/12/2026). Os números da Gestão
precisam existir no dia em que o atendimento acontece:

- **Previsto** = atendimento × preço da tabela do convênio (ou o preço do particular).
- **Recebido** = o que o convênio pagou **pelo mês de atendimento** (registrado em Demonstrativos)
  mais o que entrou no balcão. A baixa de guia não entra nessa conta.
- **Repasse** = sobre o atendido, fixo por sessão.
- A guia, o lote e o TISS ficam no app **Faturamento** (desde 21/12/2026 o setor Guias saiu da Gestão).
  Nada na Gestão espera por eles.

## O que a etapa B entregou (commits do PR #108)

| Commit | O quê | Onde |
|---|---|---|
| `e3dd5e2` | Contador de pendências por setor (Guias, Convênios), soma no grupo, "99+" | barra da Gestão |
| `ce873ca` | Folgas e férias: o bloqueio de agenda de cada profissional, com as sessões a remarcar | Equipe e repasse |
| `5f55496` | Fornecedores: o que se deve e o que se pagou a cada um, junto com as compras do estoque | Saídas |
| `97dd179` | Fluxo de caixa abre dentro da Projeção 90 dias (um alternador, uma porta) | Resultados |
| `8c0a4a3` | Demonstrativos em Convênios; Regras TISS vai para a Administração | Convênios |
| `f026947` | Contador também em Entradas, Saídas (contas vencidas) e Estoque (repor, lote vencido) | barra da Gestão |
| `7eece1b` | **Demonstrativos pelo atendimento**: o convênio paga o mês e o Recebido da Previsão e da Mesa sai daí | Convênios |

O item 6 (lote com TUSS da eletro vazio e a recusa de 31601014/10101012 digitados à mão) já estava
no código com teste (`GuiaAnsNaBaixaTests`, `TissExportServiceTests`). Não precisou de mudança.

### Demonstrativos: o convênio pagou o que os atendimentos valiam?

![Demonstrativos a 1366](mockups/gerente-v2-etapa-b/demonst-1366.png)

Uma linha por convênio no mês. O previsto é a soma da tabela de cada atendimento. O recebido é o
crédito que a gerente registra em **Registrar pagamento** (valor, dia do crédito, referência). O
crédito fica na competência do mês atendido, então dezembro pago em janeiro continua em dezembro.
O que pagou abaixo do previsto aparece primeiro.

![Registrar pagamento](mockups/gerente-v2-etapa-b/demonst-registrar-1366.png)
![Atendimentos do convênio](mockups/gerente-v2-etapa-b/demonst-aberto-1280.png)
![Demonstrativos a 1024](mockups/gerente-v2-etapa-b/demonst-1024.png)

A **Previsão** usa esse mesmo registro: o pagamento quita primeiro o que está em aberto há mais
tempo, e o previsto não muda. A **Mesa** move o valor de "a apurar" para "recebido". A regra mora
em `DemonstrativosDoMes` e `PrevisaoDeRecebimentoService.PagamentosDoConvenioAsync`, com teste que
compara as três somas.

![Previsão](mockups/gerente-v2-etapa-b/previsao-1366.png)

### Repasse do mês e eletro: sempre atendimento (18/12/2026, noite)

A direção fechou a questão: *"Repasse por atendimento, eletro conta pelo atendimento. Sempre
atendimento, nada de guia."* Na SemDor a guia serve só para cobrar o paciente de trazê-la.

- **Eletro** conta pelo atendimento em todas as contas — Previsão, Demonstrativos, Mesa e repasse.
  Saiu inteira a exigência do 2º código (baixa ou número real): `Obtido`, "Eletro sem 2º código",
  `ItensQueContam`, `EntraNaConta`.
- **Repasse do mês** (aba nova em Equipe e repasse, no lugar de "Repasses", que segue no app do
  Financeiro): por profissional, as sessões do mês, a base (convênio ao preço da tabela, eletro
  incluída; particular pelo que entrou), a regra e o valor. **Apurar** lança a saída prevista no
  caixa; **Cancelar** pede o motivo e desfaz a saída junto. A apuração RECUSA o mês se alguma
  sessão já entrou num fechamento por guia recebida — é a trava contra pagar duas vezes entre os
  dois modelos (o fechamento por guia já recusava período apurado).
- 🧑‍💻 UX: uma tela, um botão por linha, a mesma frase do cálculo no diálogo de confirmação.
  🛠️ DX: `RepasseService.DoMesAsync` escolhe a regra ITEM A ITEM (convênio, tipo, modalidade; o fixo
  paga uma vez por sessão) e `ApurarDoMesAsync` grava; a conta da linha mora em
  `ContaDoRepasseDoMes`, com teste (`RepasseDoConvenioPeloAtendidoTests`). 🤝 CX: o repasse sai do
  que foi atendido, sem esperar convênio nem faturista; o risco de pagar em dobro tem trava no serviço.

- **Jul/2026 da prévia (repasse R$ 1.160 contra produção de R$ 415 antes da correção):** o repasse estava certo, a produção não. A regra paga por sessão (fixa ou % do recebido) mesmo sem preço na tabela. O defeito era de produção: paciente só com o enum do convênio (sem `ConvenioCodigo`) era agrupado por essa chave, mas o preço era buscado pelo código em branco, então toda sessão dele virava "sem preço" (corrigido, com teste). A semente também não tinha tabela para a Unimed; agora tem. Jul passa a R$ 3.527,50 pela tabela, com 5 sessões sem preço.

### Folgas e férias, Fornecedores, Projeção

![Folgas e férias](mockups/gerente-v2-etapa-b/folgas-1366.png)
![Fornecedores](mockups/gerente-v2-etapa-b/fornecedores-1366.png)
![Projeção 90 dias](mockups/gerente-v2-etapa-b/projecao-90.png)
![Fluxo mês a mês a 1024](mockups/gerente-v2-etapa-b/projecao-mes-1024.png)

### O contador da barra

Ele aparece só onde há algo a resolver, e cada número reusa uma regra que já existe:

- **Contas a pagar/receber**: conta a receber mais conta a pagar **vencidas** (`EstaVencido`; a que vence hoje
  não conta). Até 21/12/2026 eram dois números, um em Entradas e outro em Saídas.
- **Guias**: código aberto depois do intervalo da rodada (padrão 10 dias, com carência), glosa com
  recurso que aperta e consulta a vencer. Não conformidade não conta.
- **Convênios**: preço faltando (convênio × tipo) e convênio sem prazo de pagamento.
- **Estoque**: item no mínimo ou abaixo, mais lote com validade vencida.

"Lote enviado sem retorno" e "guia baixada fora de lote" não entraram: o sistema não tem prazo para
eles, e inventar um prazo daria uma garantia que não existe.

## Para onde vamos: três caminhos

O alvo é a Gestão do Salte: finanças, atendimento, relacionamento e WhatsApp no mesmo lugar. Um
agente comparou o Salte e o Amplimed com o nosso código. Já temos repasse, metas, conciliação OFX,
estoque com lote, campanhas, confirmação, NPS, aniversariantes e produção por profissional. Temos em
parte: Pix (sem link de pagamento), resultado do mês (sem DRE por categoria), pacotes (sem conta
corrente do paciente), orçamento (sem aceite) e escala (sem ponto). Não temos: NFS-e, centro de
custo, ticket médio, LTV, agendamento online e senha extra para ação financeira.

| | A. Copiar o Salte inteiro | **B. Gestão pelo atendimento (recomendado)** | C. Só polir o que existe |
|---|---|---|---|
| O que é | Funil de CRM, IA, portal do paciente, NFS-e, link de pagamento | Todo número da Gestão nasce do atendimento × preço; fechar as lacunas de finanças que dependem só disso | Ajustar telas e textos, sem nada novo |
| 🧑‍💻 UX | Muitas telas novas de uma vez; a gerente aprende tudo junto | Os números aparecem no dia do atendimento; cada tela responde uma pergunta | Nada novo para aprender, e os números continuam esperando a baixa |
| 🛠️ DX | Integrações externas (prefeitura, PSP de pagamento, IA), muito código novo | Reusa os serviços que já existem (tabela de preço, lançamentos, agenda); sem tabela nova | Baixo custo, sem ganho de produto |
| 🤝 CX | Custo e risco altos; IA no Gerente contraria a regra fixa da casa | Parece profissional já na primeira semana e não exige contratar faturista | A clínica continua sem o número do mês |

**Recomendação: B.** É a decisão de hoje levada a todas as telas. Ela dá o número certo sem depender
de ninguém conferindo guia, e cada passo cabe num PR pequeno.

### Ondas do caminho B

**Onda 1 (próximo PR): o mês inteiro pelo atendimento**

1. **Resultado do mês pelo atendimento** (Resultados): o que foi produzido (atendimentos × tabela),
   o que foi recebido e as despesas pelo plano de contas, na competência do mês.

   ![Proposta: Resultado do mês](mockups/gerente-v2-etapa-b/proposta-A-1366.png)
   ![Proposta: Resultado do mês a 1024](mockups/gerente-v2-etapa-b/proposta-A-1024.png)

2. **Apuração com ticket médio e faltas por profissional** (Equipe e repasse): o que cada um
   produziu, o ticket médio, as faltas, o repasse fixo por sessão e o que fica na clínica.

   ![Proposta: Apuração](mockups/gerente-v2-etapa-b/proposta-B-1366.png)

3. **Conferência do circuito sem o passo "baixada"** (Visão geral): atendido → com preço → convênio
   pagou o mês. Só o que tem ação aparece, e cada linha leva à tela que resolve.

   ![Proposta: Conferência do circuito](mockups/gerente-v2-etapa-b/proposta-C-1366.png)

4. Tirar da Previsão a faixa "validado (baixada)": com o pagamento por mês ela perde o sentido.

**Onda 2: o paciente como cliente**

- Conta corrente do paciente: pacotes, créditos e o que ele deve, numa linha do tempo só.
- Orçamento de tratamento com aceite (o PDF já existe, falta o aceite).
- Link de pagamento ou Pix com confirmação. O Pix copia-e-cola já existe no Caixa.
- Ticket médio, retorno e LTV por origem, em Indicadores (regra fixa, sem IA).

**Onda 3: controle**

- Centro de custo (sala, especialidade) nas despesas e no resultado.
- Senha extra para estornar, cancelar recebimento e mudar preço (como o PIN do Salte).
- NFS-e: depende de integração com a prefeitura. É decisão comercial antes de ser código.

## A noite de 18/12/2026: tudo pelo atendimento, sem WPF

A direção pediu, antes de dormir: *"Repasse por atendimento, eletro conta pelo atendimento. Sempre
atendimento, nada de guia"*, a top bar melhor e nenhum sinal de WPF. O roteiro do que conferir em
homologação, aba por aba, está em [`gerente-v2-roteiro-de-homologacao.md`](gerente-v2-roteiro-de-homologacao.md).

| Assunto | Commits | Onde |
|---|---|---|
| Valor pelo atendimento, guia só lembrete ao paciente | `bc03d39b` `726fe9be` | Previsão, Demonstrativos, Mesa, Pendências |
| Repasse do mês (apurar e cancelar, regra item a item) | `de3bf95c` `f3936125` | Equipe e repasse |
| Sessões sem regra e vocabulário de sessão nas Regras de repasse | `08ffcb12` `b34f2f73` `92593332` `c1eba87c` `a153df01` | Equipe e repasse |
| Margem por sessão pelos itens do repasse, sem rateio | `1abbac40` | Resultados |
| Rentabilidade por convênio e Produção pela tabela | `53cb48c1` `ab0c3d91` `3bc3f2a7` `5878f613` | Resultados |
| Evolução mês a mês (produção, repasse, recebido) | `53971b3a` | Produção pela tabela |
| DRE gerencial, despesas por categoria, ponto de equilíbrio, variação sobre o mês anterior | `cbcce5ae` `6b6ea541` `76383ec7` `19f91337` `718a3488` `f455d98b` | Resultado do mês, Repasse do mês |
| Saúde dos pacientes (retenção, abandono, ticket médio, LTV) | `dc115e12` `d1dee49e` | Visão geral |
| Ocupação por sala e faltas por convênio | `bc9b4cf4` `68dfe2dc` `157309f1` | Indicadores |
| Mesa: guias a pedir ao paciente; saem os alertas de guia sem receita e de prazo vencido | `860d0954` `f17ec13b` `94f36680` `5e26b831` `97925a39` `90ecb70a` | Mesa e pauta |
| Barra do topo (hierarquia, foco, transição; marca sem setor repetido até 1280) | `c50d357b` `a40ca3c7` `11b12a3e` | Moldura |
| Sem WPF: diálogos, partida e componentes mortos | `4d311591` `869da0f2` `4644f568` `8df5832f` `592d08c4` `7e116597` `d1438025` `5b37b7db` | Documentos, partida, suíte |
| Varredura a 1024 das 106 abas | `bd3f2c13` `56b4f580` | Grade da agenda |
| Correção do job postgres do CI (semente da sala × bloqueio) | `39fd0ea6` `f1e4850f` | Prévia, convenções |
| Mesa: contas a pagar nos próximos 7 dias, pela mesma leitura | `1c5d29b6` `0265acb2` | Mesa e pauta |
| Produção pela tabela: paciente sem código de convênio achava preço nenhum (defeito); semente com tabela da Unimed | `7301b673` `a4a50f06` `11d086ef` | Produção pela tabela, prévia |
| Roteiro de homologação e esta seção, conferidos com o mapa e as telas | `1fdbde25` `cd76816f` `3f0a0808` | docs |
| Foco e cor das linhas de tabela; chat flutuante sobre a tabela (decisão da direção) | `db646698` `80b97d02` | Gestão, tabelas |

Fotos a 1366 de cada assunto da noite (Margem por sessão e Documentos emitidos ainda não têm foto a 1366):

**Mesa e valor pelo atendimento**

![](mockups/gerente-v2-etapa-b/mesa-1366.png)

**Previsão por convênio**

![](mockups/gerente-v2-etapa-b/previsao-1366.png)

**Repasse do mês**

![](mockups/gerente-v2-etapa-b/repasse-do-mes-1366.png)

**Regras de repasse**

![](mockups/gerente-v2-etapa-b/regras-de-repasse-1366.png)

**Rentabilidade por convênio**

![](mockups/gerente-v2-etapa-b/rentabilidade-convenio-1366.png)

**Produção pela tabela**

![](mockups/gerente-v2-etapa-b/producao-atendimento-1366.png)

**DRE gerencial (Resultado do mês)**

![](mockups/gerente-v2-etapa-b/resultado-dre-1366.png)

**Saúde dos pacientes**

![](mockups/gerente-v2-etapa-b/saude-pacientes-1366.png)

**Ocupação por sala (Indicadores)**

![](mockups/gerente-v2-etapa-b/ocupacao-por-sala-1366.png)

**Faltas por convênio (Indicadores)**

![](mockups/gerente-v2-etapa-b/faltas-por-convenio-1366.png)

**Barra do topo**

![](mockups/gerente-v2-etapa-b/topbar-1366.png)

O que ficou de propósito: a Segunda via de documento segue com a caixa "Salvar como" do Windows
(a Gestão web abre a prévia, e mudar trocaria o gesto); o Financeiro mantém o fechamento por guia
recebida e o texto "por guia" (é outra tela, outro app); o cálculo antigo `RepasseService.CalcularAsync`
(e o `ApurarAsync` por período) saiu em dez/2026 (D39): a única conta de repasse é a do `DoMesAsync`/`ApurarDoMesAsync`.

🧑‍💻 **UX**: as telas mostram o que foi ATENDIDO no mês, sem esperar baixa. Toda tela nova ou mexida
foi fotografada a 1366 e 1024 (várias também a 1280), em `mockups/gerente-v2-etapa-b/`. Percentual
sem base sai como traço, nunca zero; base do mês anterior zero ou negativa não gera nota.
🛠️ **DX**: uma conta só para o repasse (`RepasseService.DoMesAsync`), que a Margem, a DRE, a evolução e as
Regras de repasse leem; nenhuma migration nova; regra pura na Application com teste em cada peça.
🤝 **CX**: tudo atrás da chave `GerenteV2Navegacao` (só o usuário de homologação). Nada em produção,
nenhum release. Os números da prévia (ponto de equilíbrio absurdo, repasse perto da produção) vêm dos
dados fictícios, que quase não têm preço de tabela: conferir com os números reais na homologação.

## 🧑‍💻 UX · 🛠️ DX · 🤝 CX desta etapa

**UX**: cada aba nova abre com uma frase curta do que fazer. A gerente registra o pagamento do
convênio numa tela só, e a Previsão e a Mesa mudam juntas. As telas foram fotografadas a 1366, 1280
e 1024.

**DX**: nenhuma tabela nem migration nova. O pagamento do convênio é um `LancamentoFinanceiro` com
convênio e competência. Toda conta mora na Application com teste (`DemonstrativosDoMesTests`,
`ContadoresDosSetoresTests`, `FolgasDaEquipeTests`, `FornecedoresDaClinicaTests`). A consulta nova
(`PagamentosDeConvenioPorCompetenciaAsync`) só filtra colunas, sem navegação nem agregação.

**CX**: tudo fica atrás da chave `GerenteV2Navegacao`, ligada só para o usuário de homologação. A
produção não muda. O faturamento continua igual para quem um dia voltar a dar baixa em guia.

## O que não rodou aqui

- A suíte contra o Postgres (a consulta nova é um `Where` simples em colunas).
- Os testes Windows (`NavegacaoGerenteV2Tests`, que recebeu o teste dos setores com contador). Quem
  roda os dois é o CI do PR.

## Varredura 1024

Varredura das abas do `catalogo-gestao-v2.json` a 1024×768 (106 telas, fotografadas pela prévia).
A maior parte do que o rastreio marcou como "cortado" é reticência intencional em linha de lista
com o nome completo no `title`; não é defeito. Corrigido só o que apareceu na tela:

- **Grade de horários (Recepção · Agenda)**: o botão "Ver mais dias e horários" quebrava em duas
  linhas na coluna de próximas vagas (264 px). Passou a ocupar a largura da coluna, sem quebra
  (`rec-grade.css`, `.rg-vagas>.botao`). Fotos: `docs/mockups/gerente-v2-etapa-b/varredura-grade-agenda-antes-1024.png`
  e `varredura-grade-agenda-depois-1024.png`.

Vistos e sem defeito a 1024: Painel da direção, Mesa, Metas, Caixa dos próximos 90 dias, Pendências
de faturamento, Equipe, Ocupação por tipo, Fila 360, Retorno de pacientes.

Não é defeito da tela, fica anotado: na prévia, a conversa do WhatsApp termina antes do pé da
janela (é a moldura da aula, não o palco do app); o chat flutuante cobre a última coluna da
tabela de ocupação e o botão "Assumir" da Fila 360 nas fotos, como cobriria no app.

**UX · DX · CX**: UX, o botão deixa de partir a ação em duas linhas; DX, uma regra CSS no
arquivo da tela, só tokens; CX, nenhuma mudança de dado nem de regra de negócio.

## Chat flutuante sobre a tabela (1366 e 1024)

A bolinha do chat é da moldura do app (`MolduraDoApp` → `ChatDaEquipe`), não só da aula: o que se vê
nas fotos `varredura-chat-*-antes-*.png` acontece no app. Ela cobre a última coluna da tabela (ocupação
por tipo) e o botão à direita de uma faixa de alerta (Fila 360 / agenda do dia) enquanto essa linha
está no pé da primeira tela. O que já existe: o `.pagina` reserva o pé da rolagem
(`body:has(.chat-flutuante) .pagina`) e a bolinha sobe acima dos rodapés de formulário. Não mudou nada
nesta rodada: reservar faixa à direita em todas as telas custaria largura do conteúdo em todas elas
para um caso que só aparece no topo da rolagem. A decisão fica com a direção.

## Acabamento das tabelas da Gestão

- Foco de teclado marca a linha como o hover (`tbody tr:focus-within td`) e a troca de cor usa
  `--duracao-normal` e `--ease-padrao` (`gestao-v2.css`; o `--duracao-transicao` de 180 ms saiu no D49). O reduced-motion de `clinica.css` zera a transição.
- Não feito: esqueleto com a altura do conteúdo. Os carregamentos das telas usam alturas fixas (220, 260,
  320 px) escolhidas tela a tela; corrigir exige medir cada uma com dado real, o que não coube nesta rodada.
- Nota de copy encontrada e não mexida: a agenda do dia ainda diz "com guia vencida" no alerta de vencidos.
  (O aviso de guia vencida saiu inteiro em 21/12/2026.)

## 21/12/2026: v2 por padrão, menos abas e a Mesa na previsão de recebimento

Pedido da direção (Lucas): *"A gente quer melhorar essas telas que tem muitas abas dentro de abas da
direção"*, *"a gente quer ter já um bom de previsão de recebimento"* e *"Guias não é baseamento para nada"*.

### A v2 é o padrão

`ChaveDoGerenteV2.ValeParaUsuario`: chave vazia (ou sem leitura) vale para todos; "todos" também; uma
lista de logins continua valendo só para eles; **"desligado", "v1" ou "nao"** voltam ao menu antigo. No
app vale para quem abre o Gerente Geral; na gestão web, só para o perfil Gerente (como antes). O app
desktop só muda com um release novo do Gerente; a gestão web muda no deploy.

### O menu da Gestão (v2): oito setores, uma porta por pergunta

| Setor | Abas |
|---|---|
| Visão geral | Mesa · Indicadores · Saúde dos pacientes · Auditoria do atendimento |
| Agenda | Dia · Grade · Semana da equipe · Ocupação · Ocupação por tipo · Sem evolução |
| Contas a pagar/receber | Em aberto · Cartão · Extrato do banco (atalhos: Plano de contas · Fornecedores · Taxas e impostos) |
| Convênios | Previsão e recebimento · Conferência do circuito · Demonstrativos · Tabela de preço · Prazos · Rentabilidade |
| Equipe e repasse | Profissionais e salas · Apuração · Repasse · Folgas e férias |
| Estoque e compras | Estoque · Movimentos · Compras |
| Resultados e projeções | Resultado do mês · Produção pela tabela · Tendências · Margem por sessão · Metas · Projeção 90 dias |
| Administração | Configurações · Acessos · Regras TISS · Documentos emitidos · Histórico de alterações · Guarda do prontuário |

- **Guias** saiu inteiro, com o composto "Faturamento de guias" e cada tela dele (`ForaDaV2`: nem linha,
  nem aba, nem busca, nem endereço). O app Faturamento segue igual. As Regras TISS ficam na
  Administração, como configuração.
- **Pendências** (guias a pedir ao paciente) saiu da Visão geral; a tela e `GuiasAPedirAsync` saíram inteiros.
- **Conferência do circuito** foi para Convênios, ao lado da Previsão.
- **Estoque e compras** (21/12/2026, Lucas: "no máximo 3 em estoque e compras"): três abas. **Estoque** são os
  saldos, com os chips Todos, Abaixo do mínimo e Vence logo na mesma tabela (o item mostra o selo "repor" e o
  do lote que vence primeiro). **Movimentos** é o registro de entradas, saídas, perdas e contagens de inventário
  de todos os itens num período, com o tipo como chip; Lançar movimento e Contar estoque pedem o item e abrem os
  formulários de sempre. **Compras** segue igual. As chaves `estoque-minimo`, `estoque-validades` e
  `estoque-inventario` ficam ocultas, abrem a mesma tela no chip certo e são atalhos do setor (a busca as acha
  pelo nome de antes); a pauta da Mesa abre o alerta do estoque no chip dele. Materiais dos atendimentos e
  Custo por sessão seguem atalhos, com o link na aba Movimentos. A regra dos chips mora em `TelaDoEstoque`.
- **Repasse**: "Repasse do mês" e "Regras de repasse" viraram uma aba (`repasse-do-mes`); a chave antiga
  `repasse-medico` segue oculta e abre a mesma tela.
- **Contas a pagar/receber** (21/12/2026, à tarde): Entradas e Saídas viraram um setor só. Ver a seção
  abaixo.
- Nenhum item visível fica no grupo Financeiro; a pauta da Mesa diz o setor (Contas a pagar/receber,
  Estoque e compras, Resultados e projeções), nunca "Financeiro".
- O item do menu do Repasse (Gerente e Financeiro v1) também diz **Repasse**, como o título da tela.
- **Sessões sem evolução** (cartão da Mesa, alerta da pauta e aba Sem evolução da Agenda) lê a mesma
  regra do Meu dia (`PoliticaRegistroPendente.Pendente`): a sessão realizada sem evolução, inclusive a
  concluída pelo sistema, e a do paciente que chegou num dia anterior com o horário ainda Agendado.

### Contas a pagar/receber (21/12/2026, à tarde): Entradas e Saídas num setor só

Lucas, depois de testar na homologação: "Entradas e saidas poderia se tornar uma só chamada: Contas a
Pagar/Receber e diminuindo ainda mais as subabas retirando aquilo de taxas e impostos. [...] Em contas a
pagar/receber não precisa de 'Quem me deve', custo de receber, caixa do dia também não precisa."

| Aba | Chave | Por quê |
|---|---|---|
| Em aberto | `contas` | A tela inteira de Contas: o que se paga e o que se recebe juntos, com o filtro "Mostrar" (pagar e receber, só a pagar, só a receber). Substitui as duas abas A receber e A pagar, que eram recortes dela. |
| Cartão | `recebiveis` | O que a maquininha ainda deve depositar (a Mesa leva aqui no depósito atrasado). |
| Extrato do banco | `extrato-banco` | A conciliação bancária (a Mesa leva aqui no banco não conciliado). |

- **Atalhos do setor** (sem aba; a busca os acha com o setor no caminho e eles abrem com o setor aceso):
  Plano de contas e Taxas e impostos (cadastros que se mexem raramente) e Fornecedores (consulta).
- **Saíram do menu e da busca**, e a chave segue abrindo a tela: Quem me deve (`inadimplencia`, a Mesa
  ainda leva a ela), Custo de receber (`custo-transacao`), Caixa do dia (`caixa-do-dia`) e o Caixa
  (`caixa`, que a Central de documentos pergunta se existe). Os recortes `contas-receber` e
  `contas-pagar` ficaram sem porta no menu (a aba Em aberto faz o que eles faziam).
- **O contador** do setor é a soma do vencido a receber e a pagar (`ContadoresDosSetoresService.SetorContas`).
- O menu v1 (o app Financeiro e quem desliga a chave) não mudou.

**UX** uma linha a menos na barra e quatro abas no lugar de onze; o que pede ação (o vencido dos dois
lados) está numa aba só, e o número da barra é o dessa aba. **DX** só o mapa, os atalhos e o contador
mudaram; nenhuma tela nova, nenhuma tela apagada (`NavegacaoGerenteV2Tests`, `CatalogoDaGestaoTests`,
`BuscaDaMolduraV2Tests`, `ContadoresDosSetoresTests`). **CX** o gerente acha o dinheiro num lugar só, com
nomes de sistema de gestão (contas a pagar e a receber); nada muda no app Financeiro.

### O menu da Direção (v1, para quem desligar a chave)

| Antes | Depois |
|---|---|
| Dinheiro: 5 abas | Dinheiro: Resultado do mês · Próximos 90 dias · Custo de receber |
| Desempenho: 5 abas | Desempenho: Indicadores · Tendências · Metas |
| — | Rentabilidade (novo): Produção pela tabela · Margem por sessão · Por convênio |
| Auditoria do atendimento (aba de Desempenho) | linha própria |
| Pendências (linha) | saiu |
| Tabela de preços: 4 abas | Convênios · Prazos · Particular (Regras de repasse saiu: mora no Repasse do mês) |
| Pacientes e campanhas, Conformidade, Administração: 3 abas | iguais |

### A Visão geral (dez/2026)

A Mesa da direção virou a **Visão geral**, na mesma chave (`painel-direcao`), sem abas. Abre em **quanto entra no mês**, por
origem (particular, cartão, convênio), ao lado do que entra e do que sai. Não há conta bancária nem saldo (decisão de
21/12/2026). O atrasado fica fora do número e aparece à parte. A regra é uma só, pura: `RegraDaPrevisao.Montar`
(`PrevisaoPorOrigemTests`, `PrevisaoDeEntradaDoMesTests`), lida por `LeituraDaPrevisaoService`, a mesma da aba Previsão de
recebimento. Nada vem de guia: a receita prevista ligada a código de faturamento não entra.

Embaixo, quatro números (resultado, produção com a meta, sessões, ocupação), a pauta e as próximas quatro semanas. Cada item
da pauta pode ser **adiado** (até 60 dias) ou **dispensado** com motivo (volta quando o problema muda ou em 30 dias); se
piorar, volta na hora. A decisão vale para a clínica, mora na configuração `PautaDaDirecaoV1` e vai para a auditoria
(`RegraDaPauta`, `PautaDaDirecaoService`, `PautaDaDirecaoTests`).

Saíram da Mesa: o cartão "Guias a pedir ao paciente", a nota "já com guia emitida" das sessões sem
evolução (o alerta é o mesmo aviso com ou sem guia), os alertas de glosa e de receita glosada, e o
contador do setor Guias. O bloco da direita passou a se chamar "Convênios no mês" (atendimento × tabela).

### 🧑‍💻 UX · 🛠️ DX · 🤝 CX

**UX**: a gerente abre o Gerente e vê primeiro quanto vai entrar no mês e quanto já entrou, separado
em particular e convênio. A barra tem nove setores de no máximo seis abas, e nenhum composto da Direção
passa de três abas na v1. Cada tela tem uma porta só.

**DX**: nenhuma migration, nenhuma tabela. A regra nova é pura na Application com teste. O mapa da v2
continua sendo a fonte única (o catálogo da web é gerado dele); `ForaDaV2` diz o que a v2 não carrega,
e `Aplicar` tira dessas chaves qualquer aba. Os testes de navegação e de catálogo fixam os nove setores,
a aba única de Repasse e a ausência do faturamento de guias.

**CX**: o desktop só muda com um release novo do Gerente; a gestão web muda no deploy. Quem precisar do
menu antigo põe "desligado" na chave `GerenteV2Navegacao`. O app Faturamento e os dados não mudam.

## Nova Gestão: Convênios e Equipe e repasse (21/12/2026)

Cinco telas no lugar de onze abas. As chaves antigas continuam abrindo.

| Tela | Chave | O que ela junta |
|---|---|---|
| A receber | `convenios-a-receber` | Previsão por convênio, Conferência do circuito e Demonstrativos |
| Preços e prazos | `precos-e-prazos` | Tabela de preço, Preços do particular e Prazos |
| Repasse do mês | `repasse-do-mes` | Repasse e a parte de repasse da Apuração |
| Valores do repasse | `valores-do-repasse` | A grade que ficava dentro do Repasse |
| Profissionais | `profissionais` | Profissionais e salas, Folgas e férias |

- **A receber**: uma linha por convênio e mês. O pagamento é registrado na linha. O que veio a menos fica em aberto até alguém
  marcar a glosa, que é a mesma de Contas a pagar/receber, e isso não muda o repasse.
- **Preços e prazos**: o preço novo vale desde um dia; o histórico fica. A gaveta mostra preço, repasse e o que fica para a clínica.
- **Repasse do mês**: fecha um ou vários com prévia, e o vencimento escolhido nunca nasce no passado. Mês fechado não é recalculado.
- **Profissionais**: a sala é um filtro, e sai da agenda dos trinta dias em volta de hoje.

### 🧑‍💻 UX · 🛠️ DX · 🤝 CX

**UX**: a gerente resolve o preço que falta e o repasse sem sair da tela, e vê num lugar só quanto cada convênio deve.

**DX**: nenhuma migration e nenhuma tabela. A conta de cada tela é pura na Application, com teste. A glosa mora em Configuração.

**CX**: nada do que já foi calculado muda. O desktop recebe as telas no próximo release do Gerente; a web, no deploy.

# Os erros da GRD, barrados na origem (dez/2026)

A conferência das GRDs da Amil e da SulAmérica com o banco achou três famílias de erro: **senha
digitada errada** (dez casos), **atendimento duplicado** no mesmo dia e **agenda esquecida em
"Agendado"** (14/09/2026). Este PR ataca cada uma no ponto por onde ela entra no sistema. O mesmo PR traz o pedido seguinte
(02/12), para deixar o fluxo de guias mais firme (seção 4).

## 1. A senha na baixa, por convênio

| Convênio | O que vale | O que se corrige sozinho | O que só avisa |
|---|---|---|---|
| Amil | `CO` ou `TR` + 13 números | `C0…` (zero) → `CO…` | prefixo do outro tipo (CO numa terapia, TR numa consulta) |
| SulAmérica, acupuntura (com ou sem eletro) | 10 números começando com `50` | — | — |
| SulAmérica, consulta | o número da guia, sem pontuação | — | — |
| Todos | — | — | o mesmo número já usado na baixa de outra guia; o mesmo número em duas linhas do lote |

- **Onde mora**: `RegraNumeroGuia` (`Normalizar`, `Criticar`, `Avisar`, `Dica` e `FormatoEfetivo`).
  `FaturamentoService.DarBaixaAsync` normaliza, critica e grava o número corrigido; a correção vai
  para a trilha da baixa. A senha repetida está em `FaturamentoService.AvisoDeNumeroRepetidoAsync`,
  e no lote e na rodada em `DecisoesDaRodada.AvisosAntesDeAplicarAsync`.
- **De onde vem o formato**: nada novo vai ao banco. A Amil gravada como "Letras e números" é lida
  como senha Amil. O convênio cujo nome ou código é SulAmérica, gravado como "Sem validação" ou
  "Letras e números", é lido como SulAmérica. Os valores novos do enum não são gravados (o conversor
  do EF os devolve a "Alfanumerico") porque **o app de versão anterior não os conhece**: ele leria
  "SenhaAmil" e derrubaria a leitura do catálogo na abertura (a lição do `ConversorEnumTolerante`).
- **Como desligar**: Amil em "Sem validação"; SulAmérica em "Somente números". O cadastro do
  convênio diz isso ao lado do seletor.

## 2. O segundo atendimento igual no dia

- `AtendimentoService.MontarAsync` recusa, com `AtendimentoRepetidoException`, o atendimento do mesmo
  paciente, no mesmo dia, com a mesma modalidade do catálogo (na consulta, a mesma especialidade).
  Não contam o atendimento estornado nem a sessão que caiu (cancelada ou falta).
- A pergunta "Atendimento repetido?" do Novo atendimento e do formulário de agendamento continua. O
  "sim" dela agora é o que libera: a tela grava dentro de `RepeticaoDoAtendimento.Confirmar()`.
- É a montagem por onde passam todas as portas: avulso, horário do dia, presença (Fila e
  Consultório), marcação com guia na marcação, CRM, tablet e conclusão automática.

## 3. A agenda esquecida em "Agendado"

**Análise do 14/09: a conclusão automática por profissional NÃO cobria o caso.** Ela exige três
coisas ao mesmo tempo:

- a regra ligada no profissional (`ConcluirAutomaticamenteHoras`);
- a data "a partir de" (`ConcluirAutomaticamenteDesde`; a primeira gravada é 01/12/2026);
- a chegada registrada.

O aviso "sem chegada" do sino só existia para quem tem a regra. A "Conferir atendimentos (horários
parados)" lista o caso, mas ninguém é chamado a abri-la.

**O que mudou**:

- A mesma leitura do sino (o relógio de 5 min que já existia, **sem sondagem nova**) traz também,
  por profissional, os horários "Agendado" de **dias anteriores** (até 120 dias, a mesma janela da conferência da agenda; sem o corte de 30 dias) que a regra não
  alcança: profissional sem a regra, ou horário anterior à data dela, com ou sem chegada.
- Exemplo do aviso: "4 horários de dias anteriores ainda como Agendado na agenda de Dr. X: lance o
  atendimento, marque a falta ou confira em 'Conferir atendimentos (horários parados)'".
- O clique abre a agenda, como o aviso de sem chegada.
- **Onde aparece (decisão do dono, 02/12)**: só no sino e na conferência da agenda, onde os horários
  sem desfecho já apareciam. Nenhuma lista abre sozinha na Recepção e não há contador fixo no topo;
  este PR não criou nenhum dos dois. O aviso "sem chegada" também perdeu o corte de 30 dias: os dois
  usam a janela de 120 dias da conferência (`ConclusaoPorProfissional.DiasMaximoRetroativo`).

## 4. O fluxo de guias mais firme (pedido de 02/12, diagnóstico em `Convenios/fluxo-guias`)

- **O horário do dia se liga sozinho.** Em `AgendaService.LancarAvulsoAsync`: se o paciente tem
  horário "Agendado" e sem atendimento no dia, com a mesma modalidade (na consulta, a mesma especialidade ou nenhuma),
  o lançamento vai para ele pelo mesmo `LancarNoHorarioAsync` do botão "usar o horário do dia". O
  horário é ligado, carimbado como Realizado e não nasce encaixe ao lado. Entre vários, vai para o
  mais perto da hora (`AgendaService.HorarioParaLigar`). Modalidade diferente não se liga. Era o caso
  dos 17 horários com atendimento do paciente lançado por fora no mesmo dia.
- **Evolução sem atendimento vira pendência, não guia.** Decisão do dono: a guia nasce do "Chegou"
  ou do atendimento concluído, nunca da evolução sozinha. A linha do sino conta quantos horários já
  têm evolução vigente ("1 deles já tem evolução: o paciente veio — registre a chegada para a guia
  nascer"). A conclusão por prazo da evolução (`PoliticaConclusao`, já existente) continua valendo
  quando está ligada.
- **Horário sem profissional.** A conclusão por profissional não o alcança. A linha "SEM
  PROFISSIONAL" do sino diz o que destrava: escolher o profissional, marcar a falta ou lançar.
- **A mesma senha nas duas sessões do dia é recusada.** Em `FaturamentoService.DarBaixaAsync`: o
  número já baixado em OUTRO atendimento do mesmo paciente, no mesmo dia, é recusado ("Cada sessão
  tem a sua senha"). Outra guia do MESMO atendimento pode repetir o número (a eletro e a acupuntura
  da mesma sessão). Em outro dia, continua sendo só aviso.
- **Por que a conclusão automática não pegou os horários do Gustavo**: a regra só conclui para
  profissional com ela ligada, a partir da data dela e com chegada. Segundo a Jade (não conferido no
  banco por este PR), ela foi ligada em produção em 02/12 para todos (10 h, desde 01/10) e concluiu
  76 dos 83 horários com chegada. Sobraram 2 com convênio "a definir" (recusados de propósito, com a frase da
  pendência) e 5 sem profissional (agora no sino). O horário SEM chegada nunca gera guia sozinho: vai
  para o aviso, e a recepção dá o desfecho.
- **O serviço de criar atendimento pela agenda continua um só**: `AgendaService.ConfirmarNucleoAsync`,
  por `LancarNoHorarioAsync` ou `ConcluirAtendimentoClinicoAsync`. Foi combinado com o Arquiteto
  (telas de Fechamento do dia, Guias sem senha e conciliação por GRD), que chama esses mesmos
  métodos e não mexe nos serviços.

## 5. Nenhum horário sem desfecho (pedido bb2d4e9a, com as duas correções do dono)

Medido pela Jade no banco (01/10 a 01/12, não conferido por este PR): 151 horários do passado em
"Agendado", 83 deles com chegada. O desfecho de todo horário vencido é um destes: **Veio** (concluir
ou lançar), **Faltou**, **Remarcou**, **Cancelou pelo paciente** ou **Cancelou pela clínica**.

- **Remarcou deixa rastro.** Remarcar um horário VENCIDO para outro dia (`AgendaService.RemarcarAsync`,
  todas as portas: agenda, conferência, CRM) deixa no dia antigo uma linha **Cancelado** com
  `RemarcadoParaId` apontando para o horário que seguiu. O horário que segue é o mesmo (Id, guias e
  confirmação vão com ele). O rastro fica fora da ocupação e dos indicadores de falta e de
  cancelamento (`Agendamento.Remarcado` / `ContaComoCancelamento`), e a grade o rotula "Remarcado".
  Horário futuro só se move, como sempre. Não é valor novo de `StatusAgendamento`: o status é texto e
  o app antigo derrubaria a consulta do dia lendo "Remarcado".
- **Cancelou guarda quem e por quê.** `CancelarComMotivoAsync(..., quem)` grava `CanceladoPor`
  (Paciente ou Clinica) e `MotivoCancelamento` no horário, além da trilha. O "Cancelar horário" da
  agenda e o "Cancelou…" da conferência perguntam as duas coisas; desistir não cancela.
- **A conferência da agenda dá os desfechos numa linha só** (QA do Design SemDor): à direita,
  "Aconteceu — lançar" OU "Já foi lançada — encerrar" (nunca os dois; com sessão no dia, o selo
  "Sessão já lançada no dia" diz por quê), "Foi falta" e o menu **Outro desfecho ▾** com **Remarcou**
  (abre o formulário da agenda) e **Cancelou…**. O resumo virou selos ("3 parados", "2 realizados sem
  atendimento"). O Remarcou mostra "Era 24/11 14:00" sob o título, o botão diz "Remarcar" e a mesma
  data e hora é recusada ("Escolha a nova data ou hora"). Por decisão do dono
  ela **não abre sozinha** e não há contador fixo no topo: os horários sem desfecho aparecem no sino e
  na conferência, sem o corte de 30 dias. O Arquiteto promove esta conferência a "Fechamento do dia"
  depois deste PR, reusando estes botões.
- **Veio, e a sessão foi lançada por fora → encerra sozinho.** A etapa 4 do laço da conclusão
  automática (o mesmo relógio de 1 min do servidor, sem sondagem nova) encerra o horário vencido, sem
  chegada, cujo paciente tem UMA sessão do mesmo dia e modalidade que nenhum horário usa, pelo
  `AgendaService.SubstituirPorSessaoAsync` da conferência. Nenhuma guia nasce. Dois horários para a
  mesma sessão é ambíguo e fica para a recepção. O horário só com evolução continua pendência (a guia
  nasce do "Chegou" ou do atendimento concluído, decisão do dono), e o sem sinal nenhum continua no
  sino como "confirme falta ou presença": o sistema não marca falta sozinho.
- **Trava do repasse.** `FechamentoRepasseService.FecharAsync` recusa o fechamento do profissional
  que tem horário sem desfecho na competência (até ontem). A prévia mostra quantos ("Horários sem
  desfecho" na situação, "N horários sem desfecho" no detalhe). O **Gerente** libera com justificativa
  (mínimo de 10 letras, com o contador "Mínimo 10 letras · 4/10" sob o campo) no próprio formulário de fechamento; a liberação vai para a auditoria
  (`RepasseLiberadoSemDesfecho`) no mesmo SaveChanges do fechamento. Regra e frases: `TravaDoRepasse`.
- **Retoques do Design (PR empilhado sobre o #7)**:
  - o menu "Outro desfecho ▾" nasce sob o botão, com a borda direita alinhada à dele
    (`MenuDeContexto.Ancora`);
  - a recusa "Escolha a nova data ou hora" põe o foco na Data, que rola para a vista;
  - no Repasses, "N horários sem desfecho" é um link, e o aviso do fechamento ganha "Ver os N horários".
    Os dois abrem a conferência **só daquele profissional** (`FiltroDaConferencia`), no MESMO período da
    trava (`TravaDoRepasse.Periodo`: a competência até ontem). A lista mostra exatamente os N que travam,
    sem os órfãos (realizado sem atendimento não trava o repasse). Ao fechar, o Repasses relê se algo mudou;
  - a frase do período da conferência termina no último dia INCLUÍDO (antes dizia o dia exclusivo).
- **Migration** `DesfechoDoHorario`, só aditiva: três colunas anuláveis em `Agendamentos`
  (`RemarcadoParaId` com FK SetNull, `CanceladoPor`, `MotivoCancelamento`).

## UX · DX · CX

- 🧑‍💻 **UX**:
  - Na baixa, a crítica diz o que está errado e quanto ("Falta 1 número", "começa com C-zero").
    O C0 se corrige sozinho, com uma linha em laranja e o número corrigido na confirmação.
  - A senha repetida aparece na própria confirmação da baixa: o mesmo clique, com o aviso dentro.
    No lote e na rodada, é uma pergunta só antes de gravar, com a lista do que conferir.
  - O atendimento duplicado continua com a pergunta de sempre. Quem diz "não" não grava; o duplo
    clique e a outra máquina recebem a recusa com o número do atendimento que já existe.
  - O sino ganha uma linha por profissional, não uma por horário.
  - A conferência resolve cada horário em um clique (mais a pergunta de quem cancelou e o motivo).
    Nada abre sozinho na Recepção. O repasse travado diz quantos horários faltam e onde resolver;
    o Gerente libera no mesmo formulário, com o botão "Liberar e fechar".
- 🛠️ **DX**:
  - Cada regra mora num lugar: `RegraNumeroGuia` (Domínio), `AtendimentoService.IguaisNoDia` e
    `MontarAsync`, e `ConclusaoAutomaticaService.ConsultaDeDiasAnterioresForaDaRegra`.
  - Tela nenhuma decide sozinha: as telas só chamam essas regras.
  - Os testes são `SenhaDaGuiaAmilSulAmericaTests`, `AtendimentoRepetidoTests` e
    `ConclusaoPorProfissionalTests.Dias_anteriores_*`, mais duas consultas em `TraducaoNoNpgsqlTests`.
  - As sementes da prévia usam `NumeroDaPrevia` para dar número no formato de cada convênio.
  - O desfecho: `DesfechoDoHorarioTests` (remarcar com rastro, cancelar com quem, encerramento pela
    sessão lançada por fora) e `FechamentoRepasseTests` (a trava e a liberação do Gerente). A semente
    `DesfechoDosHorarios` põe horários parados na conferência e a trava no Repasses da prévia.
- 🤝 **CX**:
  - Menos glosa e menos retrabalho na conferência da GRD.
  - Uma migration só aditiva (três colunas anuláveis). As versões anteriores dos apps continuam
    funcionando lado a lado: elas leem o rastro como um cancelado comum.
  - O repasse deixa de fechar sobre agenda sem desfecho, e a exceção do Gerente fica na auditoria.
  - A senha exata da Amil vale assim que o app novo abrir. Se a operadora mudar a numeração, a
    clínica desliga em Configurações sem esperar versão.

## O que não foi feito

- **Senha repetida na janela bloqueante WPF** (rodada vencida na abertura): ela avisa o C0, o prefixo
  e o número em duas linhas, mas **não consulta o banco** à procura do número já usado noutra guia.
  As telas Blazor (baixa, lote e rodada do painel) consultam.
- **BSV e preventivo da SulAmérica**: ficaram no critério leve (sem pontuação), porque nenhuma GRD
  conferida mostrou a numeração deles.
- **O par CO = consulta, TR = terapia** vem das GRDs, não de documento da Amil. Por isso só avisa.
- **Conclusão automática com atendimento já lançado por fora**: o horário passa a falhar (com log) em
  vez de gerar a segunda guia. Ele aparece no aviso de dias anteriores e se resolve na conciliação.
- **O aviso não fecha horário sozinho**: é leitura. Quem conclui, marca falta ou concilia é a recepção.
- **Postgres local**: a migration `DesfechoDoHorario` e as quatro consultas novas estão na rede de
  tradução (`TraducaoNoNpgsqlTests`), mas a suíte contra o Postgres de verdade não rodou.
- **Prazo padrão da clínica para a conclusão automática**: não foi criado. A Jade ligou a regra em
  produção para todos os profissionais (10 h, desde 01/10), e ligar para quem não tem é decisão do
  dono, por profissional, no cadastro. Um padrão da clínica ligaria a regra por fora dessa decisão.
- **Profissional padrão para horário sem profissional**: não foi criado. O horário vira a linha "SEM
  PROFISSIONAL" do sino, e a recepção escolhe.
- **Abertura automática e contador fixo na Recepção**: retirados do pedido pelo dono. Não existem.
- **Histórico**: as remarcações antigas (antes deste PR) não ganham rastro retroativo.
- **Limpeza do atraso**: os 151 horários atuais não foram tocados por este PR (o banco de produção é
  só leitura). A etapa 4 encerra sozinha os que têm sessão lançada no dia; o resto fica na conferência.
- **Publicação**: nenhuma. A regra chega à clínica quando a direção mandar publicar os apps.

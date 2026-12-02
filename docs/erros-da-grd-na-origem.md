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

## UX · DX · CX

- 🧑‍💻 **UX**:
  - Na baixa, a crítica diz o que está errado e quanto ("Falta 1 número", "começa com C-zero").
    O C0 se corrige sozinho, com uma linha em laranja e o número corrigido na confirmação.
  - A senha repetida aparece na própria confirmação da baixa: o mesmo clique, com o aviso dentro.
    No lote e na rodada, é uma pergunta só antes de gravar, com a lista do que conferir.
  - O atendimento duplicado continua com a pergunta de sempre. Quem diz "não" não grava; o duplo
    clique e a outra máquina recebem a recusa com o número do atendimento que já existe.
  - O sino ganha uma linha por profissional, não uma por horário.
- 🛠️ **DX**:
  - Cada regra mora num lugar: `RegraNumeroGuia` (Domínio), `AtendimentoService.IguaisNoDia` e
    `MontarAsync`, e `ConclusaoAutomaticaService.ConsultaDeDiasAnterioresForaDaRegra`.
  - Tela nenhuma decide sozinha: as telas só chamam essas regras.
  - Os testes são `SenhaDaGuiaAmilSulAmericaTests`, `AtendimentoRepetidoTests` e
    `ConclusaoPorProfissionalTests.Dias_anteriores_*`, mais duas consultas em `TraducaoNoNpgsqlTests`.
  - As sementes da prévia usam `NumeroDaPrevia` para dar número no formato de cada convênio.
- 🤝 **CX**:
  - Menos glosa e menos retrabalho na conferência da GRD.
  - Nenhuma migration e nada novo no banco: as versões anteriores dos apps continuam funcionando
    lado a lado.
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
- **Postgres local**: não houve migration nem coluna nova. As duas consultas novas estão na rede de
  tradução (`TraducaoNoNpgsqlTests`), mas a suíte contra o Postgres de verdade não rodou.
- **Publicação**: nenhuma. A regra chega à clínica quando a direção mandar publicar os apps.

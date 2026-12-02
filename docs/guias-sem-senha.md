# Guias sem senha (dez/2026)

O diagnóstico de 02/12 (banco de produção, 01/10 a 01/12) achou **287 códigos de convênio em aberto**:
51 com até 7 dias, 210 com 8 a 30 e 26 com mais de 30. A tela de Pendências mostrava cada guia pela
**prevista** e o filtro de convênio era pela família de regra, que junta SulAmérica com qualquer outro
convênio personalizado. Ninguém via a idade da pilha por operadora.

Duas peças, sem tela nova (uma porta por pergunta):

1. **Em Pendências**: a fila por operadora × há quanto tempo a guia espera e o "há N dias" em cada
   linha. A baixa continua onde estava: na linha e na baixa em lote.
2. **Na janela do horário**: o campo opcional "Senha da guia (se o paciente trouxe)".

## 1. A fila em Pendências

- **A espera conta do atendimento** (o dia da sessão), não da prevista: é a idade que a operadora olha.
- **Faixas**: até 3 dias · 4 a 7 (selo amarelo) · 8 a 30 · mais de 30 (vermelho). Os cortes de 3 e 7
  dias são o pedido da direção (`EsperaDaGuia.DiasAtencao` / `DiasAlerta`).
- **O cartão "Guias sem senha, por convênio"**: uma linha por operadora (pelo código do catálogo), uma
  coluna por faixa; a mais urgente no topo (mais de 30 dias, depois 8 a 30, depois o total). Clicar num
  número recorta a lista abaixo (operadora + faixa); clicar no nome recorta só pela operadora; clicar no
  cabeçalho da coluna recorta a faixa em todos os convênios. As contagens são sempre sobre o total,
  antes do clique. O PARTICULAR fica fora (não tem senha). Em tela estreita o cabeçalho encurta
  ("≤3 · 4–7 · 8–30 · 30+") e cada operadora continua numa linha.
- Não há chips de espera: o cartão já é o recorte (QA do Design — a tela tinha filtros demais).
- **O combo "Convênio"** passou a listar as operadoras com guia em aberto (com a contagem), pelo
  código do catálogo. O filtro pela família (`FiltroPendencias.Convenio`) continua no record para quem
  já o usava em teste, mas saiu da tela.
- **Na linha**: abaixo da data do atendimento, "há 12 dias", em cinza — o vermelho da linha continua
  sendo o "atrasada" da prevista.
- **Três vermelhos, três perguntas**: o banner da rodada (pendente há mais de 10 dias sem resolução), o
  cartão "Urgentes" (a prevista já passou) e a fila (mais de 7 dias desde o atendimento). O cartão da fila
  diz no subtítulo o que cada cor significa.
- Guia sem data de atendimento conhecida não entra em faixa nenhuma (fica fora do recorte por espera e
  conta só no total da operadora): afirmar a idade sem a data seria pior que omiti-la.

## 2. A senha na chegada

Decisão do dono (02/12): a guia nasce no "Chegou" (com a guia na marcação) ou quando o atendimento é
concluído — nunca da evolução sozinha. A senha que o paciente traz não pode esperar a guia na cabeça
de alguém.

- **Onde**: na janela do horário (a que a Agenda do dia, a Grade, o Início e a Visão geral abrem), logo
  abaixo do "Chegou": o campo "Senha da guia" e o botão "Guardar", na mesma linha em qualquer largura. O "Chegou" continua um clique: a senha é opcional e não está no caminho dele.
- **Com a guia já nascida** e o acesso de baixa (`BaixarGuia`): a baixa é na hora, pelo caminho único
  (`FaturamentoService.DarBaixaAsync`, com a crítica de formato e a trilha dele).
- **Sem a guia** (ou sem o acesso de baixa): a senha fica no horário (`Agendamento.SenhaNaChegada`,
  com quem e quando) e vira baixa quando a guia nascer — `AgendaService.ConfirmarNucleoAsync`, depois
  do commit, por qualquer porta (Fila, Consultório, Novo atendimento, conclusão automática).
- **Quem recebe**: as guias do 1º código em aberto daquele atendimento (a acupuntura e a eletro da
  mesma sessão levam o mesmo número; o "faturado no ato" da Unimed também espera a baixa com o
  número). O 2º código (+24h) tem a senha dele.
- **Formato errado** é recusado no balcão, com o paciente ainda ali, pelo mesmo formato da baixa.
- **Recusa na hora da guia** (por exemplo, a mesma senha em outra sessão do dia, regra do PR #7):
  o lançamento NÃO é desfeito. A senha fica guardada, o lançamento mostra o aviso e o motivo vai
  para a observação da pendência, que aparece em Pendências.
- **Remarcar não apaga a senha guardada**: ela é da sessão, e a operadora costuma dar validade de
  dias a ela. Se ela não servir mais, a baixa recusa e o motivo aparece na pendência.
- **Em branco** retira a senha guardada. Tudo vai para a trilha (`SenhaNaChegadaGuardada`,
  `SenhaNaChegadaRetirada`, e a `BaixaGuia` de sempre).

## UX · DX · CX

- 🧑‍💻 **UX**
  - Pendências responde "quanto da pilha de cada operadora já passou de 7 dias?" de relance, e um
    clique leva às guias. Nada novo pisca: a fila sai da mesma leitura da lista.
  - A recepção digita a senha uma vez, no balcão; a baixa sai sozinha quando a guia nascer. O
    "Chegou" não ganhou passo nenhum.
  - Recusa vira frase no balcão (formato) ou aviso + observação (na conclusão), nunca um lançamento
    perdido.
  - Fotos: 1366, 1024 e 390 das duas telas, na pasta compartilhada do squad.
- 🛠️ **DX**
  - Duas peças novas na Application, com teste: `EsperaDaGuia` (+ `FilaSemSenha`) e
    `SenhaNaChegadaService`. A tela só desenha.
  - Uma linha em `ConfirmarNucleoAsync`, depois do commit, no mesmo padrão do número do atendimento
    (gravação própria; falha vira aviso).
  - Migration aditiva: três colunas anuláveis em `Agendamentos`.
  - Testes: `PainelPendenciasFaturamentoTests` (faixas, recorte por operadora, fila) e
    `SenhaNaChegadaTests` (guardar e aplicar, baixa na hora, formato, particular, recusa sem desfazer).
- 🤝 **CX**
  - Menos guia esquecida: a idade por operadora fica à vista, e a senha que chega no balcão não vira
    pendência.
  - Risco: a migration acrescenta colunas anuláveis; a versão anterior dos apps continua funcionando
    (não as lê nem escreve). Quem ainda roda a versão anterior não aplica a senha guardada na
    conclusão: ela fica no horário até a conclusão ser feita por um app novo, ou até alguém dar a
    baixa em Pendências. Por isso o ideal é publicar Recepção, Gerente e o serviço da conclusão
    automática juntos.
  - Nada é publicado por este PR.

## O que não foi feito

- O campo de senha **não está na linha da Agenda do dia** nem no Novo atendimento: só na janela do
  horário. Se a recepção pedir na linha (como o token da Amil), a regra já está pronta no serviço.
- O "há N dias" **não entrou no relatório impresso e no CSV**.
- A senha pelo **webservice** (pedir a autorização à operadora) é a Fase 3 da Central de Convênios
  e depende das respostas das operadoras.
- **Postgres local**: a suíte contra o Postgres não rodou; a migration é aditiva e só usa tipos já
  usados na mesma tabela.

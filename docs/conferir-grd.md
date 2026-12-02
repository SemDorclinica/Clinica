# Conferir GRD e regularizar guia cobrada sem atendimento (dez/2026)

A operadora devolve a GRD (Amil em CSV, SulAmérica em PDF) com as guias que ela cobrou e pagou.
Às vezes a sessão aconteceu (há evolução, horário ou execução no portal), mas ninguém lançou o
atendimento — então a guia não existe no sistema e a GRD aparece "cobrada sem atendimento".

A **regularização** dessas guias (sem escrever por fora do motor de regras) veio primeiro, sem
migration. A tela **Conferir GRD** (importar, cruzar, grupos e ações) vem com a tabela das GRDs
importadas — migration, por isso separada: ela exige release dos apps antes de o portal subir.

## A tela (Faturamento → Conferir GRD; também no Gerente)

1. **Importar GRD…** lê o arquivo SEM gravar (lote, fechamento, guias, total, convênio sugerido) e
   pede a confirmação do convênio. O mesmo arquivo de novo só abre a conferência dele.
2. A conferência é refeita a cada abertura contra o sistema de agora, em seções com quantidade e valor:
   **Prontas para baixa**, **Cobradas sem atendimento**, **Cobradas 2 vezes**, **Convênio da ficha
   diferente**, **Pedem conferência** (baixada com outra senha, dois atendimentos no dia, não faturável,
   estornado), **Atendidas e não cobradas** e **OK** (fechada).
3. Ações — nada é baixado sem clique, e duvidosa não tem botão:
   - **Dar baixa nas prontas (N)**, com confirmação: uma a uma por `DarBaixaAsync`; a que a crítica
     recusar volta com o nome e não impede as outras. Pede `BaixarGuia`.
   - **Corrigir senha**, por linha, com confirmação: `CorrigirNumeroGuiaAsync`, com a trilha "de → para".
     Pede `BaixarGuia` e `EstornarBaixa`.
   - **Lançar e dar baixa**, por linha sem atendimento com paciente identificado: formulário com a
     modalidade, a especialidade (consulta) e a prova (a do sistema, ou "confirmei no portal"), e a
     prévia das guias que a regra gera. Grava pela regularização abaixo e liga a guia da GRD ao código.
     Pede `LancarAtendimento` e `BaixarGuia`.

## Regra

`RegularizacaoGrdService` (Infrastructure), uma transação por guia:

1. confere o pedido: convênio do catálogo; paciente do convênio da GRD **ou** "A definir"; número
   ainda em nenhuma guia (no mesmo paciente e dia = "já regularizada"; noutro = cobrança dupla, só
   lista); nenhum atendimento do dia com guia do mesmo tipo; formato do número pelo convênio;
2. confere a **prova**: `evolucao` (evolução do dia não cancelada), `agenda` (horário do dia nem
   cancelado nem falta) ou `portal` (declarada por quem regulariza — fica escrita na trilha);
3. ficha "A definir" → `PacienteService.DefinirConvenioAsync` com o convênio da GRD;
4. `AtendimentoService.MontarAsync` (a regra do convênio, a mesma do lançamento e da recuperação);
   liga o horário do dia sem atendimento e as evoluções soltas do dia; auditoria
   `AtendimentoRegularizadoPelaGrd`;
5. baixa pelo caminho único (`FaturamentoService.DarBaixaAsync`) na 1ª guia faturável do tipo, com a
   senha (ou o nº da guia 7700000… da consulta SulAmérica, que não tem senha).

Recusa e só lista: outro convênio, sem prova, número já usado, atendimento já existente, regra que não
gera guia faturável, baixa que pede guia ANS (Petrobras — vai pela tela de baixa).
Não roda a reabertura de não conformidades da presença (o lançamento é retroativo); a renovação da
consulta roda, com a data da sessão.

## Modo administrativo na VPS

O mesmo binário da gestão (`Clinica.Gestao.Web`), com o subcomando `grd-regularizar`, roda uma vez e
sai: não abre porta nem toca no serviço `clinica-gestao` que está no ar. Usa o papel de banco da
gestão (peer, mesmo usuário Linux), com o `gestao.env` do serviço.

CSV (UTF-8, `;` ou `,`):

```csv
convenio;paciente_id;data;modalidade;senha;prova
Amil;123;01/09/2026;consulta;CO0000000000000;evolucao
SulAmerica;456;27/07/2026;acupuntura;5000000000;evolucao
SulAmerica;789;01/09/2026;consulta:Psiquiatria;7700000000;agenda
```

`modalidade`: `consulta`, `consulta:<Especialidade>`, `acupuntura`, `acupuntura+eletro`, `bsv`,
`bsv+acupuntura` ou o código do catálogo. Consulta sem especialidade: o comando deduz do horário ou do
cadastro de quem escreveu a evolução, e avisa quando não consegue.

```bash
# como clinica-admin, na VPS (o serviço clinica-gestao continua no ar: isto é um processo à parte)
sudo install -o clinica-gestao -g clinica-gestao -m 0600 lote.csv /tmp/lote-grd.csv
grd() { sudo systemd-run --quiet --pipe --wait --collect --uid=clinica-gestao --gid=clinica-gestao \
  -p EnvironmentFile=/etc/clinica-gestao/gestao.env -p WorkingDirectory=/opt/clinica-gestao/current/app \
  /opt/clinica-gestao/current/app/Clinica.Gestao.Web grd-regularizar "$@"; }
grd --simular /tmp/lote-grd.csv
grd --aplicar /tmp/lote-grd.csv            # depois de conferir; opcional: --data-baixa dd/MM/aaaa (padrão: hoje)
sudo rm /tmp/lote-grd.csv                   # o CSV tem dado de paciente
```

`--simular` mostra, por linha: paciente, convênio (e se a ficha "A definir" muda), prova, especialidade
e de onde veio, categoria, as guias que a regra geraria (tipo, 1º/2º código, status, prevista) e qual
recebe a baixa — ou o motivo da recusa. `--aplicar` refaz a análise dentro da transação de cada linha
e grava com o operador **"Servidor (GRD)"**. Saída 0 = todas passaram; 1 = alguma recusada; 2 = uso errado.

## Corrigir os atendimentos lançados por fora do motor (`grd-corrigir-lancados`)

Em 02/12/2026 a conferência das GRDs lançou atendimentos por SQL direto (trilha
`AtendimentoLancadoPelaGrd`): um código baixado, a categoria da ficha e o horário 12:00, sem o motor.
`CorrecaoLancadosGrdService` refaz cada um pela regra (`AtendimentoService.PreverParaExistenteAsync`,
a mesma montagem do lançamento, com os códigos dele fora do histórico) e corrige:

- categoria do atendimento (e a da ficha, quando ele é o atendimento mais recente do paciente);
- códigos: o baixado recebe ordem, prevista, forma, descrição e especialidade da regra — **baixa e
  senha ficam**; o que a regra pede e não existe nasce como a regra manda; o que não tem par fica e avisa;
- `RealizadoEm`: o horário ligado; senão um horário livre do dia na mesma modalidade (que passa a ser
  deste atendimento, Agendado → Realizado); senão a hora em que a evolução do dia foi escrita; senão o
  horário Cancelado/Falta do dia (avisa); senão fica 12:00 (avisa);
- evoluções soltas do dia: ligam quando este é o único atendimento do paciente no dia (senão avisa).

```bash
# (o mesmo systemd-run do roteiro acima, com outro subcomando)
sudo systemd-run --quiet --pipe --wait --collect --uid=clinica-gestao --gid=clinica-gestao \
  -p EnvironmentFile=/etc/clinica-gestao/gestao.env -p WorkingDirectory=/opt/clinica-gestao/current/app \
  /opt/clinica-gestao/current/app/Clinica.Gestao.Web grd-corrigir-lancados --simular
# --aplicar só depois do OK da direção; --atendimento <id> limita a um
```

Uma transação por atendimento, com a análise refeita lá dentro e a trilha `AtendimentoCorrigidoPeloMotor`;
rodar de novo não muda nada. Testes: `CorrecaoLancadosGrdTests`.

## UX · DX · CX

- 🧑‍💻 **UX** — quem regulariza vê, antes de gravar, exatamente o que vai nascer e por quê; uma linha
  recusada não impede as outras; rodar duas vezes não duplica ("já regularizada").
- 🛠️ **DX** — uma peça de serviço (`RegularizacaoGrdService`) e um leitor puro do CSV, com testes em
  `RegularizacaoGrdTests`; o atendimento nasce no `MontarAsync` (sem segundo motor), a baixa no
  `DarBaixaAsync`. Quando a evolução sem atendimento ganhar o núcleo único da agenda (PR do Raio-X),
  a regularização passa a chamá-lo.
- 🤝 **CX** — a regularização não tem migration (sobe com o portal); a tela tem (`ConferenciaDeGrd`,
  aditiva: duas tabelas novas) e pede release dos apps antes. Recebível conferido sem SQL à mão e com
  trilha (quem, prova, horário e evoluções ligados, convênio definido, senha corrigida de → para).
- 🧑‍💻 **UX da tela** — uma tela responde "o que a operadora pagou e o sistema não tem?": os grupos têm o
  nome do pedido do dono, o valor de cada um e a ação na própria linha; o que pede decisão humana não tem
  botão. Fotografada em 1024 e 1366 (tela e formulário).
- 🛠️ **DX da tela** — a regra mora em `ConciliacaoGrd` e `ConferenciaGrdNaTela` (Application, com teste);
  a tela chama `IConferenciaGrdService`; semente `tools/PreviaBlazor/Sementes/ConferirGrd.cs` (fictícia)
  vale para a prévia e para o `TelasBlazorAbremTests`.

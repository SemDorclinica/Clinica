# Atualização automática do sistema

O app se atualiza sozinho via **Velopack + GitHub Releases**. Instalado uma única vez pelo instalador,
ninguém mais precisa baixar exe manualmente.

> **Nov/2026 — o código vai para um repositório PRIVADO.** As releases (instaladores, pacotes e
> `releases.<canal>.json`) passam a morar num repositório **público só de instaladores**,
> `lucaszaous-creator/clinica-atualizacoes`, sem código. Com o Clinica privado, o download direto das
> releases dele pede login e os apps deixariam de se atualizar. A transição está logo abaixo.

## Dez/2026 — o domínio da clínica (Cloudflare R2) é a fonte principal

Decisão do dono: os apps buscam atualização na **conta nova**, sem deixar máquina para trás. A fonte
principal virou o domínio próprio **`https://atualizacoes.clinicasemdormacae.com.br`**, um bucket
R2 (`clinica-atualizacoes`) servido como site estático. O GitHub de antes fica como **reserva** até
o corte da conta antiga.

**Layout (o padrão do `vpk upload s3`, sem `--prefix`):** tudo na raiz do bucket.

| Arquivo | Exemplo |
|---|---|
| índice do canal | `releases.recepcao.json`, `releases.gerente.json`, `releases.clinico.json`, `releases.financeiro.json`, `releases.win.json` (faturamento) |
| pacote integral (e deltas, quando houver) | `Clinica.Recepcao-1.2.116-recepcao-full.nupkg`, `Clinica.Faturamento-1.2.61-full.nupkg` |
| instalador | `Clinica.Recepcao-recepcao-Setup.exe`, `Clinica.Faturamento-win-Setup.exe` |
| portátil | `Clinica.Recepcao-recepcao-Portable.zip` |

Os nomes não colidem porque levam o PackId e o canal. O app lê
`<domínio>/releases.<canal>.json?…` (o Velopack acrescenta `arch`, `os`, `localVersion` e `id` na
consulta) e baixa `<domínio>/<FileName>` do índice.

**Como o app escolhe (`FonteAtualizacao`, com teste em `FonteAtualizacaoDominioTests`):**

1. lê o índice do canal no domínio;
2. se o domínio falha (rede, DNS, 404) ou o índice não tem versão do app → lê do GitHub de antes
   (`FonteAtualizacaoGithub`: `lucaszaous-creator/clinica-atualizacoes`, depois a ponte
   `lucaszaous-creator/Clinica`);
3. se o domínio listou o pacote mas o download falha → baixa o MESMO arquivo (nome e SHA-256) do
   GitHub; se o GitHub não o tem, a atualização fica para a próxima tentativa.

Com o domínio respondendo, o GitHub não é consultado (a API sem login dá 60 consultas por hora por
endereço, e a clínica inteira sai por um só).

**Publicar (`release.yml`):** o passo "Publicar no domínio da clínica (R2)" roda ANTES do GitHub,
com `vpk upload s3 --endpoint https://<R2_ACCOUNT_ID>.r2.cloudflarestorage.com --keepMaxReleases 5`,
e confere pelo domínio público que o índice lista a versão. Se falhar, a release para inteira, e o
domínio nunca fica atrás do GitHub. Sem os secrets, pula com aviso enquanto o domínio não serve o
canal, e FALHA se já serve. Depois seguem, como antes, o `clinica-atualizacoes` antigo e a ponte.

**Secrets em `SemDorclinica/Clinica`:** `R2_ACCOUNT_ID`, `R2_ACCESS_KEY_ID`, `R2_SECRET_ACCESS_KEY`
(chave com *Object Read & Write* só nesse bucket), `R2_BUCKET` = `clinica-atualizacoes`, e
`ATUALIZACOES_TOKEN` (token da conta antiga com escrita em `lucaszaous-creator/clinica-atualizacoes`
e `lucaszaous-creator/Clinica`: da organização, o token do Actions não alcança a conta antiga).

**Semear (uma vez, e seguro de repetir):** `tools/semear-atualizacoes-r2.py`, de qualquer máquina com o
AWS CLI e as quatro variáveis `R2_*` (o uso está no cabeçalho do script). Copia a última release de cada
canal do `clinica-atualizacoes` antigo, confere o SHA-256 e sobe pacote, Setup e portátil antes do índice.
Canal que o domínio já serve na mesma versão ou maior é pulado. `--simular` só confere.

O workflow "Semear o domínio de atualização" saiu em dez/2026 (passo 9 da proposta de CI/homologação):
o domínio já servia os cinco canais na versão mais nova (07/12: `win` 1.2.62, `recepcao` 1.2.118,
`financeiro` 1.2.77, `gerente` 1.2.138, `clinico` 1.2.102) e o `release.yml` grava no R2 a cada versão.
A tag `semear-r2-*` não dispara mais nada.

**Roteiro da troca:**
1. merge, semear e publicar os apps: a versão nova sai no domínio, no GitHub antigo e na ponte;
2. as máquinas antigas acham a versão nova no GitHub, atualizam e passam a ler do domínio;
3. **conferir que todas atualizaram** (abaixo) antes de cortar a conta antiga. Máquina que ficar
   para trás depois do corte se reinstala pelo Setup do domínio
   (`https://atualizacoes.clinicasemdormacae.com.br/Clinica.<App>-<canal>-Setup.exe`).

**Quem já está na versão nova:** não há registro de versão por máquina no banco. Os sinais são: a
versão em Ajuda e suporte de cada app (e no rodapé do faturamento); e a contagem de downloads do
pacote da versão nova nas releases do GitHub antigo e da ponte (`download_count` do
`…-full.nupkg`). Cada máquina antiga baixa de lá uma vez para chegar à versão que conhece o domínio.
Depois disso, a máquina baixa do domínio.

## O que o dono precisa criar (uma vez)

1. **O repositório** `lucaszaous-creator/clinica-atualizacoes` — **público**, vazio (só um README dizendo
   "instaladores do sistema da clínica; não há código aqui"). Sem Actions, sem branch protegida.
2. **O token** — *Fine-grained personal access token* (Settings → Developer settings → Fine-grained tokens):
   - **Resource owner:** lucaszaous-creator;
   - **Repository access:** *Only select repositories* → **só** `clinica-atualizacoes`;
   - **Permissions → Repository → Contents: Read and write** (o *Metadata: Read* entra sozinho). Nada mais;
   - **Expiration:** 1 ano (anotar a data: token vencido = release que sai só pela ponte, com aviso amarelo).
3. **O secret** no Clinica (Settings → Secrets and variables → Actions → *New repository secret*):
   - **Nome:** `ATUALIZACOES_TOKEN`; **valor:** o token acima.
4. **(Depois da transição)** a **variável** `ATUALIZACOES_PONTE` = `desligada` (Settings → Secrets and
   variables → Actions → *Variables*). Enquanto ela não existir, a ponte fica ligada.

⛔ **Nenhum token vai dentro do app.** Os dois repositórios que o app lê são públicos; o token só existe no
Actions, para PUBLICAR.

## Roteiro da transição (sem parar a clínica)

As máquinas instaladas hoje rodam uma versão que lê as releases **do Clinica**. Elas só aprendem o endereço
novo atualizando para uma versão que o conhece — e essa versão precisa estar **no Clinica**.

1. **Merge deste PR** e criação do repositório, do token e do secret (acima).
2. **Publicar os cinco apps** (uma tag por `git push`, como sempre). Cada release sai nos **dois** lugares:
   no `clinica-atualizacoes` e, pela **ponte**, no Clinica. As máquinas antigas acham a versão no Clinica e
   atualizam; a versão nova já lê do `clinica-atualizacoes` primeiro.
3. **Esperar todas as máquinas atualizarem.** Como conferir: o rodapé do faturamento e a versão nos apps
   (Ajuda e suporte) de cada máquina; ou, sem ir até elas, a trilha de entrada dos apps. Inclua máquinas que
   ficam desligadas (férias, posto reserva): **a que não abriu ainda continua lendo do Clinica**.
4. **Desligar a ponte**: variável `ATUALIZACOES_PONTE` = `desligada`. A partir daí as releases saem só no
   repositório novo.
5. **Só então tornar o Clinica privado.** Uma máquina esquecida numa versão antiga para de atualizar; a
   solução é reinstalar pelo Setup do repositório novo (`…/clinica-atualizacoes/releases/latest`).

A versão nova lê o repositório novo **primeiro** e completa, canal a canal, com o Clinica enquanto o novo
não tiver os cinco apps (vence a versão maior). Por isso a ordem dos passos 1–2 não prende ninguém: publicar
antes de o repositório existir só mantém a leitura no Clinica (`FonteAtualizacaoGithub`, com teste).

### O que ainda depende do Clinica ser público

| O quê | Onde | O que acontece quando ficar privado | Ação |
|---|---|---|---|
| Atualização dos 5 apps | `FonteAtualizacaoGithub`, `release.yml` | resolvido por este PR | — |
| Instalação da VPS por `curl … raw.githubusercontent.com/…/Clinica/main/deploy/vps/*.sh` | `deploy/vps/preparar-vps.sh`, `instalar-gestao.sh`, `tunel-ssh.sh`, `docs/deploy-automatico.md` | o `curl` dá 404 | só afeta **instalação nova** de VPS: copiar os scripts para a VPS (ou `curl` com token) — a VPS já instalada não usa |
| Deploy do portal, da gestão e do site | `deploy-portal.yml` | continua (roda no Actions do próprio repositório), agora gastando minutos pagos | ver "Custo" |
| Links de release em documentos | `docs/operacao-infusoes-safeid.md`, `publish-exe.bat`, este documento (antes) | link quebrado para quem não tem acesso | só histórico |
| Instalador na máquina nova | página de releases | o Setup passa a sair de `…/clinica-atualizacoes/releases/latest` | avisar o suporte |
| Tablet (portal) | publicado pelo `deploy-portal.yml` na VPS | não lê o GitHub | — |

Nenhuma tela do app abre link do GitHub. (As videoaulas da aba Treinamento, que baixavam das releases, saíram por inteiro em nov/2026.)

## Custo do Actions com o repositório privado

Repositório público não paga minuto; privado consome a cota do plano (GitHub Free: 2.000 min/mês; Pro:
3.000) e o excedente é cobrado — **Windows conta 2×**. Medido nos últimos 30 dias (18/10 a 18/11/2026):

| Workflow | Execuções/mês | Minutos por execução | Minutos cobrados/mês |
|---|---|---|---|
| CI do PR (`build-exe`) | 134 (≈ 98 PRs) | 12 Windows (×2) + 39 Linux = 63 | ≈ 6.300 a 8.400 |
| Deploy do portal (cron a cada 15 min + push) | 735 | ≈ 3 Linux | ≈ 2.200 |
| Release (por app) | 75 | 4 Windows (×2) + 1 Linux = 9 | ≈ 680 |
| **Total** | | | **≈ 9.200 a 11.300** |

As videoaulas (`Videoaulas (Treinamento)` e `Publicar videoaulas`) saíram em nov/2026: nos mesmos 30 dias elas
gastaram ≈ 7.200 minutos cobrados — 8 rodadas de gravação (≈ 7.090) e 39 de publicação (≈ 110), estas disparadas
por TODO push de tag de release (filtro de `paths` não vale para tag) e quase todas falhando. Sem elas, um push
de tag dispara só o `Release`.

Acima da cota, a ≈ US$ 0,008 por minuto cobrado: **≈ US$ 55 a 75 por mês** no Free, ≈ US$ 50 a 65 no Pro
(preço público do GitHub conhecido em 2026; confira a página de cobrança antes de decidir).

Como reduzir, do maior para o menor ganho:

1. **Deploy do portal:** o cron de 15 em 15 minutos responde por ~2.000 min. Ele só procura o que publicar;
   trocar para de hora em hora (ou só push + disparo manual) corta ~75–100% disso.
2. **CI só quando o código muda:** `paths-ignore` para `docs/**` e `*.md` no `build-exe.yml`; PR só de
   documento não precisa dos 6 lotes.
3. **Cancelar rodada velha do mesmo PR** (`concurrency` com `cancel-in-progress: true` no `build-exe.yml`):
   cada push novo num PR hoje roda tudo de novo.
4. **Runner próprio** (self-hosted) na máquina Windows de trabalho ou na VPS: minuto não cobrado; o custo vira
   manter a máquina ligada e atualizada — e runner próprio em repositório privado é seguro, ao contrário do público.
5. Os 2 jobs Windows (`conferencias`, `publicar`) são os que contam 2×; o que puder ir para Linux corta pela metade.

## Como funciona no app (dez/2026: só em segundo plano, instala ao fechar)

Pedido do dono: a atualização nunca segura nem reinicia a abertura, e uma máquina não pode mais entrar
em laço de atualização (abre → atualiza → reabre → atualiza…).

1. **Na abertura**: o app abre na versão que tem, sem esperar rede. Em segundo plano, procura a versão
   nova, baixa e **agenda a instalação para quando o app fechar** (`WaitExitThenApplyUpdates`, sem
   reabrir o app depois). A próxima abertura, pela pessoa, já entra atualizada.
2. **Com o app aberto**: a mesma verificação roda de tempos em tempos (30 min na suíte, 2 h no
   faturamento) e também só agenda para o fechamento.
3. **Botão "Atualizar para vX.Y.Z"** (faturamento, rodapé da sidebar): é o ÚNICO caminho que instala na
   hora e reinicia — por escolha de quem usa.
4. A versão em uso aparece no rodapé.
5. O Velopack não instala nada sozinho na partida (`SetAutoApplyOnStartup(false)` nos cinco `Program.cs`).

### A trava contra o laço (`TravaDeAtualizacao`)

Um arquivo por app em `%LocalAppData%\ClinicaSemDor\atualizacao\<app>.json` guarda a versão agendada,
de qual versão e quando. As regras (todas com teste em `TravaDeAtualizacaoTests`):

- **Só versão maior que a instalada** é agendada: sem downgrade e sem reaplicar a mesma.
- **Na abertura seguinte**, se a instalada ainda é a antiga, a instalação falhou: aquela versão fica
  **suspensa por 24 h** a partir da tentativa, e o motivo vai para o log do app (com o caminho do log do
  Velopack, `%LOCALAPPDATA%\velopack\velopack_<app>.log`, onde está o porquê).
- **No máximo uma tentativa por versão por dia.** Uma versão MAIS nova que a suspensa pode ser agendada.
- Arquivo ilegível ou sem permissão vale como "sem registro" — e, como nada reinicia sozinho, isso não
  vira laço.

**Desligar o computador com o app aberto** conta como tentativa que falhou (o Windows encerra também o
instalador que esperava o app fechar): a versão volta a ser tentada no dia seguinte. É o preço de nunca
repetir uma instalação que falha.

### Por que havia laço (out/2026)

Diagnosticado em 26/10/2026 pelo `velopack_<app>.log` da máquina (a correção ficou na branch
`claude/atualizacao-sem-laco` e nunca entrou na `main`):

1. O `Update.exe apply` falhava ao trocar a pasta do app (`os error 32`, arquivo em uso: outra janela do
   app, antivírus, ou o `Failed to wait for process … Acesso negado. Continuing...`).
2. Chamado com reinício (`ApplyUpdatesAndRestart`), ele **relançava a versão ANTIGA**.
3. A versão antiga achava a mesma novidade no feed e chamava `ApplyUpdatesAndRestart` de novo — o código
   não tinha memória entre aberturas.
4. E o `VelopackApp.Build().Run()` padrão ainda reaplica, em toda partida, o pacote já baixado.

O que fecha cada elo hoje: nenhuma instalação reinicia (1–2), a trava lembra a tentativa (3) e a
instalação automática na partida está desligada (4).

### 🧑‍💻 UX · 🛠️ DX · 🤝 CX

- 🧑‍💻 **UX** — o app abre sempre na hora, sem a tela "atualizando" nem reinício; a versão nova chega na
  abertura seguinte ao fechamento. Uma instalação que falha não prende ninguém.
- 🛠️ **DX** — a regra mora em duas classes puras (`TravaDeAtualizacao`, `AtualizacaoAoFechar`), as mesmas
  na suíte e no faturamento, testadas sem Velopack; o Velopack fica num adaptador (`AtualizadorVelopack`)
  que não tem método de reinício.
- 🤝 **CX** — fim do suporte por acesso remoto para destravar máquina; a contrapartida é a versão nova
  chegar uma abertura depois (e, se o PC for desligado com o app aberto, um dia depois).

### O que não foi feito

- **Versão obrigatória antes do login** (branch `atualizacoes/atualizacao-antes-do-login`, nunca entrou na
  `main`): contradiz "sem reinício na abertura". Se o dono quiser de volta para versões com migration, ela
  precisa passar pela mesma trava.
- **Aviso na tela da suíte** de que há versão pronta para o fechamento: a suíte só registra no log (o
  faturamento já mostra o snackbar e o botão).

## Instalação correta (uma vez por máquina)

1. Abra <https://github.com/lucaszaous-creator/clinica-atualizacoes/releases> (até a transição terminar, as
   mesmas versões também estão nas releases do Clinica).
2. Baixe e execute o Setup do app (tabela abaixo).
3. Pronto — a partir daí as versões novas chegam sozinhas.

⚠️ **Não distribua o exe portátil** (`publish-exe.bat` ou artefato "Build EXE" do Actions) para uso na
clínica: nesse formato o Velopack se considera não-instalado e o auto-update fica desativado.

## Como publicar uma versão nova

```bash
git tag recepcao-v1.2.80
git push origin recepcao-v1.2.80
```

Ou **Actions → "Release (instalador + auto-update)" → Run workflow**, escolhendo o app, a versão e, se for o
caso, **Atualização obrigatória**. A versão que traz migration (desde a última versão daquele app) sai
obrigatória sozinha.

## Os apps e os canais

| App | Instalador | Canal |
|---|---|---|
| Faturamento | `Clinica.Faturamento-win-Setup.exe` | `win` (padrão — **não mudar**) |
| Recepção | `Clinica.Recepcao-recepcao-Setup.exe` | `recepcao` |
| Consultório | `Clinica.Clinico-clinico-Setup.exe` | `clinico` |
| Financeiro | `Clinica.Financeiro-financeiro-Setup.exe` | `financeiro` |
| Gerente Geral | `Clinica.Gerente-gerente-Setup.exe` | `gerente` |

⚠️ Mudar o `packId` ou o canal do faturamento faz as instalações que já existem perderem o canal de
auto-update e **pararem de atualizar**.

## Arquivos envolvidos

| Papel | Arquivo |
|---|---|
| De onde ler (repositório novo, com o Clinica de reserva na transição) | `src/Clinica.Desktop.Shell/Atualizacao/FonteAtualizacaoGithub.cs` |
| Cliente de update do faturamento | `src/Clinica.Desktop/UpdateService.cs` |
| Cliente de update dos apps da suíte | `src/Clinica.Desktop.Shell/Shell/AtualizadorSuite.cs` |
| Fluxo "instala ao fechar" e trava contra o laço (suíte e faturamento) | `src/Clinica.Desktop.Shell/Atualizacao/AtualizacaoAoFechar.cs`, `TravaDeAtualizacao.cs`, `AtualizadorVelopack.cs` |
| Publicação (os dois repositórios, a ponte, a marca de obrigatória) | `.github/workflows/release.yml` |
| Canais visíveis para clientes antigos | `.github/workflows/sincronizar-atualizacoes.yml`, `tools/sincronizar-atualizacoes.py` |

## UX · DX · CX

- 🧑‍💻 **UX** — quem atende não vê diferença: a atualização continua chegando sozinha, durante e depois da troca.
- 🛠️ **DX** — o endereço mora em duas constantes (`FonteAtualizacaoGithub.Repositorio`/`RepositorioAnterior`);
  a regra da transição tem teste (`AtualizacaoCanaisTests`); o token só existe no Actions.
- 🤝 **CX** — o código deixa de ser público sem parar a clínica; o custo novo é o do Actions (acima), que
  tem três cortes baratos.

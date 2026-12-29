# Deploy do portal, da gestão e do site público na VPS (nov/2026; homologação antes da produção desde dez/2026)

> **Dez/2026 (proposta do Arquiteto, passos 2 e 6):**
> - O merge na `main` que mexe no portal publica na **homologação**, não na produção: ensaia a
>   migration no banco de homologação, publica o portal e roda o **aceite HTTP** com dados fictícios.
> - A **produção** sai só por **Run workflow** com o alvo `producao`, depois da **aprovação do dono**
>   (ambiente `producao`) e **depois das 18h** (seg–sex), salvo urgência com motivo escrito. Ela não
>   compila nada: **promove o último pacote aceito na homologação**. O `--pular-hml` saiu do caminho
>   automático; a VPS recusa a produção sem os dois relatórios de homologação do mesmo SHA-256.
> - O **site público** continua sozinho, a cada 15 min.
>
> Antes: nov/2026, o merge publicava o portal e a gestão direto na produção, com `--pular-hml`;
> passo 2 (dez/2026), a produção por Run workflow, ainda com `--pular-hml`.

## Como funciona

`.github/workflows/deploy-portal.yml` roda **no merge** que mexe no portal (homologação), **a cada
15 min** (só o site público) e à mão (**Actions → "Deploy do portal, da gestão e do site (VPS)" → Run
workflow**, na `main`):

- alvo `homologacao`: o mesmo que o merge faz (útil depois de recriar a homologação);
- alvo `producao`: promove o último aceite da homologação (portal + gestão) e o site público, se houver versão nova;
- alvo `site`: só o site público, mesmo sem versão nova;
- `urgencia`: preencha **só** para a produção entre 07h e 18h, de segunda a sexta — o motivo vai para o
  resumo do run. Vazio nesse horário, o job `aprovacao` para com "Horário da clínica".

```mermaid
flowchart LR
  M[merge na main] --> C[conferir: redes]
  C --> E[migrar-hml: ensaio da migration]
  E --> H[portal-hml: publica + aceite HTTP]
  H --> A[(artefato aprovado-hml)]
  R[Run workflow: producao] --> K[candidato: último aceite]
  A --> K
  K --> D[aprovacao: dono + 18h]
  D --> P[portal-promover + gestão]
```

1. **Há o que publicar?** Lê a `main` e o `publicado` do `clinica-site`. Sem o secret `VPS_DEPLOY`, não
   publica nada. O `clinica-site` lido é o do MESMO dono do repositório (`github.repository_owner`).
2. **Homologação** (merge ou alvo `homologacao`):
   - **conferir:** testes da API do portal, do tablet e da gestão web, o atualizador e o catálogo;
   - empacota o portal (sem migration), a gestão e o `PrepararHomologacao` (linux-x64);
   - `clinica-deploy migrar-hml`: aplica as migrations do commit no banco de homologação (o nome do
     banco vem do `portal.env` da homologação; a ferramenta recusa outro nome);
   - `clinica-deploy portal-hml`: publica o pacote na homologação (`atualizar-posto.py hml`) e roda
     `verificar-continuidade-hml.py` com a credencial `/etc/clinica-posto-hml/aceite-hml.json`. O
     aceite antigo do mesmo pacote é apagado **antes**, então um aceite que falha não deixa aprovação velha;
   - verde: o artefato **`aprovado-hml`** (30 dias) guarda o commit, o portal aceito (nome + SHA-256),
     o pacote da gestão e a migration mais nova do commit.
3. **Produção** (alvo `producao`):
   - **candidato:** acha o último `aprovado-hml` da `main` e mostra o commit no resumo. Se a `main` andou
     depois dele, avisa — para levar o mais novo, rode antes com alvo `homologacao`;
   - **aprovação:** o job `aprovacao` usa o ambiente `producao` (o GitHub espera o dono aprovar) e
     confere a janela das 18h. Fica num job próprio para a espera não segurar a VPS;
   - **publicar:** `clinica-deploy portal-promover` usa o pacote que **já está** no stage da homologação
     (nada é copiado do GitHub) e o `atualizar-posto.py producao` confere os relatórios de homologação
     do mesmo SHA-256. A gestão é a do artefato, conferida pelo SHA-256. Na VPS: backup, troca do
     release, teste de saúde e **volta sozinho ao anterior se falhar**.
4. **Site público** (`clinicasemdormacae.com.br`, job `site`): o branch `publicado` do `clinica-site`, que o CI
   de lá só gera quando o portão de conteúdo passa. Mudar só o site não reinicia o portal. Na VPS,
   `clinica-deploy site` roda o `infra/atualizar.py` do `clinica-site`: confere cada arquivo pelo
   manifesto, prepara `releases/<commit>`, troca o `current` e volta ao anterior se o Nginx não responder.

Um site público que falhou é tentado de novo na janela seguinte de 6 h (ou já, com Run workflow). A
**migration da produção** continua saindo pelo release do app (o Gerente aplica ao abrir); o que mudou é
que ela já rodou antes no banco de homologação. Se o portal precisar de tabela que ainda não existe, o
atualizador recusa e nada muda. A gestão entra depois de `deploy/vps/instalar-gestao.sh` (uma vez, como
root, com o portal novo no ar) e de uma rota `^/gestao` no túnel acima da do portal; até lá, o deploy a pula.

**Faxina do stage da homologação:** cada publicação de homologação mantém os **3 pacotes aceitos mais
novos** (e os relatórios deles) em `/home/clinica-admin/tablet-stage`; a produção apaga o pacote que
promoveu. Um aceite com mais de 3 merges de idade não pode mais ser promovido: rode `homologacao` de novo.

## Configurar uma vez (só a VPS)

1. **Túnel do SSH (à parte do túnel do site):** o `cloudflared-site` é proibido de abrir conexão TCP
   local (o `probe.py` confere a cada partida; é o que protege o banco), então o SSH tem conector
   próprio. Em Networking → Tunnels → **Create Tunnel** → Cloudflared, nome `clinica-ssh`; copie o
   token (o `eyJ…` do comando de instalação) e adicione a rota `ssh.clinicasemdormacae.com.br` →
   `ssh://localhost:22`. Na VPS, como root:
   `bash <(curl -fsSL https://raw.githubusercontent.com/lucaszaous-creator/Clinica/main/deploy/vps/tunel-ssh.sh)`.
2. **Access:** em Zero Trust → Access → *Service Auth*, crie um service token `github-deploy`. Em
   *Applications*, crie uma aplicação *Self-hosted* para `ssh.clinicasemdormacae.com.br`, com uma
   política **Service Auth** que inclua esse token.
3. **Na VPS, como root:**
   ```bash
   bash <(curl -fsSL https://raw.githubusercontent.com/lucaszaous-creator/Clinica/main/deploy/vps/preparar-vps.sh)
   ```
   O script pede o Client ID e o Client Secret do token e imprime **uma linha**.
4. **GitHub:** Clinica → Settings → Secrets and variables → Actions → *New repository secret*
   `VPS_DEPLOY` = a linha.
5. **Leitura do `clinica-site` (repositório privado):** em github.com → Settings → Developer
   settings → *Fine-grained tokens* → *Generate new token*, com o repositório `clinica-site` e a
   permissão **Contents: Read-only**, sem vencimento ou com vencimento longo. Salve no Clinica como
   o secret `SITE_READ_TOKEN`. Na próxima janela de 15 min, o deploy roda.

### Na organização `SemDorclinica` (dez/2026)

Os repositórios estão migrando de `lucaszaous-creator` para a organização `SemDorclinica`. O
workflow funciona nas duas contas sem edição: lê o `clinica-site` do mesmo dono e usa
`secrets.SITE_READ_TOKEN || github.token`. Secrets que o `Clinica` da organização precisa:

- `VPS_DEPLOY` (o mesmo do passo 4) — obrigatório para este deploy;
- `ATUALIZACOES_TOKEN` — obrigatório para o release dos apps, que continua publicando em
  `lucaszaous-creator/Clinica` e `lucaszaous-creator/clinica-atualizacoes` (destinos fixos de
  propósito: as máquinas antigas leem de lá);
- `SITE_READ_TOKEN` — opcional: lá o `clinica-site` é público e o token do próprio Actions basta.

Na conta pessoal o `clinica-site` é privado: sem o `SITE_READ_TOKEN`, o passo 1 falha com
"main do clinica-site não encontrada".

Pré-requisito do portal: `/opt/clinica-tablet/current` apontando para o release no ar. Em set/2026
ele não foi encontrado (`docs/retomada-publicacao-portal.md`). Sem isso, o deploy falha sem mexer
em nada.

## Se der errado

- **"Conferir" vermelho:** nada foi publicado. Corrija na `main`.
- **"Ensaiar a migration" vermelho:** a migration falhou no banco de homologação — é o aviso que a
  produção não recebia. Nada foi publicado. Corrija a migration na `main`.
- **"Publicar o portal na homologação e rodar o aceite" vermelho:** se a saúde falhou, a homologação
  voltou ao release anterior; se o aceite falhou, ela fica no pacote novo **sem aceite**, e a produção
  continua promovendo o aceite anterior. O log do passo diz qual `assert` caiu.
- **"Sem aceite da homologação" no job `candidato`:** nenhum aceite nos últimos 30 dias; rode com alvo
  `homologacao` e, verde, com `producao`.
- **"este pacote não está no stage da homologação":** a faxina já levou o pacote (mais de 3 merges
  depois). Rode com alvo `homologacao` e promova o novo.
- **"Publicar" vermelho na produção:** o atualizador já voltou ao release anterior. O log do passo e
  `/var/backups/clinica-tablet-continuidade-*` dizem o que houve.
- **Voltar uma versão:** reverta o commit na `main`, espere a homologação ficar verde e rode o Run
  workflow com alvo `producao`; ou, no console, aponte `current` para o release anterior e reinicie o serviço.
- **Emergência sem homologação** (homologação fora do ar e produção quebrada): só no console, como root,
  com o motivo escrito — `python3 atualizar-posto.py producao <pacote> <sha256> <anterior> --pular-hml "<motivo>"`.
  O relatório registra a **dispensa**, nunca uma aprovação.
- **Desligar todo deploy (inclusive o site público):** apague o secret `VPS_DEPLOY`.
- **"Horário da clínica" no job `aprovacao`:** publique depois das 18h ou preencha `urgencia`.
- **"A base contém credenciais protegidas; dispensa recusada sem exibir valores."** A publicação
  em produção sem homologação (`--pular-hml`) roda com a cifra de credenciais DESLIGADA e sem a
  chave, então recusa qualquer valor `enc:` em `Configuracoes` que o portal precisaria abrir. A
  regra mora em `deploy/tablet/regras_publicacao.py` (`verificar_sem_credenciais_cifradas`).

### A exceção do conector TISS (nov/2026)

O deploy de 18/11/2026 (run 44372401783) parou nesse passo por causa de `TissSenha:Amil` e
`TissSenha:Petrobras`, gravadas cifradas pelo conector TISS. Desde então a trava **dispensa só os
prefixos de `PREFIXOS_CIFRADOS_DO_CONECTOR_TISS`** — hoje **`TissSenha:`**, a única chave que o
`CredenciaisTissService` cifra (o login `TissLogin:` fica em claro) — e continua recusando qualquer
outra credencial cifrada, inclusive a mistura das duas.

- **Por que é seguro:** quem abre `TissSenha:*` é só o conector (`AbrirParaEnvioAsync`), no servidor
  dele, com a chave dele. O portal (`Clinica.Assinaturas.Api`) não referencia nada do TISS; a /gestao
  hospeda telas que só perguntam se a senha EXISTE (`ParaATelaAsync`: `!IsNullOrEmpty`, sem decifrar);
  `deploy/tablet` não lê essas chaves.
- **Um lugar só:** a lista é a mesma no C# (`CredenciaisTissService.PrefixosCifradosForaDoPortal`) e no
  Python; `CredenciaisCifradasForaDoPortalTests` falha se as duas divergirem, se o serviço cifrar uma
  chave fora delas ou se surgir um método que grava sem entrar no teste.
- **Testes:** `python3 -m unittest discover -s deploy/tablet -p 'test_*.py'` (a consulta de verdade, em
  SQLite: só `TissSenha:` passa; outra cifrada recusa com a mesma frase; a mistura recusa).

## UX · DX · CX

- 🧑‍💻 **UX:** o portal e a gestão não reiniciam mais no meio do atendimento por causa de um merge. O
  que chega à clínica já foi publicado e usado (com dados fictícios) na homologação, com o MESMO
  pacote. A melhoria chega quando o dono aprova, depois das 18h. Uma atualização que derrube a saúde
  volta sozinha.
- 🛠️ **DX:** quem mergeia vê no mesmo dia, no run do merge, se a migration roda no Postgres e se o
  portal passa no aceite. O `clinica-deploy` ganhou três alvos (`migrar-hml`, `portal-hml`,
  `portal-promover`) e perdeu o `portal` com `--pular-hml`. A produção não compila: o que vai é o
  artefato `aprovado-hml`, e o resumo do run diz qual commit.
- 🤝 **CX:** a produção deixa de ser o primeiro lugar onde uma migration roda. Custo: o run do merge
  passa a publicar na homologação (alguns minutos de runner Linux por merge que mexe no portal); a
  promoção é mais curta que o deploy antigo, porque não compila. A homologação divide a VPS com a
  produção, com teto de CPU e memória (`clinica-posto-hml`: 50%, 448 MB).

## Disco da VPS: faxina e conferência (nov/2026)

**O que aconteceu em 24/11/2026:**
- O disco da VPS encheu: 82 releases em `/opt/clinica-tablet/releases` e os pacotes de todos os deploys em
  `/home/clinica-admin/tablet-stage`.
- O Postgres caiu às 19:40:23 (PANIC: sem espaço) e voltou às 19:40:56. Às 20:23 ele recusou conexões novas até a
  limpeza.
- O deploy da assinatura na gestão falhou no `scp`.

**O que mudou:**
- **Faxina depois de publicar** (`deploy/tablet/regras_publicacao.py` → `faxina_depois_de_publicar`, chamada no fim
  do `atualizar-posto.py`):
  - roda só depois de uma publicação saudável;
  - mantém o release novo, o anterior (o recuo) e os 5 mais novos, cada um com o seu `-runtime`;
  - apaga o pacote já instalado do stage;
  - se falhar, é aviso: nunca desfaz a publicação;
  - vai dentro do pacote, então não precisa reinstalar o `clinica-deploy`.
- **Espaço livre na VPS** (`deploy-portal.yml`): antes de qualquer `scp`, o workflow confere `df /`. Com menos de
  5G livres, para com "Disco da VPS quase cheio" e não copia nem troca nada.
- **Ficam para a direção decidir** (nada apagado):
  - `/opt/clinica-posto-hml/releases` (46 releases, 7,9G);
  - os backups por publicação em `/var/backups/clinica-tablet-continuidade-*` (81, cerca de 5G);
  - os dumps diários em `/var/backups/clinica` (1,5G).

**UX · DX · CX:**
- 🧑‍💻 **UX:** a clínica não fica sem banco por causa do disco do deploy.
- 🛠️ **DX:** a regra é pura e tem teste (`test_regras_publicacao.py`); o aviso do workflow diz o que fazer.
- 🤝 **CX:** um risco de produção a menos, sem custo de Actions.

## `site_ref`: testar as telas de um PR do clinica-site na homologação (dez/2026)

O Run workflow tem o campo `site_ref` (padrão `main`): branch, tag ou commit (inteiro ou abreviado) do clinica-site
cujas telas do portal entram no pacote. **Só vale com `alvo=homologacao`**; com `producao` ou `site` e qualquer valor
que não seja `main`, o workflow falha logo no início (`pronto`), dizendo o porquê. O Resumo do job registra o sha
completo usado.

- **UX**: quem testa vê na homologação as telas do PR antes do merge, sem esperar a main mudar.
- **DX**: uma decisão num lugar só (passo "Versões do clinica-site"); o `needs.pronto.outputs.site` já alimentava os checkouts.
- **CX**: a produção continua promovendo só o aceite da main; telas de PR nunca chegam a ela.

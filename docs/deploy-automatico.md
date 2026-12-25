# Deploy do portal, da gestão e do site público na VPS (nov/2026; homologação antes da produção desde dez/2026)

> **Dez/2026 (proposta do Arquiteto, passos 2 e 6):**
> - O merge na `main` que mexe no portal publica na **homologação**, não na produção: ensaia a
>   migration no banco de homologação, publica o portal e roda o **aceite HTTP** com dados fictícios.
> - A **produção** sai só por **Run workflow** com o alvo `producao`, depois da **aprovação do dono**
>   (ambiente `producao`) e **depois das 18h** (seg–sex), salvo urgência com motivo escrito. Ela não
>   compila nada: **promove o último pacote aceito na homologação**. O `--pular-hml` saiu do caminho
>   automático; a VPS recusa a produção sem os dois relatórios de homologação do mesmo SHA-256.
> - A produção aplica **a migration antes de trocar a web**, com backup, e para se algo falhar
>   (seção "Migration na produção"). Antes, quem mudava o banco era o primeiro app aberto na clínica.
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
  D --> B[migrar-producao: backup + migration]
  B --> P[portal-promover + gestão]
  B -. falhou .-> X[para: a web no ar continua]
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
     o pacote da gestão, o migrador do ensaio (nome + SHA-256) e a migration mais nova do commit.
3. **Produção** (alvo `producao`):
   - **candidato:** acha o último `aprovado-hml` da `main` e mostra o commit no resumo. Se a `main` andou
     depois dele, avisa — para levar o mais novo, rode antes com alvo `homologacao`;
   - **aprovação:** o job `aprovacao` usa o ambiente `producao` (o GitHub espera o dono aprovar) e
     confere a janela das 18h. Fica num job próprio para a espera não segurar a VPS;
   - **banco:** `clinica-deploy migrar-producao` aplica as migrations que faltam, com backup antes
     (seção "Migration na produção"). Falhou, o job para aqui: portal e gestão não são trocados;
   - **publicar:** `clinica-deploy portal-promover` usa o pacote que **já está** no stage da homologação
     (nada é copiado do GitHub) e o `atualizar-posto.py producao` confere os relatórios de homologação
     do mesmo SHA-256. A gestão é a do artefato, conferida pelo SHA-256. Na VPS: backup, troca do
     release, teste de saúde e **volta sozinho ao anterior se falhar**.
4. **Site público** (`clinicasemdormacae.com.br`, job `site`): o branch `publicado` do `clinica-site`, que o CI
   de lá só gera quando o portão de conteúdo passa. Mudar só o site não reinicia o portal. Na VPS,
   `clinica-deploy site` roda o `infra/atualizar.py` do `clinica-site`: confere cada arquivo pelo
   manifesto, prepara `releases/<commit>`, troca o `current` e volta ao anterior se o Nginx não responder.

Um site público que falhou é tentado de novo na janela seguinte de 6 h (ou já, com Run workflow). Se o portal precisar de tabela que ainda não existe, o
atualizador recusa e nada muda. A gestão entra depois de `deploy/vps/instalar-gestao.sh` (uma vez, como
root, com o portal novo no ar) e de uma rota `^/gestao` no túnel acima da do portal; até lá, o deploy a pula.

**Faxina do stage da homologação:** cada publicação de homologação mantém os **3 pacotes aceitos mais
novos** (e os relatórios deles) em `/home/clinica-admin/tablet-stage`; a produção apaga o pacote que
promoveu. Um aceite com mais de 3 merges de idade não pode mais ser promovido: rode `homologacao` de novo.

## Migration na produção (dez/2026)

**O problema:** a publicação trocava o portal e a gestão sem olhar o banco, e a migration esperava o
primeiro app novo abrir. Até lá, a gestão nova ficava no ar pedindo uma tabela que ainda não existia.

**Agora**, no job `producao`, antes do portal e da gestão, com o **mesmo migrador** (SHA-256) que fez o ensaio
na homologação, `clinica-deploy migrar-producao`:

1. pergunta quantas migrations faltam. Nenhuma: segue, sem backup e sem esperar nada;
2. faz o **backup** do banco inteiro em `/var/backups/clinica-migracao-<data>/clinica.dump` (só o root lê) e
   confere que ele abre. Sem espaço ou com o dump falho, para. Se uma tabela estiver presa por mais
   de 15 s, o backup também desiste, e nada é migrado nem trocado;
3. aplica **como o dono das tabelas** (`SET ROLE` para o dono do `__EFMigrationsHistory`, o `clinica`), nunca
   como superusuário: a tabela nova nasce do mesmo dono de sempre, e a gestão ganha o acesso pelo
   `ALTER DEFAULT PRIVILEGES` do `papel-gestao.sql`;
4. usa a **mesma trava dos apps** (`727411`). Espera até 2 minutos; sem ela, não migra (os apps seguem sem a
   trava depois de 60 s, porque lá há alguém esperando a tela);
5. aplica **todas as pendentes ou nenhuma**, numa transação só, e desiste se uma tabela estiver presa por mais
   de 15 s. O ensaio da homologação passa pelo mesmo código.

**Os apps antigos abertos** continuam funcionando com o banco à frente: as migrations só acrescentam
(`tools/verificar-suite.py` acusa a destrutiva), e o app só olha as que conhece. É o que já acontecia quando um
posto abria a versão nova antes dos outros. O app novo que abrir depois não acha nada pendente; se abrir antes,
ele migra e a publicação é que não acha.

**O que dá e o que não dá para desfazer:**

| Quando falha | O banco | A web |
|---|---|---|
| antes ou durante a migration | fica como estava | não é trocada |
| depois da migration (o portal ou a gestão não sobe) | fica **à frente**; ninguém o volta sozinho | o serviço que falhou volta ao release anterior, que funciona com o banco à frente |

Voltar o banco é restaurar o `clinica.dump` à mão, como root, com a clínica parada: **perde o que foi gravado
depois do backup**. É para dado estragado, não para tela com erro; tela se conserta com outra versão.

**Instalar uma vez, antes da primeira produção com este fluxo** (como root na VPS, de um clone da `main`
atualizada; o sudoers não muda e o `preparar-vps.sh` **não** serve, porque troca a chave do deploy):

```bash
cp -a /usr/local/sbin/clinica-deploy /root/clinica-deploy.antes
install -m 0755 -o root -g root deploy/vps/clinica-deploy /usr/local/sbin/clinica-deploy
```

Sem isso, o alvo `producao` para com "clinica-deploy da VPS desatualizado" e nada é trocado. A homologação
continua funcionando com o comando antigo.

**Voltar atrás:** reverter o PR e esperar a homologação ficar verde (o aceite volta ao formato antigo). O
`clinica-deploy` novo pode ficar: ele só ganhou um alvo.

### As opções comparadas

| | UX (quem usa) | DX (quem mantém) | CX (a clínica) |
|---|---|---|---|
| **A. A publicação migra antes da web** (escolhida) | a tela nova já sobe com o banco pronto | um alvo a mais no `clinica-deploy`; o migrador é o do ensaio | backup em toda migration, fora do horário; pede uma instalação na VPS |
| B. A publicação só confere e recusa se faltar migration | não quebra, mas a web espera alguém abrir o app novo | menor de todas | a publicação da noite trava à espera de um computador da clínica |
| C. A gestão web migra ao subir | igual à A | menos peças | o serviço exposto na internet passaria a poder mudar o esquema: a gestão perde o privilégio mínimo |
| D. Como estava (o primeiro app migra) | tela com erro até alguém abrir a versão certa | nada a fazer | erro na frente de quem atende |

- 🧑‍💻 **UX:** ninguém vê tela pedindo tabela que não existe. A publicação demora mais só quando há migration
  (o tempo do backup).
- 🛠️ **DX:** a regra mora em `deploy/tablet/homologacao/Migrar.cs`, usada pelo ensaio e pela produção. Falhou, o
  passo "Aplicar a migration no banco de produção" fica vermelho com o erro do Postgres, sem dado de paciente.
- 🤝 **CX:** a falha acontece às 18h, com backup e a versão antiga no ar, e não às 8h no balcão. Custo: um dump
  por publicação com migration, que ninguém apaga sozinho (entra na lista "Ficam para a direção decidir", abaixo).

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
- **"clinica-deploy da VPS desatualizado":** falta a instalação única de "Migration na produção". Nada foi trocado.
- **"Aceite antigo":** o último aceite é de antes do migrador. Rode `homologacao` e, verde, `producao`.
- **"Aplicar a migration no banco de produção" vermelho:** portal e gestão não foram trocados. O log do passo diz o
  motivo. Trava presa ou tabela em uso: feche os apps e rode de novo. Erro da própria migration: corrija na `main`.
  Se a conexão caiu no meio, rode de novo: ele só aplica o que faltar.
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
  - os dumps diários em `/var/backups/clinica` (1,5G);
  - os backups de cada migration em `/var/backups/clinica-migracao-*` (dez/2026).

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

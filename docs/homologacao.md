# Homologação do portal (dez/2026)

A homologação é **`https://homologacao.clinicasemdormacae.com.br`**, na mesma VPS do portal:
serviço `clinica-posto-hml` (limites: CPU 50%, 448 MB), banco `clinica_posto_hml_AAAAMMDD`, papel
`clinica-posto-hml`. Ela serve para provar o **mesmo pacote** antes da produção
(`deploy/tablet/atualizar-posto.py hml` + `deploy/tablet/verificar-continuidade-hml.py`).
Proposta completa: `Shared/Clinica/ci-homologacao/PROPOSTA.md` (Arquiteto, 08/12/2026).

## Só dados fictícios (passo 5)

| | Antes (até nov/2026) | Agora |
|---|---|---|
| Usuários | cópia dos usuários clínicos reais, **com o hash e o sal da senha** | `hml.medica` (Profissional), `hml.recepcao` (Recepção: a gestão web na Agenda do dia, e o posto) e `hml.gerente` (Gerente, a gestão web inteira), senha própria |
| Profissionais | cópia: nome, **CPF**, registro no conselho | "Dra. Teste Homologação (fictícia)", conselho `000000` |
| Prestador | cópia dos dados da clínica | "CLÍNICA FICTÍCIA DE HOMOLOGAÇÃO", código e CNPJ zerados |
| Pacientes | fictícios | fictícios (igual) |
| TISS | — | sem credencial no banco: não há envio possível |

A ferramenta (`deploy/tablet/homologacao/Program.cs`) não abre banco nenhum além do novo, e
recusa um banco que já tenha usuário, profissional ou paciente.

### Recriar a homologação do zero (uma vez, como root na VPS)

O banco antigo **não é apagado**: fica para voltar atrás até o fim do passo 6.

1. Gere o pacote `tablet-release-*` da `main` (`tools/empacotar-tablet.ps1`) e copie para
   `/home/clinica-admin/tablet-stage`.
2. Escolha a senha dos usuários de teste (8+ caracteres; **não** use a de ninguém da equipe) e
   rode, com o banco novo do dia:
   ```bash
   CLINICA_HML_SENHA='…' python3 deploy/tablet/homologacao/instalar.py \
     /home/clinica-admin/tablet-stage/tablet-release-….tar.gz <sha256> clinica_posto_hml_20261208
   ```
   O instalador cria o banco, semeia, dá as permissões, guarda o `portal.env` antigo como
   `portal.env.<data>`, escreve o novo e **reinicia só** o `clinica-posto-hml`. Ele confere que o
   release e os processos da produção não mudaram.
3. Entre em `https://homologacao…/profissional/` como `hml.medica` e cadastre o autenticador
   (segundo fator). Guarde a chave do autenticador.
4. Monte a credencial do aceite, `/etc/clinica-posto-hml/aceite-hml.json` (root 0600):
   ```json
   {"url": "https://homologacao.clinicasemdormacae.com.br/profissional/",
    "usuario": "hml.medica", "senha": "…", "totp_chave": "…"}
   ```
   E, no GitHub, o secret `CLINICA_HML_CONTAS` no ambiente `homologacao`, com o mesmo conteúdo
   (para os robôs da gestão de homologação, passo 10).

**Voltar atrás:** `mv /etc/clinica-posto-hml/portal.env.<data> /etc/clinica-posto-hml/portal.env` e
`systemctl restart clinica-posto-hml`. O banco antigo continua lá. Depois do passo 6 verde, o banco
antigo (com a cópia dos usuários reais) pode ser apagado pelo dono — decisão dele, nada aqui o apaga: `DROP DATABASE
clinica_posto_hml_20260916;`.

## Homologação automática depois da main (passo 6)

O merge na `main` que mexe no portal publica aqui sozinho (`docs/deploy-automatico.md`):

1. `clinica-deploy migrar-hml` — `PrepararHomologacao migrar <banco do portal.env>` aplica as migrations
   do commit no banco de homologação e imprime `HOMOLOGACAO_MIGRADA; aplicadas_agora=N; ultima=…`;
2. `clinica-deploy portal-hml` — `atualizar-posto.py hml` publica o pacote, e
   `verificar-continuidade-hml.py` (dentro do pacote) roda o aceite com a credencial
   `/etc/clinica-posto-hml/aceite-hml.json`. Os relatórios `<pacote>-hml.json` e
   `<pacote>-aceite-hml.json` ficam em `/home/clinica-admin/tablet-stage`;
3. a produção (`portal-promover`) só aceita um pacote que tenha os dois relatórios do mesmo SHA-256.

Sem a credencial do aceite, o passo 2 falha com "falta /etc/clinica-posto-hml/aceite-hml.json" e a
produção não recebe nada novo. O stage guarda os 3 pacotes aceitos mais novos.

**Um PR (ou uma junção de PRs) na homologação, antes da main:** Actions → "Deploy do portal, da gestão e
do site (VPS)" → Run workflow, escolhendo **o branch** e o alvo `homologacao`. O branch precisa conter o
passo 6. Vai só à homologação: o site público e a produção só saem da `main`, e o aceite de um branch nunca
é promovido. ⚠️ A migration do branch fica aplicada no banco de homologação; se ela mudar ou o PR for
abandonado, recrie a homologação (acima) antes de confiar no ensaio da próxima release.

**Pré-requisito no servidor:** reinstalar o `clinica-deploy` desta versão
(`install -m 0755 deploy/vps/clinica-deploy /usr/local/sbin/clinica-deploy`); o sudoers não muda.

**Voltar atrás:** reverter o PR do passo 6 e reinstalar o `clinica-deploy` da versão revertida.

## Gestão web na homologação (passo 7)

`https://homologacao.clinicasemdormacae.com.br/gestao` — a MESMA gestão web da produção, no serviço
`clinica-gestao-hml`, com o banco de homologação (dados fictícios) e o anel de chaves do portal de
homologação. Quem entra é a equipe fictícia da semente (`hml.gerente` na gestão inteira; `hml.recepcao` na gestão, só a área Recepção, aberta na Agenda › Dia, e no posto pela porta "Meu dia"; `hml.medica` no posto). Banco semeado sem o gerente (antes de 08/12/2026): `PrepararHomologacao completar <banco>` (como postgres, com `CLINICA_HML_SENHA`) acrescenta só o que falta.

| peça | produção | homologação |
|---|---|---|
| serviço / usuário | `clinica-gestao` | `clinica-gestao-hml` |
| socket | `/run/clinica-gestao/gestao.sock` | `/run/clinica-gestao-hml/gestao.sock` |
| configuração | `/etc/clinica-gestao/gestao.env` | `/etc/clinica-gestao-hml/gestao.env` |
| banco / papel | `clinica` / `clinica-gestao` | `clinica_posto_hml_AAAAMMDD` / `clinica-gestao-hml` |
| chaves | `/var/lib/clinica-tablet/chaves` | `/var/lib/clinica-posto-hml/chaves` |
| deploy | `clinica-deploy gestao` (promoção) | `clinica-deploy gestao-hml` (job `hml`) |

Não há porta TCP: o túnel entra pelo socket (grupo `clinica-gestao-proxy`), como na produção. A unidade
não enxerga as pastas da produção (`InaccessiblePaths`) e o papel do banco só existe no banco de
homologação — o instalador PROVA que ele não lê nem grava tabela nenhuma do banco `clinica`.

**Preparo, uma vez (root na VPS, de um clone deste branch):**

1. `bash deploy/vps/instalar-gestao-hml.sh` — usuário, leitura das chaves (ACL), papel do banco,
   `gestao.env`, a unidade e o `clinica-deploy` com o alvo `gestao-hml`. Pode rodar de novo; depois de
   **recriar a homologação** (banco novo), rode de novo: ele guarda o `gestao.env` antigo com a data.
2. Cloudflare, túnel `clinica-site`: rota `/gestao` do endereço da homologação para o socket acima,
   ARRASTADA para cima da rota da homologação (`deploy/gestao/cloudflared-gestao.md`), e o Access.
3. Actions → "Deploy do portal, da gestão e do site (VPS)" → Run workflow, alvo `homologacao`: o job
   `hml` publica o portal, roda o aceite e publica a gestão (passo "Publicar a gestão na homologação").

Sem o passo 1, o job pula a gestão com um aviso e a homologação do portal segue igual.

**Voltar atrás:** `systemctl disable --now clinica-gestao-hml`, apagar a rota `/gestao` da homologação
no painel e reverter este PR (o job volta a não publicar a gestão na homologação).

## Release dos apps: aprovação e ensaio da migration (passo 8)

A release (`.github/workflows/release.yml`) ganhou dois portões antes de compilar:

1. **`ensaio`**: se a versão traz migration desde a última tag **daquele app**, a migration mais nova
   do commit tem de ter rodado no banco de homologação — o último artefato `aprovado-hml` da `main`
   tem de ter migration igual ou mais nova. Sem migration, o ensaio não se aplica. Recusa com
   "Migration sem ensaio" e diz o que fazer (juntar na `main`, esperar a homologação verde, publicar de novo).
2. **ambiente `producao`** no job `release`: o dono aprova cada release. A tag sozinha não publica mais.

⚠️ O ambiente `producao` precisa aceitar a `main` **e** as tags dos apps (`v*`, `recepcao-v*`,
`financeiro-v*`, `gerente-v*`, `clinico-v*`) em *Deployment branches and tags*; só com a `main`, o
GitHub recusa a release disparada por tag.

**Voltar atrás:** reverter o PR do passo 8.

## UX · DX · CX

- 🧑‍💻 **UX:** quem testa na homologação entra com um usuário de teste, e não com o da produção.
  Nada que se faça lá aparece para a clínica.
- 🛠️ **DX:** a semente é uma ferramenta só, sem origem; o atualizador lê o banco do `portal.env`
  pela regra `banco_do_ambiente` (com teste), e recusa nome fora de `clinica_posto_hml_AAAAMMDD`.
- 🤝 **CX:** dado pessoal da equipe e senha da produção deixam de existir fora da produção, como
  pede a regra "só dados fictícios nos testes". Custo zero; a homologação fica fora do ar só os
  segundos do reinício.

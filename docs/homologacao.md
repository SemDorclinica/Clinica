# Homologação do portal (dez/2026)

A homologação é **`https://homologacao.clinicasemdormacae.com.br`**, na mesma VPS do portal:
serviço `clinica-posto-hml` (limites: CPU 50%, 448 MB), banco `clinica_posto_hml_AAAAMMDD`, papel
`clinica-posto-hml`. Ela serve para provar o **mesmo pacote** antes da produção
(`deploy/tablet/atualizar-posto.py hml` + `deploy/tablet/verificar-continuidade-hml.py`).
Proposta completa: `Shared/Clinica/ci-homologacao/PROPOSTA.md` (Arquiteto, 08/12/2026).

## Só dados fictícios (passo 5)

| | Antes (até nov/2026) | Agora |
|---|---|---|
| Usuários | cópia dos usuários clínicos reais, **com o hash e o sal da senha** | `hml.medica` (Profissional) e `hml.recepcao` (Recepção), senha própria |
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
antigo (com a cópia dos usuários reais) pode ser apagado pelo dono: `DROP DATABASE
clinica_posto_hml_20260916;`.

## UX · DX · CX

- 🧑‍💻 **UX:** quem testa na homologação entra com um usuário de teste, e não com o da produção.
  Nada que se faça lá aparece para a clínica.
- 🛠️ **DX:** a semente é uma ferramenta só, sem origem; o atualizador lê o banco do `portal.env`
  pela regra `banco_do_ambiente` (com teste), e recusa nome fora de `clinica_posto_hml_AAAAMMDD`.
- 🤝 **CX:** dado pessoal da equipe e senha da produção deixam de existir fora da produção, como
  pede a regra "só dados fictícios nos testes". Custo zero; a homologação fica fora do ar só os
  segundos do reinício.

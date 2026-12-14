# Endereço do banco por nome, e a saída do túnel (dez/2026)

**Contexto.** A VPS 1 (Locaweb, `177.153.66.251`) perde 15–45% dos pacotes. O banco vai para
uma VPS nova da Hostinger em São Paulo, sem túneis e sem Cloudflare, mantendo o certificado de
cliente do banco (`clientcert=verify-ca`). O IP novo ainda não existe. Este documento cobre o que
o REPOSITÓRIO precisa para isso; nada aqui mexe em servidor, DNS ou GitHub.

## 1. A troca automática do Host (feito nesta branch)

Na abertura dos cinco apps, antes de ler a conexão salva:

| Situação na máquina | O que acontece |
|---|---|
| `conexao.dat` da suíte com `Host=177.153.66.251` | testa o nome `banco.clinicasemdormacae.com.br`; conectou → copia o arquivo para `conexao.dat.antes-endereco-AAAAMMDDhhmmss` e regrava (DPAPI, usuário atual) só com o Host trocado |
| só o `conexao.dat` do faturamento (herdado) | o mesmo teste; grava a conexão migrada na pasta da SUÍTE, que passa a valer. O arquivo do faturamento não é tocado e é a própria cópia para voltar |
| variável `ConnectionStrings__Clinica` (o kit da frota, `setx /M`) | o mesmo teste; troca SÓ na variável do processo, nesta execução (sem administrador não se regrava a da máquina). O log diz para rodar o `setx` de novo com o nome |
| outro host, já migrada, URI de outro host | nada, nem teste |
| arquivo corrompido ou de outro usuário do Windows | nada; uma linha no log |
| o nome não conecta (sem DNS, certificado, rede) | nada; fica no IP, uma linha no log, tenta de novo na próxima abertura |

- **Por que testar antes de gravar:** o DNS do nome ainda não existe. Trocar às cegas levaria
  toda máquina a uma tela de erro na abertura seguinte. Testando, o pior caso é ficar no IP.
- **O que é preservado:** porta 45432, banco, usuário, senha, `SSL Mode`, `Root Certificate`,
  `SSL Certificate`, `SSL Password`, `Maximum Pool Size` e qualquer outra chave. A URI
  `postgresql://…` troca só o host no texto (o escape da senha fica igual).
- **Log:** a linha vai para o log de sempre (`erros-AAAA-MM.txt`, pasta `logs` da instalação) e
  só traz hosts e caminhos, nunca a connection string.
- **Voltar atrás:** renomear `conexao.dat.antes-endereco-…` para `conexao.dat` (ou, no caso
  herdado, apagar o `conexao.dat` da suíte). Enquanto a máquina continuar com o IP antigo, a
  troca acontece de novo na abertura seguinte se o nome conectar; para voltar de vez, é preciso
  também uma versão sem a troca.
- **Onde mora:** a regra está em `src/Clinica.Infrastructure/Conexao/` (`EnderecoDoBanco`,
  `MigracaoDoArquivoDeConexao`), testável em Linux (`EnderecoDoBancoTests`). O DPAPI e o log
  ficam no shell (`ConexaoStore.MigrarEnderecoDoBancoAsync`, chamado em `SuiteApp` e no `App`
  do faturamento). O `ConexaoStore` de `Clinica.Modulo.Faturamento` não tem chamador e ficou
  como estava.

## 2. O certificado do servidor aceita o nome?

**Depende do `SSL Mode` gravado em cada máquina. O repositório não garante que é `VerifyCA`.**

- **No código não há validação própria:** nenhum `RemoteCertificateValidationCallback`,
  `UserCertificateValidationCallback` ou conferência de nome. Quem decide é o `SSL Mode` da
  connection string.
- **`VerifyCA`** confere só a cadeia até o `ca.crt`. Trocar o Host por um nome não muda nada.
- **`VerifyFull` confere o nome**, e aparece em três lugares:
  1. `ConexaoStore.Normalizar` (shell e faturamento): toda conexão colada como URI
     `postgresql://` vira `SslMode = VerifyFull`;
  2. `docs/banco-na-vps.md` (passo 6, rota A): a string modelo da tela de Setup usa
     `SSL Mode=VerifyFull`;
  3. `tools/vps/montar-kit.sh` (rota B, a frota): o `setx /M` grava `SSL Mode=VerifyFull`.
- O `server.crt` de hoje, pelo roteiro do `docs/banco-na-vps.md`, tem **só o IP no SAN**
  (`subjectAltName=IP:$IP_DA_VPS`).
- **Efeito:** em máquina com `VerifyFull`, o nome falha no aperto de mão. A troca automática
  percebe no teste e mantém o IP, ou seja, **essas máquinas não migram sozinhas**. E levar o
  mesmo `server.crt` para a Hostinger também falha nelas, até pelo IP novo, porque o SAN aponta
  o IP da Locaweb.
- **Recomendação (servidor, fora desta branch):** na VPS nova, emitir um `server.crt` novo
  assinado pela **mesma CA**, com
  `subjectAltName=DNS:banco.clinicasemdormacae.com.br,IP:<IP novo>`. O `ca.crt` e os `.pfx`
  das máquinas continuam valendo, e `VerifyCA` e `VerifyFull` passam a aceitar o nome. Corrigir
  também o modelo do `docs/banco-na-vps.md` e do `montar-kit.sh` para usar o nome.

## 3. O que depende do cloudflared e do túnel

### Mapa

| Peça | Arquivo | Depende de |
|---|---|---|
| SSH do deploy automático | `.github/acoes/acesso-vps/action.yml` | instala o `cloudflared`; `ProxyCommand cloudflared access ssh` com service token (`CF_ID`/`CF_SECRET`); testa o Access com `CF-Access-Client-Id` |
| Quem usa a ação | `.github/workflows/deploy-portal.yml` | jobs `site` (l. 210), `hml` (l. 318) e `producao` (l. 491): `scp … vps:stage/` + `ssh vps sudo /usr/local/sbin/clinica-deploy …` |
| Secret `VPS_DEPLOY` | `deploy/vps/preparar-vps.sh` | `HOST=ssh.clinicasemdormacae.com.br`; chave com `restrict,from="127.0.0.1,::1"` (só vale chegando pelo túnel); `known_hosts` gerado de `127.0.0.1` renomeado para o host do túnel; pede o service token |
| Túnel do SSH | `deploy/vps/tunel-ssh.sh` | cria o `cloudflared-ssh.service` (token, binário e `IPAddressAllow` do `cloudflared-site`) |
| Portal do tablet e SafeID | `deploy/tablet/cloudflared-portal.conf`, `src/Clinica.Assinaturas.Api/Program.cs` | a API só ouve num socket Unix que o `cloudflared-site` alcança |
| Limite por origem do portal | `src/Clinica.Assinaturas.Api/OrigemRateLimitTablet.cs` | confia no cabeçalho `CF-Connecting-IP` |
| Gestão web (produção e hml) | `deploy/gestao/cloudflared-gestao.md`, `deploy/vps/instalar-gestao.sh` (l. 79–85), `instalar-gestao-hml.sh`, `src/Clinica.Gestao.Web/Program.cs` | socket Unix + drop-in do `cloudflared-site`; a regra `/gestao` acima da do portal; **o Access da Cloudflare na frente** |
| Origem na gestão | `src/Clinica.Gestao.Web/Hospedagem/OrigemDaRequisicao.cs` | confia no `CF-Connecting-IP` |
| Conferências do posto | `deploy/tablet/atualizar-posto.py` (l. 272), `deploy/tablet/homologacao/instalar.py` (l. 54) | listam `cloudflared-site` entre os serviços protegidos/observados |
| URLs públicas | `portal.` (`portal.env.example`, `gestao.env.example`, `instalar-gestao.sh`, `SafeIdTabletService.cs` l. 44), `homologacao.` (`instalar-gestao-hml.sh`, `verificar-continuidade-hml.py`, `cloudflared-gestao.md`) | hoje servidas pelo túnel do site |
| Atualizações (Velopack) | `src/Clinica.Desktop.Shell/Atualizacao/FonteAtualizacao.cs`, `.github/workflows/release.yml` (l. 144 e 353), `tools/semear-atualizacoes-r2.py` | **não usam túnel nem VPS:** `atualizacoes.` é um bucket do **Cloudflare R2**, com o GitHub como reserva |

### Riscos de "tirar a Cloudflare" que não são o SSH

1. **`atualizacoes.` é Cloudflare R2.** Sair da Cloudflare por inteiro tira a fonte principal
   dos cinco apps. A reserva do GitHub segura, mas no limite de 60 consultas por hora por
   endereço, e a conta antiga do GitHub vai ser cortada (`FonteAtualizacao.cs`). Recomendo
   manter o R2 (é só armazenamento, sem relação com a perda de pacotes) ou migrar o bucket antes.
2. **`CF-Connecting-IP` fica forjável.** Sem a Cloudflare na frente, qualquer um manda esse
   cabeçalho. O limite por origem do portal e da gestão precisa passar a ler o IP do proxy novo
   (ex.: `X-Forwarded-For` sobrescrito pelo Caddy/nginx), com a mudança no código e teste.
3. **O Access protege a gestão e a homologação.** Sem ele, `/gestao` e `homologacao.` ficam só
   com o login do app. Precisa de um substituto antes do corte (allowlist de IP, autenticação
   no proxy ou VPN).
4. **Portal e gestão ouvem em socket Unix.** Precisam de um proxy HTTPS local (Caddy ou nginx com
   Let's Encrypt) apontando para os mesmos sockets, com o grupo de acesso que hoje é do
   `cloudflared-site`.

### Proposta para o SSH do deploy: direto, com chave

| Opção | UX (quem publica) | DX (quem mantém) | CX (clínica) |
|---|---|---|---|
| **A. SSH direto na 22, chave restrita + allowlist de IP do GitHub (recomendada)** | igual a hoje | tira o `cloudflared` da ação; `known_hosts` real do IP/nome; allowlist dos IPs de Actions muda com o tempo (`api.github.com/meta`) | sem service token nem túnel para cair; porta 22 aberta, mas só com chave e só para os IPs de Actions |
| B. SSH direto na 22, só chave, sem allowlist | igual | mais simples ainda | a porta responde à internet inteira (só chave, sem senha, fail2ban) |
| C. Manter o túnel só para o SSH | igual | nada muda | contradiz "sem túneis" e mantém a dependência da Cloudflare |
| D. Deploy por pull (a VPS busca o pacote) | sem SSH de fora | reescreve o deploy | porta 22 pode ficar fechada; trabalho maior |

Mudanças da opção A, **para revisar e aplicar no dia do corte** (nada disso foi feito ou rodado):

- `.github/acoes/acesso-vps/action.yml`: remover a instalação do `cloudflared`, o `ProxyCommand`
  e o teste do Access. Ficam `HostName $HOST`, `Port 22`, `User clinica-deploy`,
  `IdentityFile`, `StrictHostKeyChecking yes` e o diagnóstico com `ssh -v`. O secret
  `VPS_DEPLOY` passa a ter só `HOST`, `CHAVE_B64` e `HOSTS_B64`.
- `deploy/vps/preparar-vps.sh`: `HOST` padrão = o nome novo da VPS (ou o IP); trocar
  `from="127.0.0.1,::1"` por `from="<faixas do GitHub Actions>"` (opção A) ou tirar o `from`
  (opção B); gerar o `known_hosts` do host real; não pedir mais o service token.
- `deploy/vps/tunel-ssh.sh`: aposentar (fica para referência até o corte).
- `sshd` na VPS nova: `PasswordAuthentication no`, `PermitRootLogin no`,
  `AllowUsers clinica-admin clinica-deploy`; `ufw` com a 22 só para as faixas escolhidas;
  fail2ban.
- `docs/deploy-automatico.md`: o passo 1 (túnel do SSH) sai.

## UX · DX · CX da troca do Host

- 🧑‍💻 **UX:** quem atende não vê nada. Na abertura em que o nome conecta pela primeira vez, uma
  conexão de teste a mais (o mesmo aperto de mão do banco, de 3 a 5 s pela medição da VPS,
  teto de 10 s). Enquanto o nome não conecta, cada abertura paga essa tentativa: hoje, sem
  DNS, ela falha em menos de 0,1 s. Máquina com a variável do kit paga o teste a cada abertura
  até alguém rodar o `setx` de novo.
- 🛠️ **DX:** duas classes puras na Infrastructure e um método no `ConexaoStore`, mais o
  `LogSuite.Anotar` para fato que não é erro. Os 25 testes de `EnderecoDoBancoTests` cobrem o
  IP antigo, já migrada, outro host, URI, arquivo corrompido, herança do faturamento, nome que
  não conecta e variável de ambiente. Quando a VPS 1 sair de vez e todas as máquinas estiverem
  no nome, a troca pode sair do código numa versão futura.
- 🤝 **CX:** a mudança de servidor deixa de exigir visita a cada máquina; depois dela, trocar de
  VPS é trocar o DNS. O risco de deixar a clínica sem banco é contido pelo teste antes de
  gravar e pela cópia ao lado. O que continua fora do alcance do app: as máquinas com
  `VerifyFull` dependem do certificado novo do servidor (seção 2).

# A gestão no navegador e a entrada única do portal (nov/2026)

> Pedido da cliente: *"que a gerente tenha acesso remoto … com o usuário de gerente ter todo o
> sistema de gestão que hoje a gente tem no módulo de gerente"*. Decisão da direção: um login só
> no portal, **sem o código do tablet**, que leva cada perfil às suas funções; o gerente encontra
> **Gestão · Financeiro (com o Faturamento) · Recepção · Clínico**; e o acesso endurecido.

## O que é

| Peça | Onde | O que faz |
|---|---|---|
| Entrada do portal | `Clinica.Assinaturas.Api` (`/api/entrar…`) + `clinica-site` | senha → autenticador pessoal (TOTP) → sessão; aparelho confiável por 30 dias; destinos por perfil |
| Segundo fator | `SegundoFatorPortalService`, `Totp`, migration `SegundoFatorDoPortal` | cadastro por QR, códigos de recuperação, travamento, trilha |
| Destino | `AcessoAoPortal` (Application) | gerente → gestão (as quatro áreas); recepção → gestão, só a área Recepção, aberta na Agenda do dia (dez/2026); quem atende ou colhe assinatura → posto |
| Gestão web | `src/Clinica.Gestao.Web` (Blazor Server, `/gestao`) | as MESMAS telas e a MESMA moldura dos apps |
| Catálogo | `tools/gerar-catalogo-gestao-web.py` → `catalogo-gestao.json` | o menu lido dos módulos do Gerente Geral; checagem 50 do `verificar-suite` |
| Sessão por conexão | `SessaoUsuario` (modo servidor) + `AtividadeComSessao` | cada conexão com a sua sessão; sem login, nega |

## Como a gestão reconhece quem entrou

1. A pessoa entra pelo portal (senha + código do celular). A API grava dois cookies `__Host-`,
   `HttpOnly`, `Secure`, `SameSite=Strict`: a sessão (token aleatório; o banco guarda só o
   SHA-256) e o aparelho (cifrado pela proteção de dados da API).
2. `/gestao` é o MESMO endereço: os cookies chegam sem CORS. A porta da gestão
   (`Program.cs`) abre o cookie do aparelho com o MESMO anel de chaves (em leitura) e confere a
   sessão no banco (`SessaoDoPortalNaGestao`): modo equipe, não vencida nem revogada, do mesmo
   aparelho, senha não trocada desde a entrada, usuário ativo e destravado, **perfil Gerente ou Recepção** (`AcessoAoPortal.NaGestao`).
3. A página recebe só o id da sessão (o resumo, nunca o token). A conexão Blazor reconfere ao
   abrir e **a cada minuto**: sair do portal, trocar a senha ou perder o perfil derruba a gestão
   aberta em até um minuto.
4. Cada atividade da conexão roda com `SessaoUsuario.Atual` = a sessão DESTA conexão. Sem
   sessão, a sessão do processo é a que **nega tudo** (`AtivarModoServidor`) — no desktop, sem
   login, libera; num servidor isso seria uma porta aberta.
5. Os "pedidos entre telas" (abrir a ficha de um paciente em outra tela) são singleton no app;
   na gestão são **por conexão**, para o pedido de uma pessoa nunca aparecer na tela de outra.

## Quanto dura o login

| ambiente | duração | renova com o uso? |
| --- | --- | --- |
| **Produção** (e tudo que não é homologação) | 2 horas, contadas do login | não |
| **Homologação** | 30 dias sem uso | sim |

Pedido do dono (dez/2026): na homologação, não ter de entrar de novo a cada teste nem a cada versão
publicada. Só a duração muda: a senha continua obrigatória, e o Cloudflare Access não faz parte disto.

- **Onde mora:** `DuracaoDaSessao` (Infrastructure/Tablet), a mesma regra na API do portal e na gestão. A API se
  reconhece por `Portal__Homologacao=true`; a gestão, pelo endereço `homologacao.` da `Gestao__Origem`. Fora
  disso, 2 h, mesmo que alguém configure os dias.
- **Ajuste (opcional):** `Portal__SessaoDias` nos dois `.env` da homologação (1 a 90; `0` volta às 2 h).
- **O que renova:** abrir o portal (`/api/sessao`), abrir ou recarregar a gestão e cada atividade da tela
  aberta. O banco é gravado no máximo uma vez por hora de uso; o cookie acompanha a validade do banco.
- **Publicar versão não derruba ninguém:** a sessão está no banco e as chaves dos cookies, no disco
  (`Portal__DiretorioChaves`). A sessão aberta antes desta mudança é prolongada no primeiro uso, se ainda valer.
- **O que continua encerrando na hora:** Sair, outra pessoa entrar no mesmo navegador, trocar a senha, desativar ou
  travar o usuário, tirar o perfil. Sessão encerrada ou vencida não volta.
- **O que nunca fica longo:** a sessão na mão do paciente (no máximo 2 h) e a do link do WhatsApp. A trava clínica
  do posto (15 min sem toque, `AtividadeClinicaEm`) também não mudou.

**UX:** quem testa abre o endereço e continua de onde estava. **DX:** uma classe com a regra, os dois processos a
leem. **CX:** na produção, onde há dado de paciente, nada muda; na homologação só há dados fictícios.

## Endurecimento

| Camada | O que está no código |
|---|---|
| Entrada | **segundo fator opcional, com convite a cada login** até a pessoa ativar (decisão da direção, ver abaixo); TOTP pessoal (RFC 6238, um uso por código), 10 falhas (código ou recuperação) travam; limite por aparelho/origem; entrada pendente em cookie cifrado de 5 min; confiança no aparelho por pessoa, presa à versão da senha |
| Navegador | CSP sem origem externa e sem script em linha; `frame-ancestors 'none'`; HSTS; `nosniff`; `no-store` em tudo, menos nos arquivos de estilo e script pedidos com a versão de agora (ver "A folha de estilo e os scripts"); COOP/CORP same-origin; **nenhum CORS** (nem cabeçalho `Access-Control-*`) |
| WebSocket | o `/_blazor` só é aceito com `Origin` = `Gestao:Origem` (contra sequestro de WebSocket entre sites); mensagem de entrada limitada a 64 KB; arquivos sobem e descem por stream |
| Servidor | só `/gestao` (o resto é 404); socket Unix que só o cloudflared alcança; systemd com usuário próprio, sem saída de rede, memória no teto; limite de 300 req/min por origem |
| Banco | papel `clinica-gestao` só com DML (sem DDL, sem migration, dono de nada); auditoria só-acréscimo; **raízes do prontuário sem DELETE** para este papel (`deploy/gestao/papel-gestao.sql`); o papel do portal (`clinica-tablet`) recebe o mínimo nas tabelas novas |
| CSV | neutralização de fórmula (`CsvParaExcel`) — vale para os apps também |

**Sobre RLS.** A autorização aqui é por PERMISSÃO (bits do perfil), não por "dono da linha":
uma política por linha repetiria, no banco, a régua que a aplicação já aplica — e para o gerente
(que tem todas as permissões) liberaria tudo de qualquer forma. A segunda tranca que faz sentido no
banco foi aplicada em nível de papel: privilégio mínimo por serviço, nada de DDL, auditoria
só-acréscimo e as raízes do prontuário sem DELETE para o papel web. Se um dia existir dado por
profissional que o gerente NÃO deva ver, aí uma política RLS por `ProfissionalId` passa a valer.

## A folha de estilo e os scripts (D73, #248, dez/2026)

Na homologação, a gestão abriu uma vez com a moldura sem desenho: logo gigante, menu e Sair em texto puro, até
alguém recarregar. O `clinica.css` puxava mais de cem arquivos por `@import`, cada um era um pedido `no-store`
pelo túnel, com uma ida ao banco na porta da sessão, e bastava um deles falhar.

- **Um arquivo só.** `ArquivosDaGestao` junta os `@import` na subida, na mesma ordem. Um `@import` sem arquivo, ou
  escrito fora do padrão `@import url("…");` no começo da linha, impede o serviço de subir, com o nome dele no erro.
- **Endereço com a versão do conteúdo** (`css/clinica.css?v=…`): só ele sai com `private, max-age=31536000,
  immutable`. Mudou o arquivo, muda o endereço. A versão velha, o arquivo sem versão, a página e qualquer
  resposta com dado seguem `no-store`. Os scripts que uma tela importa sozinha (`./js/…`) também seguem.
- **A porta continua na frente**: sem sessão, o arquivo é 401 e a recusa não fica guardada. Arquivo novo na
  página entra por `@Arquivos.Endereco("…")`.
- **Se a folha não chegar**, `inicio-da-gestao.js` pede de novo, até três vezes.

**UX:** a tela abre sempre com o desenho certo, e a segunda abertura não baixa estilo nem script de novo. **DX:** nada
muda para quem escreve a tela (um `.css` por tela, com o `@import` no `clinica.css`); os apps do computador continuam
lendo os arquivos separados. **CX:** menos idas ao banco por abertura, e ninguém da clínica precisa saber que
recarregar resolvia.

## O que fica de fora, e a tela diz

- **Assinatura digital** (área congelada, `docs/safeid-congelado.md`): a gestão web não assina —
  `AssinaturaForaDaGestao` responde "no aplicativo do computador ou no Consultório do portal".
- **Escolher uma pasta** (backup, exportação do prontuário em pasta): "só no aplicativo".
- **Sino**: o vigia dos pedidos e respostas é do shell do app; a moldura da web o esconde.
- **Assinar, renovar o link e tirar do ar um documento emitido**: passam pela área congelada
  (assinatura e `PublicacaoDocumentoService`); o menu da linha não os oferece no portal. A 2ª via,
  o envio, a nova versão e o cancelamento funcionam.
- **Enviar PDF pelo WhatsApp deste computador**: depende do WhatsApp instalado na máquina; no
  portal o caminho é o WhatsApp do CRM, e a opção aparece apagada com esse motivo.

## Implantação (VPS)

**Atalho (nov/2026):** os passos 2 a 5 são o `deploy/vps/instalar-gestao.sh` (root, uma vez) +
a rota `^/gestao` no painel do túnel; o app chega pelo deploy automático (`docs/deploy-automatico.md`).

Ordem — cada passo só depois do anterior conferido:

1. **Publicar um app da suíte** (Gerente) com a migration `SegundoFatorDoPortal` — os apps aplicam
   migration na abertura; o portal e a gestão não migram.
2. **Papel do banco:** `psql -d <banco> -v desktop=<papel-dono> -f deploy/gestao/papel-gestao.sql`.
3. **Chaves em leitura:** `groupadd clinica-portal-chaves`; `chgrp -R clinica-portal-chaves
   /var/lib/clinica-tablet/chaves`; `chmod 0750 /var/lib/clinica-tablet/chaves`; `chmod 0640` nos
   XML; `/var/lib/clinica-tablet` com `0710` (atravessar, não listar) — e `StateDirectoryMode=0710`
   na unidade da API.
4. **Usuário e unidade:** `useradd -r clinica-gestao`; `groupadd clinica-gestao-proxy`; publicar
   `dotnet publish src/Clinica.Gestao.Web -c Release -r linux-x64 --self-contained` em
   `/opt/clinica-gestao/<release>/app` com o link `current`; `gestao.env` a partir do exemplo;
   `deploy/gestao/clinica-gestao.service`.
5. **Túnel:** a regra de `/gestao` ANTES da do portal (`deploy/gestao/cloudflared-gestao.md`).
6. **Portal:** publicar a API e o `clinica-site` juntos (o login novo depende dos dois) pelo
   `atualizar-posto.py`, que concede ao papel do portal as tabelas do segundo fator.
7. **Conferir em produção:** entrar como enfermagem (cadastro do autenticador → posto), como
   gerente (→ gestão, as quatro áreas), como recepção (→ gestão, só a área Recepção, aberta na
   Agenda › Dia), sair (a gestão volta ao login em até 1 min), e o médico que digita `/gestao`
   volta ao login (quem atende vai ao posto).

**Depois da primeira instalação**, o merge na `main` publica o portal e a gestão sozinho:
`docs/deploy-automatico.md`.

**O segundo fator é OPCIONAL, com convite (decisão da direção, nov/2026).** Para não travar quem
não tem familiaridade técnica (e não virar chamado de suporte), quem ainda não ativou entra só com a
senha, e o portal mostra, **a cada login**, o convite "Ativar agora / Agora não" até a pessoa ativar.
A ativação é feita por dentro, já logado (`/api/conta/segundo-fator/iniciar` e `/ativar`). Quem
ativou passa a precisar do código do celular (ou do aparelho confiável). Quem perder o celular: a
direção usa "Zerar o autenticador" na tela de Acessos, e a pessoa volta a entrar só com a senha.

⚠️ **O risco aceito:** enquanto a pessoa não ativa, a conta dela vale o que vale a senha. Para a
GESTÃO (o sistema inteiro pela internet) existe a chave `Gestao__ExigirSegundoFator=true`, desligada
por padrão: ligada, a gestão só abre para quem já ativou. Recomendação: ligar assim que o gerente ativar.

**Achados da auditoria de segurança (metodologia security-audit da Cloudflare, escopo: autenticação
do portal), nov/2026:** (1) *médio* — o primeiro cadastro do autenticador exigia só a senha. Corrigido com um código de
liberação da direção e, depois, **revertido por decisão da direção** em favor do segundo fator
opcional com convite (o risco aceito está descrito acima). (2) *corrigido* — `AcessoAoWhatsApp.Pode` liberava a sessão fechada
do servidor. Rejeitados com a razão no relatório: força bruta do TOTP em paralelo (token de
concorrência), troca do cookie pendente, enumeração de usuários, aparelho confiável após troca de
senha, XSS pelo SVG do QR.

## Catálogos em memória (correção de 10/11/2026)

As telas leem `CatalogoModalidades`, `CatalogoEspecialidades` e `CatalogoConvenios` de forma
síncrona, de um cache em memória. Nos apps quem o enche é a abertura (`AberturaDoBanco`); o portal
não passa por ela e subiu **sem carga nenhuma**: no Lançar/Marcar, ao escolher quem atende, a
lista de tipos de atendimento sumia com "Nenhuma modalidade ativa que este profissional atenda"
(a habilitação é conferida contra o catálogo, e o catálogo estava vazio), enquanto o app mostrava
tudo. O cadastro da clínica estava certo; o defeito era do processo do portal.

`Hospedagem/CatalogosDaGestao.cs` carrega os três catálogos **antes** da primeira conexão e os
relê a cada 2 minutos (5 s enquanto o banco não responde) — este processo vive semanas, e o que a
clínica muda em Configurações num app precisa chegar aqui sem reinício.

- 🧑‍💻 **UX** — o portal mostra os mesmos tipos de atendimento, especialidades e nomes de convênio
  do app; mudança feita num app aparece no portal em até 2 minutos.
- 🛠️ **DX** — uma peça (`CatalogosDaGestao`), que chama a MESMA `RecarregarCatalogosAsync` dos
  apps. Processo novo que hospede as telas e não passe pela abertura precisa do equivalente.
  Teste: `PortaDaGestaoTests.O_portal_carrega_os_catalogos_que_as_telas_leem`.
- 🤝 **CX** — três leituras pequenas a cada 2 minutos; banco fora do ar na subida não derruba o
  portal (tenta de novo). Não muda nada nos cinco apps.

## As pontes das telas no portal (10/11/2026)

As telas pedem ao hospedeiro o que só ele sabe (navegar levando o contexto, entregar um PDF,
perguntar um motivo). Nos apps quem responde é o módulo WPF; o portal respondia a três pontes e,
nas outras, valia o "indisponível" da prévia. `Hospedagem/PontesDaGestao.cs` responde às que
faltavam, todas **por conexão** e chamando os mesmos serviços da Application:

| O que a pessoa faz | Antes, no portal | Agora |
|---|---|---|
| "Marcar atendimento" na agenda do dia, na grade, na visão geral, em Retornos/Acompanhamento | a aba Marcar abria vazia (ou o botão nascia apagado) | abre com dia, hora do vão, profissional, sala, duração, modalidade e paciente |
| Clicar numa célula da Visão geral | abria o dia na própria tela | abre a aba Dia, no dia, com o profissional |
| "Ver na agenda" (ficha, pedido da enfermagem) | "não está disponível" | abre a Grade no dia |
| Nome do paciente (Acompanhamento, Glosas, WhatsApp, chat) | não abria a ficha | abre a tela do paciente, ou a ficha do balcão para quem não alcança o prontuário |
| 2ª via e cancelamento de documento emitido | "é do aplicativo" | PDF no navegador (com a trilha de acesso) e cancelamento com motivo |
| "Detalhes" do pedido de exame; "Novo prontuário" | "abre no aplicativo" | abre o paciente em Exames e anexos; abre o atendimento |
| Agenda mudou noutra máquina | só pelo relógio da tela | relê em menos de um segundo (`OuvinteDeMudancas`), relógio mantido |
| Folha do médico: por que a sessão não concluiu | sem a frase | a pendência da conclusão automática |

A conclusão automática das sessões já roda no servidor (`ConclusaoAutomaticaWorker`, na API do
portal); a gestão só não mostrava o motivo da pendência.

⚠️ **O aviso do banco chega fora da conexão.** No servidor a sessão é a do fluxo
(`SessaoUsuario.UsarNesteFluxo`); `AvisosDoBancoDaGestao` guarda o contexto de execução de quem
assinou e roda o aviso nele — sem isso a releitura rodaria como "ninguém" e seria recusada.

- 🧑‍💻 **UX** — quem trabalha pelo portal deixa de redigitar o que já clicou e de ler "abra no
  aplicativo" para o que é só navegação ou PDF; o que continua fora some do menu em vez de falhar.
- 🛠️ **DX** — um arquivo de pontes no portal, nenhuma mudança nas telas nem nos cinco apps. Ponte
  nova que o app registrar precisa da irmã aqui: `O_portal_responde_a_todas_as_pontes_das_telas`
  lista as pontes e reprova a que cair no "indisponível". A 2ª via e o cancelamento repetem os
  passos do `AcoesDoDocumento` do shell (que é WPF e o portal não referencia): mudou lá, mude aqui.
- 🤝 **CX** — uma conexão ociosa a mais no banco (a escuta) e nada novo para instalar. A área
  congelada não ganhou porta: assinar e mexer no link do documento continuam só no aplicativo.
- **Não rodou:** as pontes têm teste de unidade e o registro tem teste de integração, mas o
  fluxo não foi exercitado num navegador contra o portal de verdade.

## O gerente que também atende: reabrir leva à gestão, "Abrir o consultório" leva ao posto (24/11/2026)

**O defeito** (a Jade, gerente geral com agenda própria): o LOGIN já mandava o gerente à `/gestao/`
(`PortalTabletService.Destinos` põe a gestão primeiro), mas quem REABRIA o portal com a sessão viva
— aba nova, atalho do celular, a raiz do endereço — caía no `iniciar()` de
`clinica-site/portal/profissional/clinico.js`, que só mandava à gestão quem NÃO tinha o posto. Quem
tinha os dois ficava no "Meu dia". Às vezes sim, às vezes não: dependia de a sessão estar aberta.

**A correção**, nas duas pontas:

- **Portal** (`clinica-site`): reabrir segue a MESMA ordem do login — `destinos[0]==='gestao'` vai à
  `/gestao/`. O posto fica quando foi PEDIDO: `?posto` na URL, a volta da Safeweb (`?assinatura=`) ou
  a aba que já estava no posto (`sessionStorage`, some com a aba: F5, Termos, Treinamento e a logo
  continuam no posto). O item Gestão e o Sair esquecem o pedido. Contra o laço gestão ⇄ portal
  (a gestão recusa quem ela não aceita — ex.: `Gestao__ExigirSegundoFator` sem autenticador — e
  devolve a `/profissional/`), a ida automática deixa uma marca de 20 s que o `gestao-web.js`
  apaga ao abrir; voltar com a marca é recusa, e o portal não manda de novo.
- **Gestão** (aqui): para quem passa na régua do posto, a barra ganha a entrada direta
  **"Abrir o consultório"** no fim (chamava-se "Meu dia" até 23/12/2026, D70), que abre `/profissional/?posto`. A régua é UMA função, `AcessoAoPortal.PodePosto`, usada
  pela API (destinos) e pela gestão (a porta) — botão para um posto que recusaria a pessoa seria
  função morta. A chave `Portal:AtendimentoHabilitado` da API vale também aqui (padrão ligada, como
  a clínica roda); quem a desligar na API desliga em `/etc/clinica-gestao/gestao.env` também.

**UX** — a gerente abre o portal e cai sempre na gestão; "Abrir o consultório" é um clique, à vista na barra.
Quem só atende ou só gere não vê diferença. **DX** — a régua do posto subiu para `AcessoAoPortal`
(com teste); a porta é um `GrupoDaBarra` direto, fora do catálogo gerado; a busca (Ctrl K) a acha pelo mesmo nome (D70).
`CatalogoDaGestaoTests` e o roteiro 7c de `ferramentas/testar-portal-entrada-totp.mjs` (clinica-site)
travam o comportamento. **CX** — some o "o sistema me manda para o lugar errado"; nenhum gerente que
atende perde o caminho para os pacientes do dia. Publicar as duas metades juntas: a gestão nova sem o
portal novo só acrescenta a porta; o portal novo sem a gestão nova deixa o posto sem porta.

## UX · DX · CX

- 🧑‍💻 **UX** — Um login para todos; cada um cai no que faz. A gerente tem as telas que já conhece,
  no computador e no celular (barra das áreas embaixo, abas que deslizam). A enfermagem ganha um
  passo só no primeiro acesso de cada aparelho (marcar "confiar" no tablet da sala).
- 🛠️ **DX** — Nenhuma tela reescrita: o catálogo é gerado dos módulos, e tela nova no app chega à
  web pela checagem 50. As peças novas têm teste: `TotpTests` (vetores da RFC), `SegundoFatorPortalServiceTests`,
  `SegundoFatorHttpTests` (fluxo completo pela API), `SessaoPorConexaoTests`, `Clinica.Gestao.Web.Tests`
  (a porta e o catálogo), `CsvParaExcelTests`.
- 🤝 **CX** — Sem máquina nova (mesma VPS). O sistema de gestão fica na internet atrás de senha +
  segundo fator, com trilha, e o banco recusa apagar prontuário pelo papel web. O custo é a
  mudança no login da equipe, que precisa de aviso.

## A recepção na gestão web (dez/2026)

Pedido do dono: *"liberar o acesso da recepção no portal"*. Quem tem o perfil **Recepção** entra
pelo MESMO login e cai na gestão, aberta na **Recepção › Agenda › Dia**.

- **O que ela vê:** só a área **Recepção** — o menu do app Recepção (o catálogo dá a essa área os
  itens do `ModuloRecepcao`) —, filtrada pelos bits dela como sempre (`CatalogoDaGestao.Alcanca`),
  e a tela confere de novo (`Exigir`). Fora do menu, só as telas **ocultas** que o app Recepção
  também abre por navegação (a ficha do balcão); as do Clínico continuam exigindo `VerProntuario`.
- **O que ela não vê, mesmo com o bit:** telas que o app Recepção não tem (Campanhas e Importar
  pacientes moram no Gerente Geral; Minha agenda e Meus números, no Consultório). A regra mora em
  `AcessoAoPortal.NaGestao` (área + tela inicial por perfil), não numa lista de telas: tela nova do
  módulo da Recepção entra sozinha.
- **Quem também colhe assinatura** (os bits padrão da Recepção colhem): a porta **Abrir o consultório**
  no fim da barra leva ao posto (`/profissional/?posto`), como para o gerente que atende. O login leva à
  gestão primeiro; quem abre o portal no tablet da coleta chega ao posto por esse clique.
- **Segurança:** a mesma porta, os mesmos cookies, o mesmo segundo fator opcional e o mesmo CSP; a
  reconferência a cada minuto derruba a recepção que perder o perfil. A moldura nega a chave de
  fora da área mesmo pedida direto (`MolduraDaGestao.Conhece`), e perfil que a gestão não mostra
  não vê área nenhuma. Testes: `CatalogoDaGestaoTests` e `PortaDaGestaoTests` (Gestao.Web) e
  `TotpTests` (a régua dos destinos).
- **O que só existe no app** (sino, WhatsApp deste computador, pasta, abrir a ficha num app) responde
  a mesma frase do `HostDaTelaWeb` para qualquer perfil: "Isto só existe no aplicativo do computador
  da clínica."

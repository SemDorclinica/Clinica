# Caixa única do WhatsApp na Recepção (dez/2026)

Pedido da direção, com a proposta "Conversas do WhatsApp" aprovada pelo Design SemDor. A secretária disse
que estava perdida: não sabia quem já tinha sido atendido. **Uma secretária só** atende o WhatsApp, então a
aba deixou de dividir as conversas por pessoa e virou uma caixa só, como no próprio WhatsApp.

A metade do CRM (a escolha do paciente vira etiqueta, sem responsável) está em
`semdor-crm/docs/crm-caixa-unica.md`. Esta é a metade da tela, na aba WhatsApp da Recepção e do Gerente.

## O que mudou na tela

- **A saudação continua igual.** As 4 opções (Clínica SemDor, SemDor Acupuntura, Clínica Mater Yang, Outras
  especialidades) viraram os filtros da lista.
- **Filtros, um por vez:** o seletor "Todas N | Não lidas N" e um chip por opção da saudação, com o número.
  Os números contam a caixa inteira, como no WhatsApp: o filtro ligado não os muda.
- **A linha:** "Aguardando · 27 min" (vermelho, com o ponto) quando a última fala é do paciente e a recepção
  já abriu a conversa; depois, a opção escolhida ou "Sem opção escolhida". A não lida não mostra Aguardando:
  o número dela já se destaca. Os selos ficam só quando pedem ação (Não vem, "Sem resposta · horário 16:00"…) e
  abrem a linha da prévia, no lugar da etiqueta do @SemDor, que continua: no rodapé, o selo espremia a opção até
  sumir em 1024 e 1366. O "horário" diz que a hora é a da sessão, não a do lembrete.
- **Busca:** "Buscar nome, telefone ou mensagem". Com texto, entram também as resolvidas e as encerradas por
  inatividade, com "Resolvida 28/11" ou "Encerrada 28/11", e o título "Encontradas · N".
- **Cabeçalho:** avatar, nome, a opção, e os botões Agendar, **✓ Resolver** (o principal), a lupa e o ⋯.
- **Resolver** tira a conversa da lista. O centro diz "Escolha uma conversa · N conversas abertas" (com filtro
  ou busca ligados, "N abertas no total": a conta é sempre a da caixa inteira). O aviso fica 8 s, em duas
  linhas: "Conversa resolvida" e o nome embaixo, com o Desfazer ao lado; no celular é o nome que cede.
  Desfazer a devolve aberta. Na conversa resolvida que a busca trouxe, o botão vira **Reabrir**.
- **Janela de 24 h:** a mesma lista. O aviso aparece só ao enviar, como antes.
- **A coluna da direita** (Contato e Agenda) não mudou na aba. Na conversa ao lado (a gaveta das outras telas
  e a Fila 360) ela agora abre **por cima da conversa**, com a seta "Voltar à conversa" (não um segundo X ao
  lado do X que fecha a gaveta): antes ficava escondida ali, e o Agendar, o nome e o Remarcar da gaveta eram
  botões que não abriam nada.

### O que saiu, inteiro

Os filtros Minhas, Sem resposta, Resolvidos e Janela fechada; Assumir, Transferir, Devolver à fila e
Encerrar (cabeçalho, botão direito e menus); a faixa "Com quem" e o responsável; a barra e o formulário do
turno ("Passar o turno"); o formulário de transferência; o "2 fichas" / "Sem ficha" na linha (a conversa
aberta continua dizendo). Do código: `ConversasNaTela.Situacao.cs`, `TurnoNoWhatsApp.cs`,
`WhatsAppDaRecepcaoService.Turno.cs`, `BarraDoTurno.razor`, `PassarOTurnoForm.razor`,
`TransferirConversaForm.razor`, e do `IClienteDoCrm` os métodos de assumir, transferir, decidir a
transferência, devolver à fila e encerrar.

## Onde a regra mora

- `Application/Servicos/ConversasNaTela.CaixaUnica.cs`: o que está na caixa (`EstaNaCaixa`), as opções da
  saudação (`Opcoes`, `OpcaoDa`), o filtro e a busca (`Filtrar`), os números (`Contar`), o Aguardando, o selo
  de fora da caixa, as frases do vazio e do Desfazer. Testes: `CaixaUnicaDoWhatsAppTests`.
- A linha do tempo da conversa (`ConversasNaTela.Evento`) passou a conhecer as três frases que o CRM grava ao
  resolver e reabrir: "Bruna marcou como resolvida", "(agendado)" e "Bruna reabriu a conversa". Antes elas
  apareciam como "movimentação registrada no CRM". E deixou de mostrar o "assumiu a conversa ao responder" e o
  "respondeu na conversa de…", que o CRM ainda grava por baixo: sem dono, isso não é notícia, e o balão já diz
  quem respondeu. O "assumiu" feito na web do CRM aparece como "pausou as respostas automáticas", que é o que
  ele faz.
- A tela (`ConversasDoWhatsApp.razor`) só desenha. O CSS fica em `Ativos/css/telas/conversas*.css`, só com
  tokens.
- O contrato ganhou `AppGreeting.Options` + `AppGreetingOption(Label, LabelId)`, no fim do record e com
  padrão (igual ao `ApiParaOsApps.cs` do CRM).

## 🧑‍💻 UX

- Uma lista só. A secretária não precisa lembrar em que aba a conversa caiu nem de quem ela é.
- O que pede resposta se vê na linha: o número da não lida, ou "Aguardando · N min" em vermelho.
- A pílula liga a opção, e tocar de novo na ligada volta a Todas. O **clique duplo** (comum em quem é leigo) deixa o filtro
  ligado: o segundo clique dele não desfaz o primeiro (`EscolherOpcao`, pelo `detail` do clique; teste em
  `AcabamentoDoWhatsAppNaTelaTests`). Achado na bateria de uso leigo de dez/2026.
- Resolver é um clique, com Desfazer à mão por 8 s. Nada some sem volta: a busca acha a resolvida.
- Menos botões no cabeçalho e no botão direito: sobram os que ela usa (Agendar, Resolver, nota, ficha,
  telefone).
- Na gaveta, o nome cortado se lê inteiro tocando nele (ou com Tab e Enter): abre a aba Contato por cima
  da conversa.
- **O teclado na gaveta** (dez/2026): com o painel do contato aberto por cima da conversa, a conversa fica `inert` por
  trás, e o Tab anda só pelo painel e pelo X da gaveta, sem passar pelos botões escondidos. Ao abrir, o foco vai para a
  seta "Voltar à conversa", mas só **depois** de o painel terminar de deslizar (o `focarDepoisDaTransicao` do
  `js/conversa-do-whatsapp.js` espera a transição acabar; com `prefers-reduced-motion`, que não tem transição, foca na
  hora). Ao voltar, pela seta ou pelo **Esc**, o foco cai no nome. Antes, o Esc no painel fechava a gaveta inteira; agora
  ele volta à conversa, e só o Esc seguinte fecha a gaveta. Na aba (fora da gaveta) o painel é uma coluna ao lado, e o
  foco não mudou.
- Em telas estreitas: Resolver mantém o texto, Agendar vira só o ícone e a lupa some quando o cabeçalho tem até 520 px
  (o celular e a conversa ao lado, a gaveta de 460 px das outras telas). Buscar na conversa continua no ⋯. A regra mede
  o cabeçalho (`@container`), não a janela: na gaveta a janela tem 1024 px e o nome ficava em "Maria das Gra…".
  O "está escrevendo…" fica numa linha só, com reticências.
- No celular (≤ 760 px), o ícone do aviso da conversa ("Maria não vem hoje…") voltou a ser o quadrado de 32 px: a regra
  geral `.aviso > span{flex:1 1 0}` do `clinica.css` o esticava numa faixa larga, porque ele é um `span` filho do aviso
  (estava assim na foto antiga `50-painel-agenda-480`).
- Cabeçalho estreito (1024, ou 1366 com os Dados do contato abertos): a linha sob o nome fica numa linha só, com
  a opção primeiro. O telefone, o "WhatsApp" e o "Ficha conferida" saem dali (estão na aba Contato); o selo que
  pede ação ("2 fichas — conferir", "Sem ficha — buscar") desce para a linha de baixo em vez de espremer a
  opção até "S…".

## 🛠️ DX

- **O painel da gaveta "fora da gaveta" (dez/2026) não era defeito do CSS.** A sonda sob carga mediu o painel antes de
  ele chegar: o clique vai ao servidor, a classe `.aberta` volta e só então começam os 200 ms da transição; com a
  máquina sobrecarregada isso passou de 1 s, e a sonda, de espera fixa, leu o painel ainda fechado (`left` = largura da
  janela, a posição do `translateX(100%)`) e clicou na seta ainda escondida. Medido de novo com a CPU do navegador a 6× e
  os 4 núcleos ocupados, o painel abre e fecha dentro da gaveta em 1024, 1366, 1700 e 480 — só mais devagar. Sonda de
  painel que desliza espera pelo ESTADO (visível e na borda da coluna), nunca por um tempo fixo. O foco também não
  briga com a transição: ele só vai para a seta depois dela, sempre com `preventScroll` (a `.pagina.wa` tem
  `overflow:hidden`, e o foco comum a rolaria para o lado). Teste:
  `ConversaAoLadoTests.Na_gaveta_o_painel_do_contato_cobre_a_conversa_e_o_Esc_volta_a_ela_sem_fechar_a_gaveta`.

- Menos peças: −6 arquivos de tela e serviço, −5 métodos no cliente do CRM, −1 família de testes
  (`SituacaoNoAppTests`). Uma peça nova de regra (`ConversasNaTela.CaixaUnica.cs`) com 11 testes.
- Os testes de tela abrem a conversa pela busca (`ListaDoWhatsAppNaTela`), e não clicando em aba. Conversa
  nova na semente que fique fora da caixa continua achável.
- A prévia (`tools/PreviaBlazor/CrmDeMentira.cs`) imita o CRM novo: sem transferência, e anexar não é mais
  recusado na conversa de outra pessoa (o CRM de verdade deixa todos escreverem desde nov/2026).
- O roteiro das fotos (`tools/PreviaBlazor/fotos-whatsapp.js`) voltou a rodar inteiro: vários passos ainda
  procuravam a tela de antes de nov/2026 (a ficha ao lado, os modelos fora do 📎, o "Enviar" que também acha o
  "Enviar mais tarde"). Agora abre os Dados do contato pelo nome, usa o 📎 e o botão de enviar pela classe.
  Saíram as fotos das funções que saíram (10, 11, 60, 61, 62, 75, 76, 79 e 85, a do menu com Assumir e Transferir
  desabilitados); a 25 virou `25-nota` e entraram a 90 a 95 (Não lidas, opção da saudação, busca com resolvida,
  Resolver e Desfazer).
  No `fotos-semdor.js`, o Resumo é aberto pelo ⋯; no `fotos-conversa-ao-lado.js`, o Acompanhamento passa pela Fila
  de hoje (a Ficha 360 abre no Painel desde nov/2026).

## 🤝 CX

- Sem custo novo: nenhuma mensagem nova ao paciente, a saudação é a mesma.
- A tela relê com o mesmo ritmo de antes; nada a mais na máquina do balcão.
- Risco na publicação: o CRM vai primeiro (`publicar-release-do-semdor-crm`), depois Recepção e Gerente. Um
  app novo com um CRM antigo continua funcionando: sem `Options` na saudação, a lista fica com Todas e Não
  lidas, sem os chips.
- O que muda no dia da secretária: ela atende tudo numa lista e resolve quando acabou. A conversa que volta
  em até 24 h volta na mesma opção, sem a saudação (regra do CRM).

## O que NÃO foi feito, e por quê

- **A foto 78 (contador no menu e sino) não foi refeita em dez/2026.** Ela abre a página da aula da Recepção
  (`/aula/recepcao/…`), que pede um `navegacao.json` do app Recepção; o repositório só tem o da Gestão
  (`catalogo-gestao.json`), e o dos apps era gravado pela ferramenta do Windows que saiu com as videoaulas. A foto antiga
  fica; o resto do roteiro (84 fotos) foi refeito com o relógio fixo.

- **A linha que sai em 150 ms:** o Blazor tira o elemento na hora. Para animar, a linha precisaria ficar
  montada depois de resolvida, o que complica o Desfazer. Os números mudam com 100 ms (o token de movimento
  da casa, não 120 ms), e o `prefers-reduced-motion` desliga os dois.
- **Busca no texto de todas as mensagens:** a lista só tem a última mensagem de cada conversa. Buscar o
  histórico inteiro pediria uma rota nova no CRM.
- **Apagar o `AgentId` e o "Falar com &lt;responsável&gt;" da retenção:** continuam. A retenção é outro
  fluxo (o paciente que quer cancelar). O CRM também continua gravando quem respondeu primeiro como
  responsável (`TakeForSending`); a tela não mostra.
- **Achados de passagem, sem mexer:** o `MarcarHorario` / `MarcarHorarioNaConversa` da tela já não tinha
  chamador na `main` (a marcação mora na aba Agenda); e o bloco da janela fechada ainda diz "Nota interna",
  quando o resto da tela diz "Nota para a equipe". Ficam para um PR próprio.
- **Etiquetas… no ⋯:** continua, porque as etiquetas manuais da clínica ainda existem e aparecem na faixa sob
  o cabeçalho.

## A trava da conversa (dez/2026)

Pedido da direção: **duas pessoas não respondem a mesma conversa.** A Patrycia está respondendo um
paciente, chega a Flávia e responde também, atravessando a Patrycia. Isso não pode acontecer.

### A regra (decidida pela direção; não muda sem ela)

1. A conversa fica com quem **digitou ou enviou** ao paciente por último.
2. A trava dura **15 minutos depois da última atividade** dessa pessoa; cada atividade renova os 15.
3. **Ninguém fura.** Não há "Assumir", "Responder mesmo assim" nem exceção de perfil, nem para o Gerente.
4. Com a trava de outra pessoa, quem não a tem lê a conversa normalmente, deixa **nota interna** e não envia
   nada ao paciente, por caminho nenhum.
5. Solta antes dos 15 minutos só quando quem a tem clica **Resolver**.
6. Mensagem automática (saudação, lembretes, @SemDor) não toma nem respeita a trava. Mensagem do paciente não
   a solta.
7. Continua sem dono: nada de dono permanente, Assumir, Transferir ou turno.

### Onde a regra mora

- **No CRM** (`semdor-crm/src/Clinica.Crm/TravaDaConversa.cs`, ver `semdor-crm/docs/api-para-os-apps.md`,
  "A trava da conversa"). Ela é guardada no banco do CRM, sobrevive ao reinício e é decidida **na mesma
  escrita** do envio: de dois envios ao mesmo tempo, o segundo recebe **409** com o código
  `conversa-travada` e a frase pronta. A caixa da web do CRM respeita a mesma trava.
- **O contrato**: `AppConversationLock(AgentId, Name, Until)` no fim de `AppConversationSummary`,
  `AppConversation` e `AppTyping` (só quando a trava é de OUTRA pessoa), e o `AppLockedError` do 409.
  `ContratosDoCrm.cs` continua idêntico ao `ApiParaOsApps.cs` (o hash do teste mudou junto).
- **No app**: `Application/Servicos/ConversasNaTela.Trava.cs` tem as frases (`TravaDaConversaNoApp`: título,
  "Libera às", selo, frase do 409, com o primeiro nome e a hora da clínica arredondada para cima) e a memória
  da tela (`TravasNaTela`, que só aceita a trava de linha que a releitura trouxe de novo). O cliente HTTP lê o
  409 da trava para `RecusaDoCrm.Trava`; `RecusaDoCrm.Conflito` não a confunde com o "alguém mexeu".
  A tela desenha em `ConversasDoWhatsApp.Trava.cs` e na faixa do `ConversasDoWhatsApp.razor`.

### O que a tela faz

- **A faixa** no lugar do campo, no mesmo desenho da "Janela de 24 h fechada": "Patrycia está respondendo
  esta conversa", embaixo "Libera às 14:32 se parar de responder" e um botão só, **Nota interna**. Com
  rascunho, uma terceira linha: "Seu rascunho está guardado." Nenhum botão de furar. Na nota, a volta diz
  **"Voltar à conversa"** (e não "Voltar a responder", que prometeria o proibido) e devolve a faixa.
- **O Resolver de quem não tem a trava** deixa de ser o botão primário e a dica diz "Tira a conversa da lista,
  mas não solta a trava: Patrycia continua respondendo" (QA da Design, rodada 3: o primário sugeria encerrar o
  trabalho da colega). Agendar continua igual.
- **O selo na lista**: "Patrycia respondendo", no começo do rodapé da linha e **no lugar do "Aguardando"**,
  inteiro em 1024 e 480. Os dois juntos espremiam a opção da saudação até uma letra em 1366; e o paciente já
  está sendo atendido (a trava só existe até 15 min depois de a pessoa escrever). Quem tem a trava continua
  vendo o "Aguardando" na própria lista.
- **Sozinha**: a faixa e o selo chegam e saem pela releitura que a tela já faz (a batida de 7 s e o pulso de
  "escrevendo"), sem botão de atualizar.
- **Todos os caminhos de envio** param na tela (botão desligado ou some) e na entrada do método: texto,
  texto com anexo, áudio, modelo, compartilhar endereço/contato/serviço, reação, "Enviar mais tarde",
  tentar de novo (no balão e no menu), "Responder" e "Usar como rascunho" do menu, "Enviar estes horários",
  preparar convite/mensagem, o 📎 e o colar arquivo. A terceira barreira é o 409 do CRM.
- **A corrida** (a trava chega no meio do envio): o balão local sai, o texto volta ao campo, a faixa aparece
  com a frase do CRM e o rascunho fica guardado; não há balão de "Não enviada".
- Vale na aba WhatsApp da Recepção e do Gerente, na gaveta da Agenda do dia e na Fila 360 (o mesmo
  componente).

### Quem é quem

A trava é por `AgentId`. Com `CRM_CLINIC_LOGIN` (produção), o `AgentId` é o **login do sistema da clínica**
(`UsuarioSistema.Login`): cada pessoa com o próprio login é uma pessoa para a trava. **Se duas secretárias
entrarem com o mesmo login, o sistema as vê como uma só** e a trava não as separa. Isso não se confere pelo
código; quem confere é a clínica, na tela de Acessos.

### 🧑‍💻 UX

- A Flávia abre a conversa que a Patrycia está respondendo e vê, no lugar do campo, quem está respondendo e
  até quando. Lê tudo, deixa nota para a Patrycia e não tem como mandar nada ao paciente.
- Ninguém perde o que escreveu: a trava que chega no meio da digitação ou do envio guarda o rascunho e diz
  isso na faixa.
- Na lista, o selo avisa antes de abrir. Os 15 minutos e o Resolver soltam sem ninguém clicar em nada.

### 🛠️ DX

- A regra mora no CRM, na mesma escrita do envio; o app só desenha o que o CRM manda e trata o 409.
- Peças novas no app: `ConversasNaTela.Trava.cs` (Application, com `TravaDaConversaNoAppTests`),
  `ConversasDoWhatsApp.Trava.cs` (tela, com `TravaDaConversaNaTelaTests` em bUnit: a faixa, o menu desligado,
  a nota, a corrida no Enviar e no "Enviar mais tarde", e a volta do rascunho).
- A prévia imita a trava (`tools/PreviaBlazor/CrmDeMentira.Trava.cs`): cada aba age como a pessoa do
  endereço (`/tela/ConversasDoWhatsApp?como=bruna`), a Bruna começa respondendo a Alzira e
  `POST /previa/passar-tempo?minutos=15` faz o relógio da trava andar.
- Caminho de envio novo **tem de** chamar `Travada(c)` na entrada e desligar o botão com `TravaDe(c)`; o 409
  do CRM segura de qualquer jeito, mas sem a guarda a pessoa só descobre depois de clicar.

### 🤝 CX

- Acaba a resposta dupla e contraditória ao mesmo paciente, que é o que parece pouco profissional.
- Sem custo novo: nenhuma tabela nova (a trava fica na tabela `workspace` do CRM), nenhuma rota nova de
  leitura, a mesma batida da tela.
- **Ordem de publicação: o CRM primeiro.** O app antigo, diante do 409, mostra a frase do CRM no envio de
  texto; nos outros caminhos ele trata como "alguém mexeu" e não envia nada. Depois os apps Recepção e
  Gerente.

### O que NÃO foi feito, e por quê

- **Selo na lista da web do CRM:** a web do CRM respeita a trava (o campo e o Enviar ficam desligados, com a frase), mas a lista dela
  não mostra o selo. A web é a porta de reserva; a mesa das secretárias é o app.
- **A citação não volta na corrida:** quando o 409 chega no meio do envio, o texto volta ao campo, mas a
  mensagem citada não. Refazer a citação é um clique; guardá-la pediria levar a citação junto do envio local.
- **"Enviar mais tarde" de quem perdeu a trava depois de agendar:** se a trava mudar de mão entre o agendar e
  a hora do envio, o CRM recusa na hora de mandar, com a frase da trava. O agendado não toma a trava de
  ninguém.
- **A frase diz "se parar de responder"**, sem "ela": o sistema não sabe o gênero de quem está respondendo.

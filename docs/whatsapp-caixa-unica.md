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

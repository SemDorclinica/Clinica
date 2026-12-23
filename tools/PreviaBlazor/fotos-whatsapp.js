// As fotos da tela real do WhatsApp nativo (out/2026; a trava da conversa, 96–99, de dez/2026): 24 estados × 1366 e 1024 (os cinco da mídia, 50–54, de 24/10), quatro no celular (480), e quatro fluxos
// executados de verdade (enviar, a nota para a equipe, o áudio gravado e enviado, e o Resolver com o Desfazer da caixa única). Uso, com a prévia no relógio fixo de
// docs/telas-blazor.md §5 (sexta 23/10, 10:12 — senão as horas da semente caem de madrugada):
//   TZ=America/Sao_Paulo faketime -f '@2026-10-23 10:12:00' dotnet run --project tools/PreviaBlazor --urls http://127.0.0.1:5199
//   node tools/PreviaBlazor/fotos-whatsapp.js
// PREVIA_URL troca a prévia (padrão http://127.0.0.1:5199 — outra porta para quem roda duas ao mesmo
// tempo) e FOTOS escolhe quais tirar, por prefixo separado por vírgula (FOTOS=50,51,55 só a mídia; FOTOS=8 o botão
// direito, 80–84). CANAL=chrome usa o Chrome instalado no lugar do Chromium do Playwright (Windows sem o navegador baixado).
// O microfone é o falso do Chromium (--use-fake-device-for-media-stream): a foto "gravando" e o
// fluxo 55 gravam um tom de verdade, que o CRM de mentira guarda.
// ⚠️ UMA rodada por prévia RECÉM-INICIADA: os três fluxos gravam no CRM de mentira (que vive na
// memória da prévia), e a segunda rodada fotografaria os estados já com a mensagem enviada e a
// nota guardada.
// Reprova (lista em "falhas") o que nenhuma rede vê: página que rola para o lado, filho que vaza
// da borda do grupo e selo cortado na lista.
const { chromium } = require('playwright');
const path = require('path');
const DIR = path.join(__dirname, '../../docs/mockups/whatsapp-nativo/tela-real');
const URL = (process.env.PREVIA_URL || 'http://127.0.0.1:5199').replace(/\/$/, '') + '/tela/ConversasDoWhatsApp';
const ESCOLHA = (process.env.FOTOS || '').split(',').map(x => x.trim()).filter(Boolean);
const quer = nome => !ESCOLHA.length || ESCOLHA.some(x => nome.startsWith(x));
const erros = [], feitas = [], falhas = [];
const pausa = ms => new Promise(r => setTimeout(r, ms));

async function abrir(b, w, h) {
  const p = await b.newPage({ viewport: { width: w, height: h }, deviceScaleFactor: 1, locale: 'pt-BR', permissions: ['microphone'] });
  p.on('console', m => { if (m.type() === 'error') erros.push(m.text()); });
  p.on('pageerror', e => erros.push(e.message));
  await p.goto(URL); await p.waitForSelector('.wa-linha', { timeout: 90000 }); await pausa(1500);
  return p;
}
const botao = (p, nome) => p.getByRole('button', { name: nome }).first();
async function clicar(p, nome) { await botao(p, nome).click({ timeout: 8000 }); await pausa(900); }
// Na prévia a página chega pré-desenhada, e o primeiro clique pode cair antes de o circuito do Blazor ligar (a 02 em 1366
// saiu sem a conversa em dez/2026). Sem o cabeçalho da conversa, clica de novo.
async function linha(p, texto) {
  const alvo = p.locator('.wa-linha', { hasText: texto }).first();
  await alvo.click({ timeout: 8000 });
  if (!await p.locator('.wa-cab').first().waitFor({ timeout: 6000 }).then(() => true, () => false)) await alvo.click({ timeout: 8000 });
  await pausa(1500);
}
// O mouse sai do filtro depois do clique: senão a foto mostra o chip em hover, mais escuro que o ativo (QA da Design, dez/2026).
async function filtro(p, nome) { await p.locator('.wa-filtros button', { hasText: nome }).first().click({ timeout: 8000 }); await p.mouse.move(0, 0); await pausa(900); }
// A caixa única (dez/2026): a resolvida sai da lista e só a busca a acha, junto com as abertas.
async function buscar(p, texto) { await p.locator('.wa-filtros input[type=search]').fill(texto); await pausa(900); }
// O modo Retenção saiu da aba em nov/2026 (a Fila 360, que a recebeu, saiu do sistema em dez/2026): as fotos 14–19, 24, 66 e 67 eram dele.

const ROTEIRO = [
  ['01-lista', async p => {}],
  ['02-conversa-maria', async p => { await linha(p, 'Maria das Graças'); }],
  ['04-modelos', async p => { await linha(p, 'Maria das Graças'); await clipe(p, 'Modelos aprovados'); }],
  ['05-modelo-preenchido', async p => { await linha(p, 'Maria das Graças'); await clipe(p, 'Modelos aprovados');
      await p.locator('.wa-popover .wa-opcao', { hasText: 'Horário remarcado' }).first().click({ timeout: 8000 }).catch(async () => { await p.locator('.wa-popover .wa-opcao').first().click({ timeout: 8000 }); }); await pausa(900); }],
  ['06-respostas-rapidas', async p => { await linha(p, 'Maria das Graças'); await clipe(p, 'Respostas rápidas'); }],
  ['07-janela-fechada', async p => { await linha(p, 'Carlos Eduardo'); }],
  ['08-conferir-ficha', async p => { await linha(p, 'Terezinha'); await clicar(p, /Conferir a ficha/); }],
  ['09-sem-ficha', async p => { await linha(p, '99712-0045'); }],
  ['12-cancelar-horario', async p => { await linha(p, 'Maria das Graças'); await painel(p, 'Agenda');
      await p.locator('.wa-horario button', { hasText: 'Desmarcar' }).first().click({ timeout: 8000 }); await pausa(900); }],
  ['13-nova-conversa', async p => { await clicar(p, 'Nova conversa'); }],
  ['21-busca-na-conversa', async p => { await linha(p, 'Maria das Graças'); await clicar(p, 'Buscar nesta conversa');
      await p.locator('.wa-conversa input[type=search], .wa-conversa input').first().fill('terça'); await pausa(900); }],
  // A mídia (24/10): a foto e a nota de voz do Roberto, o PDF que a Ana mandou, a foto ampliada, o
  // pedido médico e o vídeo do João (que o provedor não entregou), e a gravação de áudio.
  ['50-midia-conversa', async p => { await linha(p, 'Roberto Lima'); await mostrar(p, '.wa-midia-foto'); }],
  ['51-midia-foto-ampliada', async p => { await linha(p, 'Roberto Lima'); await p.locator('.wa-foto').first().click({ timeout: 8000 }); await pausa(900); }],
  ['52-midia-documento-e-video', async p => { await linha(p, 'João Batista'); await mostrar(p, '.wa-midia-documento'); }],
  ['53-midia-video-falhou', async p => { await linha(p, 'João Batista'); await mostrar(p, '.wa-midia-video');
      await p.locator('.wa-video-capa').first().click({ timeout: 8000 }); await pausa(1200); }],
  // A figurinha solta (sem balão nem ampliar) e o retrato da ficha nos avatares (25/10).
  ['56-figurinha', async p => { await linha(p, 'Roberto Lima'); await mostrar(p, '.wa-figurinha'); }],
  ['57-retratos-nos-avatares', async p => { await linha(p, 'João Batista'); await p.locator('.wa-linha .avatar.com-foto').first().waitFor({ timeout: 8000 }); }],
  ['54-midia-gravando', async p => { await linha(p, 'Roberto Lima'); await clicar(p, 'Gravar áudio'); await pausa(2600); }],
  // A conversa resolve (25/10, §16): marcar horário pela aba Agenda do painel (com e sem horário à frente), guardar na ficha a foto
  // recebida e perguntar ao profissional (pelo menu do balão, e o formulário). A Fernanda está resolvida: só a busca a acha.
  ['70-marcar-horario', async p => { await linha(p, 'Roberto Lima'); await painel(p, 'Agenda'); await mostrar(p, '.wa-ag-marcar'); }],
  ['71-marcar-sem-horario', async p => { await buscar(p, 'Fernanda'); await linha(p, 'Fernanda'); await painel(p, 'Agenda'); await mostrar(p, '.wa-ag-marcar'); }],
  ['72-guardar-na-ficha', async p => { await linha(p, 'Roberto Lima'); await mostrar(p, '.wa-midia-foto');
      await p.locator('.wa-midia-guardar button').first().click({ timeout: 8000 }); await pausa(900);
      await p.locator('.wa-guardar-titulos label', { hasText: 'Pedido médico' }).click(); await pausa(400); }],
  ['73-perguntar-acao', async p => { await filtro(p, 'Todas'); await linha(p, 'Lúcia'); await p.locator('.wa-m.recebida', { hasText: 'braço' }).last().hover(); await pausa(600); }],
  ['74-perguntar-ao-profissional', async p => { await filtro(p, 'Todas'); await linha(p, 'Lúcia');
      await direito(p, p.locator('.wa-m.recebida .wa-balao', { hasText: 'braço' }).last());
      await p.getByRole('menuitem', { name: 'Perguntar ao profissional' }).click({ timeout: 8000 }); await pausa(1200); }],
  // A tela diz a verdade (25/10, §14): "Sem resposta" numa palavra só, "Para resolver" e o nome no WhatsApp antes de conferir.
  ['63-sem-resposta-uma-palavra', async p => { await linha(p, 'Carlos Eduardo'); }],
  ['64-para-resolver', async p => { await linha(p, 'Maria das Graças'); await painel(p, 'Contato'); await mostrar(p, '.wa-resolver'); await pausa(900); }],
  ['65-nome-no-whatsapp', async p => { await linha(p, 'Terezinha'); }],
  // O botão direito (out/2026): o menu numa conversa da lista e num balão, o "Responder" (citando) com a barra acima do
  // campo, e o menu aberto rente ao canto de baixo à direita — o menu-de-contexto.js o puxa para dentro da janela
  // (em 1024 a conversa vai até a borda direita; em 1366 a ficha fica ao lado e o que se prova é a borda de baixo).
  ['80-menu-da-conversa', async p => { await direito(p, p.locator('.wa-linha', { hasText: 'Roberto Lima' }).first()); }],
  ['81-menu-da-mensagem', async p => { await linha(p, 'Roberto Lima'); await direito(p, balaoServeSim(p)); }],
  ['82-responder-citando', async p => { await linha(p, 'Roberto Lima'); await direito(p, balaoServeSim(p));
      await p.getByRole('menuitem', { name: 'Responder', exact: true }).click({ timeout: 8000 }); await pausa(900);
      await p.locator('.wa-rascunho-citacao').waitFor({ timeout: 8000 }); }],
  ['83-menu-no-canto', async p => { await linha(p, 'Roberto Lima');
      const ultimo = p.locator('.wa-m.enviada .wa-balao').last(); await ultimo.scrollIntoViewIfNeeded(); await pausa(400);
      const caixa = await ultimo.boundingBox();
      await direito(p, ultimo, { x: caixa.width - 12, y: caixa.height - 12 }); // 12 px: no canto arredondado o clique cai no .wa-m
      const m = await p.locator('.menu-contexto').boundingBox(), clique = { x: caixa.x + caixa.width - 12, y: caixa.y + caixa.height - 12 };
      console.log(`83-${p.viewportSize().width}: clique em ${Math.round(clique.x)},${Math.round(clique.y)}; menu em ${Math.round(m.x)},${Math.round(m.y)} ${Math.round(m.width)}×${Math.round(m.height)}`);
      if (m.x >= clique.x - 1 && m.y >= clique.y - 1) falhas.push(`83-${p.viewportSize().width}: o menu não foi puxado para dentro (abriu no ponto do clique)`); }],
  // A caixa única (dez/2026, proposta aprovada): Não lidas, uma opção da saudação, a busca com a resolvida junto ("Resolvida
  // 28/11") e a resolvida aberta pela busca, com Reabrir no lugar de Resolver. Os números do seletor e das pílulas são da caixa
  // inteira: ligar um filtro não os muda.
  ['90-nao-lidas', async p => { const antes = await p.locator('.wa-filtros').innerText(); await filtro(p, 'Não lidas');
      if (await p.locator('.wa-filtros').innerText() !== antes) falhas.push(`90-${p.viewportSize().width}: os números mudaram com o filtro`);
      if (await p.locator('.wa-linha:not(.nao-lida)').count()) falhas.push(`90-${p.viewportSize().width}: conversa lida em Não lidas`); }],
  ['91-opcao-da-saudacao', async p => { await filtro(p, 'SemDor Acupuntura');
      if (await p.locator('.wa-linha .wa-linha-opcao').evaluateAll(xs => xs.some(x => x.textContent.trim() !== 'SemDor Acupuntura')))
        falhas.push(`91-${p.viewportSize().width}: conversa de outra opção no filtro`); }],
  ['92-busca-com-resolvida', async p => { await buscar(p, 'Fernanda');
      if (!await p.locator('.wa-lista-rotulo', { hasText: 'Encontradas' }).count()) falhas.push(`92-${p.viewportSize().width}: sem o "Encontradas"`);
      if (!await p.locator('.wa-linha .selo', { hasText: 'Resolvida' }).count()) falhas.push(`92-${p.viewportSize().width}: a resolvida sem o selo`); }],
  ['93-resolvida-pela-busca', async p => { await buscar(p, 'Fernanda'); await linha(p, 'Fernanda');
      if (!await botao(p, 'Reabrir').isVisible()) falhas.push(`93-${p.viewportSize().width}: a resolvida sem o Reabrir`); }],
  // A TRAVA DA CONVERSA (dez/2026): na semente, a Bruna está respondendo a Alzira (por 15 min depois de a prévia subir — tire
  // estas logo depois de subir, FOTOS=96,97,98,99). A faixa no lugar do campo, o selo na lista, a nota interna que passa e
  // a trava que chega com o rascunho já escrito (a Bruna digita numa segunda aba, ?como=bruna).
  ['96-travada-faixa', async p => { await linha(p, 'Alzira');
      if (!await p.locator('.wa-travada', { hasText: 'Bruna está respondendo esta conversa' }).isVisible()) falhas.push(`96-${p.viewportSize().width}: sem a faixa da trava`);
      if (await p.locator('.wa-escrever textarea').count()) falhas.push(`96-${p.viewportSize().width}: o campo continua com a trava`); }],
  ['97-travada-selo-lista', async p => { await p.locator('.wa-linha', { hasText: 'Alzira' }).first().scrollIntoViewIfNeeded(); await pausa(400);
      if (await p.locator('.wa-linha', { hasText: 'Alzira' }).locator('.wa-respondendo').innerText().catch(() => '') !== 'Bruna respondendo')
        falhas.push(`97-${p.viewportSize().width}: sem o selo "Bruna respondendo"`); }],
  ['98-travada-nota', async p => { await linha(p, 'Alzira'); await p.locator('.wa-travada button', { hasText: 'Nota interna' }).click({ timeout: 8000 }); await pausa(600);
      await p.locator('.wa-escrever.nota textarea').fill('Bruna, ela perguntou se dá para remarcar para depois da viagem.'); await pausa(600); }],
  // A resposta rápida põe o texto no campo sem "digitar" (não toma a trava); a Bruna digita na mesma conversa e a batida da
  // tela traz a faixa com o "Seu rascunho está guardado". Uma conversa por largura: a trava da Bruna fica 15 min.
  ['99-travada-com-rascunho', async p => { const w = p.viewportSize().width, nome = w >= 1366 ? 'Lúcia' : 'João Batista';
      await linha(p, nome); await clipe(p, 'Respostas rápidas'); await p.locator('.wa-popover .wa-opcao').first().click({ timeout: 8000 }); await pausa(900);
      const bruna = await p.context().browser().newPage({ viewport: p.viewportSize(), deviceScaleFactor: 1, locale: 'pt-BR' });
      await bruna.goto(URL + '?como=bruna'); await bruna.waitForSelector('.wa-linha', { timeout: 90000 }); await pausa(1500);
      await linha(bruna, nome); await bruna.locator('.wa-escrever textarea').first().fill('Já estou vendo com o profissional.'); await pausa(1500); await bruna.close();
      if (!await p.locator('.wa-travada', { hasText: 'Seu rascunho está guardado' }).waitFor({ timeout: 16000 }).then(() => true, () => false))
        falhas.push(`99-${w}: a faixa não chegou com o rascunho guardado`); await p.mouse.move(0, 0); await pausa(600); }],
];
// Os Dados do contato (F1, nov/2026): o painel abre pelo nome no cabeçalho e tem as abas Contato e Agenda. Abre antes de
// mexer nele (sem isso o scrollIntoView rolava a página de lado até o painel fechado).
async function painel(p, aba = 'Contato') {
  if (!await p.locator('.wa-ficha.aberta').count()) { await p.locator('.wa-cab-nome').first().click({ timeout: 8000 }); await pausa(700); }
  await p.locator('.wa-abas-painel [role=tab]', { hasText: aba }).first().click({ timeout: 8000 }); await pausa(900);
}
// O botão de enviar (que vira "Guardar nota" na nota). Pelo nome não: "Enviar" também acha o "Enviar mais tarde" do relógio,
// e a 84 abriu o agendamento em vez de enviar (dez/2026).
async function enviar(p) { await p.locator('.wa-escrever .wa-enviar').first().click({ timeout: 8000 }); await pausa(900); }
// O 📎 (F1, nov/2026) junta anexo, modelos e respostas rápidas num menu.
async function clipe(p, item) { await p.locator('.wa-clipe').first().click({ timeout: 8000 });
  await p.getByRole('menuitem', { name: item }).click({ timeout: 8000 }); await pausa(900); }
// Contêiner com overflow:hidden também ROLA (o foco num campo fora de vista o rola): a página não passa da
// janela, mas a tela fica deslocada para o lado — o scrollWidth não vê (foto 31 em 480, 25/10/2026).
const deslocados = p => p.evaluate(() => [...document.querySelectorAll('body *')].filter(e => e.scrollLeft > 0)
  .map(e => (typeof e.className === 'string' && e.className.trim() ? e.className.trim().split(/\s+/).slice(0, 2).join('.') : e.tagName)));
async function mostrar(p, seletor) { await p.locator(seletor).first().scrollIntoViewIfNeeded({ timeout: 8000 }); await pausa(600); }
// O botão direito e a espera pelo menu: ele nasce invisível e o menu-de-contexto.js o mostra depois de posicionar.
async function direito(p, alvo, posicao) { await alvo.click({ button: 'right', timeout: 8000, ...(posicao ? { position: posicao } : {}) });
  await p.locator('.menu-contexto').waitFor({ state: 'visible', timeout: 8000 }); await pausa(600); }
const balaoServeSim = p => p.locator('.wa-m.recebida .wa-balao', { hasText: 'Serve sim' }).first();

(async () => {
  const b = await chromium.launch({ ...(process.env.CANAL ? { channel: process.env.CANAL } : {}), args: ['--use-fake-ui-for-media-stream', '--use-fake-device-for-media-stream'] });
  for (const [nome, passos] of ROTEIRO) {
    if (!quer(nome)) continue;
    for (const [w, h] of [[1366, 900], [1024, 768]]) {
      const p = await abrir(b, w, h);
      try {
        await passos(p);
        const larg = await p.evaluate(() => document.documentElement.scrollWidth);
        if (larg > w) falhas.push(`${nome}-${w}: rola para o lado (${larg})`);
        if ((await deslocados(p)).length) falhas.push(`${nome}-${w}: rolado para o lado por dentro: ${(await deslocados(p)).join(', ')}`);
        // Filho que passa da borda do grupo (o "Retenção 15" passava por baixo do "+").
        const vazam = await p.evaluate(() => [...document.querySelectorAll('.segmentado, .wa-segmento, .wa-pilulas, .wa-cab-acoes, .wa-faixa, .wa-filtros, .wa-lista-topo, .wa-escrever-rodape, .wa-doc-acoes, .wa-midia-linha, .wa-gravando, .wa-audio, .wa-desfazer, .wa-marcar, .wa-guardar-arquivo, .menu-contexto, .wa-rascunho-citacao')]
          .flatMap(g => { const r = g.getBoundingClientRect(); if (!r.width) return [];
            return [...g.children].filter(c => { const x = c.getBoundingClientRect(); return x.width && (x.right > r.right + 1 || x.left < r.left - 1); })
              .map(c => `${g.className.split(' ').pop()} > ${(c.textContent || c.className).trim().slice(0, 24)}`); }));
        if (vazam.length) falhas.push(`${nome}-${w}: vaza do grupo: ${[...new Set(vazam)].join(' | ')}`);
        // O selo da linha é a informação: cortado ("Novo contato · …") reprova (25/10/2026, item 8 da revisão).
        // E o corte pelo PAI conta (dez/2026: o selo no rodapé passava da borda da linha e espremia a opção até zero,
        // sem ele próprio transbordar). A opção da saudação precisa de largura para se ler.
        const cortados = await p.evaluate(() => [...document.querySelectorAll('.wa-linha-previa .selo, .wa-linha-rodape .selo, .wa-aguardando, .wa-respondendo')]
          .filter(s => { const pai = s.parentElement.getBoundingClientRect(), r = s.getBoundingClientRect();
            return s.scrollWidth > s.clientWidth + 1 || r.right > pai.right + 1; }).map(s => s.textContent.trim()));
        if (cortados.length) falhas.push(`${nome}-${w}: selo cortado na lista: ${[...new Set(cortados)].join(' | ')}`);
        const espremidas = await p.evaluate(() => [...document.querySelectorAll('.wa-linha-opcao')].filter(o => o.clientWidth < 48)
          .map(o => `${o.closest('.wa-linha')?.querySelector('.wa-linha-nome')?.textContent.trim()}: ${o.textContent.trim()}`));
        if (espremidas.length) falhas.push(`${nome}-${w}: opção espremida no rodapé: ${[...new Set(espremidas)].join(' | ')}`);
        // O menu do botão direito inteiro dentro da janela, e nenhum rótulo cortado dentro dele.
        const menu = await p.evaluate(() => { const m = document.querySelector('.menu-contexto'); if (!m) return null; const r = m.getBoundingClientRect();
          return { fora: r.left < 0 || r.top < 0 || r.right > innerWidth || r.bottom > innerHeight,
                   cortados: [...m.querySelectorAll('[role=menuitem]')].filter(b => b.scrollWidth > b.clientWidth + 1).map(b => b.textContent.trim()) }; });
        if (menu?.fora) falhas.push(`${nome}-${w}: o menu passa da borda da janela`);
        if (menu?.cortados.length) falhas.push(`${nome}-${w}: rótulo cortado no menu: ${menu.cortados.join(' | ')}`);
        await p.screenshot({ path: `${DIR}/${nome}-${w}.png` }); feitas.push(`${nome}-${w}`);
      } catch (e) { falhas.push(`${nome}-${w}: ${e.message.split('\n')[0]}`); }
      await p.close();
    }
  }
  // Celular (480): a lista, a conversa por cima dela e a ficha — as ações do cabeçalho alcançáveis (a lupa mora no ⋮ no celular).
  for (const [nome, passos] of [
    ['30-celular-lista', async p => {}],
    ['31-celular-conversa', async p => { await linha(p, 'Maria das Graças'); }],
    ['32-celular-ficha', async p => { await linha(p, 'Maria das Graças'); await painel(p, 'Contato'); }],
    ['33-celular-midia', async p => { await linha(p, 'Roberto Lima'); await mostrar(p, '.wa-midia-foto'); }],
    ['96-travada-faixa', async p => { await linha(p, 'Alzira'); }],
    ['97-travada-selo-lista', async p => { await p.locator('.wa-linha', { hasText: 'Alzira' }).first().scrollIntoViewIfNeeded(); await pausa(400);
        const s = p.locator('.wa-linha', { hasText: 'Alzira' }).locator('.wa-respondendo');
        if (await s.evaluate(e => e.scrollWidth > e.clientWidth + 1 || e.getBoundingClientRect().right > e.parentElement.getBoundingClientRect().right + 1).catch(() => true))
          falhas.push('97-480: o selo "Bruna respondendo" cortado ou ausente'); }],
  ]) {
    if (!quer(nome)) continue;
    const p = await abrir(b, 480, 860);
    try {
      await passos(p);
      if (await p.evaluate(() => document.documentElement.scrollWidth) > 480) falhas.push(`${nome}: rola para o lado`);
      if ((await deslocados(p)).length) falhas.push(`${nome}: rolado para o lado por dentro: ${(await deslocados(p)).join(', ')}`);
      const escondidas = await p.evaluate(() => document.querySelector('.wa-conversa.aberta')
        ? [...document.querySelectorAll('.wa-cab-acoes > button:not([data-acao=buscar])')].filter(x => !x.getBoundingClientRect().width).map(x => x.getAttribute('aria-label') || x.textContent.trim()) : []);
      if (escondidas.length) falhas.push(`${nome}: ações escondidas no celular: ${escondidas.join(', ')}`);
      await p.screenshot({ path: `${DIR}/${nome}-480.png` }); feitas.push(nome);
    } catch (e) { falhas.push(`${nome}: ${e.message.split('\n')[0]}`); }
    await p.close();
  }
  // Os fluxos executados de verdade (1366): enviar, a nota para a equipe e o áudio gravado e enviado.
  let p;
  if (quer('23')) { p = await abrir(b, 1366, 900);
  try { await linha(p, 'Maria das Graças');
    await p.locator('.wa-escrever textarea').first().fill('Combinado, Maria! Fica para quarta às 14h com a Dra. Helena.');
    await enviar(p); await pausa(1500);
    if (!await p.locator('.wa-m.enviada', { hasText: 'Fica para quarta' }).count()) falhas.push('23: a mensagem enviada não apareceu');
    await p.screenshot({ path: `${DIR}/23-enviou-1366.png` }); feitas.push('23'); }
  catch (e) { falhas.push('23: ' + e.message.split('\n')[0]); } await p.close(); }
  if (quer('25')) { p = await abrir(b, 1366, 900);
  try { await linha(p, 'Terezinha'); await p.locator('.wa-cab button[data-acao=menu]').first().click({ timeout: 8000 });
    await p.getByRole('menuitem', { name: 'Nota para a equipe' }).click({ timeout: 8000 }); await pausa(900);
    await p.locator('.wa-escrever textarea').first().fill('Conferir com a Terezinha se o Pedro vem com ela ou com o pai.');
    await enviar(p); await pausa(1500); await p.screenshot({ path: `${DIR}/25-nota-1366.png` }); feitas.push('25'); }
  catch (e) { falhas.push('25: ' + e.message.split('\n')[0]); } await p.close(); }
  if (quer('55')) { p = await abrir(b, 1366, 900);
  try { await linha(p, 'Roberto Lima'); await clicar(p, 'Gravar áudio'); await pausa(3200);
    await clicar(p, 'Enviar áudio'); await pausa(3500);
    if (!await p.locator(".wa-m.enviada .wa-audio audio").last().isVisible()) falhas.push('55: o áudio enviado não apareceu no balão');
    await p.screenshot({ path: `${DIR}/55-audio-enviado-1366.png` }); feitas.push('55'); }
  catch (e) { falhas.push('55: ' + e.message.split('\n')[0]); } await p.close(); }
  // 77 executa de verdade (o cancelamento grava no CRM de mentira); 78 é a moldura da aula com ?espera=true
  // (a prévia precisa de CLINICA_NAVEGACAO apontando para um navegacao.json com o app "recepcao" e a chave "whatsapp-crm").
  if (quer('77')) { p = await abrir(b, 1366, 900);
  try { await linha(p, 'Maria das Graças'); await painel(p, 'Agenda');
    await p.locator('.wa-horario button', { hasText: 'Desmarcar' }).first().click({ timeout: 8000 }); await pausa(900);
    await p.locator('.modal select').selectOption('Profissional ausente'); await p.locator('.modal-rodape button.perigo').click(); await pausa(2500);
    const rascunho = await p.locator('.wa-escrever textarea').first().inputValue();
    if (!rascunho.includes('desmarquei o seu horário')) falhas.push('77: o rascunho do cancelamento não ficou no campo');
    await p.screenshot({ path: `${DIR}/77-cancelou-rascunho-1366.png` }); feitas.push('77'); }
  catch (e) { falhas.push('77: ' + e.message.split('\n')[0]); } await p.close(); }
  if (quer('78')) {
    for (const [w, h] of [[1366, 900], [1024, 768]]) {
      const pa = await b.newPage({ viewport: { width: w, height: h }, deviceScaleFactor: 1, locale: 'pt-BR' });
      pa.on('console', m => { if (m.type() === 'error') erros.push(m.text()); }); pa.on('pageerror', e => erros.push(e.message));
      try {
        await pa.goto(URL.replace('/tela/ConversasDoWhatsApp', '/aula/recepcao/agenda-recepcao?espera=true'));
        await pa.waitForSelector('.moldura-nav .moldura-contador', { timeout: 90000 }); await pausa(1200);
        await pa.screenshot({ path: `${DIR}/78-contador-no-menu-${w}.png` });
        await pa.locator('.moldura-sino button').first().click(); await pausa(900);
        if (!await pa.locator('.sino-lista section', { hasText: 'Esperando resposta no WhatsApp' }).isVisible()) falhas.push(`78-${w}: a seção do sino não apareceu`);
        if (await pa.evaluate(() => document.documentElement.scrollWidth) > w) falhas.push(`78-${w}: rola para o lado`);
        await pa.screenshot({ path: `${DIR}/78-sino-esperando-${w}.png` }); feitas.push(`78-${w}`);
      } catch (e) { falhas.push(`78-${w}: ${e.message.split('\n')[0]}`); }
      await pa.close();
    }
  }
  // 94–95 (caixa única): Resolver tira a conversa da lista e mostra o aviso com Desfazer no pé da conversa; o Desfazer a devolve.
  // Nas duas larguras e no celular — cada rodada resolve e desfaz, e o CRM de mentira termina como começou.
  if (quer('94')) {
    for (const [w, h] of [[1366, 900], [1024, 768], [480, 860]]) {
      p = await abrir(b, w, h);
      try { await linha(p, 'Maria das Graças'); await clicar(p, 'Resolver'); await pausa(600);
        const aviso = p.locator('.wa-desfazer');
        if (!await aviso.isVisible()) falhas.push(`94-${w}: o aviso do Desfazer não apareceu`);
        if (await p.locator('.wa-linha', { hasText: 'Maria das Graças' }).count()) falhas.push(`94-${w}: a resolvida ficou na lista`);
        const r = await aviso.boundingBox();
        if (r && (r.x < 0 || r.x + r.width > w)) falhas.push(`94-${w}: o aviso passa da borda`);
        await p.screenshot({ path: `${DIR}/94-resolveu-${w}.png` }); feitas.push(`94-${w}`);
        await aviso.getByRole('button', { name: 'Desfazer' }).click({ timeout: 8000 }); await pausa(1500);
        if (!await p.locator('.wa-linha', { hasText: 'Maria das Graças' }).count()) falhas.push(`95-${w}: o Desfazer não a devolveu à lista`);
        await p.screenshot({ path: `${DIR}/95-desfez-${w}.png` }); feitas.push(`95-${w}`); }
      catch (e) { falhas.push(`94-${w}: ${e.message.split('\n')[0]}`); } await p.close();
    }
  }
  // 84 envia de verdade a resposta citando o "Serve sim" (o CRM de mentira guarda): a citação dentro do balão enviado.
  // Nas duas larguras — a segunda rodada envia outra, e a foto mostra a última.
  if (quer('84')) {
    for (const [w, h] of [[1366, 900], [1024, 768]]) {
      p = await abrir(b, w, h);
      try { await linha(p, 'Roberto Lima'); await direito(p, balaoServeSim(p));
        await p.getByRole('menuitem', { name: 'Responder', exact: true }).click({ timeout: 8000 }); await pausa(900);
        await p.locator('.wa-escrever textarea').first().fill('Combinado, Roberto! Fica confirmado então.');
        await enviar(p); await pausa(2000);
        const citacao = p.locator('.wa-m.enviada .wa-citacao').last();
        if (!await citacao.isVisible()) falhas.push(`84-${w}: a citação não apareceu no balão enviado`);
        else { await citacao.scrollIntoViewIfNeeded(); await pausa(400); }
        await p.screenshot({ path: `${DIR}/84-respondeu-citando-${w}.png` }); feitas.push(`84-${w}`); }
      catch (e) { falhas.push(`84-${w}: ${e.message.split('\n')[0]}`); } await p.close();
    }
  }
  await b.close();
  console.log('feitas:', feitas.length, '\nfalhas:', falhas.length ? falhas : 'nenhuma', '\nerros de console:', erros.length ? [...new Set(erros)].slice(0, 5) : 'nenhum');
})();

// Clique duplo em "Fechar a agenda" (D144, homologação do PR 108, 19/12/2026, #270).
// Põe a gestão de verdade (gestao-web.js, inicio-da-gestao.js, a caixa de reconexão e o aviso de erro do
// App.razor) sobre a prévia (dados fictícios) e, em Profissionais e salas, dá CLIQUE DUPLO no "Fechar a agenda"
// da sala e do profissional. Confere, como quem atende:
//   - grava uma agenda fechada só, fecha o diálogo, mostra "Agenda fechada no período." e abre a aba Agenda fechada;
//   - a tela continua respondendo depois (as abas trocam) e o aviso de erro do circuito não aparece;
//   - o aviso de erro (blazor-error-ui) está na página, escondido, com o Recarregar.
// Uso: node tools/responsivo/fechar-agenda-duplo-clique.mjs http://127.0.0.1:5199 [pasta da foto da falha]
//      (MOTOR=webkit|chromium, padrão chromium)
import { mkdirSync, readFileSync } from 'node:fs';
import { fileURLToPath } from 'node:url';
import path from 'node:path';
import * as pw from 'playwright';

const aqui = path.dirname(fileURLToPath(import.meta.url));
const gestao = path.join(aqui, '..', '..', 'src', 'Clinica.Gestao.Web');
const scripts = path.join(gestao, 'wwwroot');
const app = readFileSync(path.join(gestao, 'Componentes', 'App.razor'), 'utf8');
const caixa = app.match(/<div id="components-reconnect-modal"[\s\S]*?<\/div>\s*<\/div>/)[0];
const erro = (app.match(/<div id="blazor-error-ui"[\s\S]*?<\/div>\s*<\/div>/) || [''])[0];
const base = (process.argv[2] || 'http://127.0.0.1:5199').replace(/\/$/, '');
const fotos = process.argv[3] || '.';
const motor = pw[process.env.MOTOR || 'chromium'];

const falhas = [];
const conferir = (ok, nome) => { console.log((ok ? 'ok   ' : 'FALHA') + ' ' + nome); if (!ok) falhas.push(nome); };

const navegador = await motor.launch(process.env.MOTOR && process.env.MOTOR !== 'chromium' ? {}
  : { args: ['--disable-features=LocalNetworkAccessChecks,LocalNetworkAccessChecksWebSockets,BlockInsecurePrivateNetworkRequests'] });
const pagina = await navegador.newPage({ viewport: { width: 1366, height: 900 }, locale: 'pt-BR' });
pagina.setDefaultTimeout(20000);
const errosDoNavegador = [];
pagina.on('pageerror', e => errosDoNavegador.push(e.message));
const consoleComErro = [];
pagina.on('console', m => { if (m.type() === 'error') consoleComErro.push(m.text().slice(0, 300)); });
// O passo em que o roteiro está: numa falha, diz onde parou (a foto do artefato nem sempre se baixa).
let passo = 'abrir a tela';
// A /aula vem pré-renderizada: as abas e os botões já estão no HTML antes de o circuito existir, e um
// clique dado nessa hora não faz nada (foi a falha do CI de 19/12/2026). O que diz que a tela responde
// é o primeiro desenho que o circuito manda pelo WebSocket.
let lotes = 0;
pagina.on('websocket', ws => ws.on('framereceived', f => { if (String(f.payload).includes('JS.RenderBatch')) lotes++; }));

// A página da prévia com a gestão por cima, na ordem do App.razor.
let montou = false;
await pagina.route(u => u.pathname.startsWith("/aula/"), async rota => {
  const resposta = await rota.fetch();
  const original = await resposta.text();
  const html = original.replace('<script src="_framework/blazor.web.js"></script>', caixa + erro
    + '<script src="gestao-web.js"></script><script src="_framework/blazor.web.js" autostart="false"></script><script src="inicio-da-gestao.js"></script>');
  montou = html !== original;
  await rota.fulfill({ response: resposta, body: html });
});
for (const arquivo of ['gestao-web.js', 'inicio-da-gestao.js'])
  await pagina.route(`${base}/${arquivo}`, rota => rota.fulfill({ path: path.join(scripts, arquivo), contentType: 'text/javascript' }));

const aba = nome => pagina.getByRole('tab', { name: new RegExp('^' + nome) });
// Clica na aba até ela ficar marcada: um clique que chega antes de o circuito responder se perde calado.
const abrirAba = async nome => {
  passo = `abrir a aba ${nome}`;
  for (let tentativa = 0; tentativa < 10; tentativa++) {
    await aba(nome).click();
    if (await pagina.waitForFunction(n => [...document.querySelectorAll('[role="tab"]')]
      .some(t => t.textContent.trim().startsWith(n) && t.getAttribute('aria-selected') === 'true'), nome, { timeout: 2000 })
      .then(() => true, () => false)) return;
  }
  throw new Error(`a aba ${nome} não abriu depois de 10 cliques`);
};
const contagemDaAgendaFechada = async () => Number((await aba('Agenda fechada').locator('.eq-contagem').innerText()).trim());
const erroNaTela = () => pagina.locator('#blazor-error-ui').isVisible().catch(() => false);
// Um dia livre, longe de tudo o que a prévia tem: a agenda recusa faixas sobrepostas.
const dia = desloca => {
  const d = new Date(); d.setDate(d.getDate() + desloca);
  return d.toISOString().slice(0, 10);
};

const fecharComCliqueDuplo = async (nomeDaAba, rotuloDoBotao, data, motivo) => {
  await abrirAba(nomeDaAba);
  passo = `clicar em "${rotuloDoBotao}"`;
  // O primeiro botão LIGADO: o de uma sala ou profissional inativo nasce desligado.
  await pagina.locator(`button[aria-label="${rotuloDoBotao}"]:not([disabled])`).first().click();
  passo = `${nomeDaAba}: preencher o diálogo`;
  const form = pagina.locator('.modal').filter({ hasText: 'Fechar a agenda' });
  await form.waitFor();
  const antes = await contagemDaAgendaFechada();
  await form.locator('input[maxlength="200"]').fill(motivo);
  const datas = form.locator('input[type="date"]');
  await datas.nth(0).fill(data);
  await datas.nth(1).fill(data);
  await pagina.waitForTimeout(400);
  await form.getByRole('button', { name: 'Fechar a agenda' }).dblclick();

  conferir(await form.waitFor({ state: 'detached', timeout: 15000 }).then(() => true, () => false), `${nomeDaAba}: o diálogo fecha depois do clique duplo`);
  conferir(await pagina.getByText('Agenda fechada no período.').first().waitFor({ timeout: 10000 }).then(() => true, () => false), `${nomeDaAba}: mostra "Agenda fechada no período."`);
  conferir(await aba('Agenda fechada').getAttribute('aria-selected') === 'true', `${nomeDaAba}: abre a aba Agenda fechada`);
  await pagina.waitForTimeout(800);
  const depois = await contagemDaAgendaFechada();
  conferir(depois === antes + 1, `${nomeDaAba}: grava uma agenda fechada só (${antes} → ${depois})`);
  conferir(!(await erroNaTela()), `${nomeDaAba}: o aviso de erro do circuito não aparece`);
  // A tela continua respondendo: a aba troca.
  await aba(nomeDaAba).click();
  conferir(await pagina.waitForFunction(n => [...document.querySelectorAll('[role="tab"]')]
    .some(t => t.textContent.trim().startsWith(n) && t.getAttribute('aria-selected') === 'true'), nomeDaAba, { timeout: 8000 })
    .then(() => true, () => false), `${nomeDaAba}: a tela continua respondendo depois (a aba troca)`);
};

try {
  // Entra como a direção da prévia (Otávio, perfil Gerente). A sessão da prévia é do PROCESSO: o robô da
  // evolução, que roda antes, deixa o médico entrado, e o médico não fecha agenda — os botões nasciam
  // desligados (foi o que o diagnóstico do CI de 71c1413 mostrou).
  await pagina.goto(`${base}/aula/gestao/equipe?usuario=otavio.previa`, { waitUntil: 'load' });
  conferir(montou && await pagina.evaluate(() => typeof window.gestaoWeb?.reconexao === 'function'), 'a gestão (caixa, gestao-web.js e inicio-da-gestao.js) está na página');
  conferir(erro !== '' && await pagina.locator('#blazor-error-ui #erro-da-tela-recarregar').count() === 1 && !(await erroNaTela()),
    'o aviso de erro do circuito está na página, escondido, com o Recarregar');
  await aba('Salas').waitFor({ timeout: 45000 });
  for (let i = 0; i < 450 && !lotes; i++) await pagina.waitForTimeout(100);
  if (!lotes) throw new Error('o circuito do Blazor não desenhou a tela em 45 s');
  await pagina.waitForTimeout(1500);

  const marca = Math.floor(Math.random() * 1e6);
  await fecharComCliqueDuplo('Salas', 'Fechar a agenda desta sala', dia(230), `TESTE D144 sala ${marca}`);
  await fecharComCliqueDuplo('Profissionais', 'Fechar a agenda deste profissional', dia(231), `TESTE D144 profissional ${marca}`);
  conferir(errosDoNavegador.length === 0, `nenhum erro de script na página (${errosDoNavegador.slice(0, 2).join(' | ') || 'nenhum'})`);
} catch (e) {
  conferir(false, `o roteiro andou até o fim (parou em: ${passo}): ` + e.message.split('\n')[0]);
  const estado = await pagina.evaluate(() => {
    const erroUi = document.getElementById('blazor-error-ui');
    const abaSalas = [...document.querySelectorAll('[role="tab"]')].find(t => t.textContent.trim().startsWith('Salas'));
    const r = abaSalas?.getBoundingClientRect();
    const porCima = r ? document.elementFromPoint(r.x + r.width / 2, r.y + r.height / 2) : null;
    const botoes = [...document.querySelectorAll('button[aria-label^="Fechar a agenda"]')];
    const quem = el => { if (!el) return 'nada'; const b = el.getBoundingClientRect();
      const p = document.elementFromPoint(b.x + b.width / 2, b.y + b.height / 2);
      return p ? `${p.tagName}#${p.id}.${String(p.className).slice(0, 60)} em ${Math.round(b.x)},${Math.round(b.y)}` : `fora da janela em ${Math.round(b.x)},${Math.round(b.y)}`; };
    return {
      avisoDeErro: erroUi ? getComputedStyle(erroUi).display : 'ausente',
      caixaDeReconexao: document.getElementById('components-reconnect-modal')?.className ?? 'ausente',
      porCimaDaAba: porCima ? `${porCima.tagName}#${porCima.id}.${String(porCima.className).slice(0, 60)}` : 'nada',
      abas: [...document.querySelectorAll('[role="tab"]')].map(t => `${t.textContent.trim().slice(0, 25)}=${t.getAttribute('aria-selected')}`).join(' | '),
      porCimaDoBotao: quem(botoes.find(b => !b.disabled && b.getAttribute('aria-label') !== 'Fechar a agenda')),
      botoes: botoes.map(b => `${b.getAttribute('aria-label')}${b.disabled ? ' (desligado)' : ''}`).slice(0, 6).join(' | ') || 'nenhum',
    };
  }).catch(x => ({ falhou: x.message }));
  console.log('      estado da tela: ' + JSON.stringify(estado));
  console.log('      erros do console: ' + (consoleComErro.slice(0, 5).join(' | ') || 'nenhum'));
  mkdirSync(fotos, { recursive: true });
  await pagina.screenshot({ path: path.join(fotos, 'fechar-agenda-duplo-clique-falha.png') }).catch(() => {});
} finally {
  await navegador.close();
}

if (falhas.length) { console.log(`\n${falhas.length} falha(s).`); process.exit(1); }
console.log('\nClique duplo em Fechar a agenda: tudo certo.');

// O ROBÔ EXPLORADOR (dez/2026, proposta do Arquiteto — passo 10, a menor versão útil). Inspirado no do CDML.
//
// Passeia AO ACASO pela PRÉVIA (tools/PreviaBlazor, só dados fictícios — nunca a homologação nem a produção): escolhe
// uma tela solta (/tela/X) ou da gestão dentro da moldura (/aula/gestao/chave), uma largura (1366, 1024 ou 390), clica
// botões, preenche campos com valores ESTRANHOS (vazio, negativo, texto enorme, data impossível, aspas, emoji) e
// confirma. É o caminho que nenhum teste escrito à mão percorre.
//
// É DEFEITO (e reprova):
//   1. o cartão do ErrorBoundary ("Algo deu errado nesta tela") ou qualquer FalhaDeLeitura (.vazio-estado.falha);
//   2. exceção de JavaScript na página (pageerror) ou erro de circuito do Blazor no console;
//   3. resposta 5xx da prévia.
// Recusa de regra (um Aviso dizendo por que não pode) NÃO é defeito: é a tela fazendo o seu trabalho.
//
// REPRODUZÍVEL: a sequência sai de SEMENTE (padrão: a data, AAAAMMDD). Rodar de novo com a mesma semente, sobre o
// mesmo commit, refaz os mesmos passos. O relatório (DIR/relatorio.json) traz a semente e os passos de cada defeito.
//
// Uso: node tools/robo-explorador/explorador.mjs BASE [DIR]
//      env SEMENTE, PASSOS (padrão 300), CATALOGO (o catalogo-gestao.json), MOTOR=chromium|webkit (padrão chromium).
import { chromium, webkit } from 'playwright';
import { mkdir, readFile, writeFile } from 'node:fs/promises';
import path from 'node:path';

const BASE = (process.argv[2] ?? 'http://127.0.0.1:5199').replace(/\/$/, '');
const DIR = process.argv[3] ?? 'artifacts/robo-explorador';
const hoje = new Date().toISOString().slice(0, 10).replaceAll('-', '');
const SEMENTE = /^\d{1,12}$/.test(process.env.SEMENTE ?? '') ? Number(process.env.SEMENTE) : Number(hoje);
const PASSOS = Math.max(1, Number(process.env.PASSOS ?? 300));
const MOTOR = process.env.MOTOR ?? 'chromium';
const LARGURAS = [1366, 1024, 390];
const pausa = ms => new Promise(r => setTimeout(r, ms));
await mkdir(DIR, { recursive: true });

// mulberry32: pequeno, determinístico e suficiente para escolher passos.
let estado = SEMENTE >>> 0;
const acaso = () => { estado = (estado + 0x6D2B79F5) >>> 0; let t = estado; t = Math.imul(t ^ (t >>> 15), t | 1); t ^= t + Math.imul(t ^ (t >>> 7), t | 61); return ((t ^ (t >>> 14)) >>> 0) / 4294967296; };
const um = lista => lista[Math.floor(acaso() * lista.length)];

// Valores que quem digita produz de verdade (e alguns que só um robô produz).
const ESTRANHOS = ['', ' ', '0', '-1', '999999999', '1,5', '1.000,00', 'abc', '31/02/2026', '00/00/0000', '29/02/2027',
  "O'Brien \"aspas\"", '<b>negrito</b>', '😀 emoji', 'ç ã é ü', 'a'.repeat(600), '12345678901', '(21) 99999-9999', '%', '\\'];
// Nunca clica no que sai da prévia ou fecha o que se explora.
const PROIBIDO = /^(sair|imprimir|baixar|exportar|csv|pdf)\b/i;

const navegador = await (MOTOR === 'webkit' ? webkit : chromium).launch();
const indice = await navegador.newPage();
await indice.goto(BASE + '/', { waitUntil: 'networkidle' });
const alvos = (await indice.$$eval('a[href^="tela/"]', as => as.map(a => a.getAttribute('href')))).map(h => ({ nome: h.slice(5), url: '/' + h }));
await indice.close();
if (process.env.CATALOGO) {
  for (const app of JSON.parse(await readFile(process.env.CATALOGO, 'utf8')))
    for (const b of app.barra) for (const k of [...(b.itens ?? []), ...(b.direto ? [b.direto] : [])])
      alvos.push({ nome: `${app.app}/${k}`, url: `/aula/${app.app}/${k}` });
}
if (!alvos.length) { console.error('A prévia não listou nenhuma tela.'); process.exit(2); }

const defeitos = [];
const vistos = new Set();
let passos = [];   // o caminho desde a última abertura de tela: é o que se repete para reproduzir
let sinais = [];   // o que a página reclamou desde o último passo

const contexto = {};
const abrirPagina = async w => {
  contexto[w] ??= await navegador.newContext({ viewport: { width: w, height: w === 390 ? 800 : 768 }, locale: 'pt-BR', timezoneId: 'America/Sao_Paulo' });
  const p = await contexto[w].newPage();
  p.on('pageerror', e => sinais.push('exceção JS: ' + String(e.message).split('\n')[0]));
  p.on('console', m => { if (m.type() === 'error' && /circuit|unhandled|blazor/i.test(m.text())) sinais.push('console: ' + m.text().split('\n')[0].slice(0, 200)); });
  p.on('response', r => { if (r.status() >= 500 && r.url().startsWith(BASE)) sinais.push(`HTTP ${r.status()} ${r.url().slice(BASE.length)}`); });
  return p;
};

// O que a TELA mostra de errado agora (não confundir com Aviso de regra).
const olhar = () => {
  const visivel = e => e && e.getBoundingClientRect().height > 0 && getComputedStyle(e).visibility !== 'hidden';
  const achados = [];
  for (const f of document.querySelectorAll('.vazio-estado.falha')) if (visivel(f)) achados.push('falha na tela: ' + f.innerText.replace(/\s+/g, ' ').trim().slice(0, 200));
  const rc = document.getElementById('components-reconnect-modal');
  if (visivel(rc)) achados.push('circuito do Blazor caiu (reconexão)');
  return achados;
};

const registrar = async (p, tela, largura, achados) => {
  const chave = tela + '|' + achados.join('|').replace(/\d+/g, '#');
  if (vistos.has(chave)) return;
  vistos.add(chave);
  const n = defeitos.length + 1;
  defeitos.push({ n, tela, largura, achados, passos: [...passos] });
  console.log(`  ✗ #${n} ${tela} @${largura}: ${achados.join(' · ')}`);
  await p.screenshot({ path: path.join(DIR, `defeito-${n}.png`), fullPage: false }).catch(() => {});
};

let pagina = null, tela = null, largura = null, feitos = 0;
for (let i = 0; i < PASSOS; i++) {
  try {
    // Uma tela nova a cada ~12 passos (ou quando não há tela aberta).
    if (!pagina || acaso() < 1 / 12) {
      await pagina?.close().catch(() => {});
      largura = um(LARGURAS); tela = um(alvos); passos = [`abrir ${tela.url} em ${largura}px`]; sinais = [];
      pagina = await abrirPagina(largura);
      await pagina.goto(BASE + tela.url, { waitUntil: 'networkidle', timeout: 30000 }); await pausa(900);
    } else {
      const sorteio = acaso();
      if (sorteio < 0.45) {
        const botoes = await pagina.$$eval('button:not([disabled]), [role="tab"], a.botao', bs => bs
          .filter(b => b.offsetParent && b.getBoundingClientRect().width > 0)
          .map(b => (b.innerText || b.getAttribute('aria-label') || '').trim().split('\n')[0]).filter(t => t.length > 1));
        const r = um(botoes.filter(t => !PROIBIDO.test(t)));
        if (r) { passos.push(`clicar "${r}"`); await pagina.getByText(r, { exact: true }).first().click({ timeout: 2500 }); }
      } else if (sorteio < 0.8) {
        const campos = await pagina.$$eval('input:not([disabled]):not([type=hidden]):not([type=file]):not([type=checkbox]):not([type=radio]), textarea:not([disabled])',
          cs => cs.map((c, k) => c.offsetParent ? k : -1).filter(k => k >= 0));
        if (campos.length) {
          const k = um(campos), v = um(ESTRANHOS);
          passos.push(`campo #${k} ← ${JSON.stringify(v.length > 30 ? v.slice(0, 12) + `…(${v.length})` : v)}`);
          const c = pagina.locator('input:not([disabled]):not([type=hidden]):not([type=file]):not([type=checkbox]):not([type=radio]), textarea:not([disabled])').nth(k);
          await c.fill(v, { timeout: 2000 }).catch(async () => { await c.click({ timeout: 1500 }); await pagina.keyboard.type(v.slice(0, 40)); });
          await c.press('Tab').catch(() => {});
        }
      } else if (sorteio < 0.9) {
        const selects = await pagina.locator('select:not([disabled])').count();
        if (selects) {
          const s = pagina.locator('select:not([disabled])').nth(Math.floor(acaso() * selects));
          const opcoes = await s.locator('option').evaluateAll(os => os.map(o => o.value));
          const v = um(opcoes);
          if (v !== undefined) { passos.push(`escolher "${v}"`); await s.selectOption(v, { timeout: 2000 }); }
        }
      } else if (sorteio < 0.95) {
        passos.push('Escape'); await pagina.keyboard.press('Escape');
      } else {
        passos.push('Enter'); await pagina.keyboard.press('Enter');
      }
      await pausa(500);
    }
    feitos++;
  } catch (e) {
    // A prévia saiu do ar: não é defeito de tela, e seguir só repetiria o mesmo erro em cada tela.
    if (/ERR_CONNECTION_REFUSED|ECONNREFUSED/.test(e.message)) {
      console.error(`A prévia saiu do ar no passo ${i + 1} (${passos.join(' → ')}). Veja o log da prévia.`);
      defeitos.push({ n: defeitos.length + 1, tela: tela?.nome, largura, achados: ['a prévia saiu do ar'], passos: [...passos] });
      break;
    }
    // Elemento que sumiu entre o sorteio e o clique: é o acaso, não defeito.
    if (!/Timeout|detached|not visible|outside of the viewport|intercepts pointer|not an <input>|Target (page|closed)/i.test(e.message))
      sinais.push('robô: ' + e.message.split('\n')[0].slice(0, 160));
  }
  if (pagina) {
    const achados = [...await pagina.evaluate(olhar).catch(() => []), ...sinais];
    sinais = [];
    if (achados.length) {
      await registrar(pagina, tela.nome, largura, achados);
      await pagina.close().catch(() => {}); pagina = null;   // tela quebrada: recomeça noutra
    }
  }
}
await navegador.close();

const relatorio = { semente: SEMENTE, passos: feitos, motor: MOTOR, telas: alvos.length, defeitos };
await writeFile(path.join(DIR, 'relatorio.json'), JSON.stringify(relatorio, null, 1));
const md = [`### Robô explorador — semente \`${SEMENTE}\`, ${feitos} passos em ${alvos.length} telas (${MOTOR})`, ''];
if (!defeitos.length) md.push('Nenhum defeito encontrado.');
for (const d of defeitos) {
  md.push(`**#${d.n} · ${d.tela} @ ${d.largura}px** — ${d.achados.join(' · ')}`, '', '```', ...d.passos.slice(-15), '```', '');
}
md.push('', `Reproduzir: \`SEMENTE=${SEMENTE} PASSOS=${PASSOS} node tools/robo-explorador/explorador.mjs\` sobre a prévia do mesmo commit.`);
await writeFile(path.join(DIR, 'relatorio.md'), md.join('\n'));
console.log(`semente ${SEMENTE}: ${feitos} passos, ${alvos.length} telas — ${defeitos.length} defeito(s)`);
process.exitCode = defeitos.length ? 1 : 0;

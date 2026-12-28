// O editor da evolução na queda que volta sozinha (D171, homologação do PR 108, 19/12/2026, lacuna do D71).
// Abre o gestao-web.js e o editor-texto-clinico.js de verdade numa página mínima (sem servidor, sem dado
// nenhum). No lugar do Blazor fica um DotNetObject falso que anota cada Mudou do editor: com a conexão caída
// ele não responde (a mensagem some no caminho), com ela de volta ele confirma. Confere, como quem digita:
//   1. o clique dentro do editor durante a queda (inclusive num trecho em negrito) não vira o aviso
//      "o clique não chegou": o editor é campo, como a caixa de texto;
//   2. na volta, o que se digitou na queda vai ao servidor JÁ, dentro da própria volta — sem esperar o relógio
//      de reenvio do editor —, com o texto inteiro, e uma vez só (o relógio não manda de novo depois);
//   3. se o relógio do editor já entregou tudo antes de a volta ser anunciada, a volta não manda nada outra vez.
// Uso: node tools/responsivo/editor-na-reconexao.mjs   (MOTOR=webkit|chromium, padrão chromium)
// GESTAO_WWWROOT e EDITOR_JS trocam a pasta de cada script (a prova negativa roda contra os da main).
import { readFileSync } from 'node:fs';
import { fileURLToPath } from 'node:url';
import path from 'node:path';
import * as pw from 'playwright';

const aqui = path.dirname(fileURLToPath(import.meta.url));
const raiz = path.join(aqui, '..', '..', 'src');
const gestao = readFileSync(path.join(process.env.GESTAO_WWWROOT || path.join(raiz, 'Clinica.Gestao.Web', 'wwwroot'), 'gestao-web.js'), 'utf8');
const editor = readFileSync(path.join(process.env.EDITOR_JS || path.join(raiz, 'Clinica.Ui.Blazor', 'Ativos', 'js'), 'editor-texto-clinico.js'), 'utf8');
const motor = pw[process.env.MOTOR || 'chromium'];
const origem = 'https://gestao.teste';

// O DotNetObject falso: cada Mudou fica em window.mudou com o texto e a fase em que saiu. Caído, não responde.
const html = `<!doctype html><html><head><base href="/gestao/"></head><body>
<div class="editor-caixa"><div class="editor-barra"></div><div id="editor" class="editor-texto"></div></div>
<script>
  window.caixas = 0; window.mudou = []; window.conectado = true; window.fase = 'antes';
  window.Blazor = { defaultReconnectionHandler: { onConnectionDown() { window.caixas++; }, onConnectionUp() {} } };
  class DotNetObject {
    invokeMethodAsync(metodo, ...argumentos) {
      if (metodo !== 'Mudou') return Promise.resolve();
      const [trechos, sequencia] = argumentos;
      window.mudou.push({ texto: trechos.map(t => t.texto).join(''), sequencia, fase: window.fase });
      return window.conectado ? Promise.resolve() : new Promise(() => {});
    }
  }
  window.DotNet = { DotNetObject };
</script>
<script>${gestao}</script>
<script type="module">
  import * as e from '/gestao/editor-texto-clinico.js';
  window.editor = e;
  window.pronto = true;
</script></body></html>`;

const falhas = [];
const conferir = (ok, nome) => { console.log((ok ? 'ok   ' : 'FALHA') + ' ' + nome); if (!ok) falhas.push(nome); };

const navegador = await motor.launch();
const pagina = await navegador.newPage();
pagina.setDefaultTimeout(10000);
await pagina.route(origem + '/**', r => {
  const url = new URL(r.request().url());
  if (url.pathname === '/gestao/editor-texto-clinico.js') return r.fulfill({ contentType: 'text/javascript', body: editor });
  if (url.pathname === '/gestao/sessao') return r.fulfill({ status: 204, body: '' });
  return r.fulfill({ contentType: 'text/html', body: html });
});

const campo = pagina.locator('#editor');
// A folha aberta: a reconexão do Blazor entregue ao gestao-web.js (o que o inicio-da-gestao.js faz) e o editor
// ligado com um texto que tem um trecho em negrito.
const abrir = async () => {
  await pagina.goto(origem + '/gestao/');
  await pagina.waitForFunction(() => window.pronto === true);
  await pagina.evaluate(() => {
    window.reconexao = window.gestaoWeb.reconexao();
    sessionStorage.clear();
    window.editor.ligar(document.getElementById('editor'), new window.DotNet.DotNetObject(),
      [{ texto: 'Paciente refere ', negrito: false, italico: false }, { texto: 'melhora', negrito: true, italico: false }],
      false, 'robo-d171', Date.now());
  });
};
const digitarNoFim = async texto => { await pagina.keyboard.press('ControlOrMeta+End'); await pagina.keyboard.type(texto, { delay: 10 }); };
const cair = () => pagina.evaluate(() => { window.conectado = false; window.fase = 'queda'; window.reconexao.onConnectionDown({}, new Error('queda simulada')); });
// A volta: o que o editor manda DENTRO do onConnectionUp é o reenvio da volta (fase 'volta').
const voltar = () => pagina.evaluate(() => {
  window.conectado = true;
  window.fase = 'volta';
  window.reconexao.onConnectionUp();
  window.fase = 'depois';
  return window.mudou.filter(m => m.fase === 'volta');
});
const avisos = () => pagina.locator('.aviso-da-queda').allInnerTexts();

try {
  // 1 e 2. Digita na queda, clicando antes no trecho em negrito; a volta reenvia já, uma vez, o texto inteiro.
  await abrir();
  await campo.click();
  await digitarNoFim(' da dor.');
  await pagina.waitForTimeout(300);
  await cair();
  await campo.locator('b').click();
  const naQueda = ' Digitado durante a queda.';
  await digitarNoFim(naQueda);
  await pagina.waitForTimeout(200);
  const naVolta = await voltar();
  const inteiro = 'Paciente refere melhora da dor.' + naQueda;
  conferir(naVolta.length === 1, `na volta, o editor manda o que se digitou na queda na hora, uma vez (saíram ${naVolta.length})`);
  conferir(naVolta.length > 0 && naVolta.at(-1).texto === inteiro, `o reenvio da volta leva o texto inteiro ("${naVolta.at(-1)?.texto ?? ''}")`);
  await pagina.waitForTimeout(5600); // o relógio de reenvio do editor (3 s) e o aviso dos 5 s da volta
  const depois = await pagina.evaluate(() => window.mudou.filter(m => m.fase === 'depois').length);
  conferir(depois === 0, `depois da volta o relógio do editor não manda o mesmo texto de novo (mandou ${depois})`);
  const vistos = await avisos();
  conferir(!vistos.some(t => t.includes('clique não chegou')), `o clique dentro do editor na queda não vira "o clique não chegou" (${JSON.stringify(vistos)})`);

  // 3. O relógio do editor entregou tudo antes de a volta ser anunciada: a volta não manda nada de novo.
  await abrir();
  await campo.click();
  await cair();
  await digitarNoFim(' Outra frase na queda.');
  await pagina.evaluate(() => { window.conectado = true; });
  await pagina.waitForTimeout(4500); // o relógio reenvia (3 s) e o falso confirma
  const entregue = await pagina.evaluate(() => window.mudou.filter(m => m.fase === 'queda').at(-1)?.texto ?? '');
  conferir(entregue.endsWith('Outra frase na queda.'), `o relógio do editor entregou o texto antes da volta ("${entregue}")`);
  const repetidos = await voltar();
  conferir(repetidos.length === 0, `com tudo confirmado, a volta não reenvia o mesmo texto (saíram ${repetidos.length})`);
} catch (e) {
  conferir(false, 'o roteiro andou até o fim: ' + e.message.split('\n')[0]);
} finally {
  await navegador.close();
}

if (falhas.length) { console.log(`\n${falhas.length} falha(s).`); process.exit(1); }
console.log('\nEditor da evolução na reconexão: tudo certo.');

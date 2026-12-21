// Teclado e limites dos formulários da gestão web (homologação 11/12/2026, Rodada 2).
// Abre o gestao-web.js de verdade numa página mínima (sem servidor, sem dado nenhum) e confere,
// como uma pessoa no teclado:
//   G4-D1  Enter num campo = botão principal; botão desligado leva ao próximo campo; textarea e
//          campo que trata o próprio Enter ficam de fora.
//   G15-D1 fechado o formulário, o foco volta ao botão que o abriu.
//   D146   o botão que abriu sumiu com o que o formulário gravou: o foco fica no "⋯" da mesma linha.
//   G2-A5  Voltar do navegador com formulário digitado pergunta; desistir fica na mesma tela.
//   G17-D1 tela marcada com data-nao-salvo conta como trabalho pendente (F5 pergunta).
//   G1-D2/G14-D2/G1-D5  campo no teto mostra "10 de 10"; texto colado cortado diz quanto ficou de fora.
// Uso: node tools/responsivo/formularios-da-gestao.mjs   (MOTOR=webkit|chromium, padrão chromium)
import { readFileSync } from 'node:fs';
import { fileURLToPath } from 'node:url';
import path from 'node:path';
import * as pw from 'playwright';

const aqui = path.dirname(fileURLToPath(import.meta.url));
const script = readFileSync(path.join(aqui, '..', '..', 'src', 'Clinica.Gestao.Web', 'wwwroot', 'gestao-web.js'), 'utf8');
const motor = pw[process.env.MOTOR || 'chromium'];
const html = `<!doctype html><html><body>
<button id="abrir">Novo usuário</button>
<table><tbody>
<tr id="linha-1"><td>13:00</td><td><button id="fechar-sessao">Fechar sessão</button><button id="mais-1">⋯</button></td></tr>
<tr id="linha-2"><td>15:30</td><td><button id="passo-2">Chegou</button><button id="mais-2">⋯</button></td></tr>
</tbody></table>
<script>${script}</script>
<script>
  window.cliques = 0; window.voltouPara = [];
  window.abrirModal = (principalDesligado) => {
    const fundo = document.createElement('div');
    fundo.className = 'modal-fundo';
    fundo.innerHTML = '<div class="modal" tabindex="-1"><div class="modal-corpo">'
      + '<input id="nome" maxlength="10"><input id="login"><textarea id="obs"></textarea>'
      + '<input id="busca" data-enter-proprio></div>'
      + '<footer class="modal-rodape"><button class="botao primario" id="salvar"' + (principalDesligado ? ' disabled' : '') + '>Salvar</button></footer></div>';
    document.body.append(fundo);
    fundo.querySelector('#salvar').addEventListener('click', () => window.cliques++);
    fundo.querySelector('.modal').focus();
  };
  window.fecharModal = () => document.querySelector('.modal-fundo').remove();
</script></body></html>`;

const falhas = [];
const conferir = (ok, nome) => { console.log((ok ? 'ok   ' : 'FALHA') + ' ' + nome); if (!ok) falhas.push(nome); };

const navegador = await motor.launch();
const pagina = await navegador.newPage();
await pagina.route('https://gestao.teste/**', r => r.fulfill({ contentType: 'text/html', body: html }));
await pagina.goto('https://gestao.teste/gestao/');

// G4-D1: Enter = Salvar
await pagina.evaluate(() => window.abrirModal(false));
await pagina.click('#nome'); await pagina.keyboard.type('Ana');
await pagina.keyboard.press('Enter');
conferir(await pagina.evaluate(() => window.cliques) === 1, 'G4-D1 Enter no campo aperta o botão principal');
await pagina.click('#obs'); await pagina.keyboard.press('Enter');
conferir(await pagina.evaluate(() => window.cliques) === 1, 'G4-D1 Enter na área de texto não salva');
await pagina.click('#busca'); await pagina.keyboard.press('Enter');
conferir(await pagina.evaluate(() => window.cliques) === 1, 'G4-D1 Enter de campo com Enter próprio fica com o campo');
await pagina.evaluate(() => window.fecharModal());

await pagina.evaluate(() => window.abrirModal(true));
await pagina.click('#nome'); await pagina.keyboard.press('Enter');
conferir(await pagina.evaluate(() => document.activeElement.id) === 'login', 'G4-D1 botão desligado: Enter vai ao próximo campo');
await pagina.evaluate(() => window.fecharModal());

// G15-D1: foco volta a quem abriu
await pagina.focus('#abrir');
await pagina.evaluate(() => window.abrirModal(false));
await pagina.evaluate(() => window.fecharModal());
await pagina.waitForTimeout(50);
conferir(await pagina.evaluate(() => document.activeElement.id) === 'abrir', 'G15-D1 fechar devolve o foco ao botão que abriu');

// D146: o botão que abriu some da linha (a sessão fechou). Na mesma vez que o formulário fecha, e no desenho seguinte.
for (const [quando, fechar] of [
  ['junto com o formulário', () => { window.fecharModal(); document.querySelector('#fechar-sessao').remove(); }],
  ['no desenho seguinte', () => { window.fecharModal(); setTimeout(() => document.querySelector('#fechar-sessao').remove(), 30); }]]) {
  await pagina.evaluate(() => {
    if (!document.querySelector('#fechar-sessao')) {
      const b = document.createElement('button'); b.id = 'fechar-sessao'; b.textContent = 'Fechar sessão';
      document.querySelector('#mais-1').before(b);
    }
  });
  await pagina.focus('#fechar-sessao');
  await pagina.evaluate(() => window.abrirModal(false));
  await pagina.evaluate(fechar);
  await pagina.waitForTimeout(150);
  conferir(await pagina.evaluate(() => document.activeElement.id) === 'mais-1', `D146 o botão sumiu ${quando}: o foco fica no ⋯ da mesma linha`);
  await pagina.keyboard.press('Tab');
  conferir(await pagina.evaluate(() => document.activeElement.id) === 'passo-2', `D146 o Tab seguinte vai à próxima sessão (${quando})`);
}

// Limite de texto
await pagina.evaluate(() => window.abrirModal(false));
await pagina.click('#nome');
await pagina.keyboard.type('123456789');
let aviso = await pagina.evaluate(() => { const a = document.querySelector('.limite-de-texto'); return a && !a.hidden ? a.textContent : null; });
conferir(aviso === '9 de 10', 'G14-D2 perto do teto mostra o contador (' + aviso + ')');
await pagina.evaluate(() => {
  const c = document.querySelector('#nome');
  c.value = ''; c.focus();
  const dt = new DataTransfer(); dt.setData('text/plain', 'x'.repeat(15));
  c.dispatchEvent(new ClipboardEvent('paste', { clipboardData: dt, bubbles: true, cancelable: true }));
  c.value = 'x'.repeat(10);
  c.dispatchEvent(new InputEvent('input', { inputType: 'insertFromPaste', bubbles: true }));
});
aviso = await pagina.evaluate(() => document.querySelector('.limite-de-texto').textContent);
conferir(/5 ficaram de fora/.test(aviso), 'G14-D2 colar além do teto diz quanto foi cortado (' + aviso + ')');
await pagina.evaluate(() => window.fecharModal());

// G2-A5: Voltar com formulário digitado
await pagina.evaluate(() => {
  const ref = { invokeMethodAsync: (m, t) => { window.voltouPara.push(t); return Promise.resolve(); } };
  window.gestaoWeb.historico.ligar(ref, 'acessos');
  window.gestaoWeb.historico.marcar('metas');
  window.abrirModal(false);
});
await pagina.click('#login'); await pagina.keyboard.type('meta nova');
pagina.once('dialog', d => d.dismiss());
await pagina.evaluate(() => history.back());
await pagina.waitForTimeout(300);
conferir(new URL(pagina.url()).searchParams.get('tela') === 'metas' && (await pagina.evaluate(() => window.voltouPara.length)) === 0,
  'G2-A5 Voltar com formulário digitado: desistir fica na tela');
conferir(await pagina.evaluate(() => document.querySelector('#login')?.value) === 'meta nova', 'G2-A5 o que foi digitado continua no formulário');
pagina.once('dialog', d => d.accept());
await pagina.evaluate(() => history.back());
await pagina.waitForTimeout(300);
conferir(JSON.stringify(await pagina.evaluate(() => window.voltouPara)) === '["acessos"]', 'G2-A5 Voltar confirmado troca de tela');
await pagina.evaluate(() => window.fecharModal());
conferir(await pagina.evaluate(() => window.gestaoWeb.trabalhoPendente()) === false, 'sem formulário nem prévia: nada pendente');

// G17-D1: prévia pronta conta como trabalho pendente
await pagina.evaluate(() => { const s = document.createElement('section'); s.setAttribute('data-nao-salvo', 'previa'); s.id = 'previa'; document.body.append(s); });
conferir(await pagina.evaluate(() => window.gestaoWeb.trabalhoPendente()) === true, 'G17-D1 prévia pronta pede confirmação ao sair');
await pagina.evaluate(() => document.querySelector('#previa').remove());

await navegador.close();
if (falhas.length) { console.error(`\n${falhas.length} falha(s).`); process.exit(1); }
console.log('\nFormulários da gestão: tudo certo.');

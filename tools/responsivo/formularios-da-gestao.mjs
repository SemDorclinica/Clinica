// Teclado e limites dos formulários da gestão web (homologação 11/12/2026, Rodada 2).
// Abre o gestao-web.js de verdade numa página mínima (sem servidor, sem dado nenhum) e confere,
// como uma pessoa no teclado:
//   G4-D1  Enter num campo = botão principal; botão desligado leva ao próximo campo; textarea e
//          campo que trata o próprio Enter ficam de fora.
//   G15-D1 fechado o formulário, o foco volta ao botão que o abriu.
//   D146   o botão que abriu sumiu com o que o formulário gravou: o foco fica no "⋯" da mesma linha.
//   D267   o botão que abriu se desliga ANTES de a janela abrir (a Agenda lendo): o foco volta a ele assim que liga;
//          se a linha saiu da lista, vai ao "⋯" da linha seguinte; quem clicou no vazio não é levado a lugar nenhum.
//   D268   o menu "⋯" (menu-de-contexto.js) aberto pelo teclado nasce embaixo do botão, com o foco no primeiro item; as setas
//          andam; Esc, Tab e a escolha devolvem o foco ao botão. Pelo mouse ele continua nascendo no clique.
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
const menuDeContexto = readFileSync(path.join(aqui, '..', '..', 'src', 'Clinica.Ui.Blazor', 'Ativos', 'js', 'menu-de-contexto.js'), 'utf8');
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

// D267: a Agenda desliga os botões, lê, e só então abre a janela. Fechada, ela lê de novo e os religa.
const abrirComoAAgenda = async tecla => {
  await pagina.evaluate(() => {
    const b = document.querySelector('#passo-2');
    b.onclick = () => {
      b.disabled = true;
      setTimeout(() => window.abrirModal(false), 60);
    };
  });
  await pagina.focus('#passo-2');
  if (tecla) await pagina.keyboard.press(tecla); else await pagina.click('#passo-2');
  await pagina.waitForSelector('.modal');
  await pagina.waitForTimeout(60);
};
const comFoco = () => pagina.evaluate(() => document.activeElement.id || document.activeElement.tagName);
for (const tecla of ['Enter', null]) {
  const como = tecla ? 'pelo teclado' : 'pelo mouse';
  await abrirComoAAgenda(tecla);
  await pagina.evaluate(() => { window.fecharModal(); setTimeout(() => { document.querySelector('#passo-2').disabled = false; }, 80); });
  await pagina.waitForTimeout(30);
  conferir(await comFoco() === 'mais-2', `D267 aberto ${como}, com o botão ainda desligado o foco espera no ⋯ da linha`);
  await pagina.waitForTimeout(150);
  conferir(await comFoco() === 'passo-2', `D267 aberto ${como}, o foco volta ao botão quando ele liga`);
}
// De novo em seguida, dentro do instante vigiado: a origem continua sendo o botão, e não o "⋯".
await abrirComoAAgenda('Enter');
await pagina.evaluate(() => { document.querySelector('#passo-2').disabled = false; window.fecharModal(); });
await pagina.waitForTimeout(60);
conferir(await comFoco() === 'passo-2', 'D267 aberto duas vezes seguidas, o foco volta ao mesmo botão');
await pagina.keyboard.press('Tab');
await pagina.evaluate(() => { document.querySelector('#mais-1').disabled = true; document.querySelector('#mais-1').disabled = false; });
await pagina.waitForTimeout(60);
conferir(await comFoco() === 'mais-2', 'D267 o Tab anda e ninguém puxa o foco de volta');

// A linha saiu da lista (a sessão concluída sob o filtro "A concluir"): o foco vai à linha seguinte.
await pagina.evaluate(() => {
  const linha = document.createElement('tr'); linha.id = 'linha-0';
  linha.innerHTML = '<td>12:00</td><td><button id="passo-0">Concluir</button><button id="mais-0">⋯</button></td>';
  document.querySelector('#linha-1').before(linha);
});
await pagina.focus('#passo-0');
await pagina.evaluate(() => { document.querySelector('#passo-0').disabled = true; window.abrirModal(false); });
await pagina.evaluate(() => { window.fecharModal(); setTimeout(() => document.querySelector('#linha-0').remove(), 40); });
await pagina.waitForTimeout(150);
conferir(await comFoco() === 'mais-1', 'D267 a linha saiu da lista: o foco vai ao ⋯ da linha seguinte');

// Quem clica no vazio depois de fechar fica onde clicou.
await pagina.focus('#abrir');
await pagina.evaluate(() => window.abrirModal(false));
await pagina.evaluate(() => window.fecharModal());
await pagina.waitForTimeout(30);
await pagina.mouse.click(600, 500);
await pagina.evaluate(() => { document.querySelector('#mais-1').disabled = true; document.querySelector('#mais-1').disabled = false; });
await pagina.waitForTimeout(60);
conferir(await comFoco() === 'BODY', 'D267 clicou no vazio: o foco não é puxado de volta');

// D268: o menu do "⋯" como o componente MenuDeContexto o desenha.
await pagina.addScriptTag({ type: 'module', content: menuDeContexto.replace(/^export function/gm, 'function') + '\nwindow.posicionar = posicionar;' });
await pagina.evaluate(() => {
  window.escolhas = [];
  window.fecharMenu = () => document.querySelector('.menu-contexto')?.remove();
  document.querySelector('#mais-2').onclick = e => {
    const menu = document.createElement('div');
    menu.className = 'menu-contexto'; menu.tabIndex = -1; menu.setAttribute('role', 'menu');
    menu.style.cssText = 'position:fixed;width:200px';
    menu.innerHTML = '<button role="menuitem" id="i1">Um</button><button role="menuitem" id="i2" aria-disabled="true">Dois</button><button role="menuitem" id="i3">Três</button>';
    document.body.append(menu);
    window.posicionar(menu, e.clientX, e.clientY);
    // Como no Blazor: a tela fecha o menu DEPOIS da tecla e da escolha.
    menu.addEventListener('keydown', t => { if (t.key === 'Escape' || t.key === 'Tab') setTimeout(window.fecharMenu, 20); });
    menu.addEventListener('click', t => { window.escolhas.push(t.target.id); setTimeout(window.fecharMenu, 20); });
  };
});
const lugar = () => pagina.evaluate(() => {
  const m = document.querySelector('.menu-contexto').getBoundingClientRect(), b = document.querySelector('#mais-2').getBoundingClientRect();
  return { esquerda: Math.abs(m.left - Math.max(8, b.left)), abaixo: m.top - b.bottom, x: m.left, y: m.top };
});
for (const saida of ['Escape', 'Tab', 'Enter']) {
  await pagina.focus('#mais-2');
  await pagina.keyboard.press('Enter');
  const l = await lugar();
  conferir(await comFoco() === 'i1' && l.esquerda < 1 && l.abaixo >= 0 && l.abaixo <= 8, `D268 Enter abre junto do ⋯ com o foco no primeiro item (${saida})`);
  await pagina.keyboard.press('ArrowDown');
  conferir(await comFoco() === 'i3', `D268 a seta pula o item desligado (${saida})`);
  await pagina.keyboard.press(saida);
  await pagina.waitForTimeout(60);
  conferir(await comFoco() === 'mais-2' && await pagina.evaluate(() => !document.querySelector('.menu-contexto')), `D268 ${saida} fecha e devolve o foco ao ⋯`);
}
conferir(await pagina.evaluate(() => window.escolhas.join()) === 'i3', 'D268 Enter no item escolhe uma vez só');
const caixaDoMais = await pagina.locator('#mais-2').boundingBox();
await pagina.mouse.click(caixaDoMais.x + 5, caixaDoMais.y + 5);
const noClique = await lugar();
conferir(Math.abs(noClique.x - Math.max(8, caixaDoMais.x + 5)) < 2 && Math.abs(noClique.y - (caixaDoMais.y + 5)) < 2, 'D268 pelo mouse o menu continua nascendo no clique');
await pagina.evaluate(() => { window.fecharMenu(); document.querySelector('#mais-2').onclick = null; });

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

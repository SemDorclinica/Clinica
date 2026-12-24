// A data digitada inteira (D259, homologação de 23/12/2026): digitando 05/02/2027 por cima de 23/12/2026, a data virava
// outra. O campo-de-data.js segura o aviso até a data ficar pronta, e segurava mal: ao completar o dia ou o mês, o
// navegador pula para a parte seguinte, o aviso escapava, e a resposta do servidor reescrevia o campo no meio do ano.
//   A. página mínima com o campo-de-data.js de verdade e um servidor falso que devolve ao campo cada aviso, com atraso:
//      ritmos e pausas diferentes, data e data com hora, Tab, Enter, clique, calendário e campo apagado;
//   B. só com o endereço da prévia: o De dos Atendimentos por profissional, com o Blazor de verdade e a resposta atrasada.
// Uso: node tools/responsivo/data-digitada.mjs [http://127.0.0.1:5199 [pasta das fotos]]
// CAMPO_JS troca o script (a prova negativa roda contra o antigo). Só Chromium: é o campo em partes do Chrome e do Edge.
import { mkdirSync, readFileSync } from 'node:fs';
import { fileURLToPath } from 'node:url';
import path from 'node:path';
import { chromium } from 'playwright';

const aqui = path.dirname(fileURLToPath(import.meta.url));
const script = readFileSync(process.env.CAMPO_JS || path.join(aqui, '..', '..', 'src', 'Clinica.Ui.Blazor', 'Ativos', 'js', 'campo-de-data.js'), 'utf8');
const base = (process.argv[2] || '').replace(/\/$/, '');
const fotos = process.argv[3] || '.';

const falhas = [];
const conferir = (ok, nome) => { console.log((ok ? 'ok   ' : 'FALHA') + ' ' + nome); if (!ok) falhas.push(nome); };
// O dia vem antes do mês só com o navegador em português.
const navegador = await chromium.launch({ args: ['--lang=pt-BR'], env: { ...process.env, LANGUAGE: 'pt_BR', LANG: 'pt_BR.UTF-8' } });
const contexto = { locale: 'pt-BR', timezoneId: 'America/Sao_Paulo', viewport: { width: 1366, height: 768 } };

// O servidor falso é o das telas com value= e @onchange: o Blazor devolve ao campo o valor que recebeu.
const html = `<!doctype html><html lang="pt-BR"><head><script>${script}</script></head><body>
<input id="antes"><input id="data" type="date"><input id="hora" type="datetime-local" max="9999-12-31T23:59"><button id="salvar">Salvar</button>
<script>
  window.passos = []; window.atraso = 0;
  document.addEventListener('change', e => {
    const campo = e.target, valor = campo.value;
    window.passos.push({ aviso: valor, em: performance.now() });
    setTimeout(() => { campo.value = valor; }, window.atraso);
  });
  document.getElementById('salvar').addEventListener('click', () => window.passos.push({ salvar: true }));
</script></body></html>`;

// Parte de cima à esquerda do campo: a primeira parte (o dia).
const noDia = { position: { x: 8, y: 10 } };
const digitar = async (pagina, teclas, paradaDepoisDe, parada) => {
  for (const [i, tecla] of [...teclas].entries()) {
    await pagina.keyboard.press(tecla);
    await pagina.waitForTimeout(i + 1 === paradaDepoisDe ? parada : 90);
  }
};

const parteA = async () => {
  const pagina = await navegador.newPage(contexto);
  pagina.setDefaultTimeout(5000);
  await pagina.route('https://gestao.teste/**', r => r.fulfill({ contentType: 'text/html; charset=utf-8', body: html }));
  const abrir = async (atraso = 0) => {
    await pagina.goto('https://gestao.teste/gestao/');
    await pagina.evaluate(ms => {
      document.getElementById('data').value = '2026-12-23';
      document.getElementById('hora').value = '2026-12-23T10:00';
      window.atraso = ms;
    }, atraso);
  };
  const avisos = () => pagina.evaluate(() => window.passos.filter(p => 'aviso' in p).map(p => p.aviso));
  const valor = id => pagina.locator('#' + id).inputValue();

  await abrir();
  await pagina.locator('#data').click(noDia);
  await pagina.keyboard.press('ArrowUp');
  const portugues = await valor('data') === '2026-12-24';
  conferir(portugues, 'A: o navegador do teste abre a data em dia/mês/ano');
  if (!portugues) return;

  // Ritmo comum e paradas no meio, com a resposta caindo antes, durante e depois do resto da digitação.
  const casos = [
    { id: 'data', teclas: '05022027', certo: '2027-02-05', paradas: [2, 4, 6] },
    // O 1 do dia 10 e o 1 do mês 12 já são data completa: a parada ali solta o aviso com o número pela metade.
    { id: 'data', teclas: '10122027', certo: '2027-12-10', paradas: [1, 3] },
    { id: 'hora', teclas: '050220271430', certo: '2027-02-05T14:30', paradas: [4, 8, 10] },
  ];
  for (const { id, teclas, certo, paradas } of casos) {
    for (const atraso of [0, 150, 300]) {
      await abrir(atraso);
      await pagina.locator('#' + id).click(noDia);
      await digitar(pagina, teclas, 0, 0);
      await pagina.waitForTimeout(800 + atraso);
      const saiu = await avisos();
      conferir(await valor(id) === certo && saiu.length === 1 && saiu[0] === certo,
        `A: ${id}, sem parar, resposta em ${atraso} ms: um aviso só, com a data inteira (${saiu.join(', ')}; ficou ${await valor(id)})`);
    }
    for (const depois of paradas) for (const [parada, atraso] of [[640, 150], [700, 300], [900, 600]]) {
      await abrir(atraso);
      await pagina.locator('#' + id).click(noDia);
      await digitar(pagina, teclas, depois, parada);
      await pagina.waitForTimeout(900 + atraso);
      const ficou = await valor(id), ultimo = (await avisos()).at(-1);
      conferir(ficou === certo && ultimo === certo, `A: ${id}, parada de ${parada} ms depois de ${depois} números, resposta em ${atraso} ms (ficou ${ficou}, avisou ${ultimo})`);
    }
  }

  // Quem sai não espera a pausa: Enter, Tab até fora do campo e o clique no Salvar levam a data inteira na hora.
  for (const saida of ['Enter', 'Tab', 'clique']) {
    await abrir(150);
    await pagina.locator('#data').click(noDia);
    await digitar(pagina, '05022027', 0, 0);
    if (saida === 'clique') await pagina.click('#salvar');
    else if (saida === 'Enter') await pagina.keyboard.press('Enter');
    else for (let i = 0; i < 3 && await pagina.evaluate(() => document.activeElement.id === 'data'); i++) await pagina.keyboard.press('Tab');
    const passos = await pagina.evaluate(() => window.passos.map(p => p.salvar ? 'salvar' : p.aviso));
    conferir(passos.join() === (saida === 'clique' ? '2027-02-05,salvar' : '2027-02-05'), `A: ${saida} logo depois do último número avisa na hora (${passos.join(', ')})`);
    await pagina.waitForTimeout(1000);
    conferir((await avisos()).length === 1 && await valor('data') === '2027-02-05', `A: ${saida} não avisa duas vezes`);
  }

  // O calendário avisa na hora, e a tela continua podendo escrever no campo parado (Hoje, Limpar, a data corrigida).
  await abrir();
  await pagina.evaluate(() => { const c = document.getElementById('data'); c.focus(); c.value = '2027-03-10'; c.dispatchEvent(new Event('change', { bubbles: true })); });
  conferir((await avisos()).join() === '2027-03-10', 'A: a data escolhida no calendário avisa na hora');
  await pagina.locator('#data').click(noDia);
  await digitar(pagina, '05022027', 0, 0);
  await pagina.waitForTimeout(800);
  await pagina.evaluate(() => { document.getElementById('data').value = '2026-01-01'; });
  conferir(await valor('data') === '2026-01-01', 'A: com a digitação terminada, a tela escreve no campo');

  // Apagar o campo avisa vazio ao sair, e a data pela metade não vira outra data.
  await abrir(150);
  await pagina.locator('#data').click(noDia);
  for (let i = 0; i < 3; i++) { await pagina.keyboard.press('Delete'); await pagina.keyboard.press('ArrowRight'); }
  await pagina.locator('#antes').click();
  await pagina.waitForTimeout(400);
  conferir((await avisos()).at(-1) === '' && await valor('data') === '', 'A: o campo apagado avisa vazio ao sair');
  await pagina.close();
};

// ---------------------------------------------------------------- B. a tela de verdade, na prévia
const parteB = async () => {
  for (const [parada, atraso] of [[90, 0], [640, 150], [700, 300]]) {
    const pagina = await navegador.newPage(contexto);
    pagina.setDefaultTimeout(30000);
    if (atraso) await pagina.routeWebSocket(/_blazor/, ws => {
      const servidor = ws.connectToServer();
      ws.onMessage(m => servidor.send(m));
      servidor.onMessage(m => setTimeout(() => { try { ws.send(m); } catch { /* a página já fechou */ } }, atraso));
    });
    try {
      await pagina.goto(base + '/tela/RepasseDoMes');
      const janela = pagina.locator('.modal');
      // O clique antes de o circuito ligar não faz nada: tenta de novo.
      for (let i = 0; i < 10 && !(await janela.isVisible()); i++) {
        await pagina.waitForTimeout(2000);
        const botao = pagina.getByRole('button', { name: 'Atendimentos por profissional' });
        if (!(await botao.isVisible())) await pagina.locator('details.repasse-mais summary').click({ timeout: 3000 }).catch(() => {});
        await botao.click({ timeout: 3000 }).catch(() => {});
        await janela.waitFor({ timeout: 3000 }).catch(() => {});
      }
      await pagina.waitForTimeout(1000);
      const de = janela.locator('input[type=date]').first();
      await de.click(noDia);
      await digitar(pagina, '05022027', 4, parada);
      await pagina.waitForTimeout(1500 + atraso);
      const ficou = await de.inputValue();
      conferir(ficou === '2027-02-05', `B: Atendimentos por profissional, De, parada de ${parada} ms, resposta em ${atraso} ms (ficou ${ficou})`);
    } catch (e) {
      conferir(false, `B: parada de ${parada} ms, resposta em ${atraso} ms: ${e.message.split('\n')[0]}`);
    }
    if (falhas.length) { mkdirSync(fotos, { recursive: true }); await pagina.screenshot({ path: path.join(fotos, `data-digitada-${parada}-${atraso}.png`) }).catch(() => {}); }
    await pagina.close();
  }
};

try {
  await parteA();
  if (base) await parteB();
} catch (e) {
  conferir(false, 'o robô parou: ' + e.message.split('\n')[0]);
}
await navegador.close();
if (falhas.length) { console.error(`\n${falhas.length} falha(s):\n- ` + falhas.join('\n- ')); process.exit(1); }
console.log('\nA data digitada fica inteira.');

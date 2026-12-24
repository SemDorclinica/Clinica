// O servidor que não responde sem a conexão cair (D260, homologação do PR 112, 23/12/2026): 3 minutos sem efeito
// de clique e sem aviso. Duas partes, com o gestao-web.js de verdade:
//   A. página mínima com um Blazor falso e o relógio do teste: a gravação demorada não vira aviso, o aviso aparece
//      entre 10 e 12 s e some na resposta, o clique barrado não sai, a conexão presa fecha uma vez aos 30 s, e
//      nem o computador que dormiu nem a caixa de erro da tela ganham o aviso;
//   B. só com o endereço da prévia: a gestão sobre long polling (o túnel da clínica), com a ida presa, a volta
//      presa e a resposta que se perde de vez. O cadastro é gravado uma vez só e o que se digitou não se perde.
// Uso: node tools/responsivo/servidor-mudo.mjs [http://127.0.0.1:5199 [pasta das fotos]]
//      (MOTOR=webkit|chromium, padrão chromium; LARGURA, padrão 1366)
// GESTAO_WWWROOT troca a pasta dos dois scripts (a prova negativa roda o teste contra os da main).
import { mkdirSync, readFileSync } from 'node:fs';
import { fileURLToPath } from 'node:url';
import path from 'node:path';
import * as pw from 'playwright';

const aqui = path.dirname(fileURLToPath(import.meta.url));
const gestao = path.join(aqui, '..', '..', 'src', 'Clinica.Gestao.Web');
const scripts = process.env.GESTAO_WWWROOT || path.join(gestao, 'wwwroot');
const base = (process.argv[2] || '').replace(/\/$/, '');
const fotos = process.argv[3] || '.';
const largura = Number(process.env.LARGURA || 1366);
const motor = pw[process.env.MOTOR || 'chromium'];
const FRASE = 'O servidor não está respondendo. Aguarde ou recarregue a página.';

const falhas = [];
const conferir = (ok, nome) => { console.log((ok ? 'ok   ' : 'FALHA') + ' ' + nome); if (!ok) falhas.push(nome); };
const navegador = await motor.launch();

// ---------------------------------------------------------------- A. a regra, na página mínima
const html = `<!doctype html><html><body>
<label>Nome <input id="nome"></label> <button id="salvar">Salvar</button> <button id="outro">Outro</button>
<div id="blazor-error-ui" style="display:none"></div>
<script>
  window.responde = true; window.vivo = true; window.eventos = []; window.perguntas = []; window.presas = []; window.fechou = 0; window.caixas = 0;
  window.Blazor = { defaultReconnectionHandler: { onConnectionDown() { window.caixas++; }, onConnectionUp() {} }, _internal: { forceCloseConnection() { window.fechou++; } } };
  const responder = se => se ? Promise.resolve() : new Promise(ok => window.presas.push(ok));
  class DotNetObject { invokeMethodAsync() { window.eventos.push(event.type + ':' + event.target.id); return responder(window.responde); } }
  window.DotNet = { DotNetObject, invokeMethodAsync(...quem) { window.perguntas.push(quem.join('.')); return responder(window.vivo); } };
  window.soltar = () => { window.responde = window.vivo = true; window.presas.splice(0).forEach(ok => ok()); };
</script>
<script>${readFileSync(path.join(scripts, 'gestao-web.js'), 'utf8')}</script>
<script>
  const tela = new DotNet.DotNetObject();
  window.reconexao = window.gestaoWeb.reconexao();
  for (const b of document.querySelectorAll('button')) b.addEventListener('click', () => tela.invokeMethodAsync('DispatchEventAsync'));
  document.getElementById('nome').addEventListener('input', () => tela.invokeMethodAsync('DispatchEventAsync'));
</script></body></html>`;

const parteA = async () => {
  const pagina = await navegador.newPage();
  pagina.setDefaultTimeout(5000);
  await pagina.clock.install();
  await pagina.route('https://gestao.teste/**', r => r.fulfill({ contentType: 'text/html; charset=utf-8', body: html }));
  const avisos = () => pagina.locator('.aviso-da-queda').allInnerTexts().then(t => t.map(x => x.replace(/\s+/g, ' ').trim()));
  const mudo = async () => (await avisos()).some(t => t.includes(FRASE));
  const passar = async segundos => { for (let i = 0; i < segundos; i++) await pagina.clock.runFor(1000); };
  const ler = nome => pagina.evaluate(n => window[n], nome);
  const abrir = async (responde, vivo) => {
    await pagina.goto('https://gestao.teste/gestao/');
    await pagina.evaluate(([r, v]) => { window.responde = r; window.vivo = v; }, [responde, vivo]);
  };

  await abrir(false, false);
  await pagina.click('#salvar');
  await passar(4);
  conferir((await ler('perguntas')).length === 0 && !(await mudo()), 'A: até 4 s a tela só espera, sem pergunta nem aviso');
  await pagina.evaluate(() => window.soltar());
  await passar(20);
  conferir(!(await mudo()), 'A: a resposta que chegou em 4 s não deixa aviso');

  await abrir(false, true);
  await pagina.click('#salvar');
  let apareceu = false;
  for (let i = 0; i < 90; i++) { await passar(1); apareceu ||= await mudo(); }
  const perguntas = await ler('perguntas');
  conferir(!apareceu && await ler('fechou') === 0, 'A: gravação de 90 s com o servidor vivo não mostra aviso nem fecha a conexão');
  conferir(perguntas.length > 0 && perguntas.length <= 13 && perguntas.every(p => p === 'Clinica.Gestao.Web.Aqui'), `A: a pergunta ao servidor é a do SinalDeVida e para em um minuto (${perguntas.length})`);

  await abrir(false, false);
  await pagina.click('#salvar');
  await passar(9);
  conferir(!(await mudo()), 'A: com 9 s de silêncio ainda não há aviso');
  await passar(3);
  conferir(await mudo(), 'A: o aviso está na tela com 12 s de silêncio');
  conferir(await pagina.locator('.aviso-da-queda[role="alert"] .acao').innerText().catch(() => '') === 'Recarregar', 'A: o aviso é anunciado e tem o botão Recarregar');
  await passar(10);
  conferir((await avisos()).filter(t => t.includes(FRASE)).length === 1, 'A: o aviso fica, e é um só');
  await pagina.click('#salvar');
  await pagina.click('#outro');
  await pagina.locator('#nome').pressSequentially('Ana');
  conferir((await ler('eventos')).join() === 'click:salvar,input:nome,input:nome,input:nome', `A: com o aviso, o clique não sai e o digitado sai (${await ler('eventos')})`);
  await pagina.evaluate(() => window.soltar());
  await passar(1);
  conferir((await avisos()).length === 0, `A: a resposta chegou: o aviso some e ninguém manda clicar de novo no que já foi (${JSON.stringify(await avisos())})`);
  await pagina.click('#outro');
  conferir((await ler('eventos')).at(-1) === 'click:outro', 'A: depois da resposta o clique volta a sair');

  await abrir(false, false);
  await pagina.locator('#nome').pressSequentially('A');
  await passar(12);
  await pagina.click('#salvar');
  await pagina.evaluate(() => window.soltar());
  await passar(1);
  conferir((await avisos()).join().includes('O clique não chegou. Clique de novo.') && !(await mudo()), `A: só havia texto esperando: o clique barrado ganha o aviso para clicar de novo (${JSON.stringify(await avisos())})`);

  await abrir(false, false);
  await pagina.click('#salvar');
  await passar(28);
  conferir(await ler('fechou') === 0, 'A: antes de 30 s a conexão não é fechada');
  await passar(40);
  conferir(await ler('fechou') === 1, `A: depois de 30 s a conexão presa é fechada, uma vez só (${await ler('fechou')})`);
  await pagina.evaluate(() => window.reconexao.onConnectionDown({}, undefined));
  await passar(2);
  conferir(!(await mudo()) && await ler('caixas') === 1, 'A: a caixa de reconexão toma o lugar do aviso');

  await abrir(false, false);
  await pagina.click('#salvar');
  await passar(2);
  await pagina.clock.fastForward(3600 * 1000);
  await passar(1);
  conferir(!(await mudo()) && await ler('fechou') === 0, 'A: o computador que dormiu uma hora não acorda com o aviso');

  await abrir(false, false);
  await pagina.click('#salvar');
  await pagina.evaluate(() => { document.getElementById('blazor-error-ui').style.display = 'block'; });
  await passar(40);
  conferir(!(await mudo()) && await ler('fechou') === 0, 'A: a tela que parou por erro fica só com a caixa do erro');
  await pagina.close();
};

// ---------------------------------------------------------------- B. a gestão na prévia, sobre long polling
const cpf = () => {
  const d = Array.from({ length: 9 }, () => Math.floor(Math.random() * 10));
  for (const n of [9, 10]) d.push((d.reduce((s, x, i) => s + x * (n + 1 - i), 0) * 10 % 11) % 10);
  return d.join('');
};
const parteB = async () => {
  const caixa = readFileSync(path.join(gestao, 'Componentes', 'App.razor'), 'utf8')
    .match(/<div id="components-reconnect-modal"[\s\S]*?<\/div>\s*<\/div>/)[0];
  const pagina = await navegador.newPage({ viewport: { width: largura, height: 900 } });
  pagina.setDefaultTimeout(20000);
  const esperar = ms => pagina.waitForTimeout(ms);
  try {
    await pagina.route(`${base}/aula/**`, async rota => {
      const resposta = await rota.fetch();
      await rota.fulfill({ response: resposta, body: (await resposta.text()).replace('<script src="_framework/blazor.web.js"></script>', caixa
        + '<script src="gestao-web.js"></script><script src="_framework/blazor.web.js" autostart="false"></script><script src="inicio-da-gestao.js"></script>') });
    });
    for (const arquivo of ['gestao-web.js', 'inicio-da-gestao.js'])
      await pagina.route(`${base}/${arquivo}`, rota => rota.fulfill({ path: path.join(scripts, arquivo), contentType: 'text/javascript' }));

    // A rede. Sem WebSocket, como no túnel. 'ida': o que a página manda fica preso até soltar. 'volta': o servidor
    // recebe, e a resposta fica presa. 'perdida': a resposta em curso some de vez, e o resto da rede funciona.
    let rede = 'normal', soltar = () => {}, presa = Promise.resolve(), respostas = 0, perdida = null;
    const prender = modo => { presa = new Promise(r => { soltar = () => { rede = 'normal'; r(); }; }); rede = modo; };
    await pagina.routeWebSocket(/\/_blazor/, ws => ws.close());
    await pagina.route(/\/_blazor\?id=/, async rota => {
      const pedido = rota.request(), id = new URL(pedido.url()).searchParams.get('id');
      try {
        if (pedido.method() !== 'GET') {
          if (rede === 'ida') await presa;
          return await rota.continue();
        }
        const resposta = await rota.fetch({ timeout: 120000 });
        if (rede === 'perdida') perdida ??= id;
        if (perdida === id) return; // nunca responde
        if (rede === 'ida' || rede === 'volta') await presa;
        respostas++;
        await rota.fulfill({ response: resposta });
      } catch { /* a página desistiu deste pedido */ }
    });

    // Cada parte começa numa página nova: salvar leva à ficha do paciente, e a fila da parte anterior não conta aqui.
    const entrar = async () => {
      respostas = 0;
      await pagina.goto(`${base}/aula/gestao/pacientes-recepcao`, { waitUntil: 'load' });
      for (let i = 0; i < 300 && respostas < 3; i++) await esperar(100);
      if (respostas < 3) throw new Error('a gestão não abriu sobre long polling');
      await esperar(1500);
      await pagina.evaluate(() => {
        window.vistos = [];
        new MutationObserver(() => {
          for (const n of document.querySelectorAll('.notificacao:not([data-visto])')) { n.dataset.visto = '1'; window.vistos.push({ texto: n.innerText.trim(), em: performance.now() }); }
        }).observe(document.body, { childList: true, subtree: true });
      });
    };
    const agora = () => pagina.evaluate(() => performance.now());
    const vistos = async trecho => (await pagina.evaluate(() => window.vistos)).filter(v => v.texto.includes(trecho));
    const aviso = pagina.locator('.aviso-da-queda', { hasText: 'O servidor não está respondendo' });
    const form = pagina.locator('.modal');
    const abrirFicha = async nome => {
      await pagina.getByRole('button', { name: 'Novo paciente' }).first().click();
      await form.getByLabel('Nome completo').fill(nome);
      await form.getByLabel('CPF').fill(cpf());
      await form.getByLabel('Telefone / WhatsApp').fill('22999990000');
      await form.getByLabel('Sexo').selectOption({ label: 'Masculino' });
      await form.getByLabel('Data de nascimento').fill('1985-03-15');
      await form.getByLabel('Convênio ou particular').selectOption({ label: 'Particular' });
      await form.getByLabel('E-mail').focus();
      await esperar(1200);
    };
    const novoNome = () => 'Teste Mudo ' + Math.floor(100000 + Math.random() * 899999);
    // Quem diz se gravou é a lista, numa página nova: o aviso "Paciente cadastrado" dura 4 s no servidor e vence
    // com a resposta presa.
    mkdirSync(fotos, { recursive: true });
    const cadastrados = async nome => {
      await entrar();
      await pagina.getByLabel('Buscar paciente por nome, CPF ou telefone').fill(nome);
      const linhas = pagina.locator('.quem-linha', { hasText: nome });
      await linhas.first().waitFor({ timeout: 10000 }).catch(() => {});
      await esperar(1000);
      return linhas.count();
    };
    // O que a pessoa vê depois: a janela fecha e a ficha de quem foi cadastrado abre.
    const abriuAFicha = async nome => {
      await form.waitFor({ state: 'hidden', timeout: 15000 }).catch(() => {});
      return await form.count() === 0 && await pagina.getByRole('button', { name: 'Editar cadastro' }).first().waitFor({ timeout: 10000 })
        .then(() => pagina.getByText(nome).first().isVisible(), () => false);
    };

    // 1. Demora normal: três vezes, a resposta leva 4 s.
    await entrar();
    await abrirFicha(novoNome());
    for (let i = 1; i <= 3; i++) {
      prender('volta');
      await form.getByLabel('E-mail').fill(`teste${i}@example.com`);
      await esperar(4000);
      soltar();
      await esperar(2000);
    }
    await esperar(8000);
    conferir((await vistos(FRASE)).length === 0, 'B: resposta que leva 4 s não mostra aviso, três vezes');

    // 2 e 3. A ida presa e a volta presa, com o Salvar no meio.
    for (const modo of ['ida', 'volta']) {
      const nome = novoNome();
      await entrar();
      await abrirFicha(nome);
      prender(modo);
      const inicio = await agora();
      const observacao = 'Digitado com a rede presa (' + modo + ')';
      await form.getByLabel('Observações do cadastro').fill(observacao);
      await form.getByRole('button', { name: 'Salvar cadastro' }).click();
      await aviso.waitFor({ timeout: 16000 }).catch(() => {});
      const visto = (await vistos(FRASE))[0];
      const levou = visto ? ((visto.em - inicio) / 1000).toFixed(1) : null;
      // Os 10 s contam do último sinal do servidor, que pode ser de antes do clique (a janela aberta é um evento em
      // curso). A demora que não avisa está na parte 1.
      conferir(levou !== null && levou <= 12.5, `B (${modo}): o aviso aparece em até 12 s (${levou ?? 'não apareceu'})`);
      if (visto) {
        await pagina.screenshot({ path: path.join(fotos, `servidor-mudo-${modo}-${largura}.png`) });
        const folga = await aviso.evaluate(n => { const r = n.getBoundingClientRect(); return r.left >= 0 && r.right <= innerWidth && n.scrollWidth <= n.clientWidth; });
        conferir(folga, `B (${modo}): o aviso cabe na tela`);
        const fundo = await aviso.locator('.acao').evaluate(n => getComputedStyle(n).backgroundColor);
        conferir(fundo === 'rgba(0, 0, 0, 0)', `B (${modo}): o Recarregar é lido sobre o vermelho do aviso (fundo ${fundo})`);
      }
      const salvar = form.getByRole('button', { name: /Salvar cadastro|Gravando|Salvando/ });
      for (let i = 0; i < 2; i++) await salvar.click({ timeout: 1500, force: true }).catch(() => {});
      soltar();
      await aviso.waitFor({ state: 'hidden', timeout: 5000 }).catch(() => {});
      conferir(await aviso.count() === 0, `B (${modo}): a resposta chegou e o aviso some`);
      conferir(await abriuAFicha(nome), `B (${modo}): a janela fecha e a ficha de quem foi cadastrado abre`);
      if (falhas.length) await pagina.screenshot({ path: path.join(fotos, `servidor-mudo-${modo}-depois-${largura}.png`) });
      conferir((await vistos('clique não chegou')).length === 0, `B (${modo}): o Salvar que chegou não pede outro clique`);
      const gravados = await cadastrados(nome);
      conferir(gravados === 1, `B (${modo}): o Salvar cadastra uma vez só (${gravados} de 1)`);
    }

    // 4. A resposta se perde de vez, com o resto da rede bom: aos 30 s a conexão fecha e a tela se refaz.
    const nome = novoNome();
    await entrar();
    await abrirFicha(nome);
    rede = 'perdida';
    await form.getByLabel('Observações do cadastro').fill('Digitado antes de a conexão fechar');
    await form.getByRole('button', { name: 'Salvar cadastro' }).click();
    await esperar(1000);
    rede = 'normal';
    await form.waitFor({ state: 'hidden', timeout: 60000 }).catch(() => {});
    conferir(await abriuAFicha(nome) && await aviso.count() === 0, 'B (perdida): a tela volta sozinha, sem o aviso, com a ficha aberta');
    if (falhas.length) await pagina.screenshot({ path: path.join(fotos, `servidor-mudo-perdida-depois-${largura}.png`) });
    await pagina.getByRole('button', { name: 'Editar cadastro' }).first().click().catch(() => {});
    conferir(await form.waitFor({ timeout: 10000 }).then(() => true, () => false), 'B (perdida): a tela responde ao clique seguinte');
    const gravados = await cadastrados(nome);
    conferir(gravados === 1, `B (perdida): o cadastro fica gravado uma vez só (${gravados} de 1)`);
  } catch (erro) {
    conferir(false, 'B: ' + erro.message.split('\n')[0]);
    mkdirSync(fotos, { recursive: true });
    await pagina.screenshot({ path: path.join(fotos, 'servidor-mudo-falha.png') }).catch(() => {});
  }
  await pagina.close();
};

await parteA().catch(erro => conferir(false, 'A: ' + erro.message.split('\n')[0]));
if (base) await parteB();
await navegador.close();
console.log(falhas.length ? `\n${falhas.length} falha(s).` : '\nTudo certo.');
process.exit(falhas.length ? 1 : 0);

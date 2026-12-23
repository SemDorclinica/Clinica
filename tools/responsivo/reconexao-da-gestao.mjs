// Queda da gestão no meio de um formulário (D71, homologação do PR 108, 19/12/2026, #246).
// Põe a gestão de verdade (gestao-web.js, inicio-da-gestao.js e a caixa de reconexão do App.razor) sobre a
// prévia (dados fictícios) e derruba o WebSocket do Blazor como a rede derruba: primeiro um buraco, em que o
// que vai e vem some sem erro (os segundos antes de o aviso aparecer), depois o fechamento, com a conexão
// nova presa até o teste soltar. Confere, como quem atende:
//   - queda sem nada pendente volta sem aviso nenhum;
//   - a caixa promete só o que cumpre (o texto do Design SemDor);
//   - Sexo, Nascimento e Convênio escolhidos no buraco, e Modalidade e Observações mudadas com a caixa na
//     tela, chegam ao servidor na volta: o Salvar não recusa o sexo nem o convênio, e a ficha tem tudo;
//   - o Salvar clicado no buraco não vale sozinho: a tela diz que o clique não chegou e o segundo cadastra,
//     também com a moldura mudando durante a queda (D192: o contador do chat da equipe, que o servidor
//     redesenha sozinho, apagava o aviso).
// Uso: node tools/responsivo/reconexao-da-gestao.mjs http://127.0.0.1:5199 [pasta da foto da falha]
//      (MOTOR=webkit|chromium, padrão chromium)
// GESTAO_WWWROOT troca a pasta dos dois scripts (a prova negativa roda o teste contra os da main).
import { mkdirSync, readFileSync } from 'node:fs';
import { fileURLToPath } from 'node:url';
import path from 'node:path';
import * as pw from 'playwright';

const aqui = path.dirname(fileURLToPath(import.meta.url));
const gestao = path.join(aqui, '..', '..', 'src', 'Clinica.Gestao.Web');
const scripts = process.env.GESTAO_WWWROOT || path.join(gestao, 'wwwroot');
const caixa = readFileSync(path.join(gestao, 'Componentes', 'App.razor'), 'utf8')
  .match(/<div id="components-reconnect-modal"[\s\S]*?<\/div>\s*<\/div>/)[0];
const base = (process.argv[2] || 'http://127.0.0.1:5199').replace(/\/$/, '');
const fotos = process.argv[3] || '.';
const motor = pw[process.env.MOTOR || 'chromium'];

const falhas = [];
const conferir = (ok, nome) => { console.log((ok ? 'ok   ' : 'FALHA') + ' ' + nome); if (!ok) falhas.push(nome); };
// CPF válido e novo a cada rodada: a prévia recusa CPF repetido.
const cpf = () => {
  const d = Array.from({ length: 9 }, () => Math.floor(Math.random() * 10));
  for (const n of [9, 10]) d.push((d.reduce((s, x, i) => s + x * (n + 1 - i), 0) * 10 % 11) % 10);
  return d.join('');
};

// O Chromium barra o WebSocket que o Playwright repassa ao servidor ("local network access") e o SignalR
// cai no long polling, por onde o buraco não passa: sem essa trava, a queda é a do WebSocket de verdade.
const navegador = await motor.launch(process.env.MOTOR && process.env.MOTOR !== 'chromium' ? {}
  : { args: ['--disable-features=LocalNetworkAccessChecks,LocalNetworkAccessChecksWebSockets,BlockInsecurePrivateNetworkRequests'] });
const pagina = await navegador.newPage({ viewport: { width: 1366, height: 900 } });
pagina.setDefaultTimeout(15000);

// A página da prévia com a gestão por cima: a caixa de reconexão e os scripts na ordem do App.razor.
let montou = false;
await pagina.route(`${base}/aula/**`, async rota => {
  const resposta = await rota.fetch();
  const original = await resposta.text();
  const html = original.replace('<script src="_framework/blazor.web.js"></script>', caixa
    + '<script src="gestao-web.js"></script><script src="_framework/blazor.web.js" autostart="false"></script><script src="inicio-da-gestao.js"></script>');
  montou = html !== original;
  await rota.fulfill({ response: resposta, body: html });
});
for (const arquivo of ['gestao-web.js', 'inicio-da-gestao.js'])
  await pagina.route(`${base}/${arquivo}`, rota => rota.fulfill({ path: path.join(scripts, arquivo), contentType: 'text/javascript' }));

// A rede. No buraco, o que a página manda e o que o servidor responde somem sem erro. A queda fecha o
// WebSocket; a reconexão começa por um negotiate novo, que fica preso até o teste soltar.
let rede = 'normal', soltar = () => {}, presa = Promise.resolve(), lotes = 0;
const conexoes = [];
await pagina.routeWebSocket(/\/_blazor\?id=/, ws => {
  const servidor = ws.connectToServer();
  ws.onMessage(m => { if (rede === 'normal') servidor.send(m); });
  servidor.onMessage(m => {
    if (rede !== 'normal') return;
    ws.send(m);
    if (String(m).includes('JS.RenderBatch')) lotes++; // a tela já desenhada pelo circuito: dá para derrubar
  });
  conexoes.push(ws);
});
await pagina.route(/\/_blazor\/negotiate/, async rota => { await presa; await rota.continue(); });
const cair = async () => {
  presa = new Promise(r => { soltar = r; });
  await conexoes.at(-1).close({ code: 4000, reason: 'queda simulada' });
  rede = 'normal';
};
const caixaNaTela = pagina.locator('#components-reconnect-modal.components-reconnect-show');
const voltar = async () => { soltar(); await caixaNaTela.waitFor({ state: 'hidden', timeout: 45000 }); await pagina.waitForTimeout(600); };
const avisosDaQueda = () => pagina.locator('.aviso-da-queda').allInnerTexts();

try {
  await pagina.goto(`${base}/aula/gestao/pacientes-recepcao`, { waitUntil: 'load' });
  conferir(montou && await pagina.evaluate(() => typeof window.gestaoWeb?.reconexao === 'function'), 'a gestão (caixa, gestao-web.js e inicio-da-gestao.js) está na página');
  // O botão já vem no HTML da pré-renderização: o que diz que a tela responde é o primeiro desenho do circuito.
  for (let i = 0; i < 300 && !lotes; i++) await pagina.waitForTimeout(100);
  if (!conexoes.length) throw new Error('o Blazor não abriu o WebSocket pelo teste (long polling?): a queda não seria a de verdade');
  if (!lotes) throw new Error('o circuito do Blazor não desenhou a tela em 30 s');
  await pagina.waitForTimeout(500);

  // 1. Queda sem nada pendente: a caixa aparece, some sozinha e não deixa aviso.
  await cair();
  await caixaNaTela.waitFor();
  await voltar();
  conferir((await avisosDaQueda()).length === 0, 'queda sem nada pendente volta sem aviso');

  // 2. Novo paciente com a queda no meio.
  await pagina.getByRole('button', { name: 'Novo paciente' }).first().click();
  const form = pagina.locator('.modal');
  const nome = 'Teste Queda ' + Math.floor(Math.random() * 1e6);
  await form.getByLabel('Nome completo').fill(nome);
  await form.getByLabel('CPF').fill(cpf());
  await form.getByLabel('Telefone / WhatsApp').fill('22999990000');
  await form.getByLabel('E-mail').focus(); // o 'change' do telefone sai ao deixar o campo
  await pagina.waitForTimeout(800);

  rede = 'buraco';
  await form.getByLabel('Sexo').selectOption({ label: 'Masculino' });
  await form.getByLabel('Data de nascimento').fill('1985-03-15');
  await form.getByLabel('Convênio ou particular').selectOption({ label: 'Particular' });
  await form.getByRole('button', { name: 'Salvar cadastro' }).click();
  await pagina.waitForTimeout(700);
  await cair();
  await caixaNaTela.waitFor();
  const tentando = (await pagina.locator('#components-reconnect-modal .reconexao-tentando').innerText()).trim();
  conferir(tentando === 'Tentando reconectar… O que você preencheu é enviado quando a conexão voltar.', `a caixa promete só o reenvio que faz ("${tentando}")`);
  // D192: a moldura muda fora da janela durante a queda, como o contador do chat que o servidor redesenha.
  const naMoldura = await pagina.evaluate(() => {
    const el = document.querySelector('.chat-flutuante .chat-contador') || document.querySelector('.chat-flutuante');
    if (!el) return null;
    if (el.matches('.chat-contador')) el.textContent = String((+el.textContent || 0) + 1);
    else el.append(Object.assign(document.createElement('span'), { className: 'chat-contador', textContent: '1' }));
    return el.className;
  });
  conferir(!!naMoldura, `a moldura mudou durante a queda (${naMoldura || 'sem o chat da equipe na página'})`);
  await form.getByLabel('Modalidade habitual').selectOption({ label: 'Consulta' });
  await form.getByLabel('Observações do cadastro').fill('Digitado com a conexão caída');
  await pagina.keyboard.press('Tab'); // o 'change' da observação sai ao deixar o campo
  await voltar();

  const depoisDaVolta = await avisosDaQueda();
  conferir(depoisDaVolta.some(t => t.includes('A conexão caiu e o clique não chegou. Clique de novo.')), `o Salvar clicado na queda: a tela diz que o clique não chegou (${JSON.stringify(depoisDaVolta)})`);
  conferir(await form.count() === 1 && !(await pagina.locator('.notificacoes').innerText()).includes('Paciente cadastrado'), 'o clique perdido não cadastrou sozinho: o formulário continua aberto');

  await form.getByRole('button', { name: 'Salvar cadastro' }).click();
  await Promise.race([
    pagina.getByText('Paciente cadastrado').first().waitFor(),
    pagina.locator('#cad-pac-mensagem').getByText('Escolha o').first().waitFor(),
  ]).catch(() => {});
  const recusa = (await pagina.locator('#cad-pac-mensagem').allInnerTexts().catch(() => [])).join(' ').trim();
  conferir(!recusa.includes('Escolha o'), `o Salvar depois da volta não recusa o que estava na tela (${recusa || 'sem recusa'})`);
  conferir((await pagina.locator('.notificacoes').innerText()).includes('Paciente cadastrado'), 'o segundo Salvar cadastra');

  // 3. O que foi gravado: a ficha e o Editar cadastro, que leem do servidor.
  const naTela = async (...textos) => {
    for (let i = 0; i < 50; i++) {
      const texto = await pagina.locator('body').innerText();
      if (textos.every(t => texto.includes(t))) return true;
      await pagina.waitForTimeout(200);
    }
    return false;
  };
  conferir(await naTela(nome, '15/03/1985'), 'a ficha gravada tem o nascimento escolhido no buraco');
  await pagina.getByRole('button', { name: 'Editar cadastro' }).first().click();
  const edicao = pagina.locator('.modal');
  await edicao.getByLabel('Nome completo').waitFor();
  await pagina.waitForTimeout(800);
  const escolhido = rotulo => edicao.getByLabel(rotulo).evaluate(s => s.selectedOptions[0]?.text.trim());
  conferir(await escolhido('Sexo') === 'Masculino', 'Editar cadastro: o sexo escolhido no buraco foi gravado');
  conferir(await escolhido('Convênio ou particular') === 'Particular', 'Editar cadastro: o convênio escolhido no buraco foi gravado');
  conferir(await edicao.getByLabel('Data de nascimento').inputValue() === '1985-03-15', 'Editar cadastro: o nascimento escolhido no buraco foi gravado');
  conferir(await escolhido('Modalidade habitual') === 'Consulta', 'Editar cadastro: a modalidade mudada com a caixa na tela foi gravada');
  conferir(await edicao.getByLabel('Observações do cadastro').inputValue() === 'Digitado com a conexão caída', 'Editar cadastro: a observação digitada com a caixa na tela foi gravada');
} catch (e) {
  conferir(false, 'o roteiro andou até o fim: ' + e.message.split('\n')[0]);
  mkdirSync(fotos, { recursive: true });
  await pagina.screenshot({ path: path.join(fotos, 'reconexao-da-gestao-falha.png') }).catch(() => {});
} finally {
  await navegador.close();
}

if (falhas.length) { console.log(`\n${falhas.length} falha(s).`); process.exit(1); }
console.log('\nReconexão da gestão: tudo certo.');

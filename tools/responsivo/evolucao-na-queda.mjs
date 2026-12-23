// A evolução que não se perde (D155, homologação do PR 108, 19/12/2026, #276).
// Abre a folha do médico da prévia (/atendimento-medico, dados fictícios, o médico da prévia logado) e faz,
// no navegador de verdade, as três coisas que a homologação viu:
//   1. o VOLTAR do navegador no meio da digitação, com a segunda metade do texto sem chegar ao servidor
//      (o que vai e vem some sem erro, como na rede ruim): reaberta, a folha traz o texto INTEIRO e avisa;
//   2. a QUEDA do circuito segundos depois de digitar: o fim do texto some no buraco, o WebSocket cai e
//      volta; o "Salvar e concluir sessão" depois da volta grava o texto INTEIRO — conferido no Histórico,
//      que lê o que o servidor gravou (a tela, sozinha, mostrava o inteiro com o gravado cortado);
//   3. o NAVEGADOR FECHADO no meio da queda (reteste de 23/12/2026): a cópia da aba morre com ele. Reaberta, a
//      folha traz o que chegou e AVISA que o fim pode não ter chegado — e, sem queda, não avisa à toa.
// Uso: node tools/responsivo/evolucao-na-queda.mjs http://127.0.0.1:5199 [pasta da foto da falha]
//      (MOTOR=webkit|chromium, padrão chromium). Precisa da prévia no ar, como o reconexao-da-gestao.mjs.
import { mkdirSync } from 'node:fs';
import path from 'node:path';
import * as pw from 'playwright';

const base = (process.argv[2] || 'http://127.0.0.1:5199').replace(/\/$/, '');
const fotos = process.argv[3] || '.';
const motor = pw[process.env.MOTOR || 'chromium'];

const falhas = [];
const conferir = (ok, nome) => { console.log((ok ? 'ok   ' : 'FALHA') + ' ' + nome); if (!ok) falhas.push(nome); };
const marca = String(Math.floor(Math.random() * 1e6));
// O rascunho do servidor é guardado de 2 em 2 s, depois de o texto parar de mudar (RascunhoAutomatico.Intervalo).
const ESPERA_DO_RASCUNHO = 6000;

// O Chromium barra o WebSocket que o Playwright repassa ao servidor ("local network access") e o SignalR
// cai no long polling, por onde o buraco não passa: sem essa trava, a queda é a do WebSocket de verdade.
const navegador = await motor.launch(process.env.MOTOR && process.env.MOTOR !== 'chromium' ? {}
  : { args: ['--disable-features=LocalNetworkAccessChecks,LocalNetworkAccessChecksWebSockets,BlockInsecurePrivateNetworkRequests'] });
let pagina, campo, mensagem;

// A rede, como no reconexao-da-gestao.mjs. No buraco, o que a página manda e o que o servidor responde somem
// sem erro. A queda fecha o WebSocket; a reconexão começa por um negotiate novo, preso até o teste soltar.
let rede = 'normal', soltar = () => {}, presa = Promise.resolve(), lotes = 0;
const conexoes = [];
// Um navegador aberto. Com memoria (cookies e localStorage do anterior), é o MESMO navegador fechado e aberto de
// novo: o sessionStorage, que é da aba, não vem junto.
const abrirNavegador = async memoria => {
  const contexto = await navegador.newContext({ viewport: { width: 1366, height: 900 }, locale: 'pt-BR', storageState: memoria });
  pagina = await contexto.newPage();
  pagina.setDefaultTimeout(20000);
  // O F5/Voltar com texto não salvo pode perguntar antes de sair: o roteiro é o de quem SAI.
  pagina.on('dialog', d => d.accept().catch(() => {}));
  await pagina.routeWebSocket(/\/_blazor\?id=/, ws => {
    const servidor = ws.connectToServer();
    const conexao = { ws, doServidor: 0 };
    ws.onMessage(m => { if (rede === 'normal') servidor.send(m); });
    servidor.onMessage(m => {
      if (rede !== 'normal') return;
      ws.send(m);
      conexao.doServidor++;
      if (String(m).includes('JS.RenderBatch')) lotes++;
    });
    conexoes.push(conexao);
  });
  await pagina.route(/\/_blazor\/negotiate/, async rota => { await presa; await rota.continue(); });
  campo = pagina.locator('.at-editor .editor-texto[contenteditable="true"]');
  mensagem = pagina.locator('.at-rodape .at-mensagem');
};
// Fecha o navegador e abre outro com o que fica no disco (cookies e localStorage).
const fecharEAbrir = async () => {
  const memoria = await pagina.context().storageState();
  await pagina.context().close();
  rede = 'normal';
  await abrirNavegador(memoria);
  await abrirFolha();
};
await abrirNavegador();

const textoDoCampo = async () => (await campo.innerText()).replace(/\u00a0/g, ' ').trim();
const esperarTexto = async (alvo, local, ms = 20000) => {
  for (let i = 0; i < ms / 200; i++) {
    const t = await local.innerText().catch(() => '');
    if (t.includes(alvo)) return true;
    await pagina.waitForTimeout(200);
  }
  return false;
};
// A folha aberta e o circuito desenhando: dá para digitar (o campo rico só existe depois do primeiro desenho).
const abrirFolha = async () => {
  const antes = lotes;
  await pagina.goto(`${base}/atendimento-medico`, { waitUntil: 'load' });
  await campo.waitFor({ timeout: 45000 });
  for (let i = 0; i < 300 && lotes === antes; i++) await pagina.waitForTimeout(100);
  if (!conexoes.length) throw new Error('o Blazor não abriu o WebSocket pelo teste (long polling?): a queda não seria a de verdade');
  await pagina.waitForTimeout(1200);
};
const digitar = async texto => { await campo.click(); await pagina.keyboard.press('End'); await pagina.keyboard.type(texto, { delay: 12 }); };

try {
  // Uma página antes, para o Voltar ter para onde ir.
  await pagina.goto(`${base}/`, { waitUntil: 'load' });
  await abrirFolha();

  // 1. O VOLTAR no meio da digitação. A primeira metade chega ao servidor; a segunda some no buraco.
  const metade1 = `Evolução do robô ${marca}: paciente refere melhora da dor.`;
  const metade2 = ` Segunda metade digitada sem chegar ao servidor ${marca}.`;
  await campo.click();
  await pagina.keyboard.press('ControlOrMeta+a');
  await pagina.keyboard.press('Delete');
  await digitar(metade1);
  await pagina.waitForTimeout(400);
  rede = 'buraco';
  await digitar(metade2);
  await pagina.goBack({ waitUntil: 'load' });
  rede = 'normal';
  await abrirFolha();
  const reaberto = await textoDoCampo();
  conferir(reaberto.includes(metade1 + metade2), `Voltar no meio da digitação: o texto volta inteiro ao reabrir ("${reaberto.slice(0, 160)}")`);
  conferir(await esperarTexto('Rascunho recuperado', mensagem, 5000), 'Voltar: a folha avisa "Rascunho recuperado"');

  // 3 (antes da 2, que salva e fecha a sessão). O NAVEGADOR FECHADO: primeiro sem queda, depois no meio dela.
  const rascunhoGuardado = async () => { await digitar(' '); await pagina.waitForTimeout(ESPERA_DO_RASCUNHO); };
  const aviso = 'Pode faltar o fim da evolução';
  await rascunhoGuardado();
  await fecharEAbrir();
  conferir((await textoDoCampo()).includes(metade1 + metade2), 'navegador fechado sem queda: o texto volta inteiro do servidor');
  conferir(!(await esperarTexto(aviso, mensagem, 2000)), 'navegador fechado sem queda: a folha não avisa à toa');
  const perdido = ` PERDIDO-${marca}`;
  rede = 'buraco';
  await digitar(perdido);
  await pagina.waitForTimeout(700);
  await fecharEAbrir();
  const depoisDeFechar = await textoDoCampo();
  conferir(depoisDeFechar.includes(metade1 + metade2) && !depoisDeFechar.includes(perdido.trim()),
    `navegador fechado na queda: volta o que tinha chegado ("…${depoisDeFechar.slice(-60)}")`);
  conferir(await esperarTexto(aviso, mensagem, 5000), 'navegador fechado na queda: a folha avisa que o fim pode não ter chegado');
  await digitar(' Reescrito.');
  await pagina.waitForTimeout(1500);
  const marcas = await pagina.evaluate(() => Object.entries(localStorage).filter(([k]) => k.startsWith('clinica.evolucao')));
  conferir(marcas.length === 0, `com a conexão de volta, a marca sai do navegador (${JSON.stringify(marcas)})`);

  // 2. A QUEDA do circuito segundos depois de digitar. O fim do texto some no buraco; a conexão cai e volta.
  const fim = ` FIM-QUEDA-${marca}`;
  await digitar(' Parte digitada antes da queda.');
  await pagina.waitForTimeout(1000);
  rede = 'buraco';
  await digitar(fim);
  await pagina.waitForTimeout(700);
  const quantas = conexoes.length;
  presa = new Promise(r => { soltar = r; });
  await conexoes.at(-1).ws.close({ code: 4000, reason: 'queda simulada' });
  rede = 'normal';
  await pagina.waitForTimeout(1500);
  soltar();
  for (let i = 0; i < 450 && !(conexoes.length > quantas && conexoes.at(-1).doServidor > 0); i++) await pagina.waitForTimeout(100);
  conferir(conexoes.length > quantas && conexoes.at(-1).doServidor > 0, 'a conexão voltou depois da queda');
  // O reenvio do editor (o aviso sem confirmação volta a ir em poucos segundos) e a caixa de reconexão some.
  await pagina.waitForTimeout(4500);
  const naTela = await textoDoCampo();
  conferir(naTela.endsWith(fim.trim()), `depois da queda, a tela ainda mostra o texto inteiro ("…${naTela.slice(-60)}")`);

  await pagina.getByRole('button', { name: /^Salvar( e concluir)? sessão$/ }).click();
  // "Sessão salva", e não "salva": o aviso do fim que não chegou diz "antes de salvar" e passaria pela gravação.
  conferir(await esperarTexto('Sessão salva', mensagem, 30000), `o Salvar depois da volta grava ("${(await mensagem.innerText().catch(() => '')).slice(0, 160)}")`);

  // O que o SERVIDOR gravou: o Histórico relê o prontuário.
  await pagina.getByRole('button', { name: 'Consultar histórico' }).click();
  const historico = pagina.locator('.at-historico');
  await historico.waitFor();
  conferir(await esperarTexto(fim.trim(), historico, 20000), 'o gravado no prontuário termina no fim digitado antes da queda (nada cortado)');
  conferir(await esperarTexto(metade2.trim(), historico, 2000), 'o gravado tem a metade que voltou pela cópia local depois do Voltar');
} catch (e) {
  conferir(false, 'o roteiro andou até o fim: ' + e.message.split('\n')[0]);
  mkdirSync(fotos, { recursive: true });
  await pagina.screenshot({ path: path.join(fotos, 'evolucao-na-queda-falha.png') }).catch(() => {});
} finally {
  await navegador.close();
}

if (falhas.length) { console.log(`\n${falhas.length} falha(s).`); process.exit(1); }
console.log('\nEvolução na queda: tudo certo.');

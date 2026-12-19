// O Sair da gestão web (D17, homologação do PR 108, 19/12/2026, #223). Abre o gestao-web.js de verdade numa
// página mínima (sem servidor, sem dado nenhum), responde no lugar da porta da gestão (POST sair e GET sessao)
// e confere, como quem clicou Sair:
//   - o Sair vai ao login pela resposta do próprio pedido (204), com a Origin da gestão, mesmo que a conexão
//     do Blazor caia no caminho, e sem a caixa "Tentando reconectar…" na frente;
//   - 401 também é saída (a sessão já tinha acabado noutra aba);
//   - Sair que falha (banco fora) diz que não saiu, e a caixa da queda que ficou guardada aparece;
//   - a aba cuja conexão caiu com a sessão encerrada vai à sessão encerrada; com a sessão valendo, segue
//     na reconexão e para de perguntar quando a conexão volta.
// Uso: node tools/responsivo/sair-da-gestao.mjs   (MOTOR=webkit|chromium, padrão chromium)
// GESTAO_WWWROOT troca a pasta do gestao-web.js (a prova negativa roda o teste contra o da main).
import { readFileSync } from 'node:fs';
import { fileURLToPath } from 'node:url';
import path from 'node:path';
import * as pw from 'playwright';

const aqui = path.dirname(fileURLToPath(import.meta.url));
const scripts = process.env.GESTAO_WWWROOT || path.join(aqui, '..', '..', 'src', 'Clinica.Gestao.Web', 'wwwroot');
const script = readFileSync(path.join(scripts, 'gestao-web.js'), 'utf8');
const motor = pw[process.env.MOTOR || 'chromium'];
const origem = 'https://gestao.teste';
const frase = 'Não foi possível sair agora: a conexão com o servidor falhou e a sua sessão continua aberta.';
// A caixa de reconexão do Blazor fica no lugar dela: conta quantas vezes apareceu.
const html = `<!doctype html><html><head><base href="/gestao/"></head><body>
<section id="ficha">Ficha do paciente</section>
<script>window.caixas = 0; window.Blazor = { defaultReconnectionHandler: { onConnectionDown() { window.caixas++; }, onConnectionUp() {} } };</script>
<script>${script}</script></body></html>`;

const falhas = [];
const conferir = (ok, nome) => { console.log((ok ? 'ok   ' : 'FALHA') + ' ' + nome); if (!ok) falhas.push(nome); };

const navegador = await motor.launch();
const pagina = await navegador.newPage();
// O que a porta responde em cada rodada; o Sair pode ficar preso até o teste soltar.
let sair = 204, sessao = 204, perguntas = 0, origemDoSair = null, soltar = null;
await pagina.route(origem + '/**', async r => {
  const url = new URL(r.request().url());
  if (url.pathname === '/gestao/sair') {
    origemDoSair = r.request().method() + ' ' + (await r.request().headerValue('origin'));
    if (soltar) await new Promise(ok => { soltar = ok; });
    return r.fulfill({ status: sair, body: '' });
  }
  if (url.pathname === '/gestao/sessao') { perguntas++; return r.fulfill({ status: sessao, body: '' }); }
  if (url.pathname === '/profissional/') return r.fulfill({ contentType: 'text/html', body: '<!doctype html><p>Login</p>' });
  // O mesmo Referrer-Policy da gestão (Program.cs): sob ele um <form> manda Origin "null", e a porta recusa.
  return r.fulfill({ contentType: 'text/html', headers: { 'Referrer-Policy': 'no-referrer' }, body: html });
});
const abrir = async () => {
  await pagina.goto(origem + '/gestao/');
  await pagina.evaluate(() => { window.reconexao = window.gestaoWeb.reconexao(); });
};
const noLogin = async aviso => {
  try { await pagina.waitForURL(origem + '/profissional/?gestao=' + aviso, { timeout: 8000 }); return true; } catch { return false; }
};
const segurarSair = () => { soltar = () => {}; };
const soltarSair = () => { const s = soltar; soltar = null; s(); };

// 1. Sair simples: 204 e a aba vai ao "Você saiu", com a Origin da gestão no pedido.
await abrir();
sair = 204;
await pagina.evaluate(f => window.gestaoWeb.sair('/profissional/?gestao=saiu', f), frase);
conferir(await noLogin('saiu'), 'Sair (204) leva ao login com ?gestao=saiu');
conferir(origemDoSair === 'POST ' + origem, `o Sair é POST com a Origin da gestão (veio: ${origemDoSair})`);

// 2. A conexão do Blazor cai com o Sair a caminho (o long polling volta 401): sem a caixa, e a aba sai.
await abrir();
segurarSair();
await pagina.evaluate(f => window.gestaoWeb.sair('/profissional/?gestao=saiu', f), frase);
await pagina.waitForTimeout(200);
await pagina.evaluate(() => window.reconexao.onConnectionDown({}, new Error('401 no long polling')));
conferir(await pagina.evaluate(() => window.caixas) === 0, 'queda com o Sair a caminho não mostra "Tentando reconectar…"');
soltarSair();
conferir(await noLogin('saiu'), 'queda com o Sair a caminho: a resposta leva ao login');

// 3. 401: a sessão já tinha acabado (Sair noutra aba). Também é saída.
await abrir();
sair = 401;
await pagina.evaluate(f => window.gestaoWeb.sair('/profissional/?gestao=saiu', f), frase);
conferir(await noLogin('saiu'), 'Sair com a sessão já encerrada (401) leva ao login');

// 4. Sair que falha (503, banco fora): a tela diz que não saiu e a caixa da queda guardada aparece.
await abrir();
sair = 503;
segurarSair();
await pagina.evaluate(f => window.gestaoWeb.sair('/profissional/?gestao=saiu', f), frase);
await pagina.waitForTimeout(200);
await pagina.evaluate(() => window.reconexao.onConnectionDown({}, new Error('queda')));
soltarSair();
await pagina.waitForTimeout(500);
conferir(pagina.url() === origem + '/gestao/', 'Sair que falha fica na gestão');
conferir(await pagina.locator('.aviso-da-queda span', { hasText: frase }).count() === 1, 'Sair que falha diz que a sessão continua aberta');
conferir(await pagina.evaluate(() => window.caixas) === 1, 'Sair que falha com a conexão caída mostra a caixa de reconexão');
await pagina.evaluate(() => window.reconexao.onConnectionUp());

// 5. A outra aba: a conexão cai porque a sessão acabou (401 na pergunta). Vai à sessão encerrada.
await abrir();
sessao = 401;
perguntas = 0;
await pagina.evaluate(() => window.reconexao.onConnectionDown({}, new Error('401 no long polling')));
conferir(await noLogin('encerrada'), 'aba caída com a sessão encerrada vai a ?gestao=encerrada');
conferir(perguntas >= 1, 'a aba caída pergunta à porta se a sessão vale');

// 6. Queda com a sessão valendo (rede ou servidor): segue na reconexão; na volta, para de perguntar.
await abrir();
sessao = 204;
perguntas = 0;
await pagina.evaluate(() => window.reconexao.onConnectionDown({}, new Error('queda')));
await pagina.waitForTimeout(5600);
conferir(pagina.url() === origem + '/gestao/' && await pagina.evaluate(() => window.caixas) === 1, 'queda com a sessão valendo fica na reconexão');
conferir(perguntas >= 2, `com a caixa na tela, a pergunta se repete (${perguntas} vezes)`);
await pagina.evaluate(() => window.reconexao.onConnectionUp());
const depois = perguntas;
await pagina.waitForTimeout(5600);
conferir(perguntas === depois, 'conexão de volta: a aba para de perguntar');

await navegador.close();
if (falhas.length) { console.error(`\n${falhas.length} falha(s).`); process.exit(1); }
console.log('\nSair da gestão: tudo certo.');

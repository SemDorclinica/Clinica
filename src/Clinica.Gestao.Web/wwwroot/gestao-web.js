// A gestão no navegador (nov/2026): o que o hospedeiro das telas pede ao navegador — baixar um
// arquivo, escolher um arquivo para enviar, copiar texto, abrir um endereço. Os bytes vêm e vão
// por STREAM (DotNetStreamReference / IJSStreamReference), nunca numa mensagem gigante do WebSocket.
// A marca da ida automática que o portal deixa (clinica-site, clinico.js, areaPosto.irAGestao) só é
// apagada quando a gestão ABRIU DE VERDADE — a moldura montada e o histórico ligado (historico.ligar).
// Apagar no carregamento da página (como era) perdia a marca também quando a conexão era recusada
// logo em seguida: o portal não via a recusa e reabria a gestão em laço (homologação R2, R8-A10).
const marcaDoPortal = 'portal-ida-gestao';
const recargas = 'gestao-recargas-sem-abrir';
// O botão "Recarregar a página" do aviso de reconexão (App.razor): a CSP não aceita onclick em linha.
// Antes de recarregar, pergunta ao servidor se o acesso ainda vale: acesso salvo vencido volta ao
// login, em vez de recarregar para a mesma mensagem (R8-A10). E duas recargas seguidas sem a
// gestão abrir também levam ao login — "recarregar não resolveu" não pode virar um laço.
document.getElementById('reconexao-recarregar')?.addEventListener('click', async () => {
  let vezes = 0;
  try { vezes = Number(sessionStorage.getItem(recargas) || '0') + 1; sessionStorage.setItem(recargas, String(vezes)); } catch { /* sem armazenamento */ }
  try {
    const r = await fetch(location.href, { headers: { Accept: 'text/html' }, redirect: 'manual', cache: 'no-store', credentials: 'same-origin' });
    if (r.type === 'opaqueredirect' || r.status === 401 || r.status === 403 || vezes > 2) {
      try { sessionStorage.removeItem(recargas); } catch { /* sem armazenamento */ }
      location.replace('/profissional/?gestao=entrar'); // o mesmo destino de quem chega sem sessão (RaizDaGestao.DestinoSemSessao)
      return;
    }
  } catch { /* sem rede: o recarregar mostra o erro do próprio navegador */ }
  location.reload();
});

// G3-D2 (homologação 11/12): o blazor.web.js do .NET 8 avisa o servidor da saída com um ouvinte de
// 'unload', que o Chrome já recusa ("Permissions policy violation: unload is not allowed") em toda tela.
// O 'pagehide' é o evento certo para isso (e é o que o próprio Blazor usa a partir do .NET 9). Este
// arquivo carrega ANTES do blazor.web.js (App.razor), então o ouvinte já nasce no evento certo.
(() => {
  const original = window.addEventListener;
  window.addEventListener = function (tipo, ouvinte, opcoes) {
    return original.call(this, tipo === 'unload' ? 'pagehide' : tipo, ouvinte, opcoes);
  };
})();

window.gestaoWeb = {
  async baixar(nome, tipo, referencia, abrir) {
    const dados = await referencia.arrayBuffer();
    const url = URL.createObjectURL(new Blob([dados], { type: tipo }));
    try {
      if (abrir) {
        // Prévia de PDF: abre numa aba; se o navegador bloquear, cai no download.
        // Sem 'noopener' no terceiro argumento: com ele o window.open devolve null sempre. O
        // opener é cortado à mão logo depois (o blob é da mesma origem).
        const janela = window.open(url, '_blank');
        if (janela) { janela.opener = null; setTimeout(() => URL.revokeObjectURL(url), 60000); return; }
      }
      const a = document.createElement('a');
      a.href = url; a.download = nome; a.rel = 'noopener';
      document.body.appendChild(a); a.click(); a.remove();
    } finally {
      if (!abrir) setTimeout(() => URL.revokeObjectURL(url), 10000);
    }
  },

  // O PDF de um documento recém-emitido ABRE na página (nov/2026, o fluxo do receituário em todos os documentos): uma
  // janela com o PDF embutido — o visualizador do navegador tem imprimir e baixar —, sem aba nova (barrada no iPhone).
  async mostrarPdf(nome, referencia) {
    const url = URL.createObjectURL(new Blob([await referencia.arrayBuffer()], { type: 'application/pdf' }));
    const d = document.createElement('dialog');
    d.className = 'assinatura-gestao';
    d.setAttribute('aria-label', 'PDF do documento');
    d.innerHTML = '<div class="ag-corpo"><iframe class="ag-pdf" title="PDF do documento" style="width:100%;height:min(70vh,900px);border:0"></iframe></div><div class="ag-acoes"></div>';
    d.querySelector('iframe').src = url;
    const botao = (texto, primario, acao) => {
      const b = document.createElement('button');
      b.type = 'button'; b.className = 'botao' + (primario ? ' primario' : ''); b.textContent = texto; b.onclick = acao;
      d.querySelector('.ag-acoes').append(b);
    };
    botao('Baixar PDF', false, () => {
      const a = document.createElement('a'); a.href = url; a.download = nome; document.body.appendChild(a); a.click(); a.remove();
    });
    botao('Fechar', true, () => d.close());
    d.addEventListener('close', () => { URL.revokeObjectURL(url); d.remove(); });
    document.body.append(d);
    d.showModal();
  },

  escolher(aceitar, teto) {
    return new Promise(resolver => {
      // A entrada fica PRESA à página (escondida) enquanto a pessoa escolhe: solta, só a própria escuta a
      // segurava, e a coleta de lixo do navegador a levava antes do 'change' — o .ofx escolhido depois de
      // um minuto procurando na pasta era ignorado sem aviso (homologação, dez/2026).
      const entrada = document.createElement('input');
      entrada.type = 'file';
      entrada.hidden = true;
      if (aceitar) entrada.accept = aceitar;
      document.body.append(entrada);
      let respondido = false;
      const responder = valor => { if (!respondido) { respondido = true; entrada.remove(); resolver(valor); } };
      entrada.addEventListener('change', () => {
        const arquivo = entrada.files && entrada.files[0];
        if (!arquivo) return responder(null);
        if (arquivo.size > teto) return responder({ erro: 'O arquivo passa do tamanho aceito (' + Math.round(teto / 1048576) + ' MB).' });
        responder({ nome: arquivo.name, conteudo: DotNet.createJSStreamReference(arquivo) });
      });
      entrada.addEventListener('cancel', () => responder(null));
      entrada.click();
    });
  },

  async copiar(texto) {
    try { await navigator.clipboard.writeText(texto); return true; }
    catch {
      const area = document.createElement('textarea');
      area.value = texto; area.setAttribute('readonly', ''); area.style.position = 'fixed'; area.style.opacity = '0';
      document.body.appendChild(area); area.select();
      let ok = false;
      try { ok = document.execCommand('copy'); } catch { ok = false; }
      area.remove();
      return ok;
    }
  },

  abrir(url) {
    if (!/^https:\/\//i.test(url)) return;
    window.open(url, '_blank', 'noopener,noreferrer');
  },

  // O histórico do navegador (homologação dez/2026): cada tela aberta é uma entrada ?tela=chave.
  // O voltar volta à tela anterior DENTRO da gestão (antes saía dela) e o F5 reabre a mesma tela.
  historico: (() => {
    let raiz = null;
    const endereco = chave => {
      const u = new URL(location.href);
      u.searchParams.set('tela', chave);
      u.hash = '';
      return u.pathname + u.search;
    };
    window.addEventListener('popstate', () => {
      const tela = new URL(location.href).searchParams.get('tela');
      if (raiz && tela) raiz.invokeMethodAsync('VoltarPara', tela).catch(() => { /* circuito caiu: o aviso de reconexão cuida */ });
    });
    return {
      ligar(referencia, chave) {
        raiz = referencia;
        // A gestão abriu: some a marca da ida automática e a contagem de recargas (R8-A10).
        try { sessionStorage.removeItem(marcaDoPortal); sessionStorage.removeItem(recargas); } catch { /* sem armazenamento */ }
        if (chave) history.replaceState(history.state, '', endereco(chave));
      },
      marcar(chave) {
        const alvo = endereco(chave);
        if (alvo !== location.pathname + location.search) history.pushState(history.state, '', alvo);
      }
    };
  })()
};

// Formulário com texto digitado não some sem pergunta (homologação dez/2026): F5, fechar a aba ou
// voltar para FORA da gestão com um formulário (Modal) aberto e alterado pede confirmação ao
// navegador. A marca é o próprio formulário: fechado, ele sai da página e a pergunta também.
//
// A sessão que deixou de valer (Sair noutra aba, usuário desativado, OUTRA PESSOA entrou neste navegador —
// G11-A1, reteste 11/12/2026) leva a aba ao login SEM essa pergunta: o que está no formulário não pode mais ser
// salvo em nome de ninguém, e a pergunta deixava a aba parada, com o formulário à mostra e os cliques
// descartados pelo servidor. Quem chama é a raiz (RaizDaGestao.AoEncerrar).
(() => {
  let formularioAlterado = null;
  let sessaoEncerrada = false;
  window.gestaoWeb.sessaoEncerrada = destino => {
    sessaoEncerrada = true;
    formularioAlterado = null;
    location.replace(destino);
  };
  document.addEventListener('input', e => {
    const modal = e.target && e.target.closest ? e.target.closest('.modal') : null;
    if (modal) formularioAlterado = modal;
  }, true);
  window.addEventListener('beforeunload', e => {
    if (sessaoEncerrada) return;
    // Clínico R1-D17: a evolução da sessão (fora de Modal) marca a página com data-nao-gravado="sim".
    const evolucaoNaoGravada = document.querySelector('[data-nao-gravado="sim"]');
    if (!evolucaoNaoGravada && (!formularioAlterado || !formularioAlterado.isConnected)) { formularioAlterado = null; return; }
    e.preventDefault();
    e.returnValue = '';
  });
})();

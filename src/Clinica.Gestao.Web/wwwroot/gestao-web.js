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
        // G6-D1 (rodada 2): arquivo de 0 bytes não sumia em silêncio — a tela não mostrava nome nem aviso.
        if (arquivo.size === 0) return responder({ erro: 'O arquivo "' + arquivo.name + '" está vazio (0 bytes). Escolha outro arquivo.' });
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
    // R1-A5 (Rodada 2): a ficha do balcão leva o paciente (?paciente=id) para o F5 reabrir a mesma pessoa;
    // as outras telas tiram o número do endereço.
    const endereco = (chave, paciente) => {
      const u = new URL(location.href);
      u.searchParams.set('tela', chave);
      if (paciente) u.searchParams.set('paciente', paciente); else u.searchParams.delete('paciente');
      u.hash = '';
      return u.pathname + u.search;
    };
    // Onde a aba ESTAVA antes do voltar: se a pessoa desistir de descartar, o endereço volta para cá.
    let atual = location.pathname + location.search;
    window.addEventListener('popstate', () => {
      const busca = new URL(location.href).searchParams;
      const tela = busca.get('tela');
      // G2-A5 (homologação 11/12): o Voltar com formulário digitado (ou prévia de importação pronta)
      // trocava de tela e perdia tudo sem perguntar. Agora pergunta, como o F5; desistiu, fica onde estava.
      if (window.gestaoWeb.trabalhoPendente && window.gestaoWeb.trabalhoPendente()
          && !window.confirm('Descartar o que foi digitado? Este formulário tem dados que ainda não foram gravados.')) {
        history.pushState(history.state, '', atual);
        return;
      }
      atual = location.pathname + location.search;
      if (raiz && tela) raiz.invokeMethodAsync('VoltarPara', tela, busca.get('paciente')).catch(() => { /* circuito caiu: o aviso de reconexão cuida */ });
    });
    return {
      ligar(referencia, chave, paciente) {
        raiz = referencia;
        // A gestão abriu: some a marca da ida automática e a contagem de recargas (R8-A10).
        try { sessionStorage.removeItem(marcaDoPortal); sessionStorage.removeItem(recargas); } catch { /* sem armazenamento */ }
        if (chave) history.replaceState(history.state, '', endereco(chave, paciente));
        atual = location.pathname + location.search;
      },
      marcar(chave, paciente) {
        const alvo = endereco(chave, paciente);
        if (alvo !== location.pathname + location.search) history.pushState(history.state, '', alvo);
        atual = location.pathname + location.search;
      }
    };
  })()
};

// Formulário com texto digitado não some sem pergunta (homologação dez/2026): F5, fechar a aba, o
// Voltar DENTRO da gestão (G2-A5, acima) ou voltar para FORA da gestão com um formulário (Modal) aberto e alterado pede confirmação ao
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
  // Trabalho que se perde ao sair: formulário (Modal) alterado e ainda aberto, ou uma tela que se
  // marcou com data-nao-salvo (a prévia pronta da importação, G17-D1).
  window.gestaoWeb.trabalhoPendente = () => {
    if (sessaoEncerrada) return false;
    if (formularioAlterado && !formularioAlterado.isConnected) formularioAlterado = null;
    // Clínico R1-D17: a evolução da sessão (fora de Modal) marca a página com data-nao-gravado="sim".
    return !!formularioAlterado || !!document.querySelector('[data-nao-salvo], [data-nao-gravado="sim"]');
  };
  window.addEventListener('beforeunload', e => {
    if (sessaoEncerrada) return;
    // Clínico R1-D17: a evolução da sessão (fora de Modal) marca a página com data-nao-gravado="sim".
    const evolucaoNaoGravada = document.querySelector('[data-nao-gravado="sim"]');
    // Recepção R10-D1/R2-D4: o Marcar/Lançar com paciente escolhido (ou observação escrita) e nada gravado. Só o
    // F5 e o fechar a aba perdem isso — o Voltar não (a tela fica montada), por isso a marca é outra.
    const balcaoNaoGravado = document.querySelector('[data-perde-no-f5="sim"]');
    if (!evolucaoNaoGravada && !balcaoNaoGravado && !window.gestaoWeb.trabalhoPendente()) return;
    e.preventDefault();
    e.returnValue = '';
  });
})();

// Teclado nos formulários (homologação 11/12/2026).
// G4-D1: Enter num campo de texto do formulário é o botão principal do rodapé (Salvar/Criar), com a
// validação de sempre. O campo perde o foco ANTES do clique: o valor digitado (bind no 'change') chega
// ao servidor antes do clique. Botão principal ainda desligado (falta campo): o Enter leva ao próximo campo.
// Fica de fora: área de texto (Enter é quebra de linha), caixa de seleção, lista de sugestões
// (combobox/autocomplete) e campo cujo Enter é da própria tela (data-enter-proprio: a busca de paciente
// escolhe a sugestão, a declaração nova do termo se acrescenta). Este script roda ANTES do blazor.web.js,
// então o preventDefault do Blazor ainda não chegou quando esta escuta corre: a marca é o que vale.
// G15-D1: fechado o formulário, o foco volta ao botão que o abriu, e não ao topo da página.
(() => {
  document.addEventListener('keydown', e => {
    if (e.key !== 'Enter' || e.defaultPrevented || e.isComposing || e.shiftKey || e.ctrlKey || e.altKey || e.metaKey) return;
    const campo = e.target;
    if (!(campo instanceof HTMLInputElement)) return;
    if (['checkbox', 'radio', 'file', 'button', 'submit', 'reset'].includes(campo.type)) return;
    if (campo.hasAttribute('data-enter-proprio') || campo.getAttribute('role') === 'combobox' || campo.hasAttribute('aria-autocomplete') || campo.hasAttribute('list')) return;
    const modal = campo.closest('.modal');
    if (!modal) return;
    const principal = modal.querySelector('.modal-rodape .botao.primario');
    if (!principal) return;
    e.preventDefault();
    if (!principal.disabled) {
      campo.blur();
      principal.click();
      return;
    }
    const campos = [...modal.querySelectorAll('.modal-corpo input:not([disabled]):not([type=hidden]), .modal-corpo select:not([disabled]), .modal-corpo textarea:not([disabled])')];
    const proximo = campos[campos.indexOf(campo) + 1];
    if (proximo) proximo.focus();
  }, false);

  let origem = null; // { modal, botao }
  document.addEventListener('focusin', e => {
    const modal = e.target && e.target.closest ? e.target.closest('.modal') : null;
    if (!modal || (origem && origem.modal === modal)) return;
    const antes = e.relatedTarget;
    if (antes && !antes.closest('.modal')) origem = { modal, botao: antes };
  });
  new MutationObserver(() => {
    if (!origem || origem.modal.isConnected) return;
    const { botao } = origem;
    origem = null;
    if (botao.isConnected && (document.activeElement === document.body || !document.activeElement)) botao.focus();
  }).observe(document.body, { childList: true, subtree: true });
})();

// Limite de texto (G1-D2/G14-D2/G1-D5): o campo com maxlength cortava em silêncio o que passava (um
// nome de 300 letras colado virava 120 e salvava). Perto do teto aparece "118 de 120"; no teto, em
// destaque; e o que foi colado e cortado diz quanto ficou de fora. O aviso flutua junto ao campo
// (position: fixed, fora da árvore do Blazor) e some ao sair do campo.
(() => {
  let aviso = null, campoAtual = null, cortado = 0;
  const limite = c => (c instanceof HTMLInputElement || c instanceof HTMLTextAreaElement) && c.maxLength > 0
    && !['number', 'checkbox', 'radio', 'file', 'hidden', 'password'].includes(c.type) ? c.maxLength : 0;
  const esconder = () => { if (aviso) aviso.hidden = true; campoAtual = null; cortado = 0; };
  const mostrar = campo => {
    const teto = limite(campo);
    if (!teto) return;
    const n = campo.value.length;
    if (n < Math.ceil(teto * 0.9) && !cortado) { if (aviso) aviso.hidden = true; return; }
    if (!aviso) {
      aviso = document.createElement('div');
      aviso.className = 'limite-de-texto';
      aviso.setAttribute('role', 'status');
      aviso.setAttribute('aria-live', 'polite');
      document.body.append(aviso);
    }
    aviso.textContent = cortado
      ? `Cabem ${teto} letras: ${cortado} ${cortado === 1 ? 'ficou' : 'ficaram'} de fora do que foi colado.`
      : `${n} de ${teto}`;
    aviso.classList.toggle('cheio', n >= teto);
    const r = campo.getBoundingClientRect();
    aviso.style.left = Math.max(0, r.left) + 'px';
    aviso.style.top = (r.bottom + 4) + 'px';
    aviso.hidden = false;
    campoAtual = campo;
  };
  document.addEventListener('paste', e => {
    const campo = e.target, teto = limite(campo);
    if (!teto) return;
    const colado = (e.clipboardData && e.clipboardData.getData('text')) || '';
    const sobra = campo.value.length - (campo.selectionEnd - campo.selectionStart) + colado.length - teto;
    cortado = sobra > 0 ? sobra : 0;
  }, true);
  document.addEventListener('input', e => {
    if (!limite(e.target)) return;
    if (e.inputType !== 'insertFromPaste') cortado = 0;
    mostrar(e.target);
  }, true);
  document.addEventListener('focusout', e => { if (e.target === campoAtual) esconder(); }, true);
  window.addEventListener('scroll', () => { if (campoAtual) mostrar(campoAtual); }, true);
})();

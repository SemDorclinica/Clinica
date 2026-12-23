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
// O mesmo botão está no aviso do circuito que caiu por erro (blazor-error-ui, D110 e D144).
const recarregarAGestao = async () => {
  let vezes = 0;
  try { vezes = Number(sessionStorage.getItem(recargas) || '0') + 1; sessionStorage.setItem(recargas, String(vezes)); } catch { /* sem armazenamento */ }
  try {
    // Com a rede presa (D260) a pergunta não teria resposta e o botão não faria nada: em 5 s recarrega assim mesmo.
    const r = await fetch(location.href, { headers: { Accept: 'text/html' }, redirect: 'manual', cache: 'no-store', credentials: 'same-origin', signal: AbortSignal.timeout?.(5000) });
    if (r.type === 'opaqueredirect' || r.status === 401 || r.status === 403 || vezes > 2) {
      try { sessionStorage.removeItem(recargas); } catch { /* sem armazenamento */ }
      location.replace('/profissional/?gestao=entrar'); // o mesmo destino de quem chega sem sessão (RaizDaGestao.DestinoSemSessao)
      return;
    }
  } catch { /* sem rede: o recarregar mostra o erro do próprio navegador */ }
  location.reload();
};
for (const id of ['reconexao-recarregar', 'erro-da-tela-recarregar'])
  document.getElementById(id)?.addEventListener('click', recarregarAGestao);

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
  let ultimaDigitacao = 0;
  let sessaoEncerrada = false;
  window.gestaoWeb.sessaoEncerrada = destino => {
    sessaoEncerrada = true;
    formularioAlterado = null;
    location.replace(destino);
  };
  document.addEventListener('input', e => {
    const modal = e.target && e.target.closest ? e.target.closest('.modal') : null;
    if (modal) { formularioAlterado = modal; ultimaDigitacao = Date.now(); }
  }, true);
  // Trabalho que se perde ao sair: formulário (Modal) alterado e ainda aberto, ou uma tela que se
  // marcou com data-nao-salvo (a prévia pronta da importação, G17-D1).
  window.gestaoWeb.trabalhoPendente = () => {
    if (sessaoEncerrada) return false;
    if (formularioAlterado && !formularioAlterado.isConnected) formularioAlterado = null;
    // Homologação de 21/12/2026: o formulário que grava sem fechar (Termos, Campos do prontuário, Cobertura) diz
    // o que falta gravar em data-alterado. "nao" depois do Salvar desliga a pergunta; o segundo e meio de folga
    // cobre o F5 dado antes de o servidor redesenhar o que acabou de ser digitado.
    if (formularioAlterado && formularioAlterado.dataset.alterado === 'nao' && Date.now() - ultimaDigitacao > 1500) formularioAlterado = null;
    // Clínico R1-D17: a evolução da sessão (fora de Modal) marca a página com data-nao-gravado="sim".
    return !!formularioAlterado || !!document.querySelector('[data-nao-salvo], [data-nao-gravado="sim"], .modal[data-alterado="sim"]');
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

  // D146 (homologação do PR 108, F8.2): o botão que abriu pode sumir com o que o formulário gravou (o "Fechar
  // sessão" sai da linha quando a sessão fecha), às vezes no desenho seguinte ao que fecha o formulário. Aí o foco
  // fica na MESMA linha da lista, no último controle dela (o "⋯"), e o próximo Tab segue para a linha seguinte.
  // D267 (homologação do PR 112): o botão da Agenda se desliga enquanto a leitura corre, ANTES de a janela abrir. O foco
  // já caiu no vazio e a janela não sabe de onde veio: vale o último controle usado fora dela. Na volta, se ele ainda
  // está desligado, o foco espera no "⋯" da linha e volta a ele quando liga; se a linha saiu da lista, vai à seguinte.
  const focaveis = 'button:not([disabled]), a[href], input:not([disabled]):not([type=hidden]), select:not([disabled]), [tabindex]:not([tabindex="-1"])';
  const semFoco = () => {
    const atual = document.activeElement;
    return !atual || atual === document.body || atual.disabled === true;
  };
  const podeFocar = controle => controle.isConnected && !controle.disabled;
  const flutuante = el => el.closest('.modal, .menu-contexto, .rd-menu-lista, .kpi-menu-lista');
  const registrar = botao => {
    const linha = botao.closest('tr, li, [role=row]');
    return { botao, linha, seguinte: linha && linha.nextElementSibling };
  };
  let ultimo = null; // { botao, linha, seguinte }: o último controle usado na página
  let origem = null; // o mesmo, e a janela que ele abriu
  let devolvido = null; // o mesmo, vigiado por um instante; `espera` é o "⋯" que segura o foco enquanto o botão não liga
  const naLinha = linha => {
    const opcoes = linha && linha.isConnected ? [...linha.querySelectorAll(focaveis)] : [];
    const fim = opcoes[opcoes.length - 1] || null;
    if (fim) fim.focus();
    return fim;
  };
  let devolvendo = false;
  const devolver = de => {
    de.espera = null;
    devolvendo = true;
    if (podeFocar(de.botao)) de.botao.focus();
    else de.espera = naLinha(de.linha) || naLinha(de.seguinte);
    devolvendo = false;
  };
  document.addEventListener('click', e => {
    if (!e.target || !e.target.closest || flutuante(e.target)) return;
    const controle = e.target.closest(focaveis);
    ultimo = controle ? registrar(controle) : null;
    devolvido = null;
  }, true);
  document.addEventListener('focusin', e => {
    if (!e.target || !e.target.closest) return;
    if (!devolvendo) devolvido = null; // a pessoa andou: ninguém puxa o foco de volta
    const modal = e.target.closest('.modal');
    if (!modal) {
      if (!flutuante(e.target)) ultimo = registrar(e.target);
      return;
    }
    if (origem && origem.modal === modal) return;
    const antes = e.relatedTarget;
    if (antes && antes.closest('.modal')) return;
    if (antes && !flutuante(antes)) origem = { modal, ...registrar(antes) };
    else if (ultimo && document.querySelectorAll('.modal').length === 1) origem = { modal, ...ultimo };
  });
  new MutationObserver(() => {
    if (devolvido && Date.now() > devolvido.ate) devolvido = null;
    if (devolvido) {
      const esperando = devolvido.espera && devolvido.espera === document.activeElement && podeFocar(devolvido.botao);
      if (esperando || semFoco()) devolver(devolvido);
    }
    if (!origem || origem.modal.isConnected) return;
    const de = origem;
    origem = null;
    if (!semFoco()) return;
    devolvido = { ...de, ate: Date.now() + 5000 };
    devolver(devolvido);
  }).observe(document.body, { childList: true, subtree: true, attributes: true, attributeFilter: ['disabled'] });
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
    // Só o campo em que a pessoa escreve: o reenvio da reconexão (D71, abaixo) dispara 'input' em campo sem foco.
    if (!limite(e.target) || e.target !== document.activeElement) return;
    if (e.inputType !== 'insertFromPaste') cortado = 0;
    mostrar(e.target);
  }, true);
  document.addEventListener('focusout', e => { if (e.target === campoAtual) esconder(); }, true);
  window.addEventListener('scroll', () => { if (campoAtual) mostrar(campoAtual); }, true);
})();

// D71 (homologação do PR 108, 19/12/2026, #246): depois de uma queda, o formulário mostrava campos que o
// servidor não tinha recebido e gravava sem eles ("Paciente cadastrado." sem o nascimento e a modalidade).
// O Blazor leva o valor de um campo no 'input' ou no 'change'. O que muda com a conexão caída — também nos
// segundos antes de o aviso aparecer, quando a mensagem sai e se perde no caminho — fica na tela e não chega
// ao servidor. Por isso, para cada campo, fica guardado o último envio que o servidor ainda não respondeu
// (e tudo o que muda com o aviso na tela); na volta, esses eventos são disparados de novo, na ordem, ANTES
// de o aviso sair. O Blazor relê o valor da tela, e reenviar um valor que já tinha chegado não muda nada.
// Clique não se repete (um Marcar em dobro é pior que um perdido): o clique feito com o aviso na tela não
// sai, e o que saiu sem resposta e não mudou nada na tela até a volta ganha o aviso para clicar de novo.
// Quem entrega a reconexão do Blazor a este objeto é o inicio-da-gestao.js.
(() => {
  const naoEhCampo = ['file', 'button', 'submit', 'reset', 'image', 'hidden'];
  // D171: o editor da evolução (editor-texto-clinico.js) é um contenteditable, e o que se digitava nele durante
  // a queda ficava fora da fila. Ele também é campo: o clique dentro dele (também num <b> ou <i> do texto) não é
  // barrado, e o 'input' que a volta redispara faz o editor reenviar AGORA o que o servidor não confirmou — pela
  // sequência dele (D155), uma vez só, sem esperar o relógio de reenvio do editor.
  const campo = el => el instanceof HTMLSelectElement || el instanceof HTMLTextAreaElement
    || (el instanceof HTMLInputElement && !naoEhCampo.includes(el.type))
    || (el instanceof Element && !!el.closest('[contenteditable="true"]'));
  // O que não é a tela: a caixa de reconexão, os avisos desta queda e o contador de letras (acima).
  const doAviso = no => {
    const el = no && (no.nodeType === 1 ? no : no.parentElement);
    return !!(el && el.closest('#components-reconnect-modal, .aviso-da-queda, .limite-de-texto'));
  };
  let caido = false, rastreando = false, despachou = false, sequencia = 0;
  let perdeuClique = false, barrouNoSilencio = false, mudouNaQueda = false, ultimaMudanca = 0;
  const pendentes = new Map(); // campo → { input: n, change: n }: o último envio de cada tipo ainda sem resposta
  const cliques = new Set(); // { alvo, lugar, mudou }: clique que saiu e o servidor ainda não respondeu
  const marcar = (el, tipo) => {
    const p = pendentes.get(el) || {};
    p[tipo] = ++sequencia;
    pendentes.set(el, p);
    return p[tipo];
  };

  // Mudou algo no lugar do clique depois dele (fora dos avisos)? Então o servidor respondeu a ele, mesmo que a
  // resposta da chamada tenha se perdido na queda: o redesenho que não chegou é reenviado na volta.
  // D192 (homologação do PR 112): o lugar é a janela em que o botão está ou, fora de janela, a tela dele. O
  // resto da moldura muda sozinho (o chat da equipe redesenha a cada 4 s, o sino conta) e não responde ao
  // clique: contado, ele apagava o aviso do Salvar perdido. Também respondem um aviso novo da pilha
  // ("Paciente cadastrado.") e o lugar que saiu da tela (a janela fechou).
  const lugarDo = alvo => alvo.closest('.modal, [role="dialog"]') || alvo.closest('.palco-tela') || document.body;
  const avisoNovo = n => n.nodeType === 1 && n.matches('.notificacao') && !n.matches('.aviso-da-queda');
  const observador = new MutationObserver(registros => {
    const daTela = r => r.type === 'childList' ? [...r.addedNodes, ...r.removedNodes].some(n => !doAviso(n)) : !doAviso(r.target);
    const naTela = registros.filter(daTela);
    if (!naTela.length) return;
    const aviso = naTela.some(r => r.type === 'childList' && [...r.addedNodes].some(avisoNovo));
    cliques.forEach(c => {
      if (!c.mudou) c.mudou = aviso || !c.lugar.isConnected || naTela.some(r => c.lugar.contains(r.target));
    });
  });

  // Letra perdida ao digitar depressa (homologação da nova Gestão, 21/12/2026: "Teste da nova Gestão" gravou
  // "Teste da nova Gestã"). O desenho de cada letra troca o endereço do evento no servidor; a letra que sai logo
  // antes de o desenho anterior chegar vai ao endereço velho, e o servidor a recusa sem dizer nada na tela. Se foi
  // a última, o campo mostra o texto inteiro e o servidor guarda o de antes. Recusou e ninguém mudou o campo
  // depois: o evento sai de novo, já no endereço novo, e o Blazor relê o valor da tela. Três vezes no máximo.
  // A ORDEM das teclas é garantida no servidor (FilaDaConexao, SessaoDaConexao.cs); isto cobre a que foi recusada.
  const ultimos = new WeakMap(); // campo → { input: evento, change: evento }: o último de cada tipo que saiu
  let repetindo = null;
  const lembrar = (alvo, e) => {
    const u = ultimos.get(alvo) || {};
    if (u[e.type] === e) return;
    u[e.type] = e;
    e.repeticao = repetindo || 0;
    ultimos.set(alvo, u);
  };
  const repetirRecusado = (alvo, e) => {
    if (e.recusado) return; // o mesmo evento pode ir ao campo e à moldura do formulário: repete uma vez só
    e.recusado = true;
    if (e.repeticao >= 3) return;
    setTimeout(() => {
      if (caido || !alvo.isConnected || ultimos.get(alvo)[e.type] !== e) return;
      repetindo = e.repeticao + 1;
      try { alvo.dispatchEvent(new Event(e.type, { bubbles: true })); } finally { repetindo = null; }
    }, 40);
  };

  const soltarClique = clique => { cliques.delete(clique); if (!cliques.size) observador.disconnect(); };

  // Cada evento que o Blazor manda ao servidor passa pelo DispatchEventAsync de um DotNetObject do
  // blazor.web.js; a resposta dele é o servidor dizendo que recebeu e tratou o evento.
  const ligarRastreio = () => {
    const prototipo = window.DotNet && window.DotNet.DotNetObject && window.DotNet.DotNetObject.prototype;
    if (rastreando || !prototipo || typeof prototipo.invokeMethodAsync !== 'function') return;
    const original = prototipo.invokeMethodAsync;
    prototipo.invokeMethodAsync = function (metodo, ...argumentos) {
      const e = metodo === 'DispatchEventAsync' ? window.event : null;
      const alvo = e && e.target;
      let respondeu = null, recusou = null;
      if (alvo && (e.type === 'input' || e.type === 'change') && campo(alvo)) {
        despachou = true;
        const tipo = e.type, n = marcar(alvo, tipo);
        lembrar(alvo, e);
        recusou = () => repetirRecusado(alvo, e);
        respondeu = () => {
          const p = pendentes.get(alvo);
          if (!p || p[tipo] !== n) return;
          delete p[tipo];
          if (!p.input && !p.change) pendentes.delete(alvo);
        };
      } else if (alvo && (e.type === 'click' || e.type === 'submit') && !campo(alvo) && !doAviso(alvo)) {
        const clique = { alvo, lugar: lugarDo(alvo), mudou: false };
        cliques.add(clique);
        observador.observe(document.body, { childList: true, subtree: true, attributes: true, characterData: true });
        respondeu = () => soltarClique(clique);
        // O clique não se repete sozinho: só o aviso, e só se nada mudou na tela.
        recusou = () => {
          if (caido || !cliques.has(clique)) return;
          soltarClique(clique);
          if (!clique.mudou && alvo.isConnected) avisar('O clique não chegou. Clique de novo.');
        };
      }
      const resposta = original.call(this, metodo, ...argumentos);
      if (respondeu) contarSilencio(resposta);
      if (respondeu) Promise.resolve(resposta).then(respondeu, () => { if (!caido) recusou(); /* sem resposta na queda: a volta decide */ });
      return resposta;
    };
    rastreando = true;
  };

  const mudanca = e => {
    if (!campo(e.target) || doAviso(e.target)) return;
    ultimaMudanca = Date.now();
    if (!caido) return;
    marcar(e.target, e.type);
    mudouNaQueda = true;
  };
  window.addEventListener('input', mudanca, true);
  window.addEventListener('change', mudanca, true);
  // Com o aviso na tela, o clique (o Enter num botão atrás dele, ou o Enter que salva o formulário) não sai.
  window.addEventListener('click', e => {
    if (!(caido || avisoDoSilencio) || doAviso(e.target) || campo(e.target)) return;
    e.preventDefault();
    e.stopImmediatePropagation();
    if (caido) perdeuClique = true;
    // Com o servidor mudo (D260), um clique anterior pode estar a caminho e ainda valer: mandar clicar de novo
    // faria a mesma coisa duas vezes. O aviso só vem quando não há nenhum esperando.
    else if (!cliques.size) barrouNoSilencio = true;
  }, true);

  const reenviar = () => {
    const fila = [];
    pendentes.forEach((p, el) => { for (const tipo of ['input', 'change']) if (p[tipo]) fila.push({ el, tipo, n: p[tipo] }); });
    pendentes.clear();
    fila.sort((a, b) => a.n - b.n);
    const enviados = new Set();
    for (const { el, tipo } of fila) {
      if (!el.isConnected) continue;
      despachou = false;
      el.dispatchEvent(new Event(tipo, { bubbles: true }));
      if (despachou) enviados.add(el);
    }
    return [...enviados];
  };

  // O aviso tem a cara das notificações das telas (PilhaDeNotificacoes, tom de erro) e entra na mesma pilha.
  const pilhaDeAvisos = () => {
    let pilha = document.querySelector('.notificacoes');
    if (!pilha) {
      pilha = document.createElement('div');
      pilha.className = 'notificacoes';
      document.body.append(pilha);
    }
    return pilha;
  };
  const criarAviso = (texto, botao) => {
    const aviso = document.createElement('div');
    aviso.className = 'notificacao erro aviso-da-queda';
    aviso.setAttribute('role', 'alert');
    aviso.innerHTML = '<svg class="icone" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true" focusable="false"><circle cx="12" cy="12" r="9"/><path d="M12 8v5M12 16h.01"/></svg>'
      + '<span></span>' + botao;
    aviso.querySelector('span').textContent = texto;
    return aviso;
  };
  const avisar = texto => {
    const pilha = pilhaDeAvisos();
    if ([...pilha.querySelectorAll('.aviso-da-queda span')].some(s => s.textContent === texto)) return;
    const aviso = criarAviso(texto, '<button type="button" class="fechar" aria-label="Fechar">×</button>');
    const fechar = () => aviso.remove();
    aviso.querySelector('.fechar').addEventListener('click', fechar);
    setTimeout(fechar, 8000); // o tempo da notificação de erro das telas (Notificacoes.Erro)
    pilha.append(aviso);
  };

  // D260 (homologação do PR 112, 23/12/2026): a rede às vezes prende a mensagem sem derrubar a conexão. No long
  // polling (o túnel do D14) o SignalR não mede silêncio e um pedido preso espera até 100 s: a tela ficou 3 minutos
  // sem responder a clique nenhum e sem aviso. Quem mede é a tela, a partir de cada evento que saiu:
  //   - 5 s sem resposta: pergunta ao servidor (SinalDeVida.cs), pela mesma fila dos eventos. Se ele responde, o
  //     que falta é uma gravação demorada, e não há aviso;
  //   - 10 s: o aviso fica até a resposta chegar. Os cliques não saem, porque a fila presa entregaria todos depois;
  //   - 30 s: fecha a conexão presa, uma vez, e a volta é a da queda: reenvia o que se digitou e redesenha a tela.
  const PERGUNTAR = 5000, AVISAR = 10000, RECONECTAR = 30000, ACOMPANHAR = 60000;
  const esperas = new Set(); // { saiu, desde }: evento sem resposta; `desde` recomeça a cada sinal de vida
  let relogioDoSilencio = 0, ultimaBatida = 0, perguntou = false, fechouPresa = false, avisoDoSilencio = null;
  const tirarAvisoDoSilencio = () => { avisoDoSilencio?.remove(); avisoDoSilencio = null; };
  const servidorRespondeu = saiu => {
    if (caido || fechouPresa) return; // resposta atrasada da conexão que já foi fechada: quem decide é a volta
    const agora = Date.now();
    // As mensagens chegam na ordem em que saíram: a resposta a uma mostra que as de antes também chegaram.
    esperas.forEach(e => {
      if (e.saiu > saiu) return;
      if (agora - e.saiu > ACOMPANHAR) esperas.delete(e); else e.desde = agora;
    });
    perguntou = false;
    if (!avisoDoSilencio) return;
    tirarAvisoDoSilencio();
    if (barrouNoSilencio) avisar('O clique não chegou. Clique de novo.');
    barrouNoSilencio = false;
  };
  const perguntar = () => {
    perguntou = true;
    const saiu = Date.now();
    const chegou = () => servidorRespondeu(saiu); // a recusa também vem do servidor: ele está vivo
    try { window.DotNet.invokeMethodAsync('Clinica.Gestao.Web', 'Aqui').then(chegou, chegou); }
    catch { esperas.clear(); /* sem como perguntar, uma gravação demorada passaria por silêncio */ }
  };
  const mostrarAvisoDoSilencio = () => {
    if (!avisoDoSilencio) {
      avisoDoSilencio = criarAviso('O servidor não está respondendo. Aguarde ou recarregue a página.', '<button type="button" class="acao">Recarregar</button>');
      avisoDoSilencio.querySelector('.acao').addEventListener('click', recarregarAGestao);
    }
    if (!avisoDoSilencio.isConnected) pilhaDeAvisos().append(avisoDoSilencio);
  };
  const medirSilencio = () => {
    const agora = Date.now(), pulou = agora - ultimaBatida > PERGUNTAR;
    ultimaBatida = agora;
    // O circuito que caiu por erro já tem a caixa dele, com o mesmo botão (blazor-error-ui, D110 e D144).
    const parouPorErro = document.getElementById('blazor-error-ui')?.style.display === 'block';
    if (caido || parouPorErro || !esperas.size) {
      clearInterval(relogioDoSilencio);
      relogioDoSilencio = 0;
      esperas.clear();
      tirarAvisoDoSilencio();
      return;
    }
    // O computador dormiu ou a aba ficou em segundo plano: esse tempo ninguém mediu, a conta recomeça.
    if (pulou) { esperas.forEach(e => { e.desde = agora; }); return; }
    const calado = agora - Math.min(...[...esperas].map(e => e.desde));
    if (calado >= PERGUNTAR && !perguntou) perguntar();
    if (calado >= AVISAR) mostrarAvisoDoSilencio();
    if (calado >= RECONECTAR && !fechouPresa) {
      fechouPresa = true;
      window.Blazor._internal?.forceCloseConnection?.();
    }
  };
  const contarSilencio = resposta => {
    const espera = { saiu: Date.now(), desde: Date.now() };
    esperas.add(espera);
    if (!relogioDoSilencio) {
      ultimaBatida = Date.now();
      relogioDoSilencio = setInterval(medirSilencio, 1000);
    }
    const chegou = () => { esperas.delete(espera); servidorRespondeu(espera.saiu); };
    Promise.resolve(resposta).then(chegou, chegou);
  };
  const recomecarSilencio = () => {
    esperas.clear();
    perguntou = fechouPresa = false;
    tirarAvisoDoSilencio();
  };

  // D17 (homologação do PR 108, #223): o Sair ficava em "Tentando reconectar…" com a tela à vista. No long
  // polling (o túnel do D14), revogar a sessão dentro do circuito fazia a ida seguinte do Blazor voltar 401 e o
  // aviso de saída se perdia. Agora a sessão é encerrada por um pedido próprio (POST sair, na porta da gestão) e
  // a aba vai ao login pela resposta dele. 401 também é saída: a sessão já tinha acabado (o Sair noutra aba).
  // Falhou a rede ou o banco: a sessão continua aberta, e a tela diz isso. Quem chama é a raiz (RaizDaGestao.SairAsync).
  const destinoAoEncerrar = '/profissional/?gestao=encerrada'; // RaizDaGestao.DestinoAoEncerrar
  let saindo = false, quedaAoSair = null, vigia = 0;
  // A sessão acabou com a aba aberta (Sair noutra aba, usuário desativado) e a conexão caiu por isso: no long
  // polling o aviso do servidor não chega, e a reconexão insistiria por minutos numa sessão que não existe mais.
  // Com a caixa na tela, a aba pergunta ao servidor; 401 é sessão encerrada. Sem rede, ou com o servidor fora,
  // a pergunta falha e a reconexão segue como sempre.
  const vigiarSessao = () => {
    if (vigia) return;
    const perguntar = () => fetch('sessao', { credentials: 'same-origin', cache: 'no-store' })
      .then(r => { if (r.status === 401 && caido && !saindo) window.gestaoWeb.sessaoEncerrada(destinoAoEncerrar); })
      .catch(() => { /* sem rede: a reconexão segue */ });
    vigia = setInterval(() => {
      if (caido) { perguntar(); return; }
      clearInterval(vigia);
      vigia = 0;
    }, 5000);
    perguntar();
  };
  const cair = (opcoes, erro) => {
    vigiarSessao();
    return window.Blazor.defaultReconnectionHandler.onConnectionDown(opcoes, erro);
  };
  window.gestaoWeb.sair = (destino, fraseFalhou) => {
    if (saindo) return;
    saindo = true;
    fetch('sair', { method: 'POST', credentials: 'same-origin', cache: 'no-store' })
      .then(r => {
        if (r.status === 204 || r.status === 401) { window.gestaoWeb.sessaoEncerrada(destino); return; }
        throw new Error('Sair recusado: ' + r.status);
      })
      .catch(() => {
        saindo = false;
        avisar(fraseFalhou);
        // A conexão caiu enquanto o Sair estava a caminho: a caixa de reconexão que ficou guardada aparece agora.
        if (quedaAoSair && caido) cair(...quedaAoSair);
        quedaAoSair = null;
      });
  };

  window.gestaoWeb.reconexao = () => {
    ligarRastreio();
    // Sem o rastreio (um blazor.web.js diferente), a caixa não promete o reenvio que não vai acontecer.
    const tentando = document.querySelector('#components-reconnect-modal .reconexao-tentando');
    if (!rastreando && tentando) tentando.textContent = 'Tentando reconectar… Quando voltar, confira o que você preencheu antes de salvar.';
    const padrao = () => window.Blazor.defaultReconnectionHandler;
    return {
      onConnectionDown(opcoes, erro) {
        caido = true;
        recomecarSilencio(); // a caixa de reconexão toma o lugar do aviso
        // Com o Sair a caminho, a queda é a própria sessão acabando: a aba já vai ao login, sem a caixa.
        if (saindo) { quedaAoSair = [opcoes, erro]; return; }
        return cair(opcoes, erro);
      },
      onConnectionUp() {
        // O veredito do clique vem ANTES do reenvio: o que o reenvio redesenha não é resposta ao clique.
        const cliquePerdido = perdeuClique || barrouNoSilencio || [...cliques].some(c => !c.mudou && c.alvo.isConnected);
        cliques.clear();
        observador.disconnect();
        perdeuClique = barrouNoSilencio = false;
        caido = false;
        quedaAoSair = null;
        const enviados = reenviar();
        const mudou = mudouNaQueda || Date.now() - ultimaMudanca < 30000;
        mudouNaQueda = false;
        padrao().onConnectionUp();
        if (cliquePerdido) avisar('A conexão caiu e o clique não chegou. Clique de novo.');
        setTimeout(() => {
          if (caido) return; // caiu de novo: o que ficou sem resposta vai na próxima volta
          const semResposta = enviados.some(el => el.isConnected && pendentes.has(el));
          const semRastreio = !rastreando && mudou && window.gestaoWeb.trabalhoPendente();
          if (semResposta || semRastreio) avisar('A conexão caiu enquanto você preenchia. Confira os campos antes de salvar.');
        }, 5000);
      }
    };
  };
})();

// Assinatura digital NA GESTÃO (nov/2026). Autorização expressa do dono em 24/11/2026 — "Autorizo, na Gestão"
// (docs/safeid-congelado.md). O MOTOR não muda: este arquivo fala com as MESMAS rotas da API do portal que o
// Consultório usa (clinica-site, portal/profissional/safeid.js e a1.js), na MESMA ordem, com a mesma sessão (o cookie
// do portal vale em /gestao, mesma origem) e o mesmo CSRF (/api/sessao):
//   SafeID: POST /api/clinico/atendimentos/0/documento/{id}/safeid → página da Safeweb NA MESMA ABA (sem pop-up: o
//           Safari do iPhone bloqueia janela aberta depois de um await) → /safeid/retorno → /profissional/?assinatura=
//           → (o portal devolve à gestão) /gestao/?assinatura= → GET /api/clinico/safeid/{id} → "Assinar e arquivar"
//           (confirmação explícita) → POST /api/clinico/safeid/{id}/concluir.
//   A1:     POST /api/clinico/atendimentos/0/documento/{id}/a1 → senha → POST /api/clinico/a1/{id}/assinar.
// Agenda 0 = o documento pela ficha (já emitido, com ou sem atendimento), a mesma porta da ficha do Consultório.
(() => {
  'use strict';
  const SAFEWEB = ['pscsafeweb.safewebpss.com.br', 'pscsafeweb-homologacao.safewebpss.com.br'];
  // A marca de "esta autorização começou na gestão": o portal a lê para devolver a pessoa a /gestao.
  const MARCA = 'gestao-assinatura-safeid';
  // A autorização EM ANDAMENTO (dez/2026, laudo 2026/0535): o atalho do portal na tela inicial do iPhone (e o navegador
  // embutido de outros apps) é recarregado pelo iOS na volta do app SafeID — a aba nova perde o sessionStorage e a volta
  // da Safeweb (?assinatura=) às vezes nem chega. A marca abaixo fica no localStorage (sobrevive ao recarregar), só com o
  // identificador opaco e o instante de início, e vale 5 minutos, o
  // mesmo prazo da autorização no servidor. Ao reabrir, a gestão retoma por ela; a assinatura continua exigindo a
  // sessão original e a confirmação explícita "Assinar e arquivar".
  const PENDENTE = 'safeid-pendente';
  const PRAZO_PENDENTE = 5 * 60 * 1000;
  const guardarPendente = p => { try { localStorage.setItem(PENDENTE, JSON.stringify(p)); } catch { /* sem armazenamento */ } };
  const esquecerPendente = () => { try { localStorage.removeItem(PENDENTE); } catch { /* nada */ } };
  function lerPendente() {
    try {
      const p = JSON.parse(localStorage.getItem(PENDENTE) || 'null');
      if (p && typeof p.id === 'string' && Number(p.em) <= Date.now() && Date.now() - Number(p.em) < PRAZO_PENDENTE) return p;
      if (p) localStorage.removeItem(PENDENTE);
    } catch { /* nada */ }
    return null;
  }
  // iPhone/iPad (o iPadOS se apresenta como Mac com toque): o PDF embutido em iframe fica em branco no atalho da tela
  // inicial e nos navegadores embutidos.
  const ios = /iP(hone|od|ad)/.test(navigator.userAgent) || (navigator.platform === 'MacIntel' && navigator.maxTouchPoints > 1);
  let retomando = false;
  let csrf = null;

  // O diálogo usa os tokens do design system (clinica.css) e os botões da casa (.botao, .primario).
  const estilo = document.createElement('style');
  estilo.textContent = `dialog.assinatura-gestao{max-width:min(34rem,calc(100vw - 2*var(--space-4)));border:1px solid var(--borda);border-radius:var(--radius-control);background:var(--superficie);color:var(--texto-primario);padding:var(--space-6)}
dialog.assinatura-gestao::backdrop{background:rgba(0,0,0,.35)}
dialog.assinatura-gestao h2{margin:0 0 var(--space-3)}
dialog.assinatura-gestao .ag-corpo p{margin:0 0 var(--space-3)}
dialog.assinatura-gestao .ag-alergias,dialog.assinatura-gestao .ag-atencao{color:var(--texto-secundario)}
dialog.assinatura-gestao .ag-campo{display:flex;flex-direction:column;gap:var(--space-1);margin:var(--space-2) 0}
dialog.assinatura-gestao .ag-campo input{padding:var(--space-2);border:1px solid var(--borda);border-radius:var(--radius-control);font:inherit}
dialog.assinatura-gestao .ag-check{display:flex;gap:var(--space-2);align-items:flex-start;margin:var(--space-3) 0}
dialog.assinatura-gestao .ag-erro{color:var(--erro-texto);min-height:1em;margin:var(--space-2) 0}
dialog.assinatura-gestao .ag-acoes{display:flex;flex-wrap:wrap;gap:var(--space-2);justify-content:flex-end}`;
  document.head.append(estilo);

  const esc = t => String(t ?? '').replace(/[&<>"']/g, c => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' })[c]);

  async function api(caminho, corpo) {
    let r;
    try {
      r = await fetch('/api' + caminho, {
        method: corpo === undefined ? 'GET' : 'POST', credentials: 'same-origin', cache: 'no-store',
        headers: corpo === undefined ? {} : { 'Content-Type': 'application/json', 'X-CSRF-TOKEN': csrf || '' },
        body: corpo === undefined ? undefined : JSON.stringify(corpo)
      });
    } catch { throw new Error('Não foi possível falar com o portal. Confira a conexão e tente de novo.'); }
    const dados = r.status === 204 ? null : await r.json().catch(() => null);
    if (!r.ok) {
      const falha = new Error(dados?.erro || (r.status === 401 || r.status === 403
        ? 'Sua sessão do portal não permite assinar agora. Entre de novo no portal e tente outra vez.'
        : r.status === 429 ? 'Aguarde um minuto antes de tentar novamente.' : 'Não foi possível concluir. Tente novamente.'));
      falha.status = r.status; throw falha;
    }
    return dados;
  }
  const renovarCsrf = async () => { csrf = (await api('/sessao')).csrf; };

  // A ATIVIDADE CLÍNICA (25/11/2026). A API só abre o prontuário e a assinatura para a sessão com uso HUMANO nos
  // últimos 15 minutos (AtendimentoTabletService.AutorizarAsync, AtividadeClinicaEm), e só o ping explícito de toque ou
  // tecla renova esse prazo (POST /api/clinico/atividade). O Consultório faz esse ping; a gestão não fazia — quem
  // entrava pelo portal e usava a gestão por mais de 15 minutos tinha TODA rota clínica recusada (401), e a tela dizia
  // "não habilitada". Aqui a gestão faz o MESMO ping, pela MESMA regra: só depois de toque ou tecla, no máximo a cada
  // 45 s. Nada afrouxa: depois de 15 minutos SEM uso o ping também é recusado e é preciso entrar de novo, como no
  // Consultório. Recusado uma vez, ele para de tentar até a página recarregar (um 401 a cada toque não ajuda ninguém).
  const PING_MS = 45000;
  // Rodada 2 (R8-D9): quem não abre prontuário (a recepção) não faz o ping — era um 401 por página aberta. A marca
  // vem da página (App.razor, data-clinico), pela mesma permissão da rota.
  let ultimoPing = 0, pingEmCurso = null, clinicoFechado = document.body?.dataset.clinico !== '1';
  function renovarAtividade() {
    if (clinicoFechado || pingEmCurso || Date.now() - ultimoPing < PING_MS) return pingEmCurso;
    ultimoPing = Date.now();
    pingEmCurso = (async () => {
      if (!csrf) await renovarCsrf();
      try { await api('/clinico/atividade', {}); }
      catch (e) {
        if (e.status !== 400) throw e;
        await renovarCsrf(); await api('/clinico/atividade', {}); // o CSRF da aba envelheceu: uma nova tentativa
      }
    })().catch(e => { if (e.status === 401 || e.status === 403) clinicoFechado = true; })
      .finally(() => { pingEmCurso = null; });
    return pingEmCurso;
  }
  for (const tipo of ['pointerdown', 'keydown']) document.addEventListener(tipo, () => { renovarAtividade(); }, { capture: true, passive: true });

  // Por que a assinatura não abre, dito como é (nunca "não habilitada" por um erro). 401 com a sessão do portal ainda
  // válida é o prazo clínico de 15 minutos sem uso; sem ela, a sessão terminou.
  async function motivoDaRecusa(e) {
    if (e.status === 401) {
      const s = await fetch('/api/sessao', { credentials: 'same-origin', cache: 'no-store' }).then(r => r.ok ? r.json() : null).catch(() => null);
      return s?.modo === 'equipe'
        ? 'Por segurança, a assinatura só abre com uso recente: o acesso clínico se fecha depois de 15 minutos sem uso. Saia, entre de novo no portal com sua senha e assine em seguida.'
        : 'Sua sessão do portal terminou. Entre de novo no portal com sua senha e tente outra vez.';
    }
    if (e.status === 403) return 'Este aparelho está no modo paciente ou seu usuário não pode abrir o prontuário. Entre de novo no portal como profissional.';
    return e.status ? `Não foi possível consultar a assinatura agora (erro ${e.status}). Tente de novo em instantes.` : e.message;
  }
  const pdf = documento => `/api/clinico/atendimentos/0/documento/${encodeURIComponent(documento)}/pdf`;

  // Assinou, o PDF ABRE sozinho (nov/2026, o fluxo do receituário em todos os documentos) — NA PÁGINA, numa janela com o
  // PDF embutido (o visualizador do navegador tem imprimir e baixar), e não numa aba nova: pop-up é barrado no Safari
  // do iPhone, e esta tela não abre pop-up nenhum. O PDF vem como blob porque a rota responde como anexo.
  async function mostrarPdf(documento, nome, titulo) {
    const r = await fetch(pdf(documento), { credentials: 'same-origin', cache: 'no-store' });
    if (!r.ok || (r.headers.get('Content-Type') || '').split(';')[0] !== 'application/pdf') return false;
    const blob = await r.blob();
    const url = URL.createObjectURL(blob);
    const arquivo = (nome || 'documento').replace(/[^\w.-]+/g, '-') + '.pdf';
    // No iPhone o PDF embutido sai em branco: lá a janela traz Abrir, Compartilhar e Baixar, nunca uma tela vazia.
    const d = janela(titulo || 'Documento assinado', ios
      ? '<p>O PDF assinado está pronto. Toque em <strong>Abrir PDF</strong> para ver, ou em <strong>Compartilhar</strong> para enviar ou salvar.</p>'
      : `<iframe class="ag-pdf" title="PDF do documento" src="${url}" style="width:100%;height:min(70vh,900px);border:0"></iframe>`);
    d.addEventListener('close', () => URL.revokeObjectURL(url));
    let arquivoPdf = null;
    try { arquivoPdf = new File([blob], arquivo, { type: 'application/pdf' }); } catch { /* navegador sem File */ }
    if (arquivoPdf && navigator.share && navigator.canShare?.({ files: [arquivoPdf] })) botao(d, 'Compartilhar', false, async () => {
      try { await navigator.share({ files: [arquivoPdf], title: arquivo }); }
      catch (e) { if (e?.name !== 'AbortError') throw new Error('Não foi possível compartilhar agora. Use Abrir PDF.'); }
    });
    if (ios) botao(d, 'Abrir PDF', false, async () => { location.assign(pdf(documento)); });
    botao(d, 'Baixar PDF', false, async () => {
      const a = document.createElement('a'); a.href = url; a.download = arquivo; document.body.appendChild(a); a.click(); a.remove();
    });
    botao(d, 'Fechar', true, async () => d.close());
    return true;
  }


  function janela(titulo, html) {
    const d = document.createElement('dialog');
    d.className = 'assinatura-gestao';
    d.setAttribute('aria-labelledby', 'ag-titulo');
    d.innerHTML = `<h2 id="ag-titulo">${esc(titulo)}</h2><div class="ag-corpo">${html}</div><p class="ag-erro" role="alert"></p><div class="ag-acoes"></div>`;
    document.body.append(d);
    d.addEventListener('close', () => d.remove());
    d.showModal();
    return d;
  }
  function botao(d, texto, primario, acao) {
    const b = document.createElement('button');
    b.type = 'button'; b.className = 'botao' + (primario ? ' primario' : ''); b.textContent = texto;
    b.onclick = async () => {
      const erro = d.querySelector('.ag-erro'); erro.textContent = '';
      d.querySelectorAll('.ag-acoes button').forEach(x => x.disabled = true);
      try { await renovarAtividade(); await acao(); }
      catch (e) { erro.textContent = e.status === 401 || e.status === 403 ? await motivoDaRecusa(e) : e.message; }
      finally { if (d.isConnected && !d.dataset.saindo) d.querySelectorAll('.ag-acoes button').forEach(x => x.disabled = false); }
    };
    d.querySelector('.ag-acoes').append(b);
    return b;
  }

  /**
   * Abre a assinatura do documento já emitido. Resolve com null (desistiu), {frase, erro} (A1 ou recusa) ou
   * {saiu: true} (a página vai à Safeweb; a volta é retomar()).
   */
  async function assinar(pedido) {
    const documento = Number(pedido?.documento), paciente = Number(pedido?.paciente);
    if (!Number.isSafeInteger(documento) || documento <= 0) return { frase: 'Documento inválido para assinar.', erro: true };
    try {
      await renovarCsrf();
      await renovarAtividade(); // o toque em "Assinar" é uso: o prazo clínico se renova antes da consulta
      // Cada consulta devolve a resposta OU a falha. Só as duas RESPOSTAS dizendo "desligado" são "não habilitada";
      // qualquer falha (sessão, prazo clínico, permissão, servidor) diz o motivo de verdade.
      const consultar = caminho => api(caminho).then(dados => ({ dados }), falha => ({ falha }));
      const safeid = await consultar('/clinico/safeid');
      const a1r = await consultar('/clinico/a1');
      const comSafeId = safeid.dados?.habilitado === true;
      const a1 = a1r.dados;
      const comA1 = a1?.habilitado === true;
      if (!comSafeId && !comA1) {
        const falha = safeid.falha || a1r.falha;
        if (falha) return { frase: await motivoDaRecusa(falha), erro: true };
        return { frase: 'A assinatura digital não está habilitada neste portal.', erro: true };
      }
      let alergias = null;
      if (Number.isSafeInteger(paciente) && paciente > 0) {
        const f = await api(`/posto/pacientes/${paciente}?pagina=0`).catch(() => null);
        alergias = f ? (f.problemas || []).filter(p => p.tipo === 'Alergia' && p.situacao !== 'Descartado').map(p => p.descricao) : null;
      }
      const endereco = await api(`/clinico/atendimentos/0/documento/${documento}/assinatura/endereco`);
      return await new Promise(resolver => abrirEscolha({ documento, numero: pedido.numero, assunto: pedido.assunto, comSafeId, comA1, a1, alergias, endereco, resolver }));
    } catch (e) {
      return { frase: e.message, erro: true };
    }
  }

  function abrirEscolha(c) {
    const explicacao = c.comA1 && c.comSafeId
      ? 'Confira o PDF antes de autorizar e escolha como assinar: com seu certificado A1, informando a senha dele, ou com o SafeID, o certificado em nuvem autorizado pelo celular na página da Safeweb.'
      : c.comSafeId
        ? 'Confira o PDF antes de autorizar. A assinatura será feita com o SafeID: esta página irá à Safeweb para você autorizar no celular e, na volta, pedirá a confirmação final.'
        : 'Confira o PDF antes de autorizar. A assinatura será feita com seu certificado A1.';
    const alergias = c.alergias === null ? 'Confira as alergias na ficha do paciente.'
      : c.alergias.length ? c.alergias.map(esc).join(' · ') : 'Nenhuma cadastrada. Confira com o paciente.';
    const d = janela('Assinar documento', `<p><strong>${esc(c.assunto || ('Documento nº ' + (c.numero || c.documento)))}</strong></p>
      <p>${esc(explicacao)}</p>
      <p><a href="${pdf(c.documento)}" target="_blank" rel="noopener">Conferir o PDF</a></p>
      <p class="ag-alergias"><strong>Alergias no cadastro:</strong> ${alergias}</p>
      <div class="ag-endereco"></div>
      <label class="ag-check"><input type="checkbox" class="ag-revisei"> Conferi o PDF e as alergias deste paciente.</label>`);
    let resolvido = false;
    const responder = v => { if (!resolvido) { resolvido = true; c.resolver(v); } };
    d.addEventListener('close', () => responder(null));
    const revisei = () => { if (!d.querySelector('.ag-revisei').checked) throw new Error('Confirme a revisão antes de continuar.'); };
    const bloqueados = [];

    if (c.endereco?.precisaEndereco) {
      const area = d.querySelector('.ag-endereco');
      area.innerHTML = '<p class="ag-atencao">Falta o endereço residencial do paciente para assinar esta receita. Você pode completá-lo aqui.</p><label class="ag-campo"><span>Endereço residencial do paciente</span><input class="ag-endereco-campo" maxlength="300" autocomplete="off" placeholder="Rua, número, complemento, bairro, cidade e UF"></label>';
      const salvar = document.createElement('button');
      salvar.type = 'button'; salvar.className = 'botao'; salvar.textContent = 'Salvar endereço';
      salvar.onclick = async () => {
        const erro = d.querySelector('.ag-erro'); erro.textContent = '';
        const valor = area.querySelector('input').value.trim();
        if (valor.length < 5) { erro.textContent = 'Informe o endereço residencial completo do paciente.'; return; }
        try {
          await api(`/clinico/atendimentos/0/documento/${c.documento}/assinatura/endereco`, { endereco: valor });
          area.innerHTML = '<p role="status">Endereço salvo no cadastro. Confira o PDF atualizado antes de autorizar a assinatura.</p>';
          d.querySelector('.ag-revisei').checked = false;
          bloqueados.forEach(b => b.hidden = false);
        } catch (e) { erro.textContent = e.message; }
      };
      area.append(salvar);
    }

    if (c.comSafeId) bloqueados.push(botao(d, 'Assinar com SafeID', true, async () => {
      revisei();
      let r;
      try { r = await api(`/clinico/atendimentos/0/documento/${c.documento}/safeid`, { confirmouAlergia: true }); }
      catch (e) {
        // Ficou uma autorização desta sessão pendurada (o iPhone recarregou o atalho na volta do SafeID): em vez de
        // só o erro, a gestão a retoma — quem já autorizou no celular termina a anterior.
        if (e.status === 409) {
          const anterior = await api('/clinico/safeid/pendente');
          if (!anterior?.id) throw e;
          guardarPendente({ id: anterior.id, em: Date.now() });
          responder({ frase: 'Há uma assinatura com SafeID em andamento: continue por ela.', erro: false }); d.close(); await retomar(); return; }
        throw e;
      }
      let url;
      try { url = new URL(r?.url); } catch { throw new Error('Endereço de autorização indisponível.'); }
      if (url.protocol !== 'https:' || !SAFEWEB.includes(url.hostname)) throw new Error('Endereço de autorização indisponível.');
      try { sessionStorage.setItem(MARCA, JSON.stringify({ id: r.id, url: url.href, documento: c.documento, numero: c.numero || null, em: Date.now() })); } catch { /* sem armazenamento: a volta cai no Consultório, que conclui do mesmo jeito */ }
      if (typeof r.id === 'string') guardarPendente({ id: r.id, em: Date.now() });
      d.dataset.saindo = '1'; // a página vai sair: os botões ficam travados (dois toques não pedem duas autorizações)
      responder({ saiu: true });
      // A resposta ao servidor sai antes de a página trocar; a mesma aba vai à Safeweb (sem pop-up).
      setTimeout(() => location.assign(url.href), 150);
    }));
    if (c.comA1) bloqueados.push(botao(d, c.comSafeId ? 'Assinar com A1' : 'Continuar assinatura', !c.comSafeId, async () => {
      revisei();
      if (!c.a1?.cadastrado) throw new Error('Cadastre seu A1 em Meu certificado (no Consultório do portal) antes de assinar.');
      const a = await api(`/clinico/atendimentos/0/documento/${c.documento}/a1`, { confirmouAlergia: true });
      pedirSenhaA1(d, a, responder, c.documento, c.numero);
    }));
    botao(d, 'Cancelar', false, async () => d.close());
    if (c.endereco?.precisaEndereco) bloqueados.forEach(b => b.hidden = true);
  }

  function pedirSenhaA1(d, a, responder, documento, numero) {
    d.querySelector('#ag-titulo').textContent = 'Autorizar assinatura A1';
    d.querySelector('.ag-corpo').innerHTML = `<p><strong>${esc(a.documento)}</strong></p><p>Assinar com o certificado de <strong>${esc(a.titular)}</strong>.</p>
      <label class="ag-campo"><span>Senha do certificado A1</span><input class="ag-senha" type="password" autocomplete="off" maxlength="200"></label>
      <p>A senha será usada somente nesta operação.</p>`;
    d.querySelector('.ag-acoes').replaceChildren();
    botao(d, 'Assinar', true, async () => {
      const campo = d.querySelector('.ag-senha');
      if (!campo.value) throw new Error('Informe a senha do certificado.');
      const pedido = { senha: campo.value }; campo.value = '';
      try {
        await api(`/clinico/a1/${encodeURIComponent(a.id)}/assinar`, pedido);
      } catch (e) {
        throw new Error(e.message + ' Feche esta janela e confira o documento antes de autorizar novamente.');
      } finally { pedido.senha = ''; }
      d.close();
      let abriu = false;
      try { abriu = await mostrarPdf(documento, 'Documento-' + String(numero || documento).replace('/', '-')); } catch { /* fica o "Abrir PDF" da lista */ }
      responder({ frase: abriu ? 'Documento assinado com A1 e arquivado. O PDF foi aberto.' : 'Documento assinado com A1 e arquivado.', erro: false });
    });
    botao(d, 'Cancelar', false, async () => d.close());
    d.querySelector('.ag-senha').focus();
  }

  /**
   * A volta da Safeweb: /gestao/?assinatura=<id>. Confirmação explícita e, então, concluir — como o safeid.js.
   * Sem ?assinatura, retoma pela autorização em andamento guardada nesta aplicação (o iPhone recarregou o atalho na volta
   * do app SafeID): se a Safeweb já devolveu, pede a confirmação; se ainda não, oferece continuar na Safeweb.
   */
  async function retomar() {
    if (retomando || document.querySelector('dialog.assinatura-gestao[open]')) return;
    const u = new URL(location.href), daUrl = u.searchParams.get('assinatura');
    if (daUrl) {
      u.searchParams.delete('assinatura');
      history.replaceState(history.state, '', u.pathname + (u.search || '') + u.hash);
    }
    const pendente = lerPendente();
    const id = daUrl || pendente?.id;
    if (!id) return;
    retomando = true;
    let marca = null;
    try { marca = JSON.parse(sessionStorage.getItem(MARCA) || 'null'); sessionStorage.removeItem(MARCA); } catch { /* nada */ }
    if (!marca && pendente?.id === id) marca = pendente;
    const aviso = (titulo, texto, documento) => {
      const d = janela(titulo, `<p>${esc(texto)}</p>${documento ? `<p><a href="${pdf(documento)}" target="_blank" rel="noopener">Abrir o PDF do documento</a></p>` : ''}`);
      botao(d, 'Fechar', true, async () => d.close());
    };
    try {
      await renovarCsrf();
      let a;
      try { a = await api('/clinico/safeid/' + encodeURIComponent(id)); }
      catch (e) {
        // Autorização vencida (5 min) ou de outra sessão: a marca guardada some; só a volta pela URL merece o aviso.
        if ([404,410].includes(e.status)) { esquecerPendente(); aviso('Autorização indisponível', 'A autorização expirou ou não pertence a esta sessão. Confira o documento antes de tentar de novo.'); return; }
        throw e;
      }
      function oferecerCancelamento(d) {
        botao(d, 'Cancelar autorização', false, async () => {
          await api('/clinico/safeid/' + encodeURIComponent(id) + '/cancelar', {});
          esquecerPendente();
          d.close();
          aviso('Autorização cancelada', 'O documento permanece sem assinatura.');
        });
      }
      const nome = 'Documento nº ' + (marca?.documento === a.documento && marca?.numero ? marca.numero : a.documento);
      if (a.situacao === 'concluido') { esquecerPendente(); aviso('Documento assinado', `${nome}: assinado com SafeID e arquivado.`, a.documento); return; }
      if (a.situacao === 'aguardando' || a.situacao === 'assinando') {
        const d = janela('Aguardando autorização no SafeID', `<p><strong>${esc(nome)}</strong></p><p>Se já autorizou pelo aplicativo, toque em Verificar.</p>`);
        d.dataset.aguardando = '1';
        botao(d, 'Verificar', true, async () => { d.close(); await retomar(); });
        if (a.situacao === 'aguardando') {
          if (marca?.id === id && marca.url) botao(d, 'Continuar no SafeID', false, async () => {
            const destino = new URL(marca.url);
            if (destino.protocol !== 'https:' || !SAFEWEB.includes(destino.hostname)) throw new Error('Endereço de autorização indisponível.');
            try { sessionStorage.setItem(MARCA, JSON.stringify(marca)); } catch {}
            d.dataset.saindo = '1';
            location.assign(destino.href);
          });
          oferecerCancelamento(d);
        }
        botao(d, 'Voltar', false, async () => d.close());
        return;
      }
      if (a.situacao !== 'autorizado') { esquecerPendente(); aviso('Assinatura não concluída', 'A autorização do SafeID não foi concluída ou expirou. Confira o documento antes de assinar novamente.', a.documento); return; }
      const d = janela('Confirmar assinatura', `<p><strong>${esc(nome)}</strong></p><p>A autorização do SafeID foi recebida. Confirme para assinar e arquivar o documento.</p><p><a href="${pdf(a.documento)}" target="_blank" rel="noopener">Conferir o PDF</a></p>`);
      botao(d, 'Assinar e arquivar', true, async () => {
        await renovarAtividade();
        await api('/clinico/safeid/' + encodeURIComponent(id) + '/concluir', {});
        esquecerPendente();
        d.close();
        let abriu = false;
        try { abriu = await mostrarPdf(a.documento, nome, `${nome}: assinado com SafeID e arquivado`); } catch { /* cai no aviso com o link */ }
        if (!abriu) aviso('Documento assinado', `${nome}: assinado com SafeID e arquivado.`, a.documento);
      });
      oferecerCancelamento(d);
      botao(d, 'Voltar', false, async () => d.close());
    } catch (e) {
      aviso('Assinatura não concluída', e.status === 401 || e.status === 403 ? await motivoDaRecusa(e) : e.message, null);
    } finally { retomando = false; }
  }

  window.assinaturaNaGestao = { assinar, retomar };
  if (document.readyState === 'loading') document.addEventListener('DOMContentLoaded', retomar); else retomar();
  // A volta do app SafeID sem recarregar a página (o iPhone só devolve a aba): confere a autorização em andamento.
  // Voltar (seta do navegador) da Safeweb devolve a página como estava: a janela antiga sai e entra a da assinatura em andamento.
  window.addEventListener('pageshow', e => { if (e.persisted) { document.querySelectorAll('dialog.assinatura-gestao[open]').forEach(x => x.close()); retomar(); } });
  document.addEventListener('visibilitychange', () => { if (document.visibilityState === 'visible' && lerPendente()) {
    const d = document.querySelector('dialog.assinatura-gestao[open]');
    if (d?.dataset.aguardando || d?.dataset.saindo) d.close();
    retomar();
  } });
})();

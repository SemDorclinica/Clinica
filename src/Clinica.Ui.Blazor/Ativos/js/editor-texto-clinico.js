// O EDITOR DE TEXTO CLÍNICO (out/2026) — a metade do navegador do componente
// EditorTextoClinico.razor. O contrato é o MESMO do editor WPF (Clinica.Desktop.Controls.
// EditorTextoClinico): só texto, negrito e itálico. O texto simples continua canônico; quem
// decide a formatação gravada é o C# (TextoFormatado.Guardar), a partir dos trechos que este
// arquivo lê do campo. Nada de HTML vai para o banco: o campo é desenhado a partir de
// trechos, e lido de volta em trechos.
//
// Módulo ES carregado sob demanda (import()), para não exigir nada da página-hospedeira:
// funciona igual no BlazorWebView do app e na prévia.

// O estado de cada campo ligado: a ponte com o C#, a chave da cópia local, a diferença entre o relógio
// do navegador e o do servidor, e as SEQUÊNCIAS — cada mudança ganha um número, e o C# confirma o que
// recebeu. Sem isso, um aviso perdido numa queda da conexão deixava o servidor com o texto cortado
// enquanto a tela mostrava o inteiro (D155, homologação de 19/12/2026).
const estados = new WeakMap();

// A CÓPIA LOCAL (D155): cada mudança fica guardada no sessionStorage da aba, por usuário e por sessão
// (a chave vem do C#), até a evolução ser salva. O Voltar do navegador e a queda do circuito, que só
// volta recarregando, levavam o texto que o servidor ainda não tinha; a cópia sobrevive aos dois.
const PREFIXO_DA_COPIA = 'clinica.evolucao:';
// Um aviso sem confirmação por este tempo é reenviado (a conexão caiu e voltou no meio).
const REENVIO_MS = 3000;

function lerCopia(chave) {
    try {
        const valor = chave && sessionStorage.getItem(PREFIXO_DA_COPIA + chave);
        return valor ? JSON.parse(valor) : null;
    } catch { return null; }
}

function gravarCopia(chave, copia) {
    try { sessionStorage.setItem(PREFIXO_DA_COPIA + chave, JSON.stringify(copia)); } catch { /* aba sem espaço: o servidor segue com o rascunho dele */ }
}

// A MARCA DO QUE FALTA CHEGAR (D155, reteste de 23/12/2026): a cópia acima morre com o navegador. Fechado no meio de
// uma queda, o fim do texto se perdia e a folha reabria com o rascunho velho sem dizer nada. A marca fica no
// localStorage, que sobrevive, e só com a hora: nenhuma palavra do prontuário fica no disco da máquina.
const PREFIXO_DA_MARCA = 'clinica.evolucao-falta:';
const VALIDADE_DA_MARCA_MS = 7 * 24 * 60 * 60 * 1000;

function marcarFalta(chave, em) {
    try { localStorage.setItem(PREFIXO_DA_MARCA + chave, String(em)); } catch { /* sem armazenamento: fica como era */ }
}

/** O servidor tem tudo o que foi escrito nesta sessão: a marca sai. */
export function chegou(chave) {
    try { localStorage.removeItem(PREFIXO_DA_MARCA + chave); } catch { /* nada a fazer */ }
}

/** A hora do que não chegou (ou nulo). Aproveita e joga fora as marcas velhas, de qualquer sessão. */
function lerFalta(chave) {
    try {
        for (const nome of Object.keys(localStorage)) {
            if (nome.startsWith(PREFIXO_DA_MARCA) && !(Date.now() - Number(localStorage.getItem(nome)) < VALIDADE_DA_MARCA_MS))
                localStorage.removeItem(nome);
        }
        return Number(localStorage.getItem(PREFIXO_DA_MARCA + chave)) || null;
    } catch { return null; }
}

const linhas = texto => (texto || '').replace(/\r\n?/g, '\n');
const juntar = trechos => linhas((trechos || []).map(t => t.texto || '').join(''));

function empurrar(saida, texto, negrito, italico) {
    if (!texto) return;
    const ultimo = saida[saida.length - 1];
    if (ultimo && ultimo.negrito === negrito && ultimo.italico === italico) ultimo.texto += texto;
    else saida.push({ texto, negrito, italico });
}

function temTexto(saida) {
    return saida.some(t => t.texto.length > 0);
}

function andar(no, negrito, italico, saida) {
    for (const filho of no.childNodes) {
        if (filho.nodeType === Node.TEXT_NODE) {
            // O contenteditable troca espaços repetidos por NBSP: devolvê-los a espaço comum
            // é o que mantém o texto simples idêntico ao que a pessoa digitou.
            empurrar(saida, filho.nodeValue.replace(/ /g, ' '), negrito, italico);
            continue;
        }
        if (filho.nodeType !== Node.ELEMENT_NODE) continue;
        const tag = filho.tagName;
        if (tag === 'BR') { empurrar(saida, '\n', negrito, italico); continue; }
        const peso = filho.style && filho.style.fontWeight;
        const n = negrito || tag === 'B' || tag === 'STRONG' || peso === 'bold' || parseInt(peso, 10) >= 600;
        const i = italico || tag === 'I' || tag === 'EM' || (filho.style && filho.style.fontStyle === 'italic');
        if ((tag === 'DIV' || tag === 'P') && temTexto(saida)) empurrar(saida, '\n', negrito, italico);
        andar(filho, n, i, saida);
    }
}

/** Lê o campo em trechos {texto, negrito, italico}. */
export function ler(campo) {
    const saida = [];
    andar(campo, false, false, saida);
    // A quebra no FIM precisa de um <br> a mais para aparecer na tela (o navegador não
    // desenha linha vazia final): esse <br> extra não é texto da pessoa.
    if (campo.lastChild && campo.lastChild.nodeName === 'BR' && saida.length > 0) {
        const ultimo = saida[saida.length - 1];
        if (ultimo.texto.endsWith('\n')) {
            ultimo.texto = ultimo.texto.slice(0, -1);
            if (!ultimo.texto) saida.pop();
        }
    }
    return saida;
}

/** Desenha os trechos no campo (texto nunca vira HTML: só nós de texto, <b>, <i> e <br>). */
export function definir(campo, trechos) {
    const fragmento = document.createDocumentFragment();
    let tudo = '';
    for (const t of trechos || []) {
        const partes = (t.texto || '').split('\n');
        partes.forEach((parte, k) => {
            if (k > 0) fragmento.appendChild(document.createElement('br'));
            if (!parte) return;
            let no = document.createTextNode(parte);
            if (t.italico) { const el = document.createElement('i'); el.appendChild(no); no = el; }
            if (t.negrito) { const el = document.createElement('b'); el.appendChild(no); no = el; }
            fragmento.appendChild(no);
        });
        tudo += t.texto || '';
    }
    if (tudo.endsWith('\n')) fragmento.appendChild(document.createElement('br'));
    campo.replaceChildren(fragmento);
}

/** A barra mostra o estilo em que a próxima letra sai (N/I acesos), também antes da primeira. */
function marcarBarra(campo) {
    const barra = campo.parentElement && campo.parentElement.querySelector('.editor-barra');
    if (!barra) return;
    const sel = document.getSelection();
    const dentro = sel && sel.rangeCount > 0 && campo.contains(sel.anchorNode);
    for (const [rotulo, comando] of [['Negrito', 'bold'], ['Itálico', 'italic']]) {
        const botao = barra.querySelector(`[aria-label="${rotulo}"]`);
        if (botao) botao.setAttribute('aria-pressed', dentro && document.queryCommandState(comando) ? 'true' : 'false');
    }
}

/** Manda ao C# o que está no campo, com a sequência; a resposta confirma até ela. */
function enviar(campo, estado) {
    const sequencia = estado.sequencia;
    estado.enviadoEm = Date.now();
    let resposta;
    try { resposta = estado.ponte.invokeMethodAsync('Mudou', ler(campo), sequencia); } catch { return; }
    Promise.resolve(resposta).then(() => {
        if (sequencia > estado.confirmada) estado.confirmada = sequencia;
        if (estado.chave && estado.confirmada >= estado.sequencia) {
            chegou(estado.chave);
            const copia = lerCopia(estado.chave);
            if (copia && !copia.confirmado) { copia.confirmado = true; gravarCopia(estado.chave, copia); }
        }
    }, () => { /* a conexão caiu: o relógio do estado reenvia quando ela voltar */ });
}

function avisar(campo) {
    const estado = estados.get(campo);
    if (!estado) return;
    estado.sequencia++;
    if (estado.chave) {
        const em = Date.now() + estado.desvio;
        gravarCopia(estado.chave, { trechos: ler(campo), em, confirmado: false });
        marcarFalta(estado.chave, em);
    }
    enviar(campo, estado);
}

/**
 * Liga o campo: desenha o conteúdo e passa a avisar o C# a cada mudança. Com uma chave, guarda a cópia
 * local e DEVOLVE a cópia que já estava na aba (ou nulo): quem decide se ela volta é o C#, que conhece a
 * hora do que o servidor tem. Sem cópia, mas com a marca do que falta chegar, devolve só a hora (trechos nulo): o
 * navegador foi fechado antes do envio. agoraNoServidor (ms desde 1970, UTC) acerta o relógio do navegador.
 */
export function ligar(campo, ponte, trechos, somenteLeitura, chave, agoraNoServidor) {
    const anterior = estados.get(campo);
    if (anterior && anterior.relogio) clearInterval(anterior.relogio);
    const estado = {
        ponte, chave: chave || null, sequencia: 0, confirmada: 0, enviadoEm: 0,
        desvio: typeof agoraNoServidor === 'number' ? agoraNoServidor - Date.now() : 0,
    };
    estados.set(campo, estado);
    // O aviso que não voltou é reenviado: na queda que volta sozinha, o que se digitou nela chega ao servidor.
    estado.relogio = setInterval(() => {
        if (!campo.isConnected) { clearInterval(estado.relogio); return; }
        if (estado.confirmada < estado.sequencia && Date.now() - estado.enviadoEm >= REENVIO_MS) enviar(campo, estado);
    }, 1000);
    const falta = estado.chave ? lerFalta(estado.chave) : null;
    const copia = (estado.chave ? lerCopia(estado.chave) : null) || (falta ? { trechos: null, em: falta, confirmado: false } : null);
    definir(campo, trechos);
    campo.contentEditable = somenteLeitura ? 'false' : 'true';
    if (campo.dataset.ligado) return copia;
    campo.dataset.ligado = '1';

    campo.addEventListener('input', e => {
        // O 'input' que não veio da pessoa é o reenvio da volta da conexão (gestao-web.js, D71/D171): o texto não
        // mudou, então não há sequência nova nem cópia nova — vai de novo, já, o que o servidor ainda não
        // confirmou, e nada se o servidor já tem tudo. Assim o reenvio da volta e o do relógio são o mesmo envio.
        if (!e.isTrusted) {
            const estado = estados.get(campo);
            if (estado && estado.confirmada < estado.sequencia) enviar(campo, estado);
            return;
        }
        avisar(campo);
        marcarBarra(campo);
    });
    for (const evento of ['keyup', 'mouseup', 'focus', 'blur']) campo.addEventListener(evento, () => marcarBarra(campo));
    campo.addEventListener('keydown', e => {
        const k = (e.key || '').toLowerCase();
        if (e.ctrlKey && !e.altKey && !e.shiftKey && (k === 'b' || k === 'i')) {
            e.preventDefault();
            e.stopPropagation();
            aplicar(campo, k === 'b' ? 'bold' : 'italic');
            return;
        }
        // O contrato não tem sublinhado, lista nem alinhamento: o atalho não faz nada.
        if (e.ctrlKey && !e.altKey && (k === 'u' || k === 'e' || k === 'j' || k === 'l' || k === 'r')) {
            e.preventDefault();
            return;
        }
        // Enter vira quebra de linha (<br>), nunca um bloco novo: é o "\n" do texto simples.
        if (e.key === 'Enter') {
            e.preventDefault();
            document.execCommand('insertLineBreak');
            avisar(campo);
        }
    });
    // Colar entra como TEXTO SIMPLES — o formato de outra fonte não atravessa.
    campo.addEventListener('paste', e => {
        e.preventDefault();
        const texto = (e.clipboardData || window.clipboardData).getData('text/plain') || '';
        document.execCommand('insertText', false, texto.replace(/\r\n?/g, '\n'));
        avisar(campo);
    });
    campo.addEventListener('drop', e => e.preventDefault());

    // Os botões N / I agem AQUI, no mousedown, sem ida e volta ao C#: pela ida e volta o foco
    // voltava ao campo DEPOIS — a letra digitada nesse meio caía no botão (o espaço "apertava"
    // o N de novo e a primeira letra sumia). A barra nasce depois do ligar: delegação na caixa.
    const caixa = campo.parentElement;
    const botaoDe = e => {
        const b = e.target.closest && e.target.closest('.editor-botao');
        return b && !b.disabled && campo.contentEditable === 'true' ? b : null;
    };
    caixa.addEventListener('mousedown', e => {
        const b = botaoDe(e);
        if (!b) return;
        e.preventDefault();
        if (document.activeElement !== campo) campo.focus();
        aplicar(campo, b.dataset.comando);
    });
    // Pelo teclado (Tab até o botão, Enter/Espaço) chega só o click, sem mousedown.
    caixa.addEventListener('click', e => {
        const b = botaoDe(e);
        if (!b || e.detail !== 0) return;
        campo.focus();
        aplicar(campo, b.dataset.comando);
    });
    return copia;
}

/**
 * Negrito/itálico (comando 'bold' ou 'italic'). Com texto selecionado, aplica a ele e avisa o C#. Sem seleção (inclusive no
 * campo VAZIO, antes da primeira letra), liga o estilo da próxima letra e NÃO avisa: o texto não
 * mudou, e avisar faria o C# redesenhar o campo e apagar esse estilo pendente — era assim que
 * "começar em negrito" não funcionava (22/10/2026).
 */
function aplicar(campo, comando) {
    const sel = document.getSelection();
    if (!sel || sel.rangeCount === 0 || !campo.contains(sel.anchorNode)) {
        // O foco veio do botão: o cursor vai para o FIM do campo, onde a pessoa vai escrever.
        const intervalo = document.createRange();
        intervalo.selectNodeContents(campo);
        intervalo.collapse(false);
        sel.removeAllRanges();
        sel.addRange(intervalo);
    }
    document.execCommand(comando);
    if (!sel.isCollapsed) avisar(campo);
    marcarBarra(campo);
}



export function somenteLeitura(campo, valor) {
    campo.contentEditable = valor ? 'false' : 'true';
}

/**
 * O campo como está AGORA, para gravar (D155): o C# relê o texto antes do Salvar, em vez de confiar no
 * último aviso que chegou. A sequência diz ao C# até onde este texto vai.
 */
export function lerParaGravar(campo) {
    const estado = estados.get(campo);
    return { trechos: ler(campo), sequencia: estado ? estado.sequencia : 0 };
}

/** A evolução foi salva: a cópia local e a marca saem — só se ainda for o texto salvo (o que veio depois fica). */
export function apagarCopia(chave, textoSalvo) {
    const copia = lerCopia(chave);
    if (copia && juntar(copia.trechos) !== linhas(textoSalvo)) return;
    chegou(chave);
    try { sessionStorage.removeItem(PREFIXO_DA_COPIA + chave); } catch { /* nada a fazer */ }
}

export function desligar(campo) {
    const estado = estados.get(campo);
    if (estado && estado.relogio) clearInterval(estado.relogio);
    estados.delete(campo);
}

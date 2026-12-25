// O MENU DE CONTEXTO (o botão direito, out/2026 — componente MenuDeContexto): o que o Blazor não alcança sozinho.
//
// 1) A posição: o menu nasce no ponto do clique e, se passar da borda da janela, é puxado para dentro (para a
//    esquerda e para cima) — perto da borda direita ou de baixo ele abriria cortado. Medir o menu só dá depois
//    de desenhado, então é aqui, não no C#. Aberto pelo teclado não há ponto do clique (o Chrome, o Edge e o
//    Firefox dizem 0,0; o Safari diz o centro do botão): o menu nasce embaixo do botão que o abriu (D268).
// 2) O foco: o primeiro item habilitado recebe o foco, e as setas, Home e End andam entre os habilitados (o Enter
//    é o clique nativo do botão). A decisão é na hora da tecla, como no conversa-do-whatsapp.js.
//    Esc, Tab e a escolha devolvem o foco a quem abriu (D268, homologação do PR 112), como o ⋯ dos cartões (D168): sem
//    isso o foco caía no começo da página.
// 3) A seleção: o texto selecionado DENTRO do balão no instante do clique ("Copiar a seleção").

const MARGEM = 8, RESPIRO = 4;
let quemAbriu = null;

export function posicionar(menu, x, y) {
    if (!menu) return;
    const antes = document.activeElement;
    if (!menu.contains(antes)) quemAbriu = antes && antes !== document.body ? antes : null;
    const botao = quemAbriu?.getBoundingClientRect();
    if (botao && peloTeclado(botao, x, y)) {
        x = botao.left;
        y = botao.bottom + RESPIRO;
    }
    const largura = menu.offsetWidth, altura = menu.offsetHeight;
    const esquerda = Math.max(MARGEM, Math.min(x, window.innerWidth - largura - MARGEM));
    const topo = Math.max(MARGEM, Math.min(y, window.innerHeight - altura - MARGEM));
    menu.style.left = esquerda + 'px';
    menu.style.top = topo + 'px';
    const primeiro = itens(menu)[0];
    (primeiro || menu).focus();
    if (!menu.dataset.ligado) {
        menu.dataset.ligado = '1';
        menu.addEventListener('keydown', andar);
        menu.addEventListener('click', e => { if (e.target.closest('[role=menuitem]:not([aria-disabled=true])')) devolver(); });
    }
}

// Quem acerta o centro exato com o mouse também recebe o menu embaixo do botão: não atrapalha ninguém.
function peloTeclado(botao, x, y) {
    if (x === 0 && y === 0) return true;
    return Math.abs(x - (botao.left + botao.right) / 2) < 1 && Math.abs(y - (botao.top + botao.bottom) / 2) < 1;
}

function devolver() {
    const alvo = quemAbriu;
    quemAbriu = null;
    if (!alvo || !alvo.isConnected) return false;
    alvo.focus();
    return true;
}

function itens(menu) {
    return Array.from(menu.querySelectorAll('[role=menuitem]:not([aria-disabled=true])'));
}

function andar(e) {
    if (e.key === 'Escape' || e.key === 'Tab') {
        if (devolver()) e.preventDefault();
        return;
    }
    const lista = itens(e.currentTarget);
    if (lista.length === 0) return;
    const atual = lista.indexOf(document.activeElement);
    let proximo = -1;
    if (e.key === 'ArrowDown') proximo = (atual + 1) % lista.length;
    else if (e.key === 'ArrowUp') proximo = (atual - 1 + lista.length) % lista.length;
    else if (e.key === 'Home') proximo = 0;
    else if (e.key === 'End') proximo = lista.length - 1;
    if (proximo < 0) return;
    e.preventDefault();
    lista[proximo].focus();
}

export function selecaoEm(seletor) {
    const el = document.querySelector(seletor);
    const s = window.getSelection();
    if (!el || !s || s.isCollapsed || s.rangeCount === 0) return '';
    const r = s.getRangeAt(0);
    return el.contains(r.commonAncestorContainer) ? s.toString().trim() : '';
}

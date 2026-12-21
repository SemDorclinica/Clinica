// As pontes da página com as telas (out/2026): atalhos de teclado e a moldura. Num arquivo
// próprio para a página do app (index.html) e a prévia (tools/PreviaBlazor) carregarem o MESMO
// código — uma cópia na prévia divergiria na primeira mudança.
// Atalhos de teclado das telas (Ctrl+S salvar, Ctrl+P imprimir/exportar, F5 atualizar):
// com o navegador em foco o WPF não recebe a tecla, então a página a repassa à tela à
// vista (PalcoDeTelas.Atalho). preventDefault impede o navegador de recarregar (F5) ou
// abrir a impressão da página (Ctrl+P).
window.clinicaAtalhos = {
    ligar: function (ref) {
        document.addEventListener('keydown', function (e) {
            var k = (e.key || '').toLowerCase(), nome = null;
            if (e.ctrlKey && !e.altKey && !e.shiftKey && k === 's') nome = 'Salvar';
            else if (e.ctrlKey && !e.altKey && !e.shiftKey && k === 'p') nome = 'Imprimir';
            else if (e.key === 'F5' && !e.ctrlKey && !e.altKey) nome = 'Atualizar';
            if (!nome) return;
            e.preventDefault();
            ref.invokeMethodAsync('Atalho', nome);
        });
        // ATALHOS QUE A TELA PEDE (24/11/2026, F1b do "CRM com cara de WhatsApp"): Ctrl+F busca na tela,
        // Ctrl+Alt+N abre o "novo" da tela, Esc fecha o que a tela tem aberto. Só para a tela À VISTA que os
        // declara no elemento raiz: data-atalhos="buscar nova fechar" (um, dois ou os três). Sem a declaração,
        // nada muda: Ctrl+F continua indo à busca de telas da moldura e Esc só fecha o que a moldura tem por cima.
        // Na fase de CAPTURA, para o Ctrl+F da tela chegar antes do da moldura (e só ele, com stopPropagation).
        // O Esc NÃO é engolido: a moldura e os campos continuam ouvindo — a tela decide o que fechar
        // (TelaBase.AoAtalhoAsync(AtalhoDeTela.Fechar)) e o PalcoDeTelas já não repassa nada com pergunta ou
        // formulário avulso aberto por cima.
        document.addEventListener('keydown', function (e) {
            if (e.isComposing) return;
            var k = (e.key || '').toLowerCase(), pedido = null, nome = null;
            if (e.ctrlKey && !e.altKey && !e.shiftKey && k === 'f') { pedido = 'buscar'; nome = 'Buscar'; }
            else if (e.ctrlKey && e.altKey && !e.shiftKey && k === 'n') { pedido = 'nova'; nome = 'Nova'; }
            else if (e.key === 'Escape' && !e.ctrlKey && !e.altKey && !e.shiftKey) { pedido = 'fechar'; nome = 'Fechar'; }
            if (!pedido || !window.clinicaAtalhos.telaPede(pedido)) return;
            if (pedido !== 'fechar') { e.preventDefault(); e.stopPropagation(); }
            ref.invokeMethodAsync('Atalho', nome);
        }, true);
    },
    // A tela à vista declara o atalho? (As telas ficam montadas e ocultas: vale a que está VISÍVEL.)
    telaPede: function (pedido) {
        var marcadas = document.querySelectorAll('[data-atalhos]');
        for (var i = 0; i < marcadas.length; i++) {
            var el = marcadas[i];
            if (el.offsetParent === null && el.getClientRects().length === 0) continue;
            if ((' ' + el.getAttribute('data-atalhos') + ' ').indexOf(' ' + pedido + ' ') >= 0) return true;
        }
        return false;
    }
};
// A MOLDURA (out/2026): Ctrl+F e Ctrl+K (21/12/2026, "Ir para ou fazer") põem o cursor na busca de telas, Ctrl+B leva o foco ao
// menu do topo e Esc fecha o que estiver sobreposto (menu, sino, conta, busca). Os
// mesmos atalhos que a janela WPF tinha — com o navegador em foco, só a página os ouve.
window.clinicaMoldura = {
    ligar: function (ref) {
        var self = this;
        document.addEventListener('keydown', function (e) {
            var k = (e.key || '').toLowerCase();
            if ((e.ctrlKey || (e.metaKey && k === 'k')) && !e.altKey && !e.shiftKey && (k === 'f' || k === 'k')) {
                var campo = document.getElementById('pesquisa-global');
                if (campo) { e.preventDefault(); campo.focus(); campo.select(); }
            } else if (e.ctrlKey && !e.altKey && !e.shiftKey && k === 'b') {
                var menu = document.querySelector('.moldura-nav button');
                if (menu) { e.preventDefault(); menu.focus(); }
            } else if (e.key === 'Escape') {
                // O foco volta ao botão que abriu o que fecha (menu, sino, conta): sem isto ele caía
                // no corpo da página e o próximo Tab recomeçava do logo.
                var ativo = document.activeElement, pop = ativo && ativo.closest
                    && ativo.closest('.moldura-submenu, .moldura-popover');
                var dono = pop && pop.parentElement && pop.parentElement.querySelector(':scope > button');
                if (dono) dono.focus();
                ref.invokeMethodAsync('Escape');
            } else if ((e.key === 'ArrowDown' || e.key === 'ArrowUp') && e.target && e.target.id === 'pesquisa-global') {
                // A seta marca a linha da busca (MolduraDoApp); sem isto ela também levava o cursor ao começo do texto.
                e.preventDefault();
            } else if (!e.ctrlKey && !e.altKey && !e.metaKey && e.target && e.target.closest && e.target.closest('.moldura-nav')) {
                self.tecladoDoMenu(e, ref);
            } else if (!e.ctrlKey && !e.altKey && !e.metaKey && e.target && e.target.closest && e.target.closest('.moldura-abas')
                && /^(ArrowLeft|ArrowRight|Home|End)$/.test(e.key)) {
                // As abas da tela (role=tablist): as setas andam o FOCO e Enter/Espaço abrem — trocar de tela a
                // cada seta releria cada aba no caminho.
                var abas = Array.prototype.slice.call(e.target.closest('.moldura-abas').querySelectorAll('button'));
                var j = abas.indexOf(e.target);
                if (j < 0 || !abas.length) return;
                e.preventDefault();
                var n = e.key === 'Home' ? 0 : e.key === 'End' ? abas.length - 1
                    : (j + (e.key === 'ArrowRight' ? 1 : -1) + abas.length) % abas.length;
                abas[n].focus();
                abas[n].scrollIntoView({ block: 'nearest', inline: 'nearest' });
            }
        });
        // O menu aberto pelo teclado fecha quando o foco sai dele (Tab para a busca), como fecha com o
        // mouse saindo: lista aberta sem ninguém nela ficava por cima da tela.
        document.addEventListener('focusin', function (e) {
            if (!document.querySelector('.moldura-submenu')) return;
            if (e.target && e.target.closest && e.target.closest('.moldura-nav')) return;
            ref.invokeMethodAsync('FecharMenu');
        });
    },
    // A rolagem da busca até a linha marcada pelas setas.
    mostrarMarcado: function () {
        var el = document.querySelector('.moldura-resultados button.marcado');
        if (el) el.scrollIntoView({ block: 'nearest' });
    },
    // As setas no menu do topo (dez/2026), o padrão de barra de menu: ← → andam entre as áreas,
    // ↓ abre a lista e entra no primeiro item, ↑ ↓ andam na lista (dando a volta), Home/End vão às pontas.
    // Abrir é o MESMO clique do mouse; o foco entra quando o Blazor termina de desenhar a lista.
    tecladoDoMenu: function (e, ref) {
        var topo = Array.prototype.slice.call(document.querySelectorAll('.moldura-nav .moldura-grupo > button'));
        var alvo = e.target, lista = alvo.closest('.moldura-submenu');
        var grupo = alvo.closest('.moldura-grupo');
        var dono = grupo && grupo.querySelector(':scope > button');
        var i = topo.indexOf(dono);
        function entrar(botao, ultimo) {
            if (!botao) return;
            botao.focus();
            if (botao.getAttribute('aria-haspopup') !== 'true') return;
            if (botao.getAttribute('aria-expanded') !== 'true') botao.click();
            var tentativas = 0;
            (function focar() {
                var itens = botao.parentElement.querySelectorAll('.moldura-submenu button');
                if (itens.length) { itens[ultimo ? itens.length - 1 : 0].focus(); return; }
                if (++tentativas < 20) requestAnimationFrame(focar);
            })();
        }
        function vizinho(passo) { return topo.length ? topo[(i + passo + topo.length) % topo.length] : null; }
        var k = e.key;
        if (!lista) {
            if (k === 'ArrowRight' || k === 'ArrowLeft') { e.preventDefault(); vizinho(k === 'ArrowRight' ? 1 : -1).focus(); }
            else if (k === 'Home' || k === 'End') { e.preventDefault(); topo[k === 'Home' ? 0 : topo.length - 1].focus(); }
            else if ((k === 'ArrowDown' || k === 'ArrowUp') && dono && dono.getAttribute('aria-haspopup') === 'true') {
                e.preventDefault(); entrar(dono, k === 'ArrowUp');
            }
            return;
        }
        var itens = Array.prototype.slice.call(lista.querySelectorAll('button')), j = itens.indexOf(alvo);
        if (k === 'ArrowDown' || k === 'ArrowUp') {
            e.preventDefault();
            itens[(j + (k === 'ArrowDown' ? 1 : -1) + itens.length) % itens.length].focus();
        } else if (k === 'Home' || k === 'End') {
            e.preventDefault(); itens[k === 'Home' ? 0 : itens.length - 1].focus();
        } else if (k === 'ArrowRight' || k === 'ArrowLeft') {
            e.preventDefault();
            var outro = vizinho(k === 'ArrowRight' ? 1 : -1);
            if (outro && outro.getAttribute('aria-haspopup') === 'true') entrar(outro, false);
            else if (outro) { ref.invokeMethodAsync('FecharMenu'); outro.focus(); }
        }
    }
};
// A altura da janela, para o menu "⋯" da Agenda do dia abrir para CIMA quando não cabe
// embaixo (out/2026). Sem ela o menu cobria o próprio botão na última linha.
window.clinicaJanela = {
    altura: function () { return window.innerHeight; },
    // A RECUSA de um formulário (homologação 11/12/2026, 2ª rodada): numa janela mais alta que a
    // tela, o aviso de erro nascia abaixo da dobra. Rola só o necessário, e só dentro de uma
    // janela de formulário: um aviso da tela de fundo não puxa a página sozinho.
    mostrarAviso: function (el) {
        if (!el || !el.closest || !el.closest('[role=dialog]')) return;
        // "nearest" não mexe em nada quando o aviso já está à vista (na janela e na página).
        el.scrollIntoView({ block: 'nearest', behavior: 'smooth' });
    },
    // O índice das Configurações (21/12/2026): rola até a seção e leva o foco ao título dela, para o
    // teclado e o leitor de tela seguirem dali.
    irPara: function (id) {
        var el = document.getElementById(id);
        if (!el) return;
        var calmo = window.matchMedia && window.matchMedia('(prefers-reduced-motion: reduce)').matches;
        el.scrollIntoView({ block: 'start', behavior: calmo ? 'auto' : 'smooth' });
        var titulo = el.querySelector('[tabindex="-1"]');
        if (titulo) titulo.focus({ preventScroll: true });
    },
    // Acende no índice a seção que está à vista. Escuta a rolagem de qualquer caixa (o app rola a tela,
    // a gestão web a página) e se desliga quando o índice sai da página.
    acompanharIndice: function (indice) {
        if (!indice || !indice.querySelectorAll) return;
        var pedido = 0;
        function marcar() {
            pedido = 0;
            if (!indice.isConnected) { document.removeEventListener('scroll', aoRolar, true); return; }
            var atual = null, primeiro = null;
            // Coluna ao lado (tela larga): conta do topo dela. Fileira no topo (tela estreita): conta de baixo dela.
            var caixa = indice.getBoundingClientRect();
            var limite = (caixa.width > window.innerWidth * 0.6 ? caixa.bottom : caixa.top) + 80;
            indice.querySelectorAll('button[data-secao]').forEach(function (b) {
                var secao = document.getElementById(b.getAttribute('data-secao'));
                if (!secao || secao.hidden) return;
                primeiro = primeiro || b;
                if (secao.getBoundingClientRect().top <= limite) atual = b;
            });
            atual = atual || primeiro;
            indice.querySelectorAll('button[data-secao]').forEach(function (b) {
                if (b === atual) b.setAttribute('aria-current', 'true'); else b.removeAttribute('aria-current');
            });
            // Na fileira do celular, o item aceso fica à vista sem mexer na rolagem da página.
            var fila = atual && atual.parentElement;
            if (fila && fila.scrollWidth > fila.clientWidth) fila.scrollLeft = atual.offsetLeft - fila.offsetLeft - 16;
        }
        function aoRolar(e) {
            if (e && e.target && indice.contains(e.target)) return;
            if (!pedido) pedido = requestAnimationFrame(marcar);
        }
        document.addEventListener('scroll', aoRolar, true);
        marcar();
    }
};
// O TECLADO DENTRO DO FORMULÁRIO (Modal.razor; homologação 11/12/2026, D41 e D43). Ligado sozinho,
// ao carregar a página: vale para todo formulário, sem cada tela pedir.
//  • Tab e Shift+Tab ficam presos na caixa de cima (o formulário ou a pergunta por cima dele): depois
//    do último botão o foco volta ao primeiro campo, e não vai parar no chat ou no menu atrás do fundo.
//  • Enter num campo de UMA linha aciona o botão principal do rodapé (.modal-rodape .botao.primario),
//    como num formulário comum. NÃO aciona: em caixa de várias linhas (Observações — ali Enter quebra a
//    linha), em botão, em lista de escolha (select), durante a composição de acento, com o botão
//    principal desligado, com a tecla já tratada pelo campo (preventDefault) nem em campo marcado
//    data-enter-proprio (o que tem Enter seu: busca de paciente, "acrescentar declaração").
window.clinicaModal = {
    focaveis: 'a[href], button:not([disabled]), input:not([disabled]):not([type=hidden]), select:not([disabled]), '
        + 'textarea:not([disabled]), [tabindex]:not([tabindex="-1"]), [contenteditable="true"]',
    visivel: function (el) { return !!(el.offsetWidth || el.offsetHeight || el.getClientRects().length); },
    // A caixa de cima: a última à vista (a pergunta é desenhada depois do formulário que a abriu).
    caixaDeCima: function () {
        var caixas = document.querySelectorAll('[role=dialog][aria-modal=true], [role=alertdialog][aria-modal=true]');
        for (var i = caixas.length - 1; i >= 0; i--) if (this.visivel(caixas[i])) return caixas[i];
        return null;
    },
    prenderTab: function (e) {
        var caixa = this.caixaDeCima();
        if (!caixa) return;
        var self = this, itens = Array.prototype.filter.call(caixa.querySelectorAll(this.focaveis),
            function (el) { return self.visivel(el); });
        var atual = document.activeElement;
        if (itens.length === 0) { e.preventDefault(); caixa.focus(); return; }
        var primeiro = itens[0], ultimo = itens[itens.length - 1];
        if (!caixa.contains(atual)) { e.preventDefault(); (e.shiftKey ? ultimo : primeiro).focus(); }
        else if (e.shiftKey && (atual === primeiro || atual === caixa)) { e.preventDefault(); ultimo.focus(); }
        else if (!e.shiftKey && atual === ultimo) { e.preventDefault(); primeiro.focus(); }
    },
    enterGrava: function (e) {
        var alvo = e.target;
        if (!alvo || !alvo.closest || alvo.tagName !== 'INPUT') return;
        if (/^(button|submit|reset|file|checkbox|radio|image|color|range)$/i.test(alvo.type || '')) return;
        if (alvo.closest('[data-enter-proprio]')) return;
        var caixa = alvo.closest('[role=dialog]');
        if (!caixa || caixa !== this.caixaDeCima()) return;
        var botoes = caixa.querySelectorAll('.modal-rodape .botao.primario');
        if (botoes.length !== 1 || botoes[0].disabled || !this.visivel(botoes[0])) return;
        e.preventDefault();
        // O valor digitado vai à tela ANTES do clique: o @bind comum só lê o campo no "change".
        alvo.dispatchEvent(new Event('change', { bubbles: true }));
        botoes[0].click();
    }
};
(function () {
    // Tab na CAPTURA (decide antes de qualquer outro); Enter na janela, DEPOIS da página e dos campos,
    // para respeitar quem já tratou a tecla (o Blazor aplica o seu preventDefault ainda na página).
    document.addEventListener('keydown', function (e) {
        if (e.key === 'Tab' && !e.ctrlKey && !e.altKey && !e.metaKey) window.clinicaModal.prenderTab(e);
    }, true);
    window.addEventListener('keydown', function (e) {
        if (e.key !== 'Enter' || e.defaultPrevented || e.isComposing || e.shiftKey || e.ctrlKey || e.altKey || e.metaKey) return;
        window.clinicaModal.enterGrava(e);
    });
})();
// O CHAT DA EQUIPE (out/2026): o modo (bolinha / janela / encostado), a conversa aberta e
// as preferências de som moram NESTE computador, por pessoa — "só para você, neste
// computador" é o que a tela promete. O som é sintetizado (WebAudio): não há arquivo de
// áudio para empacotar, e o navegador da janela já está acordado.
window.clinicaChat = {
    ler: function (usuario) {
        try { return localStorage.getItem('clinica.chat.' + usuario); } catch (e) { return null; }
    },
    gravar: function (usuario, texto) {
        try { localStorage.setItem('clinica.chat.' + usuario, texto); } catch (e) { }
    },
    rolarAoFim: function (el) {
        if (el) el.scrollTop = el.scrollHeight;
    },
    // As teclas do chat. Enter envia, Shift+Enter quebra a linha — decidido AQUI, na hora da tecla. Pelo
    // @onkeydown:preventDefault do Blazor a decisão só valia no render seguinte, e o Enter que
    // enviava deixava passar a quebra de linha. UM ouvinte na página para o campo da conversa
    // (.chat-campo), que some e volta a cada troca de conversa; o componente novo (outro login)
    // só troca a referência. Durante a composição de acento (IME) o Enter é da composição.
    _ponte: null,
    ligarCampo: function (ref) {
        var self = this;
        self._ponte = ref;
        if (self._campoLigado) return;
        self._campoLigado = true;
        function chamar(nome) {
            if (!self._ponte) return;
            var args = Array.prototype.slice.call(arguments);
            self._ponte.invokeMethodAsync.apply(self._ponte, args).catch(function () { });
        }
        document.addEventListener('keydown', function (e) {
            // Esc fecha o que o chat tem por cima (a sugestão de @, o editor, as escolhas, a busca).
            if (e.key === 'Escape') {
                if (document.querySelector('.chat-painel')) chamar('Escape');
                return;
            }
            if (e.altKey || e.isComposing) return;
            if (!e.target || !e.target.classList || !e.target.classList.contains('chat-campo')) return;
            // Com a sugestão de @ à vista, as setas andam nela e o Tab escolhe.
            if (!e.ctrlKey && document.querySelector('.chat-mencoes') && (e.key === 'ArrowDown' || e.key === 'ArrowUp' || e.key === 'Tab')) {
                e.preventDefault();
                chamar('TeclaDaMencao', e.key);
                return;
            }
            if (e.key !== 'Enter' || e.shiftKey) return;
            // Chat AMPLIADO é onde se escreve o laudo: Enter quebra a linha e Ctrl+Enter envia.
            // No tamanho normal, Enter envia (e Ctrl+Enter também).
            var ampliado = !!e.target.closest('.chat-painel.ampliado');
            if (ampliado && !e.ctrlKey && !document.querySelector('.chat-mencoes')) return;
            e.preventDefault();
            chamar('EnviarPeloEnter');
        });

        // ARRASTAR a bolinha (o chat fechado) e a janelinha (pelo cabeçalho). Enquanto arrasta,
        // a página move o elemento direto; ao soltar, avisa o componente (Posicionar), que guarda
        // a posição por pessoa neste computador e passa a desenhá-la. Mexer menos de 6 px é
        // clique, não arrasto — e o clique que fecha um arrasto não abre o chat.
        var arrasto = null;
        // A área VISÍVEL (sem a barra de rolagem): right/bottom do CSS se medem a partir dela.
        function largura() { return document.documentElement.clientWidth; }
        function altura() { return document.documentElement.clientHeight; }
        document.addEventListener('pointerdown', function (e) {
            if (e.button !== 0 || !e.target.closest) return;
            var bola = e.target.closest('.chat-bola');
            var cab = bola ? null : e.target.closest('.chat-painel.janela:not(.ampliado) .chat-cab');
            if (cab && e.target.closest('button, input, a, select, textarea')) return;
            var alvo = bola ? bola.closest('.chat-flutuante') : cab ? cab.closest('.chat-painel') : null;
            if (!alvo) return;
            var r = alvo.getBoundingClientRect();
            arrasto = {
                alvo: alvo, qual: bola ? 'bola' : 'janela', id: e.pointerId, x: e.clientX, y: e.clientY,
                direita: largura() - r.right, base: altura() - r.bottom, moveu: false
            };
        });
        document.addEventListener('pointermove', function (e) {
            if (!arrasto || e.pointerId !== arrasto.id) return;
            var dx = e.clientX - arrasto.x, dy = e.clientY - arrasto.y;
            if (!arrasto.moveu && Math.abs(dx) + Math.abs(dy) < 6) return;
            arrasto.moveu = true;
            var r = arrasto.alvo.getBoundingClientRect();
            arrasto.d = Math.max(0, Math.min(arrasto.direita - dx, largura() - r.width));
            arrasto.b = Math.max(0, Math.min(arrasto.base - dy, altura() - r.height));
            arrasto.alvo.style.right = arrasto.d + 'px';
            arrasto.alvo.style.bottom = arrasto.b + 'px';
            arrasto.alvo.classList.add('arrastando');
            e.preventDefault();
        });
        function soltar(e) {
            if (!arrasto || e.pointerId !== arrasto.id) return;
            var a = arrasto;
            arrasto = null;
            a.alvo.classList.remove('arrastando');
            if (!a.moveu) return;
            var engolir = function (ev) { ev.stopPropagation(); ev.preventDefault(); };
            window.addEventListener('click', engolir, { capture: true, once: true });
            setTimeout(function () { window.removeEventListener('click', engolir, { capture: true }); }, 300);
            chamar('Posicionar', a.qual, Math.round(a.d), Math.round(a.b));
        }
        document.addEventListener('pointerup', soltar);
        document.addEventListener('pointercancel', soltar);
    },
    // A mensagem achada na busca: rola até ela, no meio da conversa.
    rolarAte: function (id) {
        var el = document.getElementById(id);
        if (el) el.scrollIntoView({ block: 'center' });
    },
    _ctx: null,
    tocar: function (tipo) {
        try {
            var Ctx = window.AudioContext || window.webkitAudioContext;
            if (!Ctx) return;
            var ctx = this._ctx || (this._ctx = new Ctx());
            if (ctx.state === 'suspended') ctx.resume();
            // Direta: dois toques curtos. Menção: três, mais agudos. Pedido: um grave e longo.
            var notas = tipo === 'mencao' ? [880, 1046, 1318]
                      : tipo === 'pedido' ? [523, 392]
                      : [784, 988];
            var dur = tipo === 'pedido' ? 0.22 : 0.11;
            var t = ctx.currentTime;
            notas.forEach(function (f, i) {
                var o = ctx.createOscillator(), g = ctx.createGain();
                o.type = 'sine'; o.frequency.value = f;
                var ini = t + i * (dur + 0.04);
                g.gain.setValueAtTime(0.0001, ini);
                g.gain.exponentialRampToValueAtTime(0.18, ini + 0.015);
                g.gain.exponentialRampToValueAtTime(0.0001, ini + dur);
                o.connect(g); g.connect(ctx.destination);
                o.start(ini); o.stop(ini + dur + 0.02);
            });
        } catch (e) { }
    }
};

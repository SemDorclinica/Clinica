// A data digitada inteira, e só ela (D259, homologação de 23/12/2026).
//
// O campo de data do navegador avisa "mudou" a cada tecla. Digitando 05/02/2027 por cima de 23/12/2026, ele
// avisa 05/12/2026, depois vazio (o "0" do mês), depois 05/02/2026, depois 05/02/0002. A tela respondia a cada
// aviso: o vazio virava 01/01/0001 no meio da digitação (o pagamento de 5 de fevereiro ficou em 5 de janeiro),
// e a agenda dizia "Data fora do intervalo" e voltava para hoje.
//
// Aqui o aviso espera a data ficar pronta: enquanto ela está incompleta, ou enquanto a pessoa ainda digita, ele
// fica retido. Sai quando a digitação para com a data completa, quando a pessoa deixa o campo ou aperta Enter.
// Escolher no calendário não espera. O campo apagado também avisa ao sair, e a tela diz "Informe a data".
//
// Ao completar o dia ou o mês, o navegador pula sozinho para a parte seguinte, e no meio do pulo o campo não é o
// document.activeElement: por isso o foco não decide se o aviso espera. Quem sai de verdade é visto no focusout.
//
// Quem para um instante no meio da data (com o ano antigo ainda no campo) solta um aviso, e a resposta dele volta
// quando a pessoa já digita o resto. O que está no campo é mais novo: enquanto há aviso a dar, ou a data está pela
// metade, a escrita do servidor não entra, e o campo sempre avisa depois com o que ficou nele.
//
// Vale para todo campo de data, e para o de data com hora, sem nada a escrever na tela. O de data com hora leva
// max="9999-12-31T23:59": sem ele o ano aceita 6 dígitos e engole a hora ("2027" + "14" vira o ano 202714).
// Carrega ANTES do Blazor: ouve na captura do document. Prova: tools/responsivo/data-digitada.mjs.
(() => {
    const PAUSA = 600; // ms sem tecla: a digitação acabou
    const nativo = Object.getOwnPropertyDescriptor(HTMLInputElement.prototype, 'value');
    const estados = new WeakMap();
    const de = campo => {
        if (!estados.has(campo)) {
            estados.set(campo, { digitou: 0, retido: false, solto: false, relogio: 0 });
            guardar(campo);
        }
        return estados.get(campo);
    };
    const digitando = e => Date.now() - e.digitou < PAUSA;
    const ehData = alvo => alvo instanceof HTMLInputElement && (alvo.type === 'date' || alvo.type === 'datetime-local');
    // Ano de 1 a 3 dígitos é ano pela metade: "0202" a caminho de 2027.
    const incompleta = campo => campo.validity.badInput
        || (campo.value !== '' && parseInt(campo.value, 10) < 1900);

    // O Blazor escreve por campo.value. A escrita recusada vira um aviso a dar: a tela nunca fica com outra data.
    function guardar(campo) {
        Object.defineProperty(campo, 'value', {
            configurable: true,
            enumerable: true,
            get() { return nativo.get.call(campo); },
            set(valor) {
                const e = de(campo);
                const emUso = document.activeElement === campo && (digitando(e) || campo.validity.badInput);
                if (e.retido || emUso) {
                    e.retido = true;
                    esperar(campo);
                    return;
                }
                nativo.set.call(campo, valor);
            },
        });
    }

    function soltar(campo) {
        const e = de(campo);
        clearTimeout(e.relogio);
        e.digitou = 0;
        if (!e.retido) return;
        e.retido = false;
        if (!campo.isConnected) return;
        e.solto = true;
        try { campo.dispatchEvent(new Event('change', { bubbles: true })); } finally { e.solto = false; }
    }

    function esperar(campo) {
        const e = de(campo);
        clearTimeout(e.relogio);
        e.relogio = setTimeout(() => { if (!incompleta(campo)) soltar(campo); }, PAUSA);
    }

    document.addEventListener('keydown', ev => {
        if (!ehData(ev.target)) return;
        if (ev.key === 'Enter') { soltar(ev.target); return; }
        const e = de(ev.target);
        e.digitou = Date.now();
        if (e.retido) esperar(ev.target);
    }, true);

    document.addEventListener('change', ev => {
        if (!ehData(ev.target)) return;
        const campo = ev.target, e = de(campo);
        if (e.solto) return;
        if (!digitando(e) && !incompleta(campo)) {
            clearTimeout(e.relogio);
            e.retido = false;
            return;
        }
        ev.stopImmediatePropagation();
        e.retido = true;
        esperar(campo);
        // O aviso que chega depois de a pessoa já ter saído não tem focusout para soltá-lo.
        setTimeout(() => { if (document.activeElement !== campo) soltar(campo); });
    }, true);

    document.addEventListener('focusout', ev => { if (ehData(ev.target)) soltar(ev.target); }, true);
})();

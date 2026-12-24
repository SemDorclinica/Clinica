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
// Vale para todo campo de data, e para o de data com hora, sem nada a escrever na tela. O de data com hora leva
// max="9999-12-31T23:59": sem ele o ano aceita 6 dígitos e engole a hora ("2027" + "14" vira o ano 202714).
// Carrega ANTES do Blazor: ouve na captura do document.
(() => {
    const PAUSA = 600; // ms sem tecla: a digitação acabou
    const estados = new WeakMap();
    const de = campo => {
        if (!estados.has(campo)) estados.set(campo, { digitou: 0, retido: false, solto: false, relogio: 0 });
        return estados.get(campo);
    };
    const ehData = alvo => alvo instanceof HTMLInputElement && (alvo.type === 'date' || alvo.type === 'datetime-local');
    // Ano de 1 a 3 dígitos é ano pela metade: "0202" a caminho de 2027.
    const incompleta = campo => campo.validity.badInput
        || (campo.value !== '' && parseInt(campo.value, 10) < 1900);

    function soltar(campo) {
        const e = de(campo);
        clearTimeout(e.relogio);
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
        const digitando = Date.now() - e.digitou < PAUSA;
        if (document.activeElement !== campo || !(digitando || incompleta(campo))) {
            clearTimeout(e.relogio);
            e.retido = false;
            return;
        }
        ev.stopImmediatePropagation();
        e.retido = true;
        esperar(campo);
    }, true);

    document.addEventListener('focusout', ev => { if (ehData(ev.target)) soltar(ev.target); }, true);
})();

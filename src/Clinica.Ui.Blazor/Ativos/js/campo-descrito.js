// A dica e o erro do Campo lidos junto com o controle (D205, homologação de 21/12/2026).
//
// O componente Campo põe o rótulo, o controle, a dica e o erro dentro do mesmo <label>. O controle sem
// aria-label lê tudo isso como nome. O que tem aria-label próprio ("Atendimento a partir de (dia/mês/ano)")
// troca o nome inteiro, e a frase que diz o que fazer ("Data não entendida: use 17/12…") não era lida.
// Aqui o controle ganha aria-describedby para a dica ou o erro à vista (o Campo dá o id aos dois).
//
// Por que script e não Razor: o controle é escrito por cada tela (ChildContent), e o Campo não alcança os
// atributos dele. Escrever o id à mão em cada formulário é o que o próximo campo novo esquece.
//
// O aria-describedby que a tela escreveu fica: só se mexe no que este script pôs (data-ajuda-do-campo).
// O observador não olha atributos, então gravar o vínculo não o redispara.
(() => {
    function ligar(campo) {
        const controle = campo.control;
        if (!controle) return;
        const ajuda = campo.querySelector(':scope > .campo-erro[id], :scope > .campo-dica[id]');
        const nomeProprio = controle.hasAttribute('aria-label') || controle.hasAttribute('aria-labelledby');
        const novo = ajuda && nomeProprio ? ajuda.id : null;
        const atual = controle.getAttribute('aria-describedby');
        const meu = controle.dataset.ajudaDoCampo ?? null;
        if (atual === novo || (atual && atual !== meu)) return;
        if (novo) {
            controle.setAttribute('aria-describedby', novo);
            controle.dataset.ajudaDoCampo = novo;
        } else {
            controle.removeAttribute('aria-describedby');
            delete controle.dataset.ajudaDoCampo;
        }
    }

    let agendado = false;
    function varrer() {
        agendado = false;
        document.querySelectorAll('label.campo-bloco').forEach(ligar);
    }
    new MutationObserver(() => {
        if (agendado) return;
        agendado = true;
        requestAnimationFrame(varrer);
    }).observe(document.documentElement, { childList: true, subtree: true });
    varrer();
})();

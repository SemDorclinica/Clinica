// O arranque do Blazor na gestão (homologação dez/2026). Arquivo próprio porque a CSP é
// script-src 'self': nada de script nem de onclick em linha.
//
// disableDomPreservation: sem a navegação "aprimorada" do Blazor. Ela relia a página inteira a
// cada voltar/avançar do navegador; com o histórico de telas (gestao-web.js, ?tela=chave), o
// voltar precisa só trocar a tela no palco, sem recarregar nada.
//
// reconnectionHandler (D71, #246): a reconexão passa pelo gestao-web.js, que na volta reenvia ao
// servidor o que a queda deixou só na tela e avisa quando um clique não chegou. A caixa e as
// tentativas continuam as do Blazor.
Blazor.start({ ssr: { disableDomPreservation: true }, circuit: { reconnectionHandler: gestaoWeb.reconexao() } });

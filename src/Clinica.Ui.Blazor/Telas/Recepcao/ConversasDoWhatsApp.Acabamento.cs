using Clinica.Application.Abstracoes;
using Clinica.Application.Servicos;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.JSInterop;

namespace Clinica.Ui.Blazor.Telas;

/// <summary>
/// O ACABAMENTO DA TELA DO WHATSAPP (25/10/2026, docs/whatsapp-nativo-implementacao.md §15): o teclado do
/// WhatsApp Web (Enter envia, Shift+Enter quebra a linha, o foco vai ao
/// campo), a ligação que cai no meio do uso (a faixa amarela) e os botões do modelo sob o balão. Num
/// arquivo à parte para as outras frentes da tela não esbarrarem; o que a tela AFIRMA vem de
/// <see cref="ConversasNaTela"/> e <see cref="ModeloDoWhatsApp"/>.
/// </summary>
public partial class ConversasDoWhatsApp
{
    private const string ModuloDaConversa = "./js/conversa-do-whatsapp.js";

    /// <summary>Desde quando o WhatsApp da clínica não responde (a faixa amarela e o rodapé); nulo = ligado.</summary>
    private DateTimeOffset? _semLigacaoDesde;

    private ElementReference _campoEl, _buscaEl;
    private bool _focarCampo, _focarBusca;
    private Task? _lendoModelosDosBotoes;

    /// <summary>Sem conversa no centro (nem carregando nem com falha): a coluna da ficha não ocupa lugar.</summary>
    private bool SemConversaNoCentro => AoLado is null && _aberta is null && !_carregandoConversa && _erroConversa is null;

    /// <summary>
    /// Enter (com Ctrl também) envia; Shift+Enter quebra a linha; Alt+Enter é do sistema. A MESMA regra do
    /// js/conversa-do-whatsapp.js, que impede a quebra de linha que o Enter faria.
    /// </summary>
    private static bool EnviaPeloEnter(KeyboardEventArgs e) => e.Key == "Enter" && !e.ShiftKey && !e.AltKey;

    /// <summary>A ligação com o WhatsApp caiu: a faixa amarela diz desde quando, até a próxima leitura que der certo.</summary>
    private void PerdeuLigacao(Exception ex)
    {
        if (ex is CrmIndisponivel and not CrmNaoConfigurado) _semLigacaoDesde ??= WhatsAppDaRecepcaoService.Agora;
    }

    // O Esc (fechar o que está por cima) mora desde a F1b num lugar só: o atalho Fechar (ConversasDoWhatsApp.CaraDeWhatsApp.cs).

    // ---------------------------------------------------------------- depois do desenho: as teclas e o foco

    private async Task AcabamentoDepoisDoDesenhoAsync(bool primeira)
    {
        if (primeira)
        {
            try
            {
                // Sem o módulo (o teste, sem navegador) o Enter continua enviando; só a quebra de linha não é impedida.
                if (await JS.InvokeAsync<IJSObjectReference>("import", ModuloDaConversa) is { } modulo)
                {
                    await modulo.InvokeVoidAsync("ligar");
                    await LigarColarEArrastarAsync(modulo); // colar print e arrastar arquivo (F3)
                }
            }
            catch (Exception ex) when (ex is JSException or JSDisconnectedException or InvalidOperationException or TaskCanceledException)
            {
                Clinica.Application.Diagnostico.Registrar("Blazor — as teclas da conversa do WhatsApp não foram ligadas", ex);
            }
        }
        var focou = _focarBusca || _focarCampo;
        if (_focarBusca) { _focarBusca = false; await FocarAsync(_buscaEl); }
        else if (_focarCampo) { _focarCampo = false; await FocarAsync(_campoEl); }
        await FocoDoPainelAoLadoAsync(focou);
    }

    // ---------------------------------------------------------------- o painel do contato na gaveta: o teclado

    private ElementReference _painelEl, _setaEl, _nomeEl;
    private IJSObjectReference? _moduloDoFoco;

    /// <summary>O painel aberto no último desenho (só no modo ao lado): o foco anda quando ele MUDA, não a cada desenho.</summary>
    private bool _painelAbertoNoDesenho;

    /// <summary>
    /// Na gaveta (modo ao lado) o painel do contato cobre a conversa inteira: ela fica <c>inert</c> por trás (o Tab e o leitor
    /// de tela não andam pelos botões escondidos), e o Esc dentro do painel volta à conversa em vez de fechar a gaveta.
    /// Na aba o painel é uma coluna ao lado, e nada disso vale.
    /// </summary>
    private bool PainelCobreAConversa => AoLado is not null && _fichaAberta;

    /// <summary>O Esc no painel da gaveta: o mesmo "fechar uma coisa" do atalho da aba (o que está por cima sai primeiro).</summary>
    private void TeclaNoPainel(KeyboardEventArgs e)
    {
        if (PainelCobreAConversa && e.Key == "Escape") FecharUmaCoisa();
    }

    /// <summary>
    /// Abriu o painel na gaveta: o foco vai para a seta "Voltar à conversa", mas só DEPOIS de o painel terminar de deslizar
    /// (js: focarDepoisDaTransicao) — o foco no meio da transição não deve brigar com ela. Voltou (seta, Esc): o foco cai no
    /// nome, se estava no painel (ou em lugar nenhum); se o próprio fechamento já pediu o campo ou a busca, quem ganha é ele.
    /// </summary>
    private async Task FocoDoPainelAoLadoAsync(bool jaFocou)
    {
        if (AoLado is null || _fichaAberta == _painelAbertoNoDesenho) return;
        _painelAbertoNoDesenho = _fichaAberta;
        if (jaFocou) return;
        try
        {
            _moduloDoFoco ??= await JS.InvokeAsync<IJSObjectReference>("import", ModuloDaConversa);
            if (_moduloDoFoco is null) return; // o teste, sem navegador
            if (_fichaAberta) await _moduloDoFoco.InvokeVoidAsync("focarDepoisDaTransicao", _painelEl, _setaEl);
            else await _moduloDoFoco.InvokeVoidAsync("voltarDoPainel", _painelEl, _nomeEl);
        }
        catch (Exception ex) when (ex is JSException or JSDisconnectedException or InvalidOperationException or TaskCanceledException) { }
    }

    // O campo pode não estar na tela (janela fechada, encerrada): sem ele, o foco fica onde estava. SEM ROLAR: no
    // celular a conversa ainda está deslizando para dentro quando o foco chega, e o foco comum rolava a página
    // (overflow:hidden também rola) até o campo — a tela ficava deslocada para o lado (foto 31 em 480).
    private static async Task FocarAsync(ElementReference el)
    {
        try { await el.FocusAsync(preventScroll: true); }
        catch (Exception ex) when (ex is JSException or JSDisconnectedException or InvalidOperationException or TaskCanceledException) { }
    }

    // ---------------------------------------------------------------- os botões do modelo sob o balão

    /// <summary>
    /// A conversa tem mensagem que saiu por modelo: os modelos do número dela são lidos UMA vez (a mesma lista do
    /// popover "Modelos"), para desenhar os botões que a pessoa recebeu. Falhou, o balão fica sem eles (log).
    /// </summary>
    private void PedirModelosDosBotoes(ConversaDoWhatsApp c)
    {
        if (c.Sms || c.Conversa is not { } conversa || !c.LinhaDoTempo.Any(i => i.Modelo is not null)) return;
        if (_modelos is not null && _remetenteDosModelos == conversa.Sender || _lendoModelosDosBotoes is { IsCompleted: false }) return;
        _lendoModelosDosBotoes = LerModelosDosBotoesAsync(conversa.Sender);
    }

    private async Task LerModelosDosBotoesAsync(string remetente)
    {
        try
        {
            using var escopo = Escopo();
            var modelos = await escopo.ServiceProvider.GetRequiredService<WhatsAppDaRecepcaoService>().ModelosAsync(remetente);
            if (Descartada || _modelos is not null && _remetenteDosModelos == remetente) return;
            _modelos = modelos;
            _remetenteDosModelos = remetente;
            StateHasChanged();
        }
        catch (Exception ex) when (ex is RecusaDoCrm or CrmIndisponivel)
        {
            Clinica.Application.Diagnostico.Registrar("Blazor — os botões dos modelos do WhatsApp não puderam ser lidos", ex);
        }
    }

    /// <summary>Os botões do modelo por que a mensagem saiu (os do número da conversa), ou nenhum.</summary>
    private IReadOnlyList<string> BotoesDoModelo(ConversaDoWhatsApp c, ItemDaConversa item)
        => item.Tipo != TipoNaLinhaDoTempo.Enviada || item.Modelo is null || c.Conversa?.Sender != _remetenteDosModelos ? []
            : ModeloDoWhatsApp.Botoes(item.Modelo, _modelos);
}

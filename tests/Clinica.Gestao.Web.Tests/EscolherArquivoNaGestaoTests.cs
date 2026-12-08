using Clinica.Gestao.Web.Hospedagem;
using Clinica.Ui.Blazor.Hospedagem;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.JSInterop;
using Xunit;

namespace Clinica.Gestao.Web.Tests;

/// <summary>
/// Dez/2026, homologação do portal (Extrato › Abrir extrato): o seletor de arquivo do navegador usava o prazo
/// padrão de 1 min da interop, e o .ofx escolhido depois disso era IGNORADO com "A task was canceled". O
/// navegador aqui é FALSO; nada sobe de verdade.
/// </summary>
public sealed class EscolherArquivoNaGestaoTests
{
    private sealed class NavegadorFalso(Exception? falha = null) : IJSRuntime
    {
        /// <summary>Nulo quando a chamada veio SEM token (a sobrecarga que leva o prazo padrão da interop).</summary>
        public readonly List<(string Id, CancellationToken? Ct)> Chamadas = [];

        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, object?[]? args)
        {
            Chamadas.Add((identifier, null));
            return Responder<TValue>();
        }

        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, CancellationToken cancellationToken, object?[]? args)
        {
            Chamadas.Add((identifier, cancellationToken));
            return Responder<TValue>();
        }

        private ValueTask<TValue> Responder<TValue>()
            => falha is null ? ValueTask.FromResult(default(TValue)!) : ValueTask.FromException<TValue>(falha);
    }

    private static HostDaTelaWeb Host(IJSRuntime js, Notificacoes notificacoes)
        => new(js, notificacoes, new NavegacaoDaGestao(), new ServiceCollection().BuildServiceProvider().GetRequiredService<IServiceScopeFactory>(),
            new PedidoDaTelaDoPaciente(), new PedidoDaFichaDoBalcao());

    [Fact]
    public async Task Escolher_arquivo_espera_a_pessoa_alem_do_minuto_padrao_da_interop()
    {
        var js = new NavegadorFalso();
        var r = await Host(js, new Notificacoes()).EscolherArquivoAsync("OFX|*.ofx", "Abrir extrato");

        Assert.Null(r); // desistiu: o navegador falso devolve nulo
        var (id, ct) = Assert.Single(js.Chamadas);
        Assert.Equal("gestaoWeb.escolher", id);
        Assert.NotNull(ct); // com prazo próprio, nunca a sobrecarga do minuto padrão
        Assert.True(HostDaTelaWeb.PrazoDaEscolha >= TimeSpan.FromMinutes(10));
    }

    [Fact]
    public async Task Escolha_que_passa_do_prazo_diz_o_que_fazer_em_vez_de_A_task_was_canceled()
    {
        var notificacoes = new Notificacoes();
        var r = await Host(new NavegadorFalso(new TaskCanceledException()), notificacoes).EscolherArquivoAsync("OFX|*.ofx", "Abrir extrato");

        Assert.Null(r);
        var aviso = Assert.Single(notificacoes.Ativas);
        Assert.Equal(TomNotificacao.Erro, aviso.Tom);
        Assert.Equal(HostDaTelaWeb.FraseDaEscolhaDemorada, aviso.Texto);
    }
}

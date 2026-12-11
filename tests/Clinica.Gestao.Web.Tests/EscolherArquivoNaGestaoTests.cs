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
    public void A_entrada_de_arquivo_fica_presa_a_pagina_enquanto_a_pessoa_escolhe()
    {
        // Reteste dez/2026: com o prazo já em 20 min, o .ofx escolhido depois de 70 s continuava ignorado. A entrada
        // nascia SOLTA (fora da página) e a coleta de lixo do navegador a levava antes do 'change'; forçar a coleta
        // aos 3 s reproduzia o mesmo sumiço. O navegador não roda aqui, então a rede lê o próprio JS.
        var raiz = new DirectoryInfo(AppContext.BaseDirectory);
        while (raiz is not null && !File.Exists(Path.Combine(raiz.FullName, "Clinica.sln"))) raiz = raiz.Parent;
        var js = File.ReadAllText(Path.Combine(raiz!.FullName, "src", "Clinica.Gestao.Web", "wwwroot", "gestao-web.js"));
        var inicio = js.IndexOf("escolher(aceitar, teto)", StringComparison.Ordinal);
        Assert.True(inicio >= 0);
        var escolher = js[inicio..js.IndexOf("async copiar(", inicio, StringComparison.Ordinal)];

        Assert.Contains("entrada.hidden = true", escolher);
        Assert.Contains("document.body.append(entrada)", escolher); // presa à página: a coleta não a leva
        Assert.Contains("entrada.remove()", escolher);              // e sai quando a pessoa responde (ou desiste)
        Assert.True(escolher.IndexOf("document.body.append(entrada)", StringComparison.Ordinal)
                    < escolher.IndexOf("entrada.click()", StringComparison.Ordinal)); // antes de abrir o seletor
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

    [Theory]
    // G8-D2 (homologação de 11/12): "Todos os arquivos|*.*" virava accept=".zip,.*" e o navegador
    // oferecia qualquer arquivo — foi assim que um ZIP entrou pelo botão do CSV.
    [InlineData("ZIP do Smart Clinic (*.zip)|*.zip|Todos os arquivos|*.*", ".zip")]
    [InlineData("CSV (*.csv;*.txt)|*.csv;*.txt|Todos os arquivos|*.*", ".csv,.txt")]
    public void O_filtro_todos_os_arquivos_nao_vira_accept(string filtro, string esperado)
        => Assert.Equal(esperado, HostDaTelaWeb.Aceitar(filtro));
}

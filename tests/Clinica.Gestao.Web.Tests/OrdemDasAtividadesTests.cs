using Clinica.Gestao.Web.Hospedagem;
using Xunit;

namespace Clinica.Gestao.Web.Tests;

/// <summary>Homologação de 22/12/2026: a tecla digitada por último não pode ser tratada antes da penúltima.</summary>
public class OrdemDasAtividadesTests
{
    [Fact]
    public async Task Conferencia_que_volta_primeiro_nao_passa_na_frente()
    {
        var fila = new FilaDaConexao();
        var lenta = new TaskCompletionSource<bool>();
        var campo = "";

        var penultima = fila.ExecutarAsync(() => lenta.Task, () => { campo = "Carga 3"; return Task.CompletedTask; });
        var ultima = fila.ExecutarAsync(() => Task.FromResult(true), () => { campo = "Carga 35"; return Task.CompletedTask; });

        Assert.False(ultima.IsCompleted);
        lenta.SetResult(true);
        await Task.WhenAll(penultima, ultima).WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal("Carga 35", campo);
    }

    [Fact]
    public async Task Atividade_demorada_nao_segura_a_seguinte()
    {
        var fila = new FilaDaConexao();
        var gravando = new TaskCompletionSource();
        var primeira = fila.ExecutarAsync(() => Task.FromResult(true), () => gravando.Task);
        await fila.ExecutarAsync(() => Task.FromResult(true), () => Task.CompletedTask).WaitAsync(TimeSpan.FromSeconds(10));
        Assert.False(primeira.IsCompleted);
        gravando.SetResult();
        await primeira;
    }

    [Fact]
    public async Task Recusada_ou_com_falha_passa_a_vez_sem_executar()
    {
        var fila = new FilaDaConexao();
        var executou = 0;
        await fila.ExecutarAsync(() => Task.FromResult(false), () => { executou++; return Task.CompletedTask; });
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            fila.ExecutarAsync(() => throw new InvalidOperationException(), () => { executou++; return Task.CompletedTask; }));
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            fila.ExecutarAsync(() => Task.FromException<bool>(new InvalidOperationException()), () => { executou++; return Task.CompletedTask; }));
        await fila.ExecutarAsync(() => Task.FromResult(true), () => { executou++; return Task.CompletedTask; }).WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal(1, executou);
    }
}

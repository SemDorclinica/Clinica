using Clinica.Application.Servicos;
using Clinica.Domain;
using FluentAssertions;
using Xunit;

namespace Clinica.Tests;

/// <summary>
/// A falha como frase (homologação dez/2026, D10): a recusa de regra chega a quem atende como
/// está; a falha técnica, nunca em texto cru.
/// </summary>
public class FalhaNaTelaTests
{
    private static Exception Lancada(Func<Exception> criar)
    {
        try { throw criar(); }
        catch (Exception ex) { return ex; }
    }

    [Fact]
    public void Recusa_de_regra_lancada_pela_casa_passa_como_esta()
        => FalhaNaTela.Frase(Lancada(() => new InvalidOperationException("Informe o motivo do cancelamento.")))
            .Should().Be("Informe o motivo do cancelamento.");

    [Fact]
    public void Arquivo_recusado_pela_casa_mantem_a_frase_clara()
        => FalhaNaTela.Frase(Lancada(() => new InvalidDataException("O arquivo não parece um extrato OFX.")))
            .Should().Be("O arquivo não parece um extrato OFX.");

    [Fact]
    public void ArgumentException_perde_o_nome_do_parametro()
        => FalhaNaTela.Frase(Lancada(() => new ArgumentException("Valor inválido.", "valor")))
            .Should().Be("Valor inválido.");

    [Theory]
    [InlineData(typeof(TaskCanceledException))]
    [InlineData(typeof(TimeoutException))]
    [InlineData(typeof(IOException))]
    [InlineData(typeof(HttpRequestException))]
    [InlineData(typeof(NullReferenceException))]
    [InlineData(typeof(ArgumentNullException))]
    [InlineData(typeof(KeyNotFoundException))]
    public void Falha_tecnica_vira_frase_para_quem_atende(Type tipo)
        => FalhaNaTela.Frase(Lancada(() => (Exception)Activator.CreateInstance(tipo, "Connection reset by peer")!))
            .Should().Be(FalhaNaTela.Tecnica);

    [Fact]
    public void InvalidOperationException_lancada_pela_biblioteca_e_tecnica()
    {
        // O EF lança InvalidOperationException em inglês ("A second operation was started...").
        var ex = new InvalidOperationException("A second operation was started on this context instance.") { Source = "Microsoft.EntityFrameworkCore" };
        FalhaNaTela.Frase(ex).Should().Be(FalhaNaTela.Tecnica);

        var linq = Lancada(() => { _ = Array.Empty<int>().First(); return new Exception(); });
        FalhaNaTela.Frase(linq).Should().Be(FalhaNaTela.Tecnica);
    }

    [Fact]
    public void Excecao_de_biblioteca_pelo_namespace_e_tecnica()
        => FalhaNaTela.Frase(new Microsoft.EntityFrameworkCore.DbUpdateException("An error occurred while saving the entity changes."))
            .Should().Be(FalhaNaTela.Tecnica);

    [Fact]
    public void Arquivo_ilegivel_pela_biblioteca_fala_do_conteudo_e_nao_do_sistema()
    {
        var xml = Lancada(() => { System.Xml.Linq.XDocument.Parse("isto não é xml"); return new Exception(); });
        FalhaNaTela.Frase(xml).Should().Be(FalhaNaTela.FormatoInvalido);
        var numero = Lancada(() => { _ = int.Parse("abc"); return new Exception(); });
        FalhaNaTela.Frase(numero).Should().Be(FalhaNaTela.FormatoInvalido);
    }

    [Fact]
    public void Formato_recusado_pela_casa_mantem_a_frase_da_casa()
        => FalhaNaTela.Frase(Lancada(() => new FormatException("Número da guia fora do formato do convênio.")))
            .Should().Be("Número da guia fora do formato do convênio.");

    [Fact]
    public void Agregada_de_uma_so_le_a_de_dentro()
        => FalhaNaTela.Frase(new AggregateException(Lancada(() => new InvalidOperationException("Sem saldo para devolver."))))
            .Should().Be("Sem saldo para devolver.");

    [Fact]
    public void Mensagem_vazia_nao_vira_aviso_em_branco()
        => FalhaNaTela.Frase(Lancada(() => new InvalidOperationException(" "))).Should().Be(FalhaNaTela.Tecnica);
}

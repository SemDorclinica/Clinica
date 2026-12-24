using Clinica.Application.Modelos;
using Clinica.Domain.Entities;
using Clinica.Tests.Homologacao20261222;
using FluentAssertions;
using Xunit;

namespace Clinica.Tests.Homologacao20261224;

/// <summary>
/// D280 (homologação do PR 112): na folha do documento, o × e o Esc perguntavam duas vezes, a genérica do Modal e
/// depois a da folha. Ficou só a da folha, que por isso conta tudo o que a genérica pegava e que se perde ao fechar.
/// </summary>
public class UmaPerguntaAoFecharODocumentoTests
{
    private static readonly HerancaDaSessao Sessao = new(10, "M54.5", "Lombalgia", new TimeOnly(9, 0), new TimeOnly(10, 0));

    private static RascunhoDeDocumento Folha(TipoDocumentoClinico tipo, HerancaDaSessao? heranca = null) => new(10, tipo, heranca);

    [Fact]
    public void A_folha_cala_a_pergunta_generica_do_Modal()
    {
        var form = File.ReadAllText(Path.Combine(ClassesSoCompactoTests.Raiz(), "src/Clinica.Ui.Blazor/Formularios/Documentos/DocumentoForm.razor"));
        form.Should().Contain("AoFechar=\"FecharAsync\" PerguntaAoFechar=\"true\"");
        form.Split("Descartar o documento?").Should().HaveCount(2);
    }

    [Fact]
    public void O_que_so_a_pergunta_generica_pegava_continua_perguntando()
    {
        Folha(TipoDocumentoClinico.Receita).FecharPerdeTexto.Should().BeFalse();
        new RascunhoDeDocumento(10, TipoDocumentoClinico.Receita) { Titulo = "Receita de uso contínuo" }.FecharPerdeTexto.Should().BeTrue();
        new RascunhoDeDocumento(10, TipoDocumentoClinico.Comparecimento) { HoraChegadaTexto = "09:00" }.FecharPerdeTexto.Should().BeTrue();
        new RascunhoDeDocumento(10, TipoDocumentoClinico.Comparecimento) { PeriodoInicio = new DateOnly(2026, 12, 22) }.FecharPerdeTexto.Should().BeTrue();

        var exame = Folha(TipoDocumentoClinico.PedidoExame);
        exame.Itens[0].Quantidade = "1";
        exame.FecharPerdeTexto.Should().BeTrue();
    }

    [Fact]
    public void O_que_veio_da_sessao_nao_se_perde_e_o_que_a_pessoa_trocou_se_perde()
    {
        Folha(TipoDocumentoClinico.Atestado, Sessao).FecharPerdeTexto.Should().BeFalse();

        var comparecimento = Folha(TipoDocumentoClinico.Comparecimento, Sessao);
        comparecimento.HorasVieramDaSessao.Should().BeTrue();
        comparecimento.FecharPerdeTexto.Should().BeFalse();
        comparecimento.HoraSaidaTexto = "11:15";
        comparecimento.FecharPerdeTexto.Should().BeTrue();

        var exame = Folha(TipoDocumentoClinico.PedidoExame, Sessao);
        exame.IndicacaoVeioDaSessao.Should().BeTrue();
        exame.FecharPerdeTexto.Should().BeFalse();
        exame.Itens[0].Detalhe = "Lombalgia há seis meses";
        exame.FecharPerdeTexto.Should().BeTrue();
    }

    [Fact]
    public void A_nova_versao_so_pergunta_quando_mudou_alguma_coisa()
    {
        var anterior = new DocumentoClinico
        {
            PacienteId = 10, Tipo = TipoDocumentoClinico.LaudoMedico, Titulo = "Laudo", Corpo = "Linha um\r\nLinha dois", Cid = "M54.5"
        };
        RascunhoDeDocumento Nova() => new(10, TipoDocumentoClinico.LaudoMedico, versaoDe: anterior);

        Nova().FecharPerdeTexto.Should().BeFalse();
        // O editor devolve a quebra de linha como "\n": não é mudança.
        var relida = Nova(); relida.Corpo = "Linha um\nLinha dois";
        relida.FecharPerdeTexto.Should().BeFalse();

        var corrigida = Nova(); corrigida.Corpo = "Linha um corrigida\nLinha dois";
        corrigida.FecharPerdeTexto.Should().BeTrue();
        var autorizada = Nova(); autorizada.CidAutorizado = true;
        autorizada.FecharPerdeTexto.Should().BeTrue();
    }
}

using System.Xml.Linq;
using Clinica.Application.Modelos;
using Clinica.Application.Servicos;
using Clinica.Domain;
using Clinica.Domain.Entities;
using FluentAssertions;
using Xunit;

namespace Clinica.Tests;

public class TissExportServiceTests
{
    private static readonly XNamespace Ans = "http://www.ans.gov.br/padroes/tiss/schemas";

    private static (CodigoFaturamento Codigo, DadosPrestador Prestador) CriarGuiaBaixada()
    {
        var paciente = new Paciente
        {
            Id = 1, Nome = "Maria Silva", Documento = "52998224725",
            Carteirinha = "0064.1234.5678", Convenio = Convenio.UnimedIntercambio
        };
        var atendimento = new Atendimento { Id = 10, Data = new DateOnly(2026, 7, 10), Paciente = paciente };
        var codigo = new CodigoFaturamento
        {
            Id = 100, AtendimentoId = 10, Atendimento = atendimento,
            Tipo = TipoCodigo.Acupuntura, Ordem = OrdemCodigo.Primeiro,
            NumeroGuiaReal = "GUIA-123", DataBaixa = new DateOnly(2026, 7, 11)
        };
        var prestador = new DadosPrestador
        {
            CodigoNaOperadora = "PREST-9",
            RegistroAnsOperadora = "326305",
            Cnpj = "12345678000190",
            CodigosTuss = { [TipoCodigo.Acupuntura] = "31602185" }
        };
        return (codigo, prestador);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("31601014")]
    [InlineData("10101012")]
    [InlineData("123")]
    public void Lote_com_guia_de_eletro_e_TUSS_da_eletro_vazio_ou_invalido_e_bloqueado_sem_XML(string? tussDaEletro)
    {
        var (acupuntura, prestador) = CriarGuiaBaixada();
        var eletro = new CodigoFaturamento
        {
            Id = 101, AtendimentoId = 10, Atendimento = acupuntura.Atendimento,
            Tipo = TipoCodigo.Eletroacupuntura, Ordem = OrdemCodigo.Segundo,
            NumeroGuiaReal = "GUIA-124", DataBaixa = new DateOnly(2026, 7, 12)
        };
        if (tussDaEletro is not null) prestador.CodigosTuss[TipoCodigo.Eletroacupuntura] = tussDaEletro;
        var servico = new TissExportService();

        TissExportService.BloqueiosDoLote([acupuntura, eletro], prestador).Should().ContainSingle(b => b.Contains("Eletroacupuntura"));
        // D36: o aviso diz a tela pelo nome que ela tem — não há "Parâmetros" no menu.
        TissExportService.BloqueiosDoLote([acupuntura, eletro], prestador).Single()
            .Should().Contain("Tabela de preços › Convênios › Código TUSS da eletroacupuntura").And.NotContain("Parâmetros");
        var gerar = () => servico.GerarLoteXml([acupuntura, eletro], prestador, "9");
        gerar.Should().Throw<InvalidOperationException>().WithMessage("*Eletroacupuntura*");
        // A acupuntura sozinha segue gerando: o bloqueio é só da eletro.
        TissExportService.BloqueiosDoLote([acupuntura], prestador).Should().BeEmpty();
    }

    [Theory]
    [InlineData("31601014")]
    [InlineData("10101012")]
    public void Lote_com_eletro_gravada_com_o_codigo_da_acupuntura_ou_da_consulta_e_bloqueado_mesmo_com_TUSS_do_prestador_valido(string gravado)
    {
        var (acupuntura, prestador) = CriarGuiaBaixada();
        prestador.CodigosTuss[TipoCodigo.Eletroacupuntura] = "31602030";
        var eletro = new CodigoFaturamento
        {
            Id = 101, AtendimentoId = 10, Atendimento = acupuntura.Atendimento,
            Tipo = TipoCodigo.Eletroacupuntura, Ordem = OrdemCodigo.Segundo,
            NumeroGuiaReal = "GUIA-124", DataBaixa = new DateOnly(2026, 7, 12),
            GuiaAns = new GuiaTissConsulta { CodigoProcedimento = gravado }
        };

        TissExportService.BloqueiosDoLote([acupuntura, eletro], prestador).Should().ContainSingle(b => b.Contains("1 guia de eletroacupuntura está gravada"));
        var gerar = () => new TissExportService().GerarLoteXml([acupuntura, eletro], prestador, "9");
        gerar.Should().Throw<InvalidOperationException>().WithMessage("*eletroacupuntura*");
        eletro.GuiaAns.CodigoProcedimento = "31602030";
        TissExportService.BloqueiosDoLote([acupuntura, eletro], prestador).Should().BeEmpty();
    }

    [Fact]
    public void Lote_com_eletro_e_TUSS_proprio_gera_com_o_codigo_da_eletro()
    {
        var (acupuntura, prestador) = CriarGuiaBaixada();
        var eletro = new CodigoFaturamento
        {
            Id = 101, AtendimentoId = 10, Atendimento = acupuntura.Atendimento,
            Tipo = TipoCodigo.Eletroacupuntura, Ordem = OrdemCodigo.Segundo,
            NumeroGuiaReal = "GUIA-124", DataBaixa = new DateOnly(2026, 7, 12)
        };
        prestador.CodigosTuss[TipoCodigo.Eletroacupuntura] = "31602030";

        TissExportService.BloqueiosDoLote([acupuntura, eletro], prestador).Should().BeEmpty();
        var xml = new TissExportService().GerarLoteXml([acupuntura, eletro], prestador, "9");
        xml.Should().NotContain("<ans:codigoProcedimento></ans:codigoProcedimento>");
    }

    [Fact]
    public void GerarLoteXml_Padrao401_ComGuiaSpSadtEEpilogo()
    {
        var (codigo, prestador) = CriarGuiaBaixada();

        var xml = new TissExportService().GerarLoteXml(new[] { codigo }, prestador, "7");
        var doc = XDocument.Parse(xml);

        doc.Root!.Name.Should().Be(Ans + "mensagemTISS");
        doc.Descendants(Ans + "Padrao").Single().Value.Should().Be("4.01.00");
        doc.Descendants(Ans + "numeroLote").Single().Value.Should().Be("7");

        // Acupuntura é procedimento → guia SP/SADT (não guia de consulta).
        doc.Descendants(Ans + "guiaSP-SADT").Should().HaveCount(1);
        doc.Descendants(Ans + "guiaConsulta").Should().BeEmpty();
        doc.Descendants(Ans + "codigoProcedimento").Single().Value.Should().Be("31602185");
        doc.Descendants(Ans + "numeroGuiaPrestador").Single().Value.Should().Be("GUIA-123");

        // TISS 4: beneficiário identificado pela carteirinha (sem nome).
        doc.Descendants(Ans + "numeroCarteira").Single().Value.Should().Be("0064.1234.5678");
        doc.Descendants(Ans + "nomeBeneficiario").Should().BeEmpty();

        // Epílogo com hash presente (MD5 = 32 hex).
        doc.Descendants(Ans + "hash").Single().Value.Should().MatchRegex("^[0-9a-f]{32}$");
    }

    [Fact]
    public void GerarLoteXml_ConsultaPura_ViraGuiaConsulta()
    {
        var (codigo, prestador) = CriarGuiaBaixada();
        codigo.Tipo = TipoCodigo.Consulta;
        prestador.CodigosTuss[TipoCodigo.Consulta] = "10101012";

        var xml = new TissExportService().GerarLoteXml(new[] { codigo }, prestador, "8");
        var doc = XDocument.Parse(xml);

        doc.Descendants(Ans + "guiaConsulta").Should().HaveCount(1);
        doc.Descendants(Ans + "guiaSP-SADT").Should().BeEmpty();
        doc.Descendants(Ans + "codigoProcedimento").Single().Value.Should().Be("10101012");
    }

    [Fact]
    public void GerarLoteXml_IgnoraGuiasNaoBaixadas()
    {
        var paciente = new Paciente { Id = 1, Nome = "X", Convenio = Convenio.Amil };
        var atendimento = new Atendimento { Id = 5, Data = new DateOnly(2026, 7, 10), Paciente = paciente };
        var aberto = new CodigoFaturamento { Id = 1, AtendimentoId = 5, Atendimento = atendimento, Tipo = TipoCodigo.Acupuntura };

        var xml = new TissExportService().GerarLoteXml(new[] { aberto }, new DadosPrestador(), "1");
        var doc = XDocument.Parse(xml);

        doc.Descendants(Ans + "guiaSP-SADT").Should().BeEmpty();
        doc.Descendants(Ans + "guiaConsulta").Should().BeEmpty();
    }

    [Fact]
    public void GerarRecursoGlosaXml_UmaGuiaPorGlosa_ComMotivoAns_NaEstruturaDoXsd()
    {
        var (codigo, prestador) = CriarGuiaBaixada();
        codigo.RegistrarGlosa(new DateOnly(2026, 7, 20), "quantidade divergente", "2006", 30);
        codigo.Lote = new LoteTiss { Id = 3, Numero = 3, ProtocoloOperadora = "778899" };

        var xml = new TissExportService().GerarRecursoGlosaXml(
            new[] { new TissExportService.ItemDoRecurso(codigo, "Sessão realizada conforme pedido médico.", 139m) },
            prestador, "260720000101", new DateOnly(2026, 7, 21));
        var doc = XDocument.Parse(xml);

        doc.Descendants(Ans + "identificacaoTransacao")
            .Single().Element(Ans + "tipoTransacao")!.Value.Should().Be("RECURSO_GLOSA");
        doc.Descendants(Ans + "guiaRecursoGlosa").Should().HaveCount(1);
        doc.Descendants(Ans + "recursoGuia").Should().HaveCount(1);
        doc.Descendants(Ans + "numeroGuiaOrigem").Single().Value.Should().Be("GUIA-123");
        doc.Descendants(Ans + "codGlosaGuia").Single().Value.Should().Be("2006");
        doc.Descendants(Ans + "numeroLote").Single().Value.Should().Be("3");
        doc.Descendants(Ans + "numeroProtocolo").Single().Value.Should().Be("778899");
        doc.Descendants(Ans + "valorTotalRecursado").Single().Value.Should().Be("139.00");
        doc.Descendants(Ans + "hash").Should().HaveCount(1);
    }
}

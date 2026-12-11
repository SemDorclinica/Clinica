using Clinica.Application.Modelos;
using Clinica.Application.Servicos;
using Clinica.Domain;
using Clinica.Domain.Entities;
using FluentAssertions;
using Xunit;

namespace Clinica.Tests.Homologacao20261211;

/// <summary>
/// B4 (homologação 11/12/2026): o recurso de glosa saía com a justificativa e o Registro ANS
/// vazios e numa estrutura que o XSD 4.01.00 recusa. Dados fictícios.
/// </summary>
public class RecursoDeGlosaTissTests
{
    private static DadosPrestador Prestador(string? registro = "123456") => new()
    {
        RegistroAnsOperadora = registro,
        CodigoNaOperadora = "PRE-1",
        Cnpj = "12345678000190"
    };

    private static CodigoFaturamento Glosada(int id, string numero, string? motivoCodigo, LoteTiss? lote)
    {
        var paciente = new Paciente { Nome = "Paciente Ficticio", Convenio = Convenio.UnimedPadrao };
        var atendimento = new Atendimento { Id = id, Data = new DateOnly(2026, 11, 3), Paciente = paciente };
        var c = new CodigoFaturamento { Id = id, AtendimentoId = id, Atendimento = atendimento, Tipo = TipoCodigo.Acupuntura };
        c.DarBaixa(new DateOnly(2026, 11, 4), numero, "hml", null);
        c.RegistrarGlosa(new DateOnly(2026, 11, 20), "quantidade divergente", motivoCodigo);
        c.Lote = lote;
        c.LoteTissId = lote?.Id;
        return c;
    }

    [Fact]
    public void Recurso_gerado_passa_no_XSD_4_01_00()
    {
        var lote = new LoteTiss { Id = 7, Numero = 7, ProtocoloOperadora = "445566" };
        var itens = new[]
        {
            new TissExportService.ItemDoRecurso(Glosada(1, "900000001", "2006", lote), "Sessão feita conforme pedido médico anexo.", 139m),
            new TissExportService.ItemDoRecurso(Glosada(2, "900000002", "1201", lote), "Carteirinha válida na data do atendimento.", 80.5m)
        };

        var xml = new TissExportService().GerarRecursoGlosaXml(itens, Prestador(), "261211080001", new DateOnly(2026, 12, 11));

        TissXsdEmbutido.Validar(xml).Should().BeEmpty();
        xml.Should().Contain("<ans:valorTotalRecursado>219.50</ans:valorTotalRecursado>");
        xml.Should().Contain("<ans:registroANS>123456</ans:registroANS>");
    }

    [Fact]
    public void Critica_diz_o_que_falta_antes_de_gerar()
    {
        var semProtocolo = new LoteTiss { Id = 8, Numero = 8 };
        var glosas = new[]
        {
            Glosada(1, "900000003", "9999", semProtocolo),
            Glosada(2, "900000004", "2006", null)
        };

        var problemas = TissExportService.CriticarRecurso(glosas, Prestador(registro: null));

        problemas.Should().Contain(p => p.Contains("9999 (Outro motivo)"));
        problemas.Should().Contain(p => p.Contains("não está em nenhum lote"));
        problemas.Should().Contain(p => p.Contains("Lote 8") && p.Contains("Registro ANS"));
        problemas.Should().Contain(p => p.Contains("Lote 8") && p.Contains("protocolo"));
    }

    [Fact]
    public void Glosas_de_lotes_diferentes_saem_em_arquivos_separados()
    {
        var a = new LoteTiss { Id = 1, Numero = 1, ProtocoloOperadora = "1" };
        var b = new LoteTiss { Id = 2, Numero = 2, ProtocoloOperadora = "2" };

        var grupos = TissExportService.SepararPorLote(new[] { Glosada(1, "1", "2006", b), Glosada(2, "2", "2006", a), Glosada(3, "3", "2006", b) });

        grupos.Select(g => g.Count).Should().Equal(1, 2);
        var misturado = () => new TissExportService().GerarRecursoGlosaXml(
            new[] { new TissExportService.ItemDoRecurso(grupos[0][0], "x", 1m), new TissExportService.ItemDoRecurso(grupos[1][0], "y", 1m) },
            Prestador(), "1", new DateOnly(2026, 12, 11));
        misturado.Should().Throw<InvalidOperationException>().WithMessage("*um lote só*");
    }
}

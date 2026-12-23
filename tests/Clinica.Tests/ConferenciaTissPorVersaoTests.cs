using Clinica.Application.Modelos;
using Clinica.Application.Servicos;
using Clinica.Domain;
using Clinica.Domain.Entities;
using FluentAssertions;
using Xunit;

namespace Clinica.Tests;

/// <summary>
/// D55 (homologação de dez/2026): o arquivo da Saúde Petrobras sai em TISS 4.03.00 e era conferido no
/// XSD 4.01.00, que acusava a versão e os códigos novos num arquivo certo. Cada arquivo passa a ser
/// conferido na versão que ele declara. Dados fictícios.
/// </summary>
public class ConferenciaTissPorVersaoTests
{
    private const string Petrobras = "422631";
    private const string Unimed = "326305";
    private static readonly DateOnly Dia = new(2026, 12, 17);

    private static DadosPrestador Prestador(string registroAns) => new()
    {
        RegistroAnsOperadora = registroAns,
        CodigoNaOperadora = "12345678000190",
        Cnpj = "12345678000190"
    };

    /// <summary>Uma consulta baixada com a guia conferida, como a baixa a grava.</summary>
    private static CodigoFaturamento Consulta(string registroAns, string cbos = "225133")
    {
        var convenio = registroAns == Petrobras ? Convenio.Petrobras : Convenio.UnimedPadrao;
        var codigo = new CodigoFaturamento
        {
            Id = 1, AtendimentoId = 1, Tipo = TipoCodigo.Consulta,
            Atendimento = new Atendimento
            {
                Id = 1, Data = Dia,
                Paciente = new Paciente { Nome = "Paciente Ficticio", Convenio = convenio, Carteirinha = "000123456789" }
            }
        };
        codigo.DarBaixa(Dia, "900000001", "teste", null);
        codigo.GuiaAns = new GuiaTissConsulta
        {
            RegistroAns = registroAns,
            NumeroCarteira = "000123456789",
            NomeBeneficiario = "Paciente Ficticio",
            CodigoPrestadorNaOperadora = "12345678000190",
            NomeContratado = "Clínica Fictícia Ltda",
            Cnes = "9999999",
            NomeProfissional = "Dra. Fictícia",
            ConselhoProfissional = "06",
            NumeroConselho = "123456",
            UfConselho = "33",
            Cbos = cbos,
            IndicacaoAcidente = "9",
            RegimeAtendimento = "01",
            DataAtendimento = Dia,
            CodigoTabela = "22",
            TipoConsulta = "1",
            CodigoProcedimento = "10101012",
            ValorProcedimento = 139.00m
        };
        return codigo;
    }

    /// <summary>O lote como a tela o gera, e como a 2ª via o gera de novo: a mesma chamada.</summary>
    private static string Lote(string registroAns, string cbos = "225133")
        => new TissExportService().GerarLoteXml([Consulta(registroAns, cbos)], Prestador(registroAns), "7");

    private static string Recurso(string registroAns)
    {
        var lote = new LoteTiss { Id = 7, Numero = 7, ProtocoloOperadora = "445566", RegistroAnsOperadora = registroAns };
        var glosada = Consulta(registroAns);
        glosada.RegistrarGlosa(Dia.AddDays(10), "quantidade divergente", "2006");
        glosada.Lote = lote;
        glosada.LoteTissId = lote.Id;
        return new TissExportService().GerarRecursoGlosaXml(
            [new TissExportService.ItemDoRecurso(glosada, "Sessão feita conforme pedido médico anexo.", 139m)],
            Prestador(registroAns), "261223080001", Dia.AddDays(12));
    }

    [Theory]
    [InlineData(Petrobras, "4.03.00")]
    [InlineData(Unimed, "4.01.00")]
    public void Lote_segunda_via_e_recurso_certos_passam_sem_aviso_na_versao_que_declaram(string registroAns, string versao)
    {
        foreach (var xml in new[] { Lote(registroAns), Recurso(registroAns) })
        {
            xml.Should().Contain($"<ans:Padrao>{versao}</ans:Padrao>");
            TissXsdEmbutido.VersaoDaConferencia(xml).Should().Be(versao);
            TissXsdEmbutido.Validar(xml).Should().BeEmpty();
            ExportacaoLoteTiss.ValidarXml(xml, null).Should().BeEmpty();
        }
    }

    [Theory]
    [InlineData(Petrobras, "4.03")]
    [InlineData(Unimed, "4.01")]
    public void Erro_de_verdade_continua_acusado_e_a_frase_diz_a_versao(string registroAns, string versao)
    {
        // CBO fora da tabela da ANS nas duas versões.
        var problemas = ExportacaoLoteTiss.ValidarXml(Lote(registroAns, cbos: "111111"), null);

        problemas.Should().NotBeEmpty().And.OnlyContain(p => p.StartsWith($"Padrão TISS {versao} (XSD)"));
        problemas.Should().Contain(p => p.Contains("111111"));
    }

    [Fact]
    public void O_codigo_que_so_a_4_03_tem_passa_nela_e_continua_recusado_na_4_01()
    {
        ExportacaoLoteTiss.ValidarXml(Lote(Petrobras, cbos: "223575"), null).Should().BeEmpty();
        ExportacaoLoteTiss.ValidarXml(Lote(Unimed, cbos: "223575"), null).Should().Contain(p => p.Contains("223575"));
    }

    [Fact]
    public void Versao_que_o_sistema_nao_escreve_e_acusada_pela_4_01()
    {
        var xml = Lote(Unimed).Replace("<ans:Padrao>4.01.00</ans:Padrao>", "<ans:Padrao>9.99.00</ans:Padrao>");

        TissXsdEmbutido.VersaoDaConferencia(xml).Should().Be("4.01.00");
        TissXsdEmbutido.Validar(xml).Should().Contain(p => p.Contains("9.99.00"));
        TissXsdEmbutido.VersaoDaConferencia("isto não é xml").Should().Be("4.01.00");
    }

    [Fact]
    public void O_xsd_4_01_copiado_na_maquina_nao_acusa_o_arquivo_4_03()
    {
        var pasta = Directory.CreateTempSubdirectory("tiss-d55-").FullName;
        try
        {
            File.WriteAllText(Path.Combine(pasta, "tissV4_01_00.xsd"), """
                <schema xmlns="http://www.w3.org/2001/XMLSchema" targetNamespace="http://www.ans.gov.br/padroes/tiss/schemas">
                  <element name="outraMensagem" type="string"/>
                </schema>
                """);

            ExportacaoLoteTiss.ValidarXml(Lote(Petrobras), pasta).Should().BeEmpty("o XSD da pasta é de outra versão");
            ExportacaoLoteTiss.ValidarXml(Lote(Unimed), pasta).Should().NotBeEmpty("o da própria versão continua valendo");
        }
        finally { Directory.Delete(pasta, recursive: true); }
    }

    [Theory]
    [InlineData("4.01.00")]
    [InlineData("4.03.00")]
    public void O_schema_embutido_e_o_mesmo_dos_testes(string versao)
    {
        var prefixo = $"TissXsd{versao[..4].Replace(".", string.Empty)}.";
        var embutidos = typeof(TissXsdEmbutido).Assembly.GetManifestResourceNames().Where(n => n.StartsWith(prefixo)).ToList();

        embutidos.Should().Contain(prefixo + TissXsdEmbutido.ArquivoDaVersao(versao));
        foreach (var nome in embutidos)
        {
            using var leitor = new StreamReader(typeof(TissXsdEmbutido).Assembly.GetManifestResourceStream(nome)!);
            leitor.ReadToEnd().Should().Be(
                File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Tiss", "xsd-" + versao, nome[prefixo.Length..])), nome);
        }
    }
}

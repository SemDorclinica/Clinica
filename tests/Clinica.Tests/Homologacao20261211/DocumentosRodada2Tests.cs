using System.Text;
using System.Text.RegularExpressions;
using Clinica.Application.Modelos;
using Clinica.Application.Servicos;
using Clinica.Application.Tablet;
using Clinica.Domain;
using Clinica.Domain.Entities;
using FluentAssertions;
using PdfSharp.Pdf.IO;
using Xunit;

namespace Clinica.Tests.Homologacao20261211;

/// <summary>
/// Homologação 11/12/2026, rodada 2 — os papéis. O que a noite achou nos documentos: o controle especial sem
/// assinatura saía como "VIA DIGITAL" com QR (R6-A2), o papel sem assinatura parecia final e a conferência dizia
/// "válido" (R6-A3), a infusão externa aceitava volume 0 e 999 h (R5-A2), o comparecimento repetia "atendimento"
/// (R6-A5/R8-D5), o atestado do posto vinha sem CID nem atestação (R6-D1) e o registro de enfermagem não
/// destacava sinal fora da faixa (R6-D6). Só dados fictícios; nenhuma assinatura real.
/// </summary>
public sealed class DocumentosRodada2Tests
{
    // ==================== R6-A2: controle especial sem assinatura ====================

    [Fact]
    public void Controle_especial_sem_assinatura_nao_desenha_o_QR_da_via_digital()
    {
        var digital = ReceituarioControleEspecialPdf.Gerar(ControleEspecial(), Prestador(), null, previa: false,
            "https://validar.iti.gov.br", viaDigital: true);
        var papel = ReceituarioControleEspecialPdf.Gerar(ControleEspecial(), Prestador(), null, previa: false,
            "https://validar.iti.gov.br", viaDigital: false);

        // O QR é desenhado módulo a módulo (retângulos "re"): sem ele, a página perde centenas de retângulos.
        Retangulos(digital).Should().BeGreaterThan(Retangulos(papel) + 100);
        ReceituarioControleEspecialPdf.FraseSemAssinatura.Should().Contain("NÃO ASSINADO").And.NotContain("VIA DIGITAL –");
    }

    [Fact]
    public void Controle_especial_assinado_ou_para_assinar_continua_via_digital()
    {
        var assinado = ControleEspecial();
        assinado.AssinadoEm = new DateTime(2026, 12, 11, 10, 0, 0);
        assinado.AssinaturaTipo = TipoAssinatura.IcpBrasil;
        // Doc assinado devolve os bytes guardados; o que interessa aqui é a decisão viaDigital do serviço:
        DocumentosClinicosPdfService.SemAssinaturaDigital(assinado, false, false).Should().BeFalse();
        DocumentosClinicosPdfService.SemAssinaturaDigital(ControleEspecial(), paraAssinaturaEletronica: true, previa: false)
            .Should().BeFalse();
    }

    // ==================== R6-A3: o papel sem assinatura digital e a conferência ====================

    [Fact]
    public void Papel_sem_assinatura_digital_leva_a_ressalva_e_previa_cancelado_termo_e_anamnese_nao()
    {
        DocumentosClinicosPdfService.SemAssinaturaDigital(Doc(), false, false).Should().BeTrue();
        DocumentosClinicosPdfService.SemAssinaturaDigital(Doc(), false, previa: true).Should().BeFalse();
        DocumentosClinicosPdfService.SemAssinaturaDigital(Doc(cancelado: true), false, false).Should().BeFalse();
        DocumentosClinicosPdfService.SemAssinaturaDigital(Doc(TipoDocumentoClinico.TermoProcedimento), false, false).Should().BeFalse();
        DocumentosClinicosPdfService.SemAssinaturaDigital(Doc(TipoDocumentoClinico.Anamnese), false, false).Should().BeFalse();
        DocumentosClinicosPdfService.SemAssinaturaDigital(Doc(assinado: true), false, false).Should().BeFalse();
    }

    [Fact]
    public void Conferencia_so_diz_valido_para_quem_foi_assinado_digitalmente()
    {
        ConferenciaPeloCodigo.Situacao(Doc(assinado: true)).Should().Be("válido");
        ConferenciaPeloCodigo.Situacao(Doc()).Should().Be(ConferenciaPeloCodigo.NaoAssinado);
        ConferenciaPeloCodigo.Situacao(Doc(TipoDocumentoClinico.Consentimento)).Should().Be("válido");
        ConferenciaPeloCodigo.Situacao(Doc(cancelado: true)).Should().StartWith("CANCELADO em 04/12/2026");
        ConferenciaPeloCodigo.Achado(Doc()).Should().EndWith("· " + ConferenciaPeloCodigo.NaoAssinado);
    }

    [Fact]
    public void O_PDF_sem_assinatura_digital_e_o_assinado_saem_diferentes()
    {
        // O selo e a ressalva entram só no papel sem assinatura digital; o PDF para assinar não os leva.
        var svc = new DocumentosClinicosPdfService(null!);
        var papel = svc.Gerar(Doc(), Prestador());
        var paraAssinar = svc.Gerar(Doc(), Prestador(), paraAssinaturaEletronica: true);
        papel.Should().NotBeEmpty();
        paraAssinar.Should().NotBeEmpty();
        papel.Should().NotEqual(paraAssinar);
    }

    // ==================== R6-A5 / R8-D5: comparecimento ====================

    [Theory]
    [InlineData("08:10", "09:05", ", das 08:10 às 09:05, para atendimento.")]
    [InlineData("08:10", null, ", a partir das 08:10, para atendimento.")]
    [InlineData(null, "09:05", ", até as 09:05, para atendimento.")]
    [InlineData(null, null, " para atendimento.")]
    public void Comparecimento_traz_as_horas_e_nao_repete_atendimento(string? chegada, string? saida, string esperado)
    {
        var d = Doc(TipoDocumentoClinico.Comparecimento);
        d.HoraChegada = chegada is null ? null : TimeOnly.Parse(chegada);
        d.HoraSaida = saida is null ? null : TimeOnly.Parse(saida);
        var fim = DocumentosClinicosPdfService.FimDoComparecimento(d);
        fim.Should().Be(esperado);
        Regex.Matches(fim, "atendimento").Count.Should().Be(1);
    }

    [Fact]
    public void Horas_do_dia_vem_da_chegada_ate_o_fim_ignorando_cancelado_e_falta()
    {
        var dia = new DateTime(2026, 12, 11);
        var horas = RegraDoComparecimento.HorasDoDia(
        [
            new Agendamento { DataHora = dia.AddHours(9), ChegadaEm = dia.AddHours(8).AddMinutes(50), FimAtendimentoEm = dia.AddHours(9).AddMinutes(40) },
            new Agendamento { DataHora = dia.AddHours(10), InicioAtendimentoEm = dia.AddHours(10), FimAtendimentoEm = dia.AddHours(10).AddMinutes(30) },
            new Agendamento { DataHora = dia.AddHours(7), ChegadaEm = dia.AddHours(7), Status = StatusAgendamento.Cancelado },
            new Agendamento { DataHora = dia.AddHours(15), FimAtendimentoEm = dia.AddHours(16), Status = StatusAgendamento.Faltou },
        ]);
        horas.Should().Be((new TimeOnly(8, 50), new TimeOnly(10, 30)));
        RegraDoComparecimento.HorasDoDia([]).Should().Be(((TimeOnly?)null, (TimeOnly?)null));
    }

    // ==================== R6-D1: atestado ====================

    [Fact]
    public void Atestado_tem_a_frase_de_atestacao_com_o_inicio()
    {
        var d = Doc(TipoDocumentoClinico.Atestado);
        d.DiasAfastamento = 3;
        d.PeriodoInicio = new DateOnly(2026, 12, 12);
        DocumentosClinicosPdfService.FraseDeAtestacao(d).Should().Be(
            "Atesto, para os devidos fins, que o(a) paciente acima esteve em atendimento nesta data e necessita de "
            + "3 dia(s) de afastamento de suas atividades, a partir de 12/12/2026.");

        d.Corpo = "Atesto que a paciente esteve em consulta.";
        DocumentosClinicosPdfService.FraseDeAtestacao(d).Should().BeNull("o texto do médico já atesta");

        var semDias = Doc(TipoDocumentoClinico.Atestado);
        DocumentosClinicosPdfService.FraseDeAtestacao(semDias).Should().BeNull();
    }

    [Theory]
    [InlineData(0, true)]
    [InlineData(-30, true)]
    [InlineData(30, true)]
    [InlineData(31, false)]
    [InlineData(-31, false)]
    public void Inicio_do_afastamento_fica_a_ate_30_dias_de_hoje(int deslocamento, bool aceita)
    {
        var hoje = new DateOnly(2026, 12, 11);
        var acao = () => ValidacaoFormularioTablet.InicioAfastamento(hoje.AddDays(deslocamento), hoje);
        if (aceita) acao.Should().NotThrow();
        else acao.Should().Throw<InvalidOperationException>().WithMessage(ValidacaoFormularioTablet.FraseInicioAfastamento);
        ValidacaoFormularioTablet.InicioAfastamento(null, hoje);
    }

    // ==================== R5-A2: infusão — a folha marca o que não confere ====================

    [Theory]
    [InlineData("1h", "1h")]
    [InlineData("999 horas", "999 horas" + PrescricaoInternaPdfService.Conferir)]
    [InlineData(null, "—")]
    public void Tempo_de_infusao_absurdo_sai_marcado_para_conferir(string? tempo, string esperado)
        => PrescricaoInternaPdfService.TempoNaFolha(tempo).Should().Be(esperado);

    // ==================== R6-D6: sinais vitais fora da faixa ====================

    [Fact]
    public void Sinais_fora_da_faixa_sao_apontados_e_os_normais_nao()
    {
        var e = new EvolucaoEnfermagem
        {
            PressaoSistolica = 120, PressaoDiastolica = 80, FrequenciaCardiaca = 300, FrequenciaRespiratoria = 16,
            Temperatura = 36.5m, SaturacaoOxigenio = 50, Dor = 2
        };
        FaixaDosSinaisVitais.ForaDaFaixa(e).Should().Equal("frequenciaCardiaca", "saturacaoOxigenio");
        FaixaDosSinaisVitais.ForaDaFaixa(new EvolucaoEnfermagem()).Should().BeEmpty();
    }

    // ==================== apoio ====================

    private static DocumentoClinico Doc(TipoDocumentoClinico tipo = TipoDocumentoClinico.Receita,
        bool cancelado = false, bool assinado = false) => new()
    {
        Id = 1, Numero = "2026/9001", Tipo = tipo, Data = new DateOnly(2026, 12, 3),
        Corpo = "Texto clínico fictício",
        Paciente = new Paciente { Nome = "Paciente Fictícia de Teste" },
        Profissional = new Profissional { Nome = "Dra. Fictícia de Teste", RegistroConselho = "CRM-RJ 000000" },
        CanceladoEm = cancelado ? new DateTime(2026, 12, 4, 10, 0, 0) : null,
        AssinaturaTipo = assinado ? TipoAssinatura.EletronicaAvancada : null,
        AssinadoEm = assinado ? new DateTime(2026, 12, 3, 11, 0, 0) : null
    };

    private static DocumentoClinico ControleEspecial()
    {
        var d = Doc(TipoDocumentoClinico.ReceituarioControleEspecial);
        d.Corpo = "Medicamento fictício 500 mg\nUso oral, 1 comprimido de 12/12 h por 7 dias";
        d.Paciente = new Paciente { Nome = "Paciente Fictícia de Teste", Endereco = "Rua Fictícia, 10", Cidade = "Macaé", Uf = "RJ" };
        return d;
    }

    private static DadosPrestador Prestador() => new()
    {
        RazaoSocial = "Clínica Fictícia Ltda", Cnpj = "00000000000000", Endereco = "RUA FICTÍCIA, 10, CENTRO,MACAÉ-RJ",
        Telefone = "(22) 0000-0000"
    };

    private static int Retangulos(byte[] pdf)
    {
        using var doc = PdfReader.Open(new MemoryStream(pdf, writable: false), PdfDocumentOpenMode.Modify);
        var texto = new StringBuilder();
        foreach (var conteudo in doc.Pages[0].Contents)
            texto.Append(Encoding.Latin1.GetString(conteudo.Stream.UnfilteredValue));
        return Regex.Matches(texto.ToString(), @"\bre\b").Count;
    }
}

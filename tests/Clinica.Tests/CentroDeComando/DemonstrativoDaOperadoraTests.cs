using System.Text;
using Clinica.Application.CentroDeComando;
using Clinica.Application.Servicos;
using Clinica.Domain;
using Clinica.Domain.Entities;
using FluentAssertions;
using static Clinica.Tests.CentroDeComando.RecuperacaoPorCompetenciaTests;

namespace Clinica.Tests.CentroDeComando;

/// <summary>
/// Importação OPCIONAL de demonstrativo, só para conferência. O que estes testes protegem:
/// 1. **Os arquivos de teste seguem o XSD TISS 4.01** (fictícios, nada real).
/// 2. **Glosa do protocolo não marca guia nenhuma** — marcar todas seria inventar.
/// 3. **Arquivo errado é recusado com a frase certa** (extrato OFX, CSV de pacientes, outra operadora, DTD).
/// 4. **O número da guia decide; carteira + data é só indício; duas candidatas ficam pendentes.**
/// </summary>
public class DemonstrativoDaOperadoraTests
{
    private static DemonstrativoLido Ler(string texto, OperadoraRecuperacao op, string nome = "demonstrativo.xml")
    {
        var r = LeitorDeDemonstrativo.Ler(nome, DemonstrativosFicticios.Bytes(texto), op);
        r.Erro.Should().BeNull();
        return r.Demonstrativo!;
    }

    private static string Erro(string texto, OperadoraRecuperacao op)
        => LeitorDeDemonstrativo.Ler("arquivo", Encoding.UTF8.GetBytes(texto), op).Erro!;

    [Fact]
    public void Fixtures_passam_no_xsd_tiss()
    {
        TissXsdEmbutido.Validar(DemonstrativosFicticios.AnaliseAmil()).Should().BeEmpty();
        TissXsdEmbutido.Validar(DemonstrativosFicticios.PagamentoSulAmerica()).Should().BeEmpty();
    }

    [Fact]
    public void Analise_de_conta_le_guia_a_guia_e_glosa_do_protocolo_vira_aviso()
    {
        var d = Ler(DemonstrativosFicticios.AnaliseAmil(), OperadoraRecuperacao.Amil);

        d.Formato.Should().Be(FormatoDoDemonstrativo.TissAnaliseDeConta);
        d.Operadora.Should().Be(OperadoraRecuperacao.Amil);
        d.Numero.Should().Be("DA-FICT-0001");
        d.LayoutConfirmado.Should().BeFalse();
        d.Itens.Should().HaveCount(4);

        var glosada = d.Itens.Single(i => i.NumeroGuiaPrestador == "G-1002");
        glosada.CodigosGlosa.Should().Equal("1705");
        glosada.ValorLiberado.Should().Be(0m);
        glosada.ValorGlosa.Should().Be(100m);
        glosada.NumeroLote.Should().Be("9201");
        glosada.DataAtendimento.Should().Be(new DateOnly(2026, 10, 4));

        var doProtocoloGlosado = d.Itens.Single(i => i.NumeroGuiaPrestador == "G-1003");
        doProtocoloGlosado.TemGlosa.Should().BeFalse("a glosa é do protocolo, não desta guia");
        d.Avisos.Should().Contain(a => a.Contains("PROT-A-2") && a.Contains("1001"));
    }

    [Fact]
    public void Pagamento_traz_data_e_debito_nao_vira_guia()
    {
        var d = Ler(DemonstrativosFicticios.PagamentoSulAmerica(), OperadoraRecuperacao.SulAmerica);

        d.Formato.Should().Be(FormatoDoDemonstrativo.TissPagamento);
        d.Itens.Should().HaveCount(2);
        d.Itens.Should().OnlyContain(i => i.DataPagamento == new DateOnly(2026, 12, 20));
        d.Itens.Single(i => i.NumeroGuiaPrestador == "G-2002").ValorLiberado.Should().Be(80m);
        d.Avisos.Should().Contain(a => a.StartsWith("Débito") && a.Contains("TAXA FICTICIA"));
    }

    [Fact]
    public void Planilha_com_valores_em_pt_br_ignora_total_e_linha_vazia()
    {
        var d = Ler(DemonstrativosFicticios.PlanilhaPetrobras, OperadoraRecuperacao.SaudePetrobras, "aps.csv");

        d.Formato.Should().Be(FormatoDoDemonstrativo.Planilha);
        d.Itens.Select(i => i.NumeroGuiaPrestador).Should().Equal("P-3001", "P-3002");
        d.Itens[0].ValorLiberado.Should().Be(150m);
        d.Itens[0].DataPagamento.Should().Be(new DateOnly(2026, 12, 15));
        d.Itens[0].DataAtendimento.Should().Be(new DateOnly(2026, 10, 3));
        d.Itens[1].CodigosGlosa.Should().Equal("1705");
        d.Avisos[0].Should().Contain("não foi confirmado");
    }

    [Fact]
    public void Arquivos_errados_sao_recusados_com_a_frase_certa()
    {
        Erro("OFXHEADER:100\nDATA:OFXSGML\n<OFX><BANKMSGSRSV1></BANKMSGSRSV1></OFX>", OperadoraRecuperacao.Amil)
            .Should().Contain("extrato bancário");
        Erro("Nome;Telefone;Nascimento\nFulano Fictício;22999990000;01/01/1980\n", OperadoraRecuperacao.SaudePetrobras)
            .Should().Contain("Não reconheci as colunas");
        Erro("%PDF-1.7 ...", OperadoraRecuperacao.Amil).Should().Contain("PDF");
        Erro(DemonstrativosFicticios.AnaliseAmil(), OperadoraRecuperacao.SulAmerica).Should().Contain("é da Amil");
        Erro(DemonstrativosFicticios.AnaliseAmil("999999"), OperadoraRecuperacao.Amil).Should().Contain("999999");
        Erro(DemonstrativosFicticios.AnaliseAmil(), OperadoraRecuperacao.UnimedCostaDoSol).Should().Contain("Digitar do demonstrativo");
        LeitorDeDemonstrativo.Ler("vazio", [], OperadoraRecuperacao.Amil).Erro.Should().Contain("vazio");
        Erro("<?xml version=\"1.0\"?><outra/>", OperadoraRecuperacao.Amil).Should().Contain("mensagemTISS");
    }

    [Fact]
    public void Xml_com_dtd_e_recusado_sem_resolver_entidade()
    {
        const string xxe = """
            <?xml version="1.0"?>
            <!DOCTYPE mensagemTISS [ <!ENTITY x SYSTEM "file:///etc/passwd"> ]>
            <mensagemTISS>&x;</mensagemTISS>
            """;
        Erro(xxe, OperadoraRecuperacao.Amil).Should().Contain("não é um XML legível");
    }

    [Theory]
    [InlineData("1.234,56", 1234.56)]
    [InlineData("R$ 91,41", 91.41)]
    [InlineData("100.00", 100.00)]
    public void Valor_em_pt_br_ou_tiss(string texto, double esperado)
        => LeitorDeDemonstrativo.Valor(texto).Should().Be((decimal)esperado);

    [Fact]
    public void Valor_ilegivel_e_nulo_nao_zero()
    {
        LeitorDeDemonstrativo.Valor("abc").Should().BeNull();
        LeitorDeDemonstrativo.Valor("").Should().BeNull();
    }

    // ------------------------------------------------------------------ vínculos

    private static ItemDoDemonstrativo Item(string? guia = null, string? carteira = null, DateOnly? data = null,
        decimal? liberado = null, string? codigoGlosa = null, DateOnly? pagamento = null)
        => new(guia, null, carteira, data, null, null, null, liberado, null,
            codigoGlosa is null ? [] : [codigoGlosa], pagamento, null);

    [Fact]
    public void Numero_da_guia_e_vinculo_forte_mesmo_com_zeros_e_pontuacao()
    {
        var guias = new[] { Guia(1, numero: "000123-4") };
        var s = SugestaoDeVinculos.Sugerir([Item("1234", liberado: 100m)], guias).Single();
        s.Forca.Should().Be(ForcaDoVinculo.Forte);
        s.Guia!.CodigoId.Should().Be(1);
        s.PodeAceitar.Should().BeTrue();
        s.Divergencias.Should().BeEmpty();
    }

    [Fact]
    public void Carteira_e_data_sao_so_indicio_e_duas_candidatas_ficam_pendentes()
    {
        var dia = new DateOnly(2026, 10, 5);
        var guias = new[]
        {
            Guia(1, dia: dia, numero: "X-1", carteira: "0 400 111 0"),
            Guia(2, dia: dia, numero: "X-2", carteira: "0 400 222 0"),
            Guia(3, dia: dia, numero: "X-3", carteira: "0 400 222 0"),
        };

        var s = SugestaoDeVinculos.Sugerir(
            [Item(carteira: "04001110", data: dia), Item(carteira: "04002220", data: dia), Item("NAO-EXISTE")], guias);

        s[0].Forca.Should().Be(ForcaDoVinculo.Indicio);
        s[0].Guia!.CodigoId.Should().Be(1);
        s[1].Forca.Should().Be(ForcaDoVinculo.Ambiguo);
        s[1].Guia.Should().BeNull();
        s[1].Candidatas.Should().Be(2);
        s[1].PodeAceitar.Should().BeFalse();
        s[2].Forca.Should().Be(ForcaDoVinculo.SemCorrespondente);
        SugestaoDeVinculos.ParaPrevisao(s[1], "x").Should().BeNull();
    }

    [Fact]
    public void Mesmo_numero_em_duas_guias_e_ambiguo()
    {
        var s = SugestaoDeVinculos.Sugerir([Item("G-9")], [Guia(1, numero: "G-9"), Guia(2, numero: "G-9")]).Single();
        s.Forca.Should().Be(ForcaDoVinculo.Ambiguo);
        s.PodeAceitar.Should().BeFalse();
    }

    [Fact]
    public void Divergencias_dizem_o_que_o_sistema_nao_sabe()
    {
        var guias = new[]
        {
            Guia(1, numero: "A"),                                   // demonstrativo glosa, sistema não
            Guia(2, numero: "B", glosa: StatusGlosa.Glosada),       // sistema glosa, demonstrativo não
            Guia(3, numero: "C"),                                   // liberado abaixo sem glosa + pagamento sem recebimento
            Guia(4, numero: "D", recebido: 90m),                    // liberado ≠ recebido
        };
        var s = SugestaoDeVinculos.Sugerir(
        [
            Item("A", codigoGlosa: "1705", liberado: 0m),
            Item("B", liberado: 100m),
            Item("C", liberado: 80m, pagamento: new DateOnly(2026, 12, 20)),
            Item("D", liberado: 100m),
            Item("D", liberado: 100m),
        ], guias);

        s[0].Divergencias.Should().Contain(d => d.Contains("1705") && d.Contains("não registra"));
        s[1].Divergencias.Should().Contain(d => d.Contains("glosa aberta"));
        s[2].Divergencias.Should().Contain(d => d.Contains("abaixo da tabela"));
        s[2].Divergencias.Should().Contain(d => d.Contains("Confirme no extrato antes de dar baixa"));
        s[3].Divergencias.Should().Contain(d => d.Contains("o Financeiro registra"));
        s[4].Divergencias.Should().Contain(d => d.Contains("já aparece no item 4"));
    }

    [Fact]
    public void Sugestao_aceita_documenta_a_previsao()
    {
        var s = SugestaoDeVinculos.Sugerir([Item("G-5", liberado: 70m, pagamento: new DateOnly(2026, 12, 20))], [Guia(5)]).Single();
        SugestaoDeVinculos.ParaPrevisao(s, "teste").Should().Be(new PrevisaoDoDemonstrativo(5, 70m, new DateOnly(2026, 12, 20), "teste"));
    }

    // ------------------------------------------------------------------ manual

    [Fact]
    public void Lancamento_manual_valida_o_que_a_gerente_digita()
    {
        var item = DemonstrativoManual.Item(" G-7 ", "91,41", "20/12/2026", null, null);
        item.NumeroGuiaPrestador.Should().Be("G-7");
        item.ValorLiberado.Should().Be(91.41m);
        item.DataPagamento.Should().Be(new DateOnly(2026, 12, 20));

        Action semGuia = () => DemonstrativoManual.Item("", "10", null, null, null);
        semGuia.Should().Throw<InvalidOperationException>().WithMessage("*número da guia*");
        Action valorRuim = () => DemonstrativoManual.Item("G", "dez", null, null, null);
        valorRuim.Should().Throw<InvalidOperationException>().WithMessage("*não é um número*");
        Action dataRuim = () => DemonstrativoManual.Item("G", "10", "31/02/2026", null, null);
        dataRuim.Should().Throw<InvalidOperationException>().WithMessage("*dd/mm/aaaa*");
        Action nada = () => DemonstrativoManual.Item("G", null, null, null, null);
        nada.Should().Throw<InvalidOperationException>().WithMessage("*ao menos*");
        Action negativo = () => DemonstrativoManual.Item("G", "-5", null, null, null);
        negativo.Should().Throw<InvalidOperationException>().WithMessage("*negativos*");
    }
}

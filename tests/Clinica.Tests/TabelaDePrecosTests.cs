using Clinica.Application.Modelos;
using Clinica.Application.Servicos;
using Clinica.Domain;
using Clinica.Domain.Entities;
using FluentAssertions;
using Xunit;

namespace Clinica.Tests;

/// <summary>Preços e prazos (nova Gestão, 21/12/2026): a grade única do particular e dos convênios, e o histórico da célula.</summary>
public sealed class TabelaDePrecosTests
{
    private static readonly DateOnly Dia = new(2026, 12, 21);

    private static ConvenioCadastro Convenio(string codigo, string nome, bool ativo = true, bool cobra = true)
        => new() { Codigo = codigo, Nome = nome, Ativo = ativo, GeraGuia = cobra };

    private static PrecoConvenio Preco(int id, string convenio, TipoCodigo tipo, decimal valor, DateOnly? de = null, DateOnly? ate = null, Especialidade? esp = null, bool ativo = true)
        => new() { Id = id, ConvenioCodigo = convenio, Tipo = tipo, Valor = valor, VigenteDe = de, VigenteAte = ate, Especialidade = esp, Ativo = ativo };

    private static PrecoParticular DoBalcao(int id, ModalidadeAtendimento modalidade, decimal valor, DateOnly? de = null, string? esp = null, int? profissional = null)
        => new() { Id = id, ModalidadeCodigo = modalidade.ToString(), Valor = valor, VigenteDe = de, EspecialidadeCodigo = esp, ProfissionalId = profissional, Ativo = true };

    private static GradeDePrecos Grade(IReadOnlyList<PrecoConvenio> convenios, IReadOnlyList<PrecoParticular>? particular = null, IReadOnlyList<PrecoQueFalta>? faltam = null, DateOnly? dia = null)
        => TabelaDePrecos.Montar(dia ?? Dia,
            TabelaDePrecos.Colunas([Convenio("Amil", "Amil"), Convenio("Petrobras", "Petrobras")],
                new Dictionary<string, PrazoDePagamento> { ["Amil"] = new(30, "Atendimento") }),
            convenios, particular ?? [], faltam ?? [], c => c);

    private static CelulaDePreco Celula(GradeDePrecos g, string coluna, TipoCodigo tipo, string? esp = null)
        => g.Linhas.Single(l => l.Tipo == tipo && l.Especialidade == esp).Celulas[g.Colunas.Select(c => c.Codigo).ToList().IndexOf(coluna)];

    [Fact]
    public void As_colunas_sao_o_particular_e_os_convenios_ativos_com_o_prazo()
    {
        var prazos = new Dictionary<string, PrazoDePagamento> { ["Amil"] = new(30, "Atendimento"), ["Zeta"] = new(1, "Competencia") };
        var colunas = TabelaDePrecos.Colunas(
            [Convenio("Zeta", "Zeta"), Convenio("Amil", "Amil"), Convenio("Velho", "Velho", ativo: false), Convenio("Petrobras", "Petrobras"),
             Convenio(ConvenioCadastro.CodigoParticular, "Particular", cobra: false)], prazos);

        colunas.Select(c => (c.Nome, c.Prazo)).Should().Equal(
            ("Particular", "no balcão"), ("Amil", "paga em 30 dias"), ("Petrobras", "prazo em aberto"), ("Zeta", "paga em 1 dia"));
        colunas[0].EhParticular.Should().BeTrue();
    }

    [Fact]
    public void A_celula_diz_o_preco_o_que_segue_o_que_falta_e_o_que_nao_existe()
    {
        var g = Grade(
            [Preco(1, "Amil", TipoCodigo.Consulta, 120m), Preco(2, "Petrobras", TipoCodigo.Consulta, 150m, esp: Especialidade.Psiquiatria)],
            [DoBalcao(1, ModalidadeAtendimento.Consulta, 400m)],
            [new PrecoQueFalta("Petrobras", "Petrobras", TipoCodigo.Acupuntura, null, 4, Dia, Dia)]);

        Celula(g, "Amil", TipoCodigo.Consulta).Texto.Should().Be("120,00");
        Celula(g, "Amil", TipoCodigo.Consulta, nameof(Especialidade.Psiquiatria)).Texto.Should().Be("segue 120,00");
        Celula(g, "Petrobras", TipoCodigo.Consulta, nameof(Especialidade.Psiquiatria)).Texto.Should().Be("150,00");
        Celula(g, "Petrobras", TipoCodigo.Consulta).Texto.Should().Be("—", "o preço da especialidade não vira o geral");
        Celula(g, "Petrobras", TipoCodigo.Acupuntura).Texto.Should().Be("sem preço · 4 atend.");
        Celula(g, "Petrobras", TipoCodigo.Acupuntura).Falta.Should().BeTrue();
        g.Colunas[0].EhParticular.Should().BeTrue();
        g.Linhas.Single(l => l.Tipo == TipoCodigo.Consulta && !l.Sublinha).Celulas[0].Texto.Should().Be("400,00");
        g.Linhas.Single(l => l.Tipo == TipoCodigo.Eletroacupuntura).Celulas[0].Existe.Should().BeFalse("no particular a eletro é combinação");
        g.AtendimentosSemPreco.Should().Be(4);
    }

    [Fact]
    public void A_tabela_que_vale_em_outro_dia_mostra_o_preco_daquele_dia_e_o_reajuste_que_vem()
    {
        IReadOnlyList<PrecoConvenio> precos =
            [Preco(1, "Amil", TipoCodigo.Consulta, 120m, new(2026, 1, 1)), Preco(2, "Amil", TipoCodigo.Consulta, 135m, new(2027, 1, 1))];

        var hoje = Celula(Grade(precos), "Amil", TipoCodigo.Consulta);
        (hoje.Texto, hoje.Reajuste).Should().Be(("120,00", "135,00 a partir de 01/01/2027"));
        var depois = Celula(Grade(precos, dia: new(2027, 1, 15)), "Amil", TipoCodigo.Consulta);
        (depois.Texto, depois.Reajuste).Should().Be(("135,00", (string?)null));
    }

    [Fact]
    public void O_historico_tem_um_so_valendo_e_a_mesma_data_e_correcao()
    {
        IReadOnlyList<PrecoConvenio> precos =
        [
            Preco(1, "Amil", TipoCodigo.Consulta, 120m, new(2026, 1, 1)), Preco(2, "Amil", TipoCodigo.Consulta, 130m, new(2026, 6, 1)),
            Preco(3, "Amil", TipoCodigo.Consulta, 150m, new(2026, 6, 1), esp: Especialidade.Geriatria), Preco(4, "Petrobras", TipoCodigo.Consulta, 99m)
        ];
        var historico = TabelaDePrecos.Historico("Amil", TipoCodigo.Consulta, null, Dia, precos, []);

        historico.Select(h => (h.Id, h.Valendo)).Should().Equal((2, true), (1, false));
        historico[1].Situacao.Should().Be("substituído");
        TabelaDePrecos.OQueComecaEm(historico, new DateOnly(2026, 6, 1))!.Id.Should().Be(2);
        TabelaDePrecos.OQueComecaEm(historico, Dia).Should().BeNull("outra data é reajuste: linha nova");
    }

    [Fact]
    public void A_combinacao_e_o_preco_de_um_profissional_so_ficam_fora_da_grade()
    {
        var g = Grade([], [DoBalcao(1, ModalidadeAtendimento.AcupunturaComEletro, 260m), DoBalcao(2, ModalidadeAtendimento.Consulta, 500m, profissional: 7),
            DoBalcao(3, ModalidadeAtendimento.AcupunturaSimples, 200m)]);

        g.Combinacoes.Select(c => c.PrecoId).Should().BeEquivalentTo([1, 2]);
        g.Linhas.Single(l => l.Tipo == TipoCodigo.Acupuntura).Celulas[0].Valor.Should().Be(200m);
        g.Linhas.Single(l => l.Tipo == TipoCodigo.Consulta).Celulas[0].Valor.Should().BeNull("o preço do profissional não é o de todos");
    }

    [Fact]
    public void A_planilha_e_o_aviso_dizem_o_mesmo_que_a_tela()
    {
        IReadOnlyList<PrecoQueFalta> faltam =
            [new("Petrobras", "Petrobras", TipoCodigo.Acupuntura, null, 1, Dia, Dia.AddDays(-12)), new("Desligado", "Desligado", TipoCodigo.Bsv, null, 9, Dia, Dia)];
        var g = Grade([Preco(1, "Amil", TipoCodigo.Consulta, 120m)], faltam: faltam);

        var (cabecalho, linhas) = TabelaDePrecos.Planilha(g);
        cabecalho.Should().Equal("Atendimento", "Particular", "Amil", "Petrobras");
        linhas[0].Should().Equal("Prazo", "no balcão", "paga em 30 dias", "prazo em aberto");
        linhas.Single(l => l[0] == "Consulta")[2].Should().Be("120,00");
        linhas.Should().OnlyContain(l => l.Length == cabecalho.Length);
        TabelaDePrecos.TextoDaFalta(faltam, g).Should().StartWith("1 atendimento dos últimos 90 dias está sem preço: ")
            .And.Contain("em Petrobras. Fica fora").And.NotContain("Desligado");
        TabelaDePrecos.DesdeQuandoFalta(faltam, "petrobras", TipoCodigo.Acupuntura, null).Should().Be(Dia.AddDays(-12), "o preço precisa alcançar o atendimento que ficou sem ele");
        TabelaDePrecos.DesdeQuandoFalta(faltam, "Petrobras", TipoCodigo.Consulta, null).Should().BeNull();
    }
}

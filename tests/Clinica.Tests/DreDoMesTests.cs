using Clinica.Application.Modelos;
using Clinica.Application.Servicos;
using Clinica.Domain;
using Clinica.Domain.Entities;
using Clinica.Domain.Regras;
using Clinica.Infrastructure;
using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Clinica.Tests;

/// <summary>A tabela do Resultado do mês, pura: linhas, comparação e teto.</summary>
public class DreDoMesNaTelaTests
{
    private static DreGerencial Mes(int mes, decimal produzido, decimal repasse, params (string Nome, decimal Valor)[] despesas)
        => new(2026, mes, produzido, 10, 0, repasse, despesas.Sum(d => d.Valor))
        {
            ReceitaParticular = produzido / 4,
            Taxas = 30m,
            Impostos = 20m,
            Categorias = despesas.Select(d => new DespesaPorCategoria(d.Nome, d.Valor)).ToList(),
            CategoriaDoRepasse = "Repasse"
        };

    [Fact]
    public void A_conta_fecha_da_receita_ao_resultado()
    {
        var d = Mes(12, 1000m, 300m, ("Aluguel", 400m));

        d.ReceitaLiquida.Should().Be(950m);
        d.MargemDeContribuicao.Should().Be(650m);
        d.Resultado.Should().Be(250m);
        d.MargemDoResultado.Should().Be(0.25m);

        var linhas = DreDoMesNaTela.Linhas(d, []);
        linhas.Select(l => l.Rotulo).Should().Equal("Receita dos atendimentos", "Particular", "Convênio", "Taxas de cartão", "Impostos",
            "Repasse dos profissionais", "Margem de contribuição", "Despesas do mês", "Aluguel", "Resultado");
        linhas[^1].Valor.Should().Be(250m);
        linhas.Should().OnlyContain(l => l.Anterior == null && l.Media == null, "sem os meses de trás não há comparação, e não há zero");
    }

    [Fact]
    public void Compara_com_o_mes_anterior_e_a_media_ignora_mes_sem_movimento()
    {
        var vazio = new DreGerencial(2026, 9, 0m, 0, 0, 0m, 0m);
        var linhas = DreDoMesNaTela.Linhas(Mes(12, 1000m, 300m), [Mes(11, 800m, 200m), Mes(10, 600m, 200m), vazio]);

        linhas[0].Anterior.Should().Be(800m);
        linhas[0].Media.Should().Be(700m, "setembro não teve nada: não puxa a média");
    }

    [Fact]
    public void Mes_anterior_que_faltou_nao_e_trocado_por_outro_mais_velho()
        => DreDoMesNaTela.Linhas(Mes(12, 1000m, 300m), [Mes(10, 600m, 200m)])[0].Anterior.Should().BeNull();

    [Fact]
    public void O_teto_aparece_na_categoria_dele_mesmo_sem_gasto_e_o_do_repasse_na_linha_do_repasse()
    {
        var tetos = new[]
        {
            new OrcamentoApurado(1, "Aluguel", 500m, 400m, null), new OrcamentoApurado(2, "Marketing", 200m, 0m, null),
            new OrcamentoApurado(3, "Repasse", 900m, 300m, null)
        };

        var linhas = DreDoMesNaTela.Linhas(Mes(12, 1000m, 300m, ("Aluguel", 400m)), [], tetos);

        linhas.Single(l => l.Rotulo == "Aluguel").Teto!.Teto.Should().Be(500m);
        linhas.Single(l => l.Rotulo == "Marketing").Valor.Should().Be(0m);
        linhas.Single(l => l.Rotulo == "Repasse dos profissionais").Teto!.Teto.Should().Be(900m);
        linhas.Should().NotContain(l => l.Rotulo == "Repasse", "o repasse não aparece de novo entre as despesas");
    }

    [Fact]
    public void As_frases_dizem_o_mes_e_a_diferenca_para_o_caixa()
    {
        var d = Mes(12, 1000m, 300m, ("Aluguel", 400m));

        DreDoMesNaTela.Resumo(d).Should().Contain("250,00").And.Contain("25%");
        DreDoMesNaTela.Resumo(Mes(12, 0m, 0m, ("Aluguel", 400m))).Should().Contain("vermelho");
        DreDoMesNaTela.Resumo(d, emAndamento: true).Should().StartWith("Até hoje").And.Contain("250,00").And.NotContain("fecha");
        DreDoMesNaTela.Resumo(Mes(12, 0m, 0m, ("Aluguel", 400m)), emAndamento: true).Should().Contain("faltam").And.NotContain("vermelho");
        DreDoMesNaTela.ResultadoContraCaixa(d, new ResultadoMensal(2026, 12, 100m, 0m, 0m, [], [])).Should().Contain("150,00").And.Contain("maior");
        DreDoMesNaTela.Csv(DreDoMesNaTela.Linhas(d, [])).Should().OnlyContain(l => l.Count == DreDoMesNaTela.CabecalhoDoCsv.Count);
    }

    /// <summary>D235: janeiro só com o repasse de uma sessão de mês fechado. A frase não diz "nada" com o resultado em −R$ 60,00.</summary>
    [Fact]
    public void Mes_que_so_tem_repasse_diz_de_onde_vem_o_resultado_e_entra_na_media()
    {
        var soRepasse = new DreGerencial(2027, 1, 0m, 0, 0, 60m, 0m);

        DreDoMesNaTela.Resumo(soRepasse).Should().Contain("60,00").And.EndWith("vem só do repasse.");
        DreDoMesNaTela.Resumo(soRepasse with { Taxas = 5m }).Should().Contain("65,00").And.EndWith("vem só do repasse, das taxas e dos impostos.");
        DreDoMesNaTela.Resumo(new DreGerencial(2027, 1, 0m, 0, 0, 0m, 0m)).Should().Be("Nada produzido e nenhuma despesa lançada neste mês.");

        var marco = new DreGerencial(2027, 3, 0m, 0, 0, 0m, 0m);
        var fevereiroVazio = new DreGerencial(2027, 2, 0m, 0, 0, 0m, 0m);
        var dezembro = new DreGerencial(2026, 12, 0m, 0, 0, 100m, 0m);
        DreDoMesNaTela.Linhas(marco, [fevereiroVazio, soRepasse, dezembro]).Single(l => l.Rotulo == "Repasse dos profissionais")
            .Media.Should().Be(80m, "a média é de janeiro e dezembro; fevereiro não teve nada");
    }
}

/// <summary>A DRE montada no banco: taxas e impostos da sessão, retenção do convênio e o repasse contado uma vez só.</summary>
public sealed class DreDoMesNoBancoTests : IDisposable
{
    private readonly SqliteConnection _conn;
    private readonly ClinicaDbContext _db;
    private static readonly DateOnly Dia = new(2026, 11, 10);

    public DreDoMesNoBancoTests()
    {
        _conn = new SqliteConnection("DataSource=:memory:");
        _conn.Open();
        _db = new(new DbContextOptionsBuilder<ClinicaDbContext>().UseSqlite(_conn).Options);
        _db.Database.EnsureCreated();
    }

    public void Dispose() { _db.Dispose(); _conn.Dispose(); }

    private async Task<Atendimento> SessaoAsync(string nome, bool particular)
    {
        var paciente = new Paciente { Nome = nome, Sexo = Sexo.Feminino, Convenio = Convenio.UnimedPadrao, ConvenioCodigo = "UnimedPadrao" };
        _db.Pacientes.Add(paciente);
        await _db.SaveChangesAsync();
        var a = new Atendimento
        {
            PacienteId = paciente.Id, Data = Dia, Particular = particular, Modalidade = ModalidadeAtendimento.AcupunturaSimples,
            RealizadoEm = Dia.ToDateTime(new TimeOnly(10, 0))
        };
        a.Codigos.Add(new CodigoFaturamento
        {
            Tipo = TipoCodigo.Acupuntura, Ordem = OrdemCodigo.Primeiro, DataPrevistaFaturamento = Dia,
            Status = particular ? StatusCodigo.NaoAplicavel : StatusCodigo.Aberto
        });
        _db.Atendimentos.Add(a);
        await _db.SaveChangesAsync();
        return a;
    }

    private Task<DreGerencial> LerAsync()
    {
        var repo = new ClinicaRepositorio(_db);
        return new DreGerencialService(repo, new ValorDoAtendimentoService(repo, new PrecoConvenioService(repo)), new RepasseService(repo))
            .CalcularAsync(2026, 11);
    }

    [Fact]
    public async Task Taxa_imposto_e_retencao_saem_da_receita_e_a_soma_dos_pagadores_e_a_margem()
    {
        _db.PrecosConvenio.Add(new PrecoConvenio { ConvenioCodigo = "UnimedPadrao", Tipo = TipoCodigo.Acupuntura, Valor = 100m });
        await SessaoAsync("Do convênio", particular: false);
        var p = await SessaoAsync("Particular", particular: true);
        _db.Lancamentos.AddRange(
            new LancamentoFinanceiro
            {
                Tipo = TipoLancamento.Entrada, Status = StatusLancamento.Realizado, Valor = 200m, ValorTaxa = 6m, ValorImposto = 10m,
                Data = Dia, DataPagamento = Dia, Descricao = "Sessão", AtendimentoId = p.Id, FormaPagamento = FormaPagamento.Pix
            },
            new LancamentoFinanceiro
            {
                Tipo = TipoLancamento.Entrada, Status = StatusLancamento.Realizado, Valor = 100m, ValorImposto = 5m,
                Data = new DateOnly(2026, 11, 1), DataPagamento = new DateOnly(2026, 12, 10), Descricao = "Unimed de novembro",
                ConvenioCodigo = "UnimedPadrao", FormaPagamento = FormaPagamento.Convenio
            });
        await _db.SaveChangesAsync();

        var d = await LerAsync();

        d.Produzido.Should().Be(300m, "o pagamento do convênio não soma de novo o que a tabela já contou");
        d.ReceitaParticular.Should().Be(200m);
        d.ReceitaConvenio.Should().Be(100m);
        d.Taxas.Should().Be(6m);
        d.Impostos.Should().Be(15m);
        d.Pagadores.Sum(x => x.Margem).Should().Be(d.MargemDeContribuicao);
        d.Pagadores.Single(x => x.Nome == "Particular").Atendimentos.Should().Be(1);
    }

    [Fact]
    public async Task A_conta_a_pagar_do_repasse_nao_entra_de_novo_nas_despesas()
    {
        // O plano de contas pode já vir com a categoria do repasse: o teste usa a que houver.
        var repasse = await _db.CategoriasFinanceiras.FirstOrDefaultAsync(c => c.Codigo == CategoriaPorOrigem.Repasse);
        if (repasse is null)
            _db.CategoriasFinanceiras.Add(repasse = new CategoriaFinanceira { Codigo = CategoriaPorOrigem.Repasse, Nome = "Repasse", Tipo = TipoLancamento.Saida });
        var aluguel = new CategoriaFinanceira { Codigo = "ALUGUEL_TESTE", Nome = "Aluguel do teste", Tipo = TipoLancamento.Saida };
        _db.CategoriasFinanceiras.Add(aluguel);
        await _db.SaveChangesAsync();
        foreach (var (categoria, valor) in new[] { (repasse.Id, 900m), (aluguel.Id, 400m) })
            _db.Lancamentos.Add(new LancamentoFinanceiro
            {
                Tipo = TipoLancamento.Saida, Status = StatusLancamento.Previsto, Valor = valor, Data = new DateOnly(2026, 11, 30),
                DataVencimento = new DateOnly(2026, 12, 5), Descricao = "Conta", CategoriaFinanceiraId = categoria
            });
        await _db.SaveChangesAsync();

        var d = await LerAsync();

        d.Despesas.Should().Be(400m);
        d.Categorias.Select(c => c.Categoria).Should().Equal("Aluguel do teste");
        d.CategoriaDoRepasse.Should().Be(repasse.Nome);
    }
}

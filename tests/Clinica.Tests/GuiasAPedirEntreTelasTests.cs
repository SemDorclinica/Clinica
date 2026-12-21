using Clinica.Application.Modelos;
using Clinica.Application.Servicos;
using Clinica.Domain;
using Clinica.Domain.Entities;
using Clinica.Infrastructure;
using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Clinica.Tests;

/// <summary>
/// D44 e D152 (homologação do PR 108): a Mesa dizia 164 guias a pedir, a Gestão › Pendências 163 e
/// Guias › Pendências e baixas 162; a não conformidade continuava sendo pedida ao paciente na Gestão e na
/// Mesa, e em 01/01 as guias de dezembro sumiriam delas. Uma fonte só (D152): PendenciaService.Pendentes
/// sobre os códigos em aberto, de todos os meses. Hoje (o número da Mesa) é exatamente Pendências e baixas;
/// Semana e Mês só acrescentam as de prazo futuro, marcadas No prazo (PendenciasDoMes.AindaNoPrazo, D44).
/// </summary>
public sealed class GuiasAPedirEntreTelasTests : IDisposable
{
    private readonly SqliteConnection _conn;
    private readonly ClinicaDbContext _db;
    private readonly ClinicaRepositorio _repo;
    private readonly ParametrosService _parametros;

    public GuiasAPedirEntreTelasTests()
    {
        _conn = new SqliteConnection("DataSource=:memory:");
        _conn.Open();
        _db = new ClinicaDbContext(new DbContextOptionsBuilder<ClinicaDbContext>().UseSqlite(_conn).Options);
        _db.Database.EnsureCreated();
        _repo = new ClinicaRepositorio(_db);
        _parametros = new ParametrosService(_repo);
    }

    private PrevisaoDeRecebimentoService Previsao() => new(_repo, new PrecoConvenioService(_repo), _parametros);

    [Fact]
    public async Task D44_a_guia_ainda_no_prazo_e_a_diferenca_entre_a_Mesa_e_Pendencias_e_baixas_e_cada_tela_diz_quantas_sao()
    {
        // O caso da homologação: o 2º código (eletro) da Unimed Intercâmbio é de amanhã; o 1º vence hoje.
        var hoje = new DateOnly(2026, 7, 10);
        var atendimentos = new AtendimentoService(_repo);
        await atendimentos.LancarAsync((await Paciente("Paciente Fictício A")).Id, hoje, ModalidadeAtendimento.AcupunturaComEletro);
        await atendimentos.LancarAsync((await Paciente("Paciente Fictício B")).Id, hoje.AddDays(-7), ModalidadeAtendimento.AcupunturaSimples);

        // O que cada tela lê.
        var guias = await Previsao().GuiasAPedirAsync(hoje);
        var mesa = MesaDaDirecaoNaTela.GuiasAPedir(guias, hoje);
        var gestaoHoje = PendenciasDoMes.Montar(guias, JanelaDaPendencia.Hoje, hoje);
        var gestaoMes = PendenciasDoMes.Montar(guias, JanelaDaPendencia.Mes, hoje);
        var pendenciasEBaixas = await new PendenciaService(_repo, _parametros).CodigosPendentesAsync(hoje);
        var relatorio = await new RelatorioService(_repo).GerarAsync(new DateOnly(2026, 7, 1), new DateOnly(2026, 7, 31), hoje);

        pendenciasEBaixas.Should().HaveCount(2, "Pendências e baixas só conta a guia que já chegou à data");
        // D152: o número da Mesa é o de Hoje, igual ao de Pendências e baixas e ao da Gestão em Hoje.
        mesa.Total.Should().Be(pendenciasEBaixas.Count);
        gestaoHoje.Should().HaveCount(pendenciasEBaixas.Count);
        mesa.AindaNoPrazo.Should().Be(1, "o Mês acrescenta só o 2º código, de amanhã");
        (gestaoMes.Count - PendenciasDoMes.AindaNoPrazo(gestaoMes, hoje)).Should().Be(pendenciasEBaixas.Count);
        relatorio.Resumo.Pendentes.Should().Be(3);
        relatorio.Resumo.AindaNoPrazo.Should().Be(mesa.AindaNoPrazo);
        (relatorio.Resumo.Pendentes - relatorio.Resumo.AindaNoPrazo).Should().Be(pendenciasEBaixas.Count);
        relatorio.Envelhecimento.Sum(f => f.Quantidade).Should().Be(pendenciasEBaixas.Count);

        mesa.Nota.Should().Be("1 com prazo vencido · mais 1 no prazo até o fim do mês");
        PendenciasDoMes.FraseAindaNoPrazo(relatorio.Resumo.AindaNoPrazo).Should().Be("1 ainda no prazo");
    }

    [Fact]
    public async Task D152_em_01_01_a_guia_de_dezembro_ainda_conta_na_Mesa_e_na_Gestao()
    {
        var atendimentos = new AtendimentoService(_repo);
        await atendimentos.LancarAsync((await Paciente("Paciente Fictício D")).Id, new DateOnly(2026, 12, 20), ModalidadeAtendimento.AcupunturaSimples);
        var hoje = new DateOnly(2027, 1, 1);

        var guias = await Previsao().GuiasAPedirAsync(hoje);
        var faturamento = await new PendenciaService(_repo, _parametros).CodigosPendentesAsync(hoje);

        faturamento.Should().HaveCount(1);
        MesaDaDirecaoNaTela.GuiasAPedir(guias, hoje).Total.Should().Be(1, "a guia de dezembro continua a pedir em janeiro");
        PendenciasDoMes.Montar(guias, JanelaDaPendencia.Hoje, hoje).Should().ContainSingle()
            .Which.Prazo.Should().Be(SituacaoDoPrazo.Vencida);
    }

    [Fact]
    public async Task D152_as_tres_telas_contam_as_mesmas_guias_com_baixa_nao_conformidade_paga_mes_anterior_e_prazo_futuro()
    {
        var hoje = new DateOnly(2026, 12, 19);
        var atendimentos = new AtendimentoService(_repo);
        var baixada = await Codigo(atendimentos, "Paciente Fictício Baixada", hoje.AddDays(-3));
        var naoConforme = await Codigo(atendimentos, "Paciente Fictício NC", hoje.AddDays(-2));
        var paga = await Codigo(atendimentos, "Paciente Fictício Paga", hoje.AddDays(-1));
        var anterior = await Codigo(atendimentos, "Paciente Fictício Novembro", new DateOnly(2026, 11, 25));
        var deHoje = await Codigo(atendimentos, "Paciente Fictício Hoje", hoje);
        // A de prazo futuro: o 2º código da eletro de hoje, liberado amanhã.
        await atendimentos.LancarAsync((await Paciente("Paciente Fictício Eletro")).Id, hoje, ModalidadeAtendimento.AcupunturaComEletro);

        baixada.DarBaixa(hoje, "2026-000001", "faturamento", null);
        naoConforme.MarcarNaoConformidade("Paciente sem guia: justificado na rodada (fictício).");
        _db.Lancamentos.Add(new LancamentoFinanceiro
        {
            Tipo = TipoLancamento.Entrada, Status = StatusLancamento.Realizado, Valor = 50m, Descricao = "Guia paga (fictícia)",
            Data = hoje, DataVencimento = hoje, DataPagamento = hoje, CodigoFaturamentoId = paga.Id
        });
        await _db.SaveChangesAsync();

        async Task<(IReadOnlyList<int> Faturamento, IReadOnlyList<int> GestaoHoje, int Mesa, IReadOnlyList<PendenciaDeBaixa> Mes)> Ler()
        {
            var guias = await Previsao().GuiasAPedirAsync(hoje);
            var faturamento = (await new PendenciaService(_repo, _parametros).CodigosPendentesAsync(hoje)).Select(p => p.CodigoId).Order().ToList();
            var gestaoHoje = PendenciasDoMes.Montar(guias, JanelaDaPendencia.Hoje, hoje).Select(p => p.Guia.Guia.CodigoId).Order().ToList();
            return (faturamento, gestaoHoje, MesaDaDirecaoNaTela.GuiasAPedir(guias, hoje).Total, PendenciasDoMes.Montar(guias, JanelaDaPendencia.Mes, hoje));
        }

        var (fat, gestao, mesa, mes) = await Ler();
        gestao.Should().Equal(fat, "Hoje é exatamente o que o Faturamento mostra");
        mesa.Should().Be(fat.Count);
        fat.Should().BeEquivalentTo(new[] { paga.Id, anterior.Id, deHoje.Id, PrimeiroCodigoDe("Paciente Fictício Eletro") });
        fat.Should().NotContain(baixada.Id).And.NotContain(naoConforme.Id);
        // O Mês acrescenta só a de prazo futuro, marcada No prazo; a paga diz que falta a baixa.
        mes.Select(p => p.Guia.Guia.CodigoId).Except(fat).Should().ContainSingle()
            .Which.Should().Be(SegundoCodigoDe("Paciente Fictício Eletro"));
        mes.Single(p => !fat.Contains(p.Guia.Guia.CodigoId)).Prazo.Should().Be(SituacaoDoPrazo.NoPrazo);
        PendenciasDoMes.FraseDoPrazo(mes.Single(p => p.Guia.Guia.CodigoId == paga.Id)).Should().Be("Paga · falta a baixa");

        // Reabrir a não conformidade devolve a guia às três telas.
        naoConforme.ReabrirNaoConformidade();
        await _db.SaveChangesAsync();
        (fat, gestao, mesa, _) = await Ler();
        fat.Should().Contain(naoConforme.Id);
        gestao.Should().Equal(fat);
        mesa.Should().Be(fat.Count);
    }

    private async Task<CodigoFaturamento> Codigo(AtendimentoService atendimentos, string nome, DateOnly dia)
    {
        await atendimentos.LancarAsync((await Paciente(nome)).Id, dia, ModalidadeAtendimento.AcupunturaSimples);
        return _db.Codigos.Single(c => c.Atendimento!.Paciente!.Nome == nome);
    }

    private int PrimeiroCodigoDe(string nome) => _db.Codigos.Where(c => c.Atendimento!.Paciente!.Nome == nome).OrderBy(c => c.Ordem).First().Id;
    private int SegundoCodigoDe(string nome) => _db.Codigos.Where(c => c.Atendimento!.Paciente!.Nome == nome).OrderBy(c => c.Ordem).Last().Id;

    [Fact]
    public async Task D44_mes_que_ja_passou_nao_tem_guia_no_prazo_e_a_nota_some()
    {
        var atendimentos = new AtendimentoService(_repo);
        await atendimentos.LancarAsync((await Paciente("Paciente Fictício C")).Id, new DateOnly(2026, 6, 30), ModalidadeAtendimento.AcupunturaComEletro);

        var relatorio = await new RelatorioService(_repo).GerarAsync(new DateOnly(2026, 6, 1), new DateOnly(2026, 6, 30), new DateOnly(2026, 7, 10));

        relatorio.Resumo.Pendentes.Should().Be(2);
        relatorio.Resumo.AindaNoPrazo.Should().Be(0);
        PendenciasDoMes.FraseAindaNoPrazo(relatorio.Resumo.AindaNoPrazo).Should().BeNull();
        new GuiasAPedirNaMesa(2, 0).Nota.Should().Be("nenhuma com prazo vencido");
        PendenciasDoMes.FraseAindaNoPrazo(3).Should().Be("3 ainda no prazo");
    }

    private async Task<Paciente> Paciente(string nome)
    {
        var p = new Paciente { Nome = nome, Convenio = Convenio.UnimedIntercambio, Sexo = Sexo.Feminino };
        _db.Pacientes.Add(p);
        await _db.SaveChangesAsync();
        return p;
    }

    public void Dispose()
    {
        _db.Dispose();
        _conn.Dispose();
    }
}

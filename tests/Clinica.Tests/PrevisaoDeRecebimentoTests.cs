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
/// A previsão de recebimento do mês na Mesa, pelos ATENDIMENTOS × tabela (dez/2026 — decisão da direção:
/// "nada, nada se baseia por guia"). O total é a soma dos convênios e é o MESMO número do convênio da aba
/// Produção pela tabela; guia baixada, guia sem baixa e dinheiro ligado ao código não mudam nada; o que o
/// convênio pagou pelo mês é mostrado à parte e nunca somado; o agendado fica fora do total.
/// </summary>
public class PrevisaoDeRecebimentoTests : IDisposable
{
    private readonly SqliteConnection _conn;
    private readonly ClinicaDbContext _db;
    private readonly ClinicaRepositorio _repo;
    private static readonly DateOnly Hoje = new(2026, 12, 17);

    public PrevisaoDeRecebimentoTests()
    {
        _conn = new SqliteConnection("DataSource=:memory:");
        _conn.Open();
        _db = new ClinicaDbContext(new DbContextOptionsBuilder<ClinicaDbContext>().UseSqlite(_conn).Options);
        _db.Database.EnsureCreated();
        _repo = new ClinicaRepositorio(_db);
    }

    public void Dispose() { _db.Dispose(); _conn.Dispose(); }

    private static AtendimentoNaPrevisao A(int id, string convenio, decimal valor, bool semPreco = false, DateOnly? recebe = null)
        => new(id, Hoje.AddDays(-id), $"P{id}", null, null, convenio, valor, semPreco, recebe);

    [Fact]
    public void O_total_e_a_producao_dos_convenios_e_o_pago_fica_a_parte()
    {
        var atendimentos = new List<AtendimentoNaPrevisao>
        {
            A(1, "Unimed", 106.33m, recebe: new DateOnly(2027, 1, 10)),
            A(2, "Unimed", 106.33m, recebe: new DateOnly(2027, 1, 12)),
            A(3, "Amil", 80m),
            A(4, "Petrobras", 0m, semPreco: true),        // sem preço nenhum: contado, nada somado
            A(5, "Petrobras", 50m, semPreco: true),       // parte com preço: entra com o que tem preço, como na Produção
        };
        var agendados = new List<AgendadoNaPrevisao> { new("Unimed", 106.33m), new("Petrobras", null) };
        var prazos = new Dictionary<string, PrazoDePagamento>(StringComparer.OrdinalIgnoreCase) { ["Unimed"] = new(30, "Atendimento") };

        var p = PrevisaoDeRecebimentoDoMes.Montar(atendimentos, agendados, meta: 1000m,
            new Dictionary<string, decimal> { ["Unimed"] = 150m, ["Bradesco"] = 40m }, prazos);

        p.Total.Should().Be(342.66m, "o pago pelo mês e o agendado não entram no total");
        p.Atendimentos.Should().Be(5);
        p.SemPreco.Should().Be(2);
        p.RecebidoDoMes.Should().Be(190m);
        p.SeTodosVierem.Valor.Should().Be(106.33m);
        p.FracaoDaMeta.Should().BeApproximately(0.34266, 1e-9, "produção comparada com a meta de produção");
        p.Fecha.Should().BeTrue();

        var unimed = p.PorConvenio.Single(c => c.ConvenioCodigo == "Unimed");
        unimed.Produzido.Should().Be(212.66m);
        unimed.Recebido.Should().Be(150m);
        unimed.RecebimentoPrevisto.Should().Be(new DateOnly(2027, 1, 12));
        unimed.Quando.Should().Be("recebe até 12/01");
        p.PorConvenio.Single(c => c.ConvenioCodigo == "Amil").Quando.Should().Be("sem prazo");
        p.PorConvenio.Single(c => c.ConvenioCodigo == "Bradesco").Produzido.Should().Be(0m, "pagamento sem atendimento não vira produção");
    }

    [Fact]
    public void O_prazo_conta_do_atendimento_ou_do_fim_do_mes_e_do_lote_nao_ha_data()
    {
        var dia = new DateOnly(2026, 12, 5);
        PrevisaoDeRecebimentoDoMes.RecebimentoPrevisto(dia, new PrazoDePagamento(30, "Atendimento")).Should().Be(new DateOnly(2027, 1, 4));
        PrevisaoDeRecebimentoDoMes.RecebimentoPrevisto(dia, new PrazoDePagamento(30, "Competencia")).Should().Be(new DateOnly(2027, 1, 30));
        PrevisaoDeRecebimentoDoMes.RecebimentoPrevisto(dia, new PrazoDePagamento(30, "EnvioDoLote")).Should().BeNull();
        PrevisaoDeRecebimentoDoMes.RecebimentoPrevisto(dia, null).Should().BeNull();
        PrevisaoDeRecebimentoDoMes.DescreverPrazo(new PrazoDePagamento(45, "EnvioDoLote")).Should().Be("45 dias do envio do lote");
        PrevisaoDeRecebimentoDoMes.DescreverPrazo(null).Should().Be("sem prazo");
    }

    [Fact]
    public void Sem_atendimentos_nada_e_inventado()
    {
        var p = PrevisaoDeRecebimentoDoMes.Montar([], [], meta: null);
        p.Total.Should().Be(0m);
        p.Fecha.Should().BeTrue();
        p.FracaoDaMeta.Should().BeNull();
    }

    [Fact]
    public async Task D96_a_apuracao_mostra_o_profissional_pelo_mesmo_nome_do_repasse()
    {
        // F1.6: a Apuração dizia "Dra. Teste Homologação (fictícia)" e o Repasse do mês "Dra. Teste HML".
        _db.PrecosConvenio.Add(new PrecoConvenio { ConvenioCodigo = "Unimed", Tipo = TipoCodigo.Acupuntura, Valor = 106.33m });
        var pro = new Profissional { Nome = "Dra. Teste Homologação (fictícia)", NomeCurto = "Dra. Teste HML", Ativo = true };
        _db.Profissionais.Add(pro);
        var paciente = new Paciente { Nome = "Fictícia D96", Convenio = Convenio.UnimedPadrao, ConvenioCodigo = "Unimed" };
        _db.Pacientes.Add(paciente);
        await _db.SaveChangesAsync();
        var r = await new AtendimentoService(_repo).LancarAsync(paciente.Id, Hoje.AddDays(-3), ModalidadeAtendimento.AcupunturaSimples);
        _db.Agendamentos.Add(new Agendamento { PacienteId = paciente.Id, ProfissionalId = pro.Id, AtendimentoId = r.Atendimento.Id,
            DataHora = Hoje.AddDays(-3).ToDateTime(new TimeOnly(9, 0)), Status = StatusAgendamento.Realizado });
        await _db.SaveChangesAsync();

        var servico = new PrevisaoDeRecebimentoService(_repo, new PrecoConvenioService(_repo), new ParametrosService(_repo));
        var doMes = await servico.AtendimentosDoMesAsync(Hoje);

        doMes.Should().ContainSingle().Which.Profissional.Should().Be(pro.Rotulo, "o Repasse do mês, as Regras e o relatório usam o Rotulo");
    }

    [Fact]
    public async Task O_servico_conta_atendimentos_e_a_guia_baixada_ou_o_dinheiro_da_guia_nao_mudam_o_numero()
    {
        _db.PrecosConvenio.Add(new PrecoConvenio { ConvenioCodigo = "Unimed", Tipo = TipoCodigo.Acupuntura, Valor = 106.33m });
        _db.PrecosConvenio.Add(new PrecoConvenio { ConvenioCodigo = "Unimed", Tipo = TipoCodigo.Eletroacupuntura, Valor = 350m });
        await _db.SaveChangesAsync();
        var atendimentos = new AtendimentoService(_repo);
        var financeiro = new FinanceiroService(_repo);
        var parametros = new ParametrosService(_repo);
        await parametros.DefinirPrazoDePagamentoAsync("Unimed", 30, "Atendimento");

        async Task<Atendimento> AtendeAsync(string codigo, Convenio familia, bool eletro = false)
        {
            var paciente = new Paciente { Nome = $"P {codigo} {Guid.NewGuid():N}", Convenio = familia, ConvenioCodigo = codigo };
            await _repo.AdicionarPacienteAsync(paciente);
            await _repo.SalvarAsync();
            var r = await atendimentos.LancarAsync(paciente.Id, Hoje.AddDays(-3), ModalidadeAtendimento.AcupunturaSimples);
            foreach (var c in r.Atendimento.Codigos.Skip(1)) c.Status = StatusCodigo.NaoAplicavel;
            if (eletro) r.Atendimento.Codigos.Add(new CodigoFaturamento { Tipo = TipoCodigo.Eletroacupuntura, Ordem = OrdemCodigo.Segundo, Status = StatusCodigo.Aberto, DataPrevistaFaturamento = Hoje });
            await _repo.SalvarAsync();
            return r.Atendimento;
        }

        var comGuia = await AtendeAsync("Unimed", Convenio.UnimedPadrao);
        await AtendeAsync("Unimed", Convenio.UnimedPadrao, eletro: true);   // acupuntura + eletro, a eletro sem 2º código
        await AtendeAsync("Petrobras", Convenio.Petrobras);                 // sem preço

        var servico = new PrevisaoDeRecebimentoService(_repo, new PrecoConvenioService(_repo), parametros);
        var antes = await servico.MesAsync(Hoje, meta: 1000m);

        antes.Total.Should().Be(562.66m);
        antes.Atendimentos.Should().Be(3);
        antes.SemPreco.Should().Be(1);
        antes.Fecha.Should().BeTrue();
        antes.ConveniosSemPrazo.Should().ContainSingle().Which.Should().Be(Clinica.Domain.Regras.CatalogoConvenios.NomeOuCodigo("Petrobras"));
        antes.PorConvenio.Single(c => c.ConvenioCodigo == "Unimed").RecebimentoPrevisto.Should().Be(Hoje.AddDays(27));

        // O número é o convênio da aba Produção pela tabela.
        var producao = await new ProducaoPorAtendimentoService(_repo, new PrecoConvenioService(_repo))
            .LerAsync(new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 31));
        antes.Total.Should().Be(producao.Sum(a => a.ValorTabela));

        // Baixar a guia e lançar dinheiro ligado a ela não muda nada da previsão.
        comGuia.Codigos[0].Status = StatusCodigo.Baixado;
        comGuia.Codigos[0].DataBaixa = Hoje.AddDays(-2);
        await _repo.SalvarAsync();
        var guia = (await financeiro.GuiasSemLancamentoAsync(Hoje.AddDays(-3), Hoje)).First(g => g.CodigoId == comGuia.Codigos[0].Id);
        var lancamento = await financeiro.LancarReceitaDaGuiaAsync(guia, 100m);
        await financeiro.RealizarAsync(lancamento.Id, Hoje.AddDays(-1));

        var depois = await servico.MesAsync(Hoje, meta: 1000m);
        depois.Total.Should().Be(antes.Total);
        depois.RecebidoDoMes.Should().Be(0m, "o recebido é o pagamento do convênio pelo mês, nunca o dinheiro da guia");
        depois.PorConvenio.Should().BeEquivalentTo(antes.PorConvenio);

        // As telas do Gerente v2 leem os MESMOS atendimentos: a soma por faixa e o circuito são o número da Mesa.
        var doMes = await servico.AtendimentosDoMesAsync(Hoje);
        doMes.Should().HaveCount(3);
        PrevisaoPorFaixa.Montar(doMes, Hoje).Sum(l => l.Previsto).Should().Be(depois.Total);
        ConferenciaDoCircuito.Montar(doMes).Atendidos.Valor.Should().Be(depois.Total);

        // A Previsão mostra os MESMOS avisos curtos da Mesa (prazo e preço), e o contador da barra também.
        var avisos = await servico.AvisosDosAtendimentosAsync(doMes, Hoje);
        avisos.ConveniosSemPrazo.Should().BeEquivalentTo(depois.ConveniosSemPrazo);
        avisos.AvisosDePreco.Should().BeEquivalentTo(depois.AvisosDePreco);
        (await servico.AvisosDoMesAsync(Hoje)).ConveniosSemPrazo.Should().BeEquivalentTo(depois.ConveniosSemPrazo);

        // A aba Prazos marca as operadoras com atendimento no mês pelo MESMO filtro (homologação 21/12/2026): os
        // atendidos são os convênios dos atendimentos da Mesa, cada um uma vez.
        var atendidos = await servico.ConveniosAtendidosNoMesAsync(Hoje);
        atendidos.Should().BeEquivalentTo(doMes.Select(a => a.ConvenioCodigo).Distinct(StringComparer.OrdinalIgnoreCase));
    }
}

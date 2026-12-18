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
/// A previsão de recebimento do mês na Mesa (#15, F1). O invariante que o CI exige: o total é a
/// soma das faixas com valor, e a soma por convênio fecha com ele. Guia sem preço só é CONTADA,
/// nunca somada; o agendado fica fora do total.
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

    [Fact]
    public void Cada_guia_cai_numa_faixa_so_e_o_total_fecha_com_as_faixas_e_os_convenios()
    {
        var guias = new List<GuiaNaPrevisao>
        {
            new(1, "Unimed", Baixada: true, Recebido: 100m, ALancar: null, VencimentoLancado: null, PrecoDeTabela: 106.33m),
            new(2, "Unimed", true, 0m, 106.33m, new DateOnly(2027, 1, 10), 106.33m),
            new(3, "Unimed", true, 0m, null, null, 106.33m),       // guia baixada sem lançamento: a baixa não decide nada, vale a tabela
            new(4, "Amil", false, 0m, null, null, 80m),            // a apurar com preço
            new(5, "Petrobras", false, 0m, null, null, null),      // sem preço: só conta
            new(6, "Petrobras", true, 0m, null, null, null),       // validada sem preço: só conta
        };
        var agendados = new List<AgendadoNaPrevisao> { new("Unimed", 106.33m), new("Petrobras", null) };

        var p = PrevisaoDeRecebimentoDoMes.Montar(guias, agendados, meta: 1000m);

        p.JaRecebido.Valor.Should().Be(100m);
        p.ValidadoAReceber.Valor.Should().Be(106.33m, "só o lançado a receber; a baixa da guia não conta");
        p.ValidadoAReceber.Guias.Should().Be(1);
        p.ValidadoSemDataDePagamento.Should().Be(0);
        p.AApurarComPreco.Valor.Should().Be(186.33m);
        p.SemPreco.Should().Be(2);
        p.SeTodosVierem.Valor.Should().Be(106.33m);

        p.Total.Should().Be(p.JaRecebido.Valor + p.ValidadoAReceber.Valor + p.AApurarComPreco.Valor);
        p.Total.Should().Be(392.66m, "o agendado e o sem preço ficam fora do total");
        p.Fecha.Should().BeTrue();
        p.FracaoDaMeta.Should().BeApproximately(0.39266, 1e-9);
        (p.JaRecebido.Guias + p.ValidadoAReceber.Guias + p.AApurarComPreco.Guias + p.SemPreco)
            .Should().Be(guias.Count, "cada guia está em exatamente uma faixa");
    }

    [Fact]
    public void Sem_guias_nada_e_inventado()
    {
        var p = PrevisaoDeRecebimentoDoMes.Montar([], [], meta: null);
        p.Total.Should().Be(0m);
        p.Fecha.Should().BeTrue();
        p.FracaoDaMeta.Should().BeNull();
    }

    [Fact]
    public async Task O_servico_le_o_banco_e_o_total_fecha_com_as_faixas()
    {
        _db.PrecosConvenio.Add(new PrecoConvenio { ConvenioCodigo = "Unimed", Tipo = TipoCodigo.Acupuntura, Valor = 106.33m });
        await _db.SaveChangesAsync();
        var atendimentos = new AtendimentoService(_repo);
        var financeiro = new FinanceiroService(_repo);

        async Task<Atendimento> AtendeAsync(string codigo, Convenio familia, bool baixar)
        {
            var paciente = new Paciente { Nome = $"P {codigo} {Guid.NewGuid():N}", Convenio = familia, ConvenioCodigo = codigo };
            await _repo.AdicionarPacienteAsync(paciente);
            await _repo.SalvarAsync();
            var r = await atendimentos.LancarAsync(paciente.Id, Hoje.AddDays(-3), ModalidadeAtendimento.AcupunturaSimples);
            foreach (var c in r.Atendimento.Codigos.Skip(1)) c.Status = StatusCodigo.NaoAplicavel;
            if (baixar)
            {
                r.Atendimento.Codigos[0].Status = StatusCodigo.Baixado;
                r.Atendimento.Codigos[0].DataBaixa = Hoje.AddDays(-2);
            }
            await _repo.SalvarAsync();
            return r.Atendimento;
        }

        var recebida = await AtendeAsync("Unimed", Convenio.UnimedPadrao, baixar: true);
        await AtendeAsync("Unimed", Convenio.UnimedPadrao, baixar: false);   // a apurar, tabela
        await AtendeAsync("Petrobras", Convenio.Petrobras, baixar: false);   // sem preço

        var guia = (await financeiro.GuiasSemLancamentoAsync(Hoje.AddDays(-3), Hoje))
            .First(g => g.CodigoId == recebida.Codigos[0].Id);
        var lancamento = await financeiro.LancarReceitaDaGuiaAsync(guia, 100m);
        await financeiro.RealizarAsync(lancamento.Id, Hoje.AddDays(-1));

        var servico = new PrevisaoDeRecebimentoService(_repo, new PrecoConvenioService(_repo), new ParametrosService(_repo));
        var p = await servico.MesAsync(Hoje, meta: 500m);

        p.JaRecebido.Valor.Should().Be(100m);
        p.AApurarComPreco.Valor.Should().Be(106.33m);
        p.SemPreco.Should().Be(1);
        p.Total.Should().Be(206.33m);
        p.Fecha.Should().BeTrue();
        // Sem prazo cadastrado, as duas operadoras com guia no mês aparecem como pendência.
        p.ConveniosSemPrazo.Should().HaveCount(2);
        p.PorConvenio.Select(c => c.Convenio).Should().Contain(new[] { "Unimed", "Petrobras" }.Select(Clinica.Domain.Regras.CatalogoConvenios.NomeOuCodigo));

        // As telas do Gerente v2 leem as MESMAS guias: o total por faixa é o da Mesa.
        var detalhadas = await servico.GuiasDoMesAsync(Hoje);
        detalhadas.Should().HaveCount(3);
        detalhadas.Should().OnlyContain(d => d.Paciente.StartsWith("P "));
        PrevisaoPorFaixa.Montar(detalhadas, Hoje).Sum(l => l.Previsto).Should().Be(p.Total);

        // A Previsão mostra os MESMOS avisos curtos da Mesa (prazo e preço).
        var avisos = await servico.AvisosDasGuiasAsync(detalhadas, Hoje);
        avisos.ConveniosSemPrazo.Should().BeEquivalentTo(p.ConveniosSemPrazo);
        avisos.AvisosDePreco.Should().BeEquivalentTo(p.AvisosDePreco);
    }
}

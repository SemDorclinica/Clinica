using System.Data.Common;
using Clinica.Application.Servicos;
using Clinica.Domain;
using Clinica.Domain.Entities;
using Clinica.Infrastructure;
using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Xunit;

namespace Clinica.Tests;

/// <summary>
/// As leituras que as telas da Gestão v2 fazem (dez/2026, desempenho): cada uma devolve o MESMO
/// resultado de antes e vai menos vezes ao banco. O SQLite não mede a rede; o que se prova aqui é
/// o número de consultas e a igualdade do que volta.
/// </summary>
public sealed class LeiturasDaGestaoTests : IDisposable
{
    private readonly SqliteConnection _conexao = new("DataSource=:memory:");
    private readonly Medidor _medidor = new();
    private readonly ClinicaDbContext _db;
    private readonly ClinicaRepositorio _repo;
    private static readonly DateOnly Dia = new(2026, 11, 10);

    public LeiturasDaGestaoTests()
    {
        _conexao.Open();
        _db = Contexto(_medidor);
        _db.Database.EnsureCreated();
        _repo = new ClinicaRepositorio(_db);
    }

    private ClinicaDbContext Contexto(Medidor? medidor = null)
    {
        var b = new DbContextOptionsBuilder<ClinicaDbContext>().UseSqlite(_conexao);
        if (medidor is not null) b.AddInterceptors(medidor);
        return new ClinicaDbContext(b.Options);
    }

    private async Task<Paciente> PacienteComSessaoAsync(string nome, DateOnly dia)
    {
        var p = new Paciente
        {
            Nome = nome, Convenio = Convenio.UnimedIntercambio, Sexo = Sexo.Feminino,
            FotoMiniatura = [1, 2, 3], Observacoes = "Observação importada do sistema anterior."
        };
        _db.Pacientes.Add(p);
        await _db.SaveChangesAsync();
        await new AtendimentoService(_repo).LancarAsync(p.Id, dia, ModalidadeAtendimento.AcupunturaComEletro);
        return p;
    }

    [Fact]
    public async Task Codigos_do_periodo_para_leitura_sao_os_mesmos_com_a_ficha_leve()
    {
        await PacienteComSessaoAsync("Paciente fictícia A", Dia);
        await PacienteComSessaoAsync("Paciente fictício B", Dia.AddDays(3));
        await PacienteComSessaoAsync("Fora do período", Dia.AddMonths(1));

        using var outro = Contexto();
        var completos = await new ClinicaRepositorio(outro).CodigosNoPeriodoAsync(Dia.AddDays(-9), Dia.AddDays(20));
        var leves = await _repo.CodigosNoPeriodoParaLeituraAsync(Dia.AddDays(-9), Dia.AddDays(20));

        completos.Should().NotBeEmpty();
        static object Linha(CodigoFaturamento c) => new
        {
            c.Id, c.Tipo, c.Status, c.Especialidade, c.AtendimentoId, c.Atendimento!.Data, c.Atendimento.EstornadoEm,
            c.Atendimento.LancadoPor, c.Atendimento.Paciente!.Nome, c.Atendimento.Paciente.Convenio, c.Atendimento.Paciente.ConvenioCodigo
        };
        leves.Select(Linha).Should().BeEquivalentTo(completos.Select(Linha));
        leves.Should().OnlyContain(c => c.Atendimento!.Paciente!.FotoMiniatura == null && c.Atendimento.Paciente.Observacoes == null,
            "a leitura da Gestão não traz a foto nem as observações importadas");
        _db.ChangeTracker.Entries<CodigoFaturamento>().Should().NotContain(e => leves.Contains(e.Entity),
            "é só leitura: nada entra no rastreio do escopo");

        // Irmãos do mesmo atendimento continuam apontando para a MESMA instância, como no Include.
        foreach (var g in leves.GroupBy(c => c.AtendimentoId))
            g.Select(c => c.Atendimento).Distinct().Should().ContainSingle();
    }

    [Fact]
    public async Task Codigos_do_periodo_repetidos_na_carga_vao_uma_vez_ao_banco_e_a_gravacao_apaga_a_memoria()
    {
        var p = await PacienteComSessaoAsync("Paciente fictícia", Dia);
        _medidor.Consultas.Clear();

        var primeira = await _repo.CodigosNoPeriodoParaLeituraAsync(Dia, Dia);
        var segunda = await _repo.CodigosNoPeriodoParaLeituraAsync(Dia, Dia);
        segunda.Should().BeSameAs(primeira);
        _medidor.Consultas.Count(q => q.Contains("FROM \"Codigos\"")).Should().Be(1);

        await new AtendimentoService(_repo).LancarAsync(p.Id, Dia, ModalidadeAtendimento.AcupunturaSimples);
        var depois = await _repo.CodigosNoPeriodoParaLeituraAsync(Dia, Dia);
        depois.Count.Should().BeGreaterThan(primeira.Count, "uma gravação no escopo apaga a memória");
    }

    [Fact]
    public async Task Sessoes_realizadas_do_periodo_sao_as_mesmas_com_a_ficha_leve_e_vao_uma_vez_ao_banco()
    {
        var pac = await PacienteComSessaoAsync("Paciente fictícia", Dia);
        var pro = new Profissional { Nome = "Dra. Fictícia", RegistroConselho = "CRM-RJ 1" };
        _db.Profissionais.Add(pro);
        await _db.SaveChangesAsync();
        var atendimentoId = _db.Atendimentos.Select(a => a.Id).First();
        _db.Agendamentos.AddRange(
            new Agendamento { PacienteId = pac.Id, ProfissionalId = pro.Id, AtendimentoId = atendimentoId,
                DataHora = Dia.ToDateTime(new TimeOnly(9, 0)), Status = StatusAgendamento.Realizado },
            new Agendamento { PacienteId = pac.Id, ProfissionalId = pro.Id, AtendimentoId = atendimentoId,
                DataHora = Dia.ToDateTime(new TimeOnly(10, 0)), Status = StatusAgendamento.Cancelado },
            new Agendamento { PacienteId = pac.Id, ProfissionalId = pro.Id,
                DataHora = Dia.ToDateTime(new TimeOnly(11, 0)), Status = StatusAgendamento.Realizado });
        await _db.SaveChangesAsync();

        // A consulta de antes (ficha inteira por Include), escrita aqui para comparar.
        using var outro = Contexto();
        var de = Dia.ToDateTime(TimeOnly.MinValue);
        var ate = Dia.ToDateTime(TimeOnly.MaxValue);
        var antes = await outro.Agendamentos.AsNoTracking().Include(a => a.Profissional).Include(a => a.Paciente)
            .Where(a => a.DataHora >= de && a.DataHora <= ate && a.Status == StatusAgendamento.Realizado
                        && a.AtendimentoId != null && a.ProfissionalId != null)
            .OrderBy(a => a.DataHora).ToListAsync();

        _medidor.Consultas.Clear();
        var agora = await _repo.AgendamentosComAtendimentoAsync(Dia, Dia);
        (await _repo.AgendamentosComAtendimentoAsync(Dia, Dia)).Should().BeSameAs(agora);
        _medidor.Consultas.Count(q => q.Contains("FROM \"Agendamentos\"")).Should().Be(1);

        antes.Should().ContainSingle();
        static object Linha(Agendamento a) => new
        {
            a.Id, a.AtendimentoId, a.ProfissionalId, a.DataHora, a.ModalidadeCodigo, a.ModalidadePrevista, a.Particular, a.CasalId,
            Profissional = a.Profissional!.Rotulo, a.Paciente!.Nome, a.Paciente.Convenio, a.Paciente.ConvenioCodigo, a.Paciente.ConvenioNome
        };
        agora.Select(Linha).Should().Equal(antes.Select(Linha));
        agora.Should().OnlyContain(a => a.Paciente!.FotoMiniatura == null && a.Paciente.Observacoes == null);
    }

    [Fact]
    public async Task Pendencias_da_Mesa_leem_codigos_dinheiro_e_tabela_uma_vez_e_a_conta_nao_muda()
    {
        // O que PendenciasDaMesa faz numa carga: as guias do mês e a previsão do mês, no mesmo escopo.
        await PacienteComSessaoAsync("Paciente fictícia", Dia);
        _db.PrecosConvenio.Add(new PrecoConvenio { ConvenioCodigo = nameof(Convenio.UnimedIntercambio), Tipo = TipoCodigo.Acupuntura, Valor = 106.33m });
        await _db.SaveChangesAsync();
        var codigo = _db.Codigos.First();
        await new ContasService(_repo).LancarContaAsync(TipoLancamento.Entrada, "Guia", 50m, vencimento: Dia.AddDays(30));
        var lancamento = _db.Lancamentos.First();
        lancamento.CodigoFaturamentoId = codigo.Id;
        await _db.SaveChangesAsync();

        using var outro = Contexto();
        var semMemoria = new PrevisaoDeRecebimentoService(new ClinicaRepositorio(outro), new PrecoConvenioService(new ClinicaRepositorio(outro)), new ParametrosService(new ClinicaRepositorio(outro)));
        var esperadoGuias = await semMemoria.GuiasDoMesAsync(Dia);
        var esperadoMes = await semMemoria.MesAsync(Dia, null);

        var previsao = new PrevisaoDeRecebimentoService(_repo, new PrecoConvenioService(_repo), new ParametrosService(_repo));
        _medidor.Consultas.Clear();
        var guias = await previsao.GuiasDoMesAsync(Dia);
        var mes = await previsao.MesAsync(Dia, null);

        guias.Should().BeEquivalentTo(esperadoGuias);
        mes.Should().BeEquivalentTo(esperadoMes);
        guias.Should().Contain(g => g.Guia.PrecoDeTabela == 106.33m);
        _medidor.Consultas.Count(q => q.Contains("FROM \"Codigos\"")).Should().Be(1);
        _medidor.Consultas.Count(q => q.Contains("FROM \"Lancamentos\"")).Should().Be(2,
            "o dinheiro dos códigos uma vez, e o pagamento do convênio pelo mês (só a previsão pergunta)");
        _medidor.Consultas.Count(q => q.Contains("FROM \"PrecosConvenio\"")).Should().Be(1);
    }

    private void Conta(TipoLancamento tipo, StatusLancamento status, DateOnly vencimento, string? quem = null, DateOnly? pago = null)
        => _db.Lancamentos.Add(new LancamentoFinanceiro
        {
            Tipo = tipo, Status = status, Valor = 100m, Descricao = "Conta fictícia", Contraparte = quem,
            Data = vencimento, DataVencimento = vencimento, DataPagamento = pago
        });

    [Fact]
    public async Task Contas_vencidas_contadas_no_banco_sao_as_mesmas_da_lista()
    {
        Conta(TipoLancamento.Entrada, StatusLancamento.Previsto, Dia.AddDays(-20));
        Conta(TipoLancamento.Entrada, StatusLancamento.Previsto, Dia.AddDays(-1));
        Conta(TipoLancamento.Entrada, StatusLancamento.Previsto, Dia);                 // vence hoje: não é atraso
        Conta(TipoLancamento.Entrada, StatusLancamento.Realizado, Dia.AddDays(-9), pago: Dia.AddDays(-9));
        Conta(TipoLancamento.Saida, StatusLancamento.Previsto, Dia.AddDays(-3));
        Conta(TipoLancamento.Saida, StatusLancamento.Cancelado, Dia.AddDays(-3));
        Conta(TipoLancamento.Saida, StatusLancamento.Previsto, Dia.AddDays(5));
        await _db.SaveChangesAsync();

        var contas = new ContasService(_repo);
        var lista = await contas.VencidasAsync(Dia);
        var contadas = await contas.ContarVencidasAsync(Dia);

        contadas.Should().BeEquivalentTo(lista.GroupBy(l => l.Tipo).ToDictionary(g => g.Key, g => g.Count()));
        contadas[TipoLancamento.Entrada].Should().Be(2);
        contadas[TipoLancamento.Saida].Should().Be(1);
    }

    [Fact]
    public async Task Fornecedores_leem_so_as_saidas_pagas_e_o_quadro_nao_muda()
    {
        var ano = Dia.Year;
        Conta(TipoLancamento.Saida, StatusLancamento.Realizado, new DateOnly(ano, 3, 5), "Fornecedor Fictício", new DateOnly(ano, 3, 6));
        Conta(TipoLancamento.Saida, StatusLancamento.Realizado, new DateOnly(ano - 1, 12, 20), "Fornecedor Fictício", new DateOnly(ano, 1, 4));
        Conta(TipoLancamento.Saida, StatusLancamento.Realizado, new DateOnly(ano, 12, 28), "Outro Fornecedor", new DateOnly(ano + 1, 1, 2));
        Conta(TipoLancamento.Saida, StatusLancamento.Previsto, new DateOnly(ano, 10, 1), "Outro Fornecedor");
        Conta(TipoLancamento.Saida, StatusLancamento.Cancelado, new DateOnly(ano, 4, 1), "Fornecedor Fictício", new DateOnly(ano, 4, 1));
        Conta(TipoLancamento.Entrada, StatusLancamento.Realizado, new DateOnly(ano, 5, 1), "Paciente fictícia", new DateOnly(ano, 5, 1));
        await _db.SaveChangesAsync();

        // A composição de antes: o ano inteiro de lançamentos, filtrado em memória.
        var doAno = await _repo.LancamentosNoPeriodoAsync(new DateOnly(ano, 1, 1), new DateOnly(ano, 12, 31));
        var abertas = (await _repo.LancamentosComVencimentoAteAsync(Dia.AddYears(2), TipoLancamento.Saida))
            .Where(l => l.Status == StatusLancamento.Previsto);
        var esperado = Clinica.Application.Modelos.FornecedoresDaClinica.Montar(ano,
            doAno.Where(l => l.Status == StatusLancamento.Realizado).Concat(abertas),
            await _repo.MovimentosNoPeriodoAsync(new DateOnly(ano, 1, 1), new DateOnly(ano, 12, 31)), [], Dia);

        var pagas = await _repo.SaidasPagasNoPeriodoAsync(new DateOnly(ano, 1, 1), new DateOnly(ano, 12, 31));
        pagas.Should().HaveCount(2).And.OnlyContain(l => l.Tipo == TipoLancamento.Saida && l.Status == StatusLancamento.Realizado);
        (await new FornecedoresService(_repo).QuadroAsync(ano, Dia)).Should().BeEquivalentTo(esperado);
    }

    private static ContadoresDosSetoresService Contadores(ClinicaRepositorio repo, Clinica.Application.Abstracoes.ILeituraParalela? paralela = null)
    {
        var parametros = new ParametrosService(repo);
        return new ContadoresDosSetoresService(new PendenciaService(repo, parametros), parametros,
            new PrevisaoDeRecebimentoService(repo, new PrecoConvenioService(repo), parametros),
            new ContasService(repo), new EstoqueService(repo), paralela);
    }

    /// <summary>Um contexto NOVO por bloco, como o escopo do app; em fila, porque o SQLite em memória é uma
    /// conexão só — o que se prova é a independência dos blocos, não o relógio.</summary>
    private sealed class PorEscopo(Func<ClinicaDbContext> novo) : Clinica.Application.Abstracoes.ILeituraParalela
    {
        private readonly SemaphoreSlim _fila = new(1, 1);
        public int Blocos { get; private set; }
        public Task<T> LerAsync<T>(Func<Clinica.Application.Abstracoes.IClinicaRepositorio, Task<T>> leitura)
            => LerAsync<Clinica.Application.Abstracoes.IClinicaRepositorio, T>(leitura);
        public async Task<T> LerAsync<TServico, T>(Func<TServico, Task<T>> leitura) where TServico : notnull
        {
            await _fila.WaitAsync();
            try
            {
                Blocos++;
                using var db = novo();
                var repo = new ClinicaRepositorio(db);
                object servico = typeof(TServico) == typeof(ContadoresDosSetoresService) ? Contadores(repo) : repo;
                return await leitura((TServico)servico);
            }
            finally { _fila.Release(); }
        }
    }

    private async Task SementeDosContadoresAsync()
    {
        await PacienteComSessaoAsync("Sessão do mês", Dia.AddDays(-5));
        await PacienteComSessaoAsync("Sessão antiga", Dia.AddMonths(-2));
        var contas = new ContasService(_repo);
        await contas.LancarContaAsync(TipoLancamento.Entrada, "Sessão avulsa", 120m, vencimento: Dia.AddDays(-20));
        await contas.LancarContaAsync(TipoLancamento.Saida, "Aluguel", 900m, vencimento: Dia.AddDays(-3));
        await contas.LancarContaAsync(TipoLancamento.Saida, "Luz", 90m, vencimento: Dia);
    }

    [Fact]
    public async Task Contadores_em_paralelo_dao_o_mesmo_numero_que_em_fila()
    {
        await SementeDosContadoresAsync();

        var emFila = await Contadores(_repo).LerAsync(Dia);
        var paralela = new PorEscopo(() => Contexto());
        var emParalelo = await Contadores(_repo, paralela).LerAsync(Dia);

        emFila.Should().ContainKey(ContadoresDosSetoresService.SetorEntradas)
            .And.ContainKey(ContadoresDosSetoresService.SetorSaidas)
            .And.ContainKey(ContadoresDosSetoresService.SetorConvenios);
        emFila[ContadoresDosSetoresService.SetorSaidas].Should().Be(1, "a conta que vence hoje ainda não é atraso");
        emParalelo.Should().Equal(emFila);
        paralela.Blocos.Should().Be(4, "guias, convênios, contas e estoque, cada um no seu escopo");
    }

    [Fact]
    public async Task Avisos_do_mes_sao_os_mesmos_da_previsao_sem_ler_os_lancamentos_das_guias()
    {
        await SementeDosContadoresAsync();
        var parametros = new ParametrosService(_repo);
        var previsao = new PrevisaoDeRecebimentoService(_repo, new PrecoConvenioService(_repo), parametros);

        var pelaPrevisao = await previsao.AvisosDasGuiasAsync(await previsao.GuiasDoMesAsync(Dia), Dia);
        _medidor.Consultas.Clear();
        var doMes = await previsao.AvisosDoMesAsync(Dia);

        pelaPrevisao.ConveniosSemPrazo.Should().NotBeEmpty();
        doMes.ConveniosSemPrazo.Should().Equal(pelaPrevisao.ConveniosSemPrazo);
        doMes.AvisosDePreco.Should().Equal(pelaPrevisao.AvisosDePreco);
        _medidor.Consultas.Should().NotContain(q => q.Contains("FROM \"Lancamentos\""), "o contador não precisa do dinheiro de cada guia");
    }

    private sealed class Medidor : DbCommandInterceptor
    {
        public List<string> Consultas { get; } = [];
        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default)
        {
            lock (Consultas) Consultas.Add(command.CommandText);
            return ValueTask.FromResult(result);
        }
    }

    public void Dispose() { _db.Dispose(); _conexao.Dispose(); }
}

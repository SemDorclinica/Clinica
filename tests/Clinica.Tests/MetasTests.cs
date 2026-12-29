using Clinica.Application.Servicos;
using Clinica.Domain;
using Clinica.Domain.Entities;
using Clinica.Infrastructure;
using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Clinica.Tests;

/// <summary>
/// Metas da direção (parcela 28).
///
/// O painel comparava o mês com o MÊS ANTERIOR — variação, não desempenho. Variação
/// responde "melhorou?" e nunca "chegamos onde a gente disse que ia chegar?", que é a
/// única pergunta capaz de mudar a conduta no dia 12.
///
/// O que estes testes protegem:
///
/// 1. **O realizado vem do serviço dono do indicador** (a produção, do atendimento × tabela), não de conta refeita aqui — dois
///    números para a mesma pergunta é como a direção perde a confiança na tela.
/// 2. **Não se projeta o mês com dois dias.** Projetar cedo multiplica ruído: um único
///    dia forte diria que a clínica vai fechar o dobro.
/// 3. **Ocupação não se projeta por regra de três** — ela já é uma média, e multiplicá-la
///    pelos dias que faltam daria 300%.
/// 4. **Meta ausente é diferente de meta zero**: sem linha, a apuração devolve vazio em
///    vez de "meta batida".
/// </summary>
public class MetasTests : IDisposable
{
    private readonly SqliteConnection _conn;
    private readonly ClinicaDbContext _db;
    private readonly ClinicaRepositorio _repo;
    private readonly FinanceiroService _financeiro;
    private readonly MetaService _metas;

    /// <summary>Dia 10: sobra mês para trás e para frente nos recortes.</summary>
    private static readonly DateOnly Hoje = new(2026, 8, 10);

    public MetasTests()
    {
        _conn = new SqliteConnection("DataSource=:memory:");
        _conn.Open();
        var options = new DbContextOptionsBuilder<ClinicaDbContext>().UseSqlite(_conn).Options;
        _db = new ClinicaDbContext(options);
        _db.Database.EnsureCreated();
        _repo = new ClinicaRepositorio(_db);
        _financeiro = new FinanceiroService(_repo);
        var parametros = new ParametrosService(_repo);
        _metas = new MetaService(_repo, _financeiro, new IndicadoresService(_repo, parametros));
    }

    private Task EntradaAsync(DateOnly dia, decimal valor)
        => _financeiro.LancarAsync(dia, TipoLancamento.Entrada, "Sessão", valor,
            StatusLancamento.Realizado, FormaPagamento.Dinheiro);

    private const string Unimed = "UnimedPadrao";

    /// <summary>
    /// Um ATENDIMENTO realizado (presença confirmada). Sem convênio, vai marcado como particular e vale o que
    /// entrou no balcão ligado a ele; com convênio, um código de acupuntura que vale o preço da tabela. O horário
    /// da agenda só diz quem atendeu (<paramref name="comHorario"/>).
    /// </summary>
    private async Task<Atendimento> SessaoAsync(DateOnly dia, decimal? pagoNoBalcao = null, bool convenio = false,
        int? profissionalId = null, bool comHorario = true, bool realizado = true)
    {
        var paciente = new Paciente
        {
            Nome = $"Paciente {dia:dd} {Guid.NewGuid():N}"[..20], Sexo = Sexo.Feminino,
            Convenio = convenio ? Domain.Convenio.UnimedPadrao : Domain.Convenio.Amil,
            ConvenioCodigo = convenio ? Unimed : null
        };
        _db.Pacientes.Add(paciente);
        await _db.SaveChangesAsync();
        var atendimento = new Atendimento
        {
            PacienteId = paciente.Id, Data = dia, Modalidade = ModalidadeAtendimento.AcupunturaSimples, Particular = !convenio,
            RealizadoEm = realizado ? dia.ToDateTime(new TimeOnly(10, 30)) : null
        };
        _db.Atendimentos.Add(atendimento);
        await _db.SaveChangesAsync();
        if (comHorario) _db.Agendamentos.Add(new Agendamento
        {
            PacienteId = paciente.Id, ProfissionalId = profissionalId, AtendimentoId = atendimento.Id, Particular = !convenio,
            DataHora = dia.ToDateTime(new TimeOnly(10, 0)), Status = StatusAgendamento.Realizado,
            ModalidadePrevista = ModalidadeAtendimento.AcupunturaSimples
        });
        if (convenio)
            _db.Codigos.Add(new CodigoFaturamento
            {
                AtendimentoId = atendimento.Id, Tipo = TipoCodigo.Acupuntura, Ordem = OrdemCodigo.Primeiro,
                DataPrevistaFaturamento = dia, Status = StatusCodigo.Aberto
            });
        if (pagoNoBalcao is { } v)
            _db.Lancamentos.Add(new LancamentoFinanceiro
            {
                Tipo = TipoLancamento.Entrada, Status = StatusLancamento.Realizado, Valor = v, Data = dia, DataPagamento = dia,
                Descricao = "Sessão particular", AtendimentoId = atendimento.Id
            });
        await _db.SaveChangesAsync();
        return atendimento;
    }

    // ==================== Cadastro ====================

    [Fact]
    public async Task Meta_definida_fica_gravada_e_auditada()
    {
        await _metas.DefinirAsync(2026, 8, IndicadorMeta.Faturamento, 30000m, operador: "direcao");

        var doAno = await _metas.DoAnoAsync(2026);
        doAno.Should().ContainSingle();
        doAno[0].Valor.Should().Be(30000m);

        (await _repo.EventosAuditoriaAsync())
            .Should().Contain(e => e.Acao == "MetaDefinida" && e.Operador == "direcao");
    }

    [Fact]
    public async Task Redefinir_o_mesmo_mes_substitui_em_vez_de_duplicar()
    {
        await _metas.DefinirAsync(2026, 8, IndicadorMeta.Faturamento, 30000m);
        await _metas.DefinirAsync(2026, 8, IndicadorMeta.Faturamento, 35000m, operador: "direcao");

        // Duas linhas dariam dois alvos para a mesma pergunta, e a tela escolheria um
        // deles sem dizer qual.
        var doAno = await _metas.DoAnoAsync(2026);
        doAno.Should().ContainSingle();
        doAno[0].Valor.Should().Be(35000m);

        (await _repo.EventosAuditoriaAsync())
            .Should().Contain(e => e.Acao == "MetaAlterada");
    }

    [Fact]
    public async Task Meta_de_ocupacao_acima_de_cem_e_recusada()
    {
        var definir = () => _metas.DefinirAsync(2026, 8, IndicadorMeta.Ocupacao, 120m);

        await definir.Should().ThrowAsync<InvalidOperationException>()
            .WithMessage("*percentual*");
    }

    [Fact]
    public async Task Meta_de_quem_voltou_e_da_clinica_inteira_e_sem_o_servico_o_realizado_e_nulo()
    {
        var prof = new Profissional { Nome = "Dra. Fictícia", Ativo = true };
        _db.Profissionais.Add(prof);
        await _db.SaveChangesAsync();

        await FluentActions.Awaiting(() => _metas.DefinirAsync(2026, 8, IndicadorMeta.Retornos, 10m, profissionalId: prof.Id))
            .Should().ThrowAsync<InvalidOperationException>().WithMessage("*clínica inteira*");
        await FluentActions.Awaiting(() => _metas.DefinirAsync(2026, 8, IndicadorMeta.Retornos, 10m, modalidadeCodigo: "BSV"))
            .Should().ThrowAsync<InvalidOperationException>().WithMessage("*clínica inteira*");

        await _metas.DefinirAsync(2026, 8, IndicadorMeta.Retornos, 10m);
        // Este MetaService não tem o serviço do acompanhamento: "não medido", nunca zero (que pareceria meta perdida).
        var apurada = (await _metas.ApurarMesAsync(Hoje)).Single(m => m.Indicador == IndicadorMeta.Retornos);
        apurada.Realizado.Should().BeNull();
        MetasNaTela.Formatar(IndicadorMeta.Retornos, 1m).Should().Be("1 paciente");
        MetasNaTela.Formatar(IndicadorMeta.Retornos, 15m).Should().Be("15 pacientes");
        MetasNaTela.Recorte(IndicadorMeta.Retornos, null, null).Should().Be("Clínica inteira");
        MetasNaTela.TentarLerAlvo("7,5", IndicadorMeta.Retornos, out _, out var erro).Should().BeFalse();
        erro.Should().Contain("inteiro");
    }

    [Fact]
    public async Task Meta_de_quem_voltou_e_apurada_pelo_servico_do_acompanhamento()
    {
        var paciente = new Paciente { Nome = "Paciente fictício", Telefone = "21999999999", Convenio = Convenio.UnimedPadrao };
        _db.Pacientes.Add(paciente);
        await _db.SaveChangesAsync();
        _db.Acompanhamentos.Add(new AcompanhamentoPaciente { PacienteId = paciente.Id, Tipo = TipoAcompanhamento.Recall,
            Modalidade = ModalidadeAtendimento.AcupunturaSimples, ReferenciaEm = new DateTime(2026, 6, 1), ProximoContato = new DateOnly(2026, 6, 1), CriadoEm = new DateTime(2026, 6, 1) });
        _db.Atendimentos.Add(new Atendimento { PacienteId = paciente.Id, Modalidade = ModalidadeAtendimento.AcupunturaSimples,
            Data = new DateOnly(2026, 8, 4), RealizadoEm = new DateTime(2026, 8, 4, 10, 0, 0) });
        await _db.SaveChangesAsync();
        var acompanhamento = new AcompanhamentoPacienteService(_db, _repo, new PacoteService(_repo));
        var metas = new MetaService(_repo, _financeiro, new IndicadoresService(_repo, new ParametrosService(_repo)), acompanhamento);

        await metas.DefinirAsync(2026, 8, IndicadorMeta.Retornos, 3m);
        var apurada = (await metas.ApurarMesAsync(Hoje)).Single(m => m.Indicador == IndicadorMeta.Retornos);

        apurada.Realizado.Should().Be(1m);
    }

    [Fact]
    public async Task Metas_de_profissionais_diferentes_convivem_no_mesmo_mes()
    {
        var ana = new Profissional { Nome = "Ana", RegistroConselho = "CRM-SP 1" };
        var bia = new Profissional { Nome = "Bia", RegistroConselho = "CRM-SP 2" };
        _db.Profissionais.AddRange(ana, bia);
        await _db.SaveChangesAsync();

        await _metas.DefinirAsync(2026, 8, IndicadorMeta.Sessoes, 40m, ana.Id);
        await _metas.DefinirAsync(2026, 8, IndicadorMeta.Sessoes, 60m, bia.Id);
        await _metas.DefinirAsync(2026, 8, IndicadorMeta.Sessoes, 100m);

        // "A clínica bateu" costuma esconder uma agenda lotada compensando outra vazia —
        // é essa diferença que a meta por profissional revela.
        (await _metas.DoAnoAsync(2026)).Should().HaveCount(3);
    }

    // ==================== Apuração ====================

    [Fact]
    public async Task Sem_meta_definida_a_apuracao_devolve_vazio()
    {
        await EntradaAsync(Hoje, 500m);

        // Vazio, e não "meta batida": ausência é "não decidimos", e inventar zero faria
        // todo mês não planejado aparecer como alvo alcançado.
        (await _metas.ApurarMesAsync(Hoje)).Should().BeEmpty();
    }

    [Fact]
    public async Task Producao_vem_do_atendimento_pela_tabela_e_nao_do_caixa()
    {
        // Direção, 18/12/2026: a meta "Faturamento" é a PRODUÇÃO — ATENDIMENTO realizado × preço da tabela.
        _db.PrecosConvenio.Add(new PrecoConvenio { ConvenioCodigo = Unimed, Tipo = TipoCodigo.Acupuntura, Valor = 145m });
        await _db.SaveChangesAsync();
        await _metas.DefinirAsync(2026, 8, IndicadorMeta.Faturamento, 30000m);
        await SessaoAsync(new DateOnly(2026, 8, 2), convenio: true);            // convênio: 145 pela tabela, sem pagamento
        await SessaoAsync(new DateOnly(2026, 8, 3), pagoNoBalcao: 200m);        // particular: o que entrou no balcão
        await SessaoAsync(new DateOnly(2026, 8, 4));                            // particular sem nada lançado: sem preço
        await SessaoAsync(new DateOnly(2026, 7, 30), pagoNoBalcao: 900m);       // mês anterior: fora
        await SessaoAsync(new DateOnly(2026, 8, 6), pagoNoBalcao: 50m, comHorario: false); // lançado sem horário na agenda: conta
        await SessaoAsync(new DateOnly(2026, 8, 7), pagoNoBalcao: 800m, realizado: false); // presença não confirmada: fora
        // Horário "Realizado" na agenda sem atendimento lançado não é produção: a base é o atendimento.
        var semAtendimento = new Paciente { Nome = "Só na agenda", Sexo = Sexo.Feminino };
        _db.Pacientes.Add(semAtendimento);
        await _db.SaveChangesAsync();
        _db.Agendamentos.Add(new Agendamento { PacienteId = semAtendimento.Id, Particular = true, Status = StatusAgendamento.Realizado,
            DataHora = new DateTime(2026, 8, 8, 9, 0, 0), ModalidadePrevista = ModalidadeAtendimento.AcupunturaSimples });
        await _db.SaveChangesAsync();
        // Dinheiro que entrou no caixa sem atendimento (pagamento de convênio, por exemplo) não é produção.
        await EntradaAsync(new DateOnly(2026, 8, 5), 9000m);

        var apurada = (await _metas.ApurarMesAsync(Hoje)).Single();

        apurada.Realizado.Should().Be(395m);
        apurada.SemPreco.Should().Be(1);
        MetasNaTela.NotaSemPreco(apurada).Should().Be("1 atendimento sem preço, fora da conta");
        apurada.Rotulo.Should().Be("Produção pela tabela");
    }

    [Fact]
    public async Task Convenio_sem_preco_na_tabela_nao_soma_e_fica_dito()
    {
        await _metas.DefinirAsync(2026, 8, IndicadorMeta.Faturamento, 1000m);
        await SessaoAsync(new DateOnly(2026, 8, 2), convenio: true);
        await SessaoAsync(new DateOnly(2026, 8, 3), convenio: true);

        var apurada = (await _metas.ApurarMesAsync(Hoje)).Single();

        apurada.Realizado.Should().Be(0m);
        apurada.SemPreco.Should().Be(2);
        MetasNaTela.NotaSemPreco(apurada).Should().Be("2 atendimentos sem preço, fora da conta");
    }

    [Fact]
    public async Task Convenio_da_meta_e_o_mesmo_numero_da_producao_pela_tabela()
    {
        // Metas, DRE e a aba Produção pela tabela leem o convênio pela MESMA regra: o número tem de ser igual.
        _db.PrecosConvenio.Add(new PrecoConvenio { ConvenioCodigo = Unimed, Tipo = TipoCodigo.Acupuntura, Valor = 145m });
        await _db.SaveChangesAsync();
        await _metas.DefinirAsync(2026, 8, IndicadorMeta.Faturamento, 1000m);
        await SessaoAsync(new DateOnly(2026, 8, 2), convenio: true);
        await SessaoAsync(new DateOnly(2026, 8, 3), convenio: true, comHorario: false);
        await SessaoAsync(new DateOnly(2026, 8, 4), convenio: true, realizado: false);

        var producao = await new ProducaoPorAtendimentoService(_repo, new PrecoConvenioService(_repo))
            .LerAsync(new DateOnly(2026, 8, 1), Hoje);
        var apurada = (await _metas.ApurarMesAsync(Hoje)).Single();

        producao.Sum(a => a.ValorTabela).Should().Be(290m);
        apurada.Realizado.Should().Be(290m);
        apurada.SemPreco.Should().Be(0);
    }

    [Fact]
    public async Task Meta_de_producao_de_um_profissional_soma_so_as_sessoes_dele()
    {
        var ana = new Profissional { Nome = "Ana", RegistroConselho = "CRM-SP 1" };
        var bia = new Profissional { Nome = "Bia", RegistroConselho = "CRM-SP 2" };
        _db.Profissionais.AddRange(ana, bia);
        await _db.SaveChangesAsync();
        await _metas.DefinirAsync(2026, 8, IndicadorMeta.Faturamento, 1000m, ana.Id);
        await SessaoAsync(new DateOnly(2026, 8, 2), pagoNoBalcao: 300m, profissionalId: ana.Id);
        await SessaoAsync(new DateOnly(2026, 8, 3), profissionalId: ana.Id);
        await SessaoAsync(new DateOnly(2026, 8, 3), pagoNoBalcao: 700m, profissionalId: bia.Id);

        var apurada = (await _metas.ApurarMesAsync(Hoje)).Single();

        apurada.Realizado.Should().Be(300m);
        apurada.SemPreco.Should().Be(1);
    }

    [Fact]
    public async Task Projecao_usa_o_ritmo_do_mes_e_acusa_o_risco()
    {
        await _metas.DefinirAsync(2026, 8, IndicadorMeta.Faturamento, 40000m);
        await SessaoAsync(new DateOnly(2026, 8, 5), pagoNoBalcao: 10000m);

        var apurada = (await _metas.ApurarMesAsync(Hoje))[0];

        // 10.000 em 10 dias → 31.000 em 31 dias. Abaixo dos 40.000 combinados.
        apurada.Projecao.Should().Be(31000m);
        apurada.EmRisco.Should().BeTrue();
        apurada.DesvioProjetado.Should().BeApproximately(-22.5, 0.1);
    }

    [Fact]
    public async Task Mes_com_poucos_dias_nao_e_projetado()
    {
        await _metas.DefinirAsync(2026, 8, IndicadorMeta.Faturamento, 40000m);
        await SessaoAsync(new DateOnly(2026, 8, 1), pagoNoBalcao: 3000m);

        // No dia 2, projetar seria multiplicar ruído por quinze — um único dia forte
        // diria que a clínica vai fechar o dobro.
        var apurada = (await _metas.ApurarMesAsync(new DateOnly(2026, 8, 2)))[0];

        apurada.Projecao.Should().BeNull();
        apurada.EmRisco.Should().BeFalse();
    }

    [Fact]
    public async Task Meta_batida_nao_entra_em_risco()
    {
        await _metas.DefinirAsync(2026, 8, IndicadorMeta.Faturamento, 5000m);
        await SessaoAsync(new DateOnly(2026, 8, 3), pagoNoBalcao: 8000m);

        var apurada = (await _metas.ApurarMesAsync(Hoje))[0];

        apurada.Atingida.Should().BeTrue();
        apurada.EmRisco.Should().BeFalse();
        apurada.PercentualAtingido.Should().Be(160.0);
    }

    [Fact]
    public async Task Ocupacao_sem_agenda_fica_nula_e_nao_vira_meta_perdida()
    {
        await _metas.DefinirAsync(2026, 8, IndicadorMeta.Ocupacao, 70m);

        var apurada = (await _metas.ApurarMesAsync(Hoje))[0];

        // 0% de ocupação e "não medido" são coisas diferentes; a segunda não pode virar
        // meta perdida, senão a clínica que ainda não usa a agenda começa no vermelho.
        apurada.Realizado.Should().BeNull();
        apurada.EmRisco.Should().BeFalse();
        apurada.PercentualAtingido.Should().BeNull();
    }

    [Fact]
    public async Task Excluir_meta_apaga_o_alvo_e_deixa_rastro()
    {
        var meta = await _metas.DefinirAsync(2026, 8, IndicadorMeta.Sessoes, 120m);

        await _metas.ExcluirAsync(meta.Id, "direcao");

        (await _metas.DoAnoAsync(2026)).Should().BeEmpty();
        (await _repo.EventosAuditoriaAsync())
            .Should().Contain(e => e.Acao == "MetaExcluida" && e.Operador == "direcao");
    }

    public void Dispose()
    {
        _db.Dispose();
        _conn.Dispose();
        GC.SuppressFinalize(this);
    }
}

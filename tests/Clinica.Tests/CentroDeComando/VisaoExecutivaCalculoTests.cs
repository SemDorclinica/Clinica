using Clinica.Application.CentroDeComando;
using Clinica.Domain;
using Clinica.Domain.Entities;
using Clinica.Domain.Regras;
using FluentAssertions;
using Xunit;

namespace Clinica.Tests.CentroDeComando;

/// <summary>
/// A visão executiva do centro de comando (dez/2026) contra os casos fictícios de aceitação de
/// gerente-1312/previsao-agenda.md §5. Puro: preços falsos, nenhum banco. Os nomes e valores são
/// inventados — nenhum dado de paciente real.
/// </summary>
public class VisaoExecutivaCalculoTests
{
    private static readonly DateOnly Dez = new(2026, 12, 1);
    private static readonly DateOnly Jan = new(2027, 1, 1);
    private static readonly DateOnly Hoje = new(2026, 12, 13);

    private sealed class PrecosFalsos : IPrecosDoCentro
    {
        public decimal? Particular { get; set; } = 180m;
        public Dictionary<TipoCodigo, decimal> Convenio { get; } = new();
        public int Consultas { get; private set; }

        public Task<decimal?> ParticularAsync(string? m, ModalidadeAtendimento f, string? e, DateOnly d, int? p, CancellationToken ct = default)
        {
            Consultas++;
            return Task.FromResult(Particular);
        }

        public Task<decimal?> ConvenioAsync(string? c, TipoCodigo tipo, DateOnly d, Especialidade? e, CancellationToken ct = default)
        {
            Consultas++;
            return Task.FromResult(Convenio.TryGetValue(tipo, out var v) ? v : (decimal?)null);
        }
    }

    private static Paciente Particular(int id) => new()
    {
        Id = id, Nome = $"Paciente fictício {id}", Convenio = Convenio.Personalizado,
        ConvenioCodigo = ConvenioCadastro.CodigoParticular,
    };

    private static Paciente Unimed(int id) => new() { Id = id, Nome = $"Paciente fictício {id}", Convenio = Convenio.UnimedPadrao };

    private static Agendamento Horario(int id, int paciente, DateTime quando, StatusAgendamento status = StatusAgendamento.Agendado,
        int? sessao = null) => new()
    {
        Id = id, PacienteId = paciente, DataHora = quando, Status = status, AtendimentoId = sessao,
        ModalidadePrevista = ModalidadeAtendimento.AcupunturaSimples,
    };

    private static Atendimento Sessao(int id, int paciente, DateOnly dia, bool realizada = true) => new()
    {
        Id = id, PacienteId = paciente, Data = dia, Modalidade = ModalidadeAtendimento.AcupunturaSimples,
        RealizadoEm = realizada ? dia.ToDateTime(new TimeOnly(10, 0)) : null,
    };

    private static FotoDoMes Foto(IEnumerable<Agendamento>? ags = null, IEnumerable<Atendimento>? ats = null,
        IEnumerable<Paciente>? pacs = null, IEnumerable<LancamentoFinanceiro>? ligadas = null,
        IEnumerable<LancamentoFinanceiro>? recebidos = null, IEnumerable<ConsumoPacote>? consumos = null,
        IEnumerable<RepasseFechamento>? repasses = null, DateOnly? inicio = null)
    {
        var de = inicio ?? Dez;
        return new FotoDoMes(de, de.AddMonths(1), (ags ?? []).ToList(), (ats ?? []).ToList(),
            (pacs ?? []).ToDictionary(p => p.Id), (ligadas ?? []).ToList(), (recebidos ?? []).ToList(),
            (consumos ?? []).ToList(), (repasses ?? []).ToList());
    }

    private static Task<VisaoExecutiva> Calcular(FotoDoMes foto, PrecosFalsos? precos = null, bool guias = true)
        => VisaoExecutivaCalculo.CalcularAsync(foto, Hoje, precos ?? new PrecosFalsos(), new RegistroRegras(), default, guias);

    [Fact]
    public async Task Horario_futuro_com_sessao_antecipada_sem_presenca_projeta_e_nao_produz()
    {
        var foto = Foto(
            ags: [Horario(1, 10, new DateTime(2026, 12, 20, 9, 0, 0), sessao: 100)],
            ats: [Sessao(100, 10, new DateOnly(2026, 12, 20), realizada: false)],
            pacs: [Particular(10)]);

        var v = await Calcular(foto);

        v[IndicadorExecutivo.Projetado].Conhecido.Should().Be(180m);
        v[IndicadorExecutivo.Produzido].Conhecido.Should().Be(0m);
        v[IndicadorExecutivo.Produzido].Quantidade.Should().Be(0);
        v.Agenda.Futuras.Should().Be(1);
    }

    [Fact]
    public async Task Horario_remarcado_para_janeiro_sai_de_dezembro_e_entra_uma_vez_em_janeiro()
    {
        var precos = new PrecosFalsos { Particular = 210m };
        var movido = Horario(1, 10, new DateTime(2027, 1, 8, 9, 0, 0));
        var dezembro = await Calcular(Foto(ags: [movido], pacs: [Particular(10)]), precos);
        var janeiro = await VisaoExecutivaCalculo.CalcularAsync(
            Foto(ags: [movido], pacs: [Particular(10)], inicio: Jan), Hoje, precos, new RegistroRegras());

        dezembro[IndicadorExecutivo.Projetado].Conhecido.Should().Be(0m);
        janeiro[IndicadorExecutivo.Projetado].Conhecido.Should().Be(210m);
        janeiro.Agenda.Futuras.Should().Be(1);
    }

    [Fact]
    public async Task Presenca_troca_a_projecao_pela_producao_e_o_saldo_nao_soma_de_novo()
    {
        var precos = new PrecosFalsos { Particular = 230m };
        var foto = Foto(
            ags: [Horario(1, 10, new DateTime(2026, 12, 10, 9, 0, 0), StatusAgendamento.Realizado, sessao: 100)],
            ats: [Sessao(100, 10, new DateOnly(2026, 12, 10))],
            pacs: [Particular(10)]);

        var v = await Calcular(foto, precos);

        v[IndicadorExecutivo.Produzido].Conhecido.Should().Be(230m);
        v[IndicadorExecutivo.Projetado].Conhecido.Should().Be(230m, "o projetado é produzido + agenda ativa, nunca os dois");
        v[IndicadorExecutivo.AReceber].Conhecido.Should().Be(230m);
        v[IndicadorExecutivo.Produzido].Linhas.Should().ContainSingle().Which.Destino.Should().Be(VisaoExecutivaCalculo.DestinoProducao);
    }

    [Fact]
    public async Task Falta_cancelamento_e_substituicao_saem_e_o_reaberto_volta()
    {
        var foto = Foto(
            ags:
            [
                Horario(1, 10, new DateTime(2026, 12, 15, 9, 0, 0), StatusAgendamento.Faltou),
                Horario(2, 10, new DateTime(2026, 12, 16, 9, 0, 0), StatusAgendamento.Cancelado),
                Horario(3, 10, new DateTime(2026, 12, 17, 9, 0, 0), StatusAgendamento.Substituido),
                Horario(4, 10, new DateTime(2026, 12, 18, 9, 0, 0)), // o reaberto: voltou a Agendado
            ],
            pacs: [Particular(10)]);

        var v = await Calcular(foto);

        v[IndicadorExecutivo.Projetado].Conhecido.Should().Be(180m);
        v.Agenda.Should().Be(new ContagemDaAgenda(0, 1, 0, 1, 1, 1));
    }

    [Fact]
    public async Task Dois_horarios_da_mesma_sessao_produzem_uma_vez_e_outra_sessao_no_dia_conta_a_parte()
    {
        var dia = new DateOnly(2026, 12, 9);
        var direto = Horario(1, 10, new DateTime(2026, 12, 9, 9, 0, 0), StatusAgendamento.Realizado, sessao: 100);
        var substituido = Horario(2, 10, new DateTime(2026, 12, 9, 8, 0, 0), StatusAgendamento.Substituido);
        substituido.AtendimentoSubstitutoId = 100;
        var foto = Foto(ags: [direto, substituido], ats: [Sessao(100, 10, dia), Sessao(101, 10, dia)], pacs: [Particular(10)]);

        var v = await Calcular(foto);

        v[IndicadorExecutivo.Produzido].Quantidade.Should().Be(2);
        v[IndicadorExecutivo.Produzido].Conhecido.Should().Be(360m);
    }

    [Fact]
    public async Task Componente_sem_tarifa_fica_pendente_sem_total_completo()
    {
        var precos = new PrecosFalsos();
        precos.Convenio[TipoCodigo.Consulta] = 140m;
        var sessao = Sessao(100, 20, new DateOnly(2026, 12, 9));
        sessao.Codigos =
        [
            new CodigoFaturamento { Id = 1, Tipo = TipoCodigo.Consulta, Status = StatusCodigo.Baixado, DataPrevistaFaturamento = new(2026, 12, 9) },
            new CodigoFaturamento { Id = 2, Tipo = TipoCodigo.Preventivo, Status = StatusCodigo.Baixado, DataPrevistaFaturamento = new(2026, 12, 9) },
        ];
        var v = await Calcular(Foto(ats: [sessao], pacs: [Unimed(20)]), precos);

        var prod = v[IndicadorExecutivo.Produzido];
        prod.Conhecido.Should().Be(140m);
        prod.NaoApurados.Should().Be(1);
        prod.Completo.Should().BeFalse();
        prod.Linhas.Single().Valor.Should().BeNull("o total não é completo; a linha diz o subtotal na nota");
        prod.Linhas.Single().Nota.Should().Contain("140,00").And.Contain("1 parte(s) sem preço");
    }

    [Fact]
    public async Task Casal_particular_divide_com_o_centavo_impar_na_titular()
    {
        var precos = new PrecosFalsos { Particular = 301.01m };
        var titular = Horario(1, 10, new DateTime(2026, 12, 20, 9, 0, 0));
        titular.CasalId = "casal-ficticio-7"; titular.CasalTitular = true;
        var parceiro = Horario(2, 11, new DateTime(2026, 12, 20, 9, 0, 0));
        parceiro.CasalId = "casal-ficticio-7"; parceiro.CasalTitular = false;

        var v = await Calcular(Foto(ags: [titular, parceiro], pacs: [Particular(10), Particular(11)]), precos);

        v[IndicadorExecutivo.Projetado].Linhas.Select(l => l.Valor).Should().Equal(150.51m, 150.50m);
        v[IndicadorExecutivo.Projetado].Conhecido.Should().Be(301.01m);
    }

    [Fact]
    public async Task Consumo_de_pacote_confirmado_nao_cria_saldo_a_receber()
    {
        var foto = Foto(
            ags: [Horario(1, 10, new DateTime(2026, 12, 9, 9, 0, 0), StatusAgendamento.Realizado, sessao: 100)],
            ats: [Sessao(100, 10, new DateOnly(2026, 12, 9))],
            pacs: [Particular(10)],
            consumos: [new ConsumoPacote { Id = 1, AtendimentoId = 100 }]);

        var v = await Calcular(foto);

        v[IndicadorExecutivo.Produzido].Conhecido.Should().Be(180m);
        v[IndicadorExecutivo.AReceber].Conhecido.Should().Be(0m);
        v[IndicadorExecutivo.AReceber].Linhas.Should().BeEmpty();
    }

    [Fact]
    public async Task Adiantamento_com_dois_vinculos_deduz_uma_vez()
    {
        var precos = new PrecosFalsos { Particular = 200m };
        var adiantamento = new LancamentoFinanceiro
        {
            Id = 50, Tipo = TipoLancamento.Entrada, Status = StatusLancamento.Realizado, Valor = 60m,
            Data = new(2026, 12, 1), AtendimentoId = 100, AgendamentoId = 1, FormaPagamento = FormaPagamento.Pix,
        };
        var foto = Foto(
            ags: [Horario(1, 10, new DateTime(2026, 12, 9, 9, 0, 0), StatusAgendamento.Realizado, sessao: 100)],
            ats: [Sessao(100, 10, new DateOnly(2026, 12, 9))],
            pacs: [Particular(10)],
            ligadas: [adiantamento, adiantamento]);

        var v = await Calcular(foto, precos);

        v[IndicadorExecutivo.Produzido].Conhecido.Should().Be(200m, "o bruto é preservado");
        v[IndicadorExecutivo.AReceber].Conhecido.Should().Be(140m);
    }

    [Fact]
    public async Task Entrada_automatica_diferente_da_tabela_e_revisao_nunca_nova_cobranca()
    {
        var precos = new PrecosFalsos { Particular = 200m };
        var automatica = new LancamentoFinanceiro
        {
            Id = 51, Tipo = TipoLancamento.Entrada, Status = StatusLancamento.Realizado, Valor = 180m,
            Data = new(2026, 12, 9), AtendimentoId = 100, FormaPagamento = null,
        };
        var foto = Foto(ats: [Sessao(100, 10, new DateOnly(2026, 12, 9))], pacs: [Particular(10)], ligadas: [automatica]);

        var v = await Calcular(foto, precos);

        var receber = v[IndicadorExecutivo.AReceber];
        receber.Conhecido.Should().Be(0m);
        receber.Linhas.Should().ContainSingle().Which.Nota.Should().Contain("20,00").And.Contain("sem nova cobrança");
    }

    [Fact]
    public async Task Excesso_de_entrada_nao_deixa_saldo_negativo_e_e_contado_a_parte()
    {
        var entrada = new LancamentoFinanceiro
        {
            Id = 52, Tipo = TipoLancamento.Entrada, Status = StatusLancamento.Realizado, Valor = 250m,
            Data = new(2026, 12, 9), AtendimentoId = 100, FormaPagamento = FormaPagamento.Pix,
        };
        var v = await Calcular(Foto(ats: [Sessao(100, 10, new DateOnly(2026, 12, 9))], pacs: [Particular(10)], ligadas: [entrada]));

        v[IndicadorExecutivo.AReceber].Conhecido.Should().Be(0m);
        v.RecebidoAMais.Should().Be(1);
    }

    [Fact]
    public async Task Sessao_estornada_sai_da_producao_e_do_saldo()
    {
        var estornada = Sessao(100, 10, new DateOnly(2026, 12, 9));
        estornada.EstornadoEm = new DateTime(2026, 12, 10, 8, 0, 0);
        var v = await Calcular(Foto(ats: [estornada], pacs: [Particular(10)]));

        v[IndicadorExecutivo.Produzido].Conhecido.Should().Be(0m);
        v[IndicadorExecutivo.AReceber].Linhas.Should().BeEmpty();
    }

    [Fact]
    public async Task Horario_de_dia_passado_ainda_agendado_vai_para_parado_e_nao_para_o_projetado()
    {
        var v = await Calcular(Foto(ags: [Horario(1, 10, new DateTime(2026, 12, 5, 9, 0, 0))], pacs: [Particular(10)]));

        v[IndicadorExecutivo.Projetado].Conhecido.Should().Be(0m);
        v[IndicadorExecutivo.Parado].Conhecido.Should().Be(180m);
        v[IndicadorExecutivo.Parado].Linhas.Single().Destino.Should().Be(VisaoExecutivaCalculo.DestinoAgenda);
        v.Agenda.SemDesfecho.Should().Be(1);
    }

    [Fact]
    public async Task Realizado_sem_sessao_vai_para_conferencia_fora_dos_totais_firmes()
    {
        var v = await Calcular(Foto(ags: [Horario(1, 10, new DateTime(2026, 12, 9, 9, 0, 0), StatusAgendamento.Realizado)],
            pacs: [Particular(10)]));

        var parado = v[IndicadorExecutivo.Parado];
        parado.Conhecido.Should().Be(0m);
        parado.NaoApurados.Should().Be(1);
        parado.Linhas.Single().Origem.Should().Be("Realizado sem sessão");
    }

    [Fact]
    public async Task Guias_paradas_so_aparecem_com_ver_faturamento()
    {
        var precos = new PrecosFalsos();
        precos.Convenio[TipoCodigo.Acupuntura] = 80m;
        var sessao = Sessao(100, 20, new DateOnly(2026, 12, 2));
        sessao.Codigos =
        [
            new CodigoFaturamento { Id = 1, Tipo = TipoCodigo.Acupuntura, Status = StatusCodigo.Aberto, DataPrevistaFaturamento = new(2026, 12, 3) },
        ];
        var foto = Foto(ats: [sessao], pacs: [Unimed(20)]);

        var com = await Calcular(foto, precos, guias: true);
        var sem = await Calcular(foto, precos, guias: false);

        com[IndicadorExecutivo.Parado].Linhas.Should().ContainSingle()
            .Which.Destino.Should().Be(VisaoExecutivaCalculo.DestinoPendencias);
        com[IndicadorExecutivo.Parado].Conhecido.Should().Be(80m);
        sem[IndicadorExecutivo.Parado].Linhas.Should().BeEmpty();
        com[IndicadorExecutivo.AReceber].Linhas.Single().Nota.Should().Be("recebimento não verificado");
    }

    [Fact]
    public async Task Recebido_e_repasse_devido_vem_das_entradas_e_dos_fechamentos_em_aberto()
    {
        var recebidos = new[]
        {
            new LancamentoFinanceiro { Id = 1, Tipo = TipoLancamento.Entrada, Status = StatusLancamento.Realizado, Valor = 100m, Data = new(2026, 11, 30), DataPagamento = new(2026, 12, 2) },
            new LancamentoFinanceiro { Id = 2, Tipo = TipoLancamento.Entrada, Status = StatusLancamento.Previsto, Valor = 999m, Data = new(2026, 12, 2) },
            new LancamentoFinanceiro { Id = 3, Tipo = TipoLancamento.Entrada, Status = StatusLancamento.Realizado, Valor = 50m, Data = new(2026, 12, 4) },
        };
        var repasses = new[]
        {
            new RepasseFechamento { Id = 1, Competencia = new(2026, 11, 1), Quantidade = 3, Valor = 300m },
            new RepasseFechamento { Id = 2, Competencia = new(2026, 11, 1), Quantidade = 1, Valor = 90m, CanceladoEm = new DateTime(2026, 12, 1) },
        };

        var v = await Calcular(Foto(recebidos: recebidos, repasses: repasses));

        v[IndicadorExecutivo.Recebido].Conhecido.Should().Be(150m);
        v[IndicadorExecutivo.Recebido].Linhas.Should().OnlyContain(l => l.Destino == VisaoExecutivaCalculo.DestinoContas);
        v[IndicadorExecutivo.RepasseDevido].Conhecido.Should().Be(300m);
        v[IndicadorExecutivo.RepasseDevido].Linhas.Single().Destino.Should().Be(VisaoExecutivaCalculo.DestinoRepasses);
    }

    [Fact]
    public async Task Sem_preco_particular_e_nao_apurado_nunca_zero()
    {
        var precos = new PrecosFalsos { Particular = null };
        var v = await Calcular(Foto(ags: [Horario(1, 10, new DateTime(2026, 12, 20, 9, 0, 0))], pacs: [Particular(10)]), precos);

        var proj = v[IndicadorExecutivo.Projetado];
        proj.NaoApurados.Should().Be(1);
        proj.Linhas.Single().Valor.Should().BeNull();
        proj.Linhas.Single().Nota.Should().Be("sem preço na tabela do particular");
    }

    [Fact]
    public async Task Nenhuma_linha_de_origem_carrega_nome_de_paciente()
    {
        var foto = Foto(
            ags: [Horario(1, 10, new DateTime(2026, 12, 20, 9, 0, 0)), Horario(2, 10, new DateTime(2026, 12, 5, 9, 0, 0))],
            ats: [Sessao(100, 10, new DateOnly(2026, 12, 9))],
            pacs: [Particular(10)]);

        var v = await Calcular(foto);

        v.Indicadores.Values.SelectMany(i => i.Linhas)
            .Should().NotBeEmpty()
            .And.OnlyContain(l => !l.Detalhe.Contains("fictício") && !l.Pagador.Contains("fictício") && !(l.Nota ?? "").Contains("fictício"));
    }
}

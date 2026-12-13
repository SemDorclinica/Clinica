using Clinica.Application.CentroDeComando;
using Clinica.Domain;
using Clinica.Domain.Entities;
using Clinica.Domain.Regras;
using FluentAssertions;
using Xunit;

namespace Clinica.Tests.CentroDeComando;

/// <summary>
/// O motor ligado à tela: a foto do mês (a mesma dos seis números) + as tabelas viram a leitura da
/// agenda, o motor calcula e a tela recebe os recortes (convênio, profissional, procedimento) e as
/// perdas com as linhas de origem. Dados fictícios.
/// </summary>
public sealed class AgendaDoCentroTests
{
    private static readonly DateOnly Hoje = new(2026, 12, 13);
    private const int Prof = 7;

    private static Paciente Particular(int id) => new()
    {
        Id = id, Nome = $"Paciente fictício {id}", Convenio = Convenio.Personalizado,
        ConvenioCodigo = ConvenioCadastro.CodigoParticular,
    };

    private static Agendamento Horario(int id, int paciente, DateTime quando, StatusAgendamento status,
        int? sessao = null, bool encaixe = false, int? prof = Prof) => new()
    {
        Id = id, PacienteId = paciente, DataHora = quando, Status = status, AtendimentoId = sessao,
        ModalidadePrevista = ModalidadeAtendimento.AcupunturaSimples, ProfissionalId = prof, Encaixe = encaixe,
    };

    private static Atendimento Sessao(int id, int paciente, DateOnly dia) => new()
    {
        Id = id, PacienteId = paciente, Data = dia, Modalidade = ModalidadeAtendimento.AcupunturaSimples,
        RealizadoEm = dia.ToDateTime(new TimeOnly(10, 0)),
    };

    private static PrecoParticular Preco(int id, string modalidade, decimal valor, string? especialidade = null) => new()
    {
        Id = id, ModalidadeCodigo = modalidade, EspecialidadeCodigo = especialidade, Valor = valor, Ativo = true,
    };

    private static FotoDoMes Foto(IEnumerable<Agendamento> ags, IEnumerable<Atendimento> ats, IEnumerable<Paciente> pacs)
        => new(new DateOnly(2026, 12, 1), new DateOnly(2027, 1, 1), ags.ToList(), ats.ToList(),
            pacs.ToDictionary(p => p.Id), [], [], [], []);

    private static TabelasDoCentro Tabelas(params PrecoParticular[] precos)
        => new(precos, [], [], new Dictionary<int, string> { [Prof] = "Dra. Exemplo" });

    private static AgendaDoCentro Montar(FotoDoMes foto, TabelasDoCentro tabelas, decimal produzidoDoCartao = 0m)
    {
        var leitura = MontagemDaLeituraDaAgenda.Montar(foto, tabelas);
        var prev = new PrevisaoPelaAgendaService().Calcular(leitura, 2026, 12, Hoje);
        var perdas = new IndicadorDePerdasService().Calcular(leitura, 2026, 12);
        return AgendaDoCentroCalculo.Montar(prev, perdas, tabelas.Profissionais, produzidoDoCartao);
    }

    /// <summary>Um mês fictício: uma sessão realizada, um horário futuro, uma falta, um cancelamento e um encaixe no dia da falta.</summary>
    private static FotoDoMes MesFicticio() => Foto(
        [
            Horario(1, 10, new DateTime(2026, 12, 2, 9, 0, 0), StatusAgendamento.Realizado, sessao: 100),
            Horario(2, 11, new DateTime(2026, 12, 3, 9, 0, 0), StatusAgendamento.Faltou),
            Horario(3, 12, new DateTime(2026, 12, 3, 11, 0, 0), StatusAgendamento.Realizado, sessao: 101, encaixe: true),
            Horario(4, 13, new DateTime(2026, 12, 4, 9, 0, 0), StatusAgendamento.Cancelado),
            Horario(5, 10, new DateTime(2026, 12, 20, 9, 0, 0), StatusAgendamento.Agendado),
        ],
        [Sessao(100, 10, new DateOnly(2026, 12, 2)), Sessao(101, 12, new DateOnly(2026, 12, 3))],
        [Particular(10), Particular(11), Particular(12), Particular(13)]);

    [Fact]
    public void Producao_por_convenio_profissional_e_procedimento_vem_da_agenda()
    {
        var a = Montar(MesFicticio(), Tabelas(Preco(1, "AcupunturaSimples", 180m)));

        var particular = a[RecorteDaProducao.Convenio].Should().ContainSingle().Subject;
        particular.Rotulo.Should().Be("Particular");
        particular.Produzidas.Should().Be(2);
        particular.ProduzidoFirme.Should().Be(360m);
        particular.Agendadas.Should().Be(1);
        particular.AgendadoFirme.Should().Be(180m);
        particular.ProjetadoFirme.Should().Be(540m);

        a[RecorteDaProducao.Profissional].Should().ContainSingle()
            .Which.Rotulo.Should().Be("Dra. Exemplo", "o profissional da sessão vem do horário ligado a ela");
        a[RecorteDaProducao.Procedimento].Should().ContainSingle().Which.ProjetadoFirme.Should().Be(540m);
        a.Total.ProjetadoFirme.Should().Be(540m);
    }

    [Fact]
    public void Perdas_tem_valor_e_as_linhas_de_origem_sem_nome_de_paciente()
    {
        var a = Montar(MesFicticio(), Tabelas(Preco(1, "AcupunturaSimples", 180m)));

        a[PerdaDoMes.Faltas].Quantidade.Should().Be(1);
        a[PerdaDoMes.Faltas].ValorFirme.Should().Be(180m);
        a[PerdaDoMes.Cancelados].Quantidade.Should().Be(1);
        a[PerdaDoMes.RecuperadasComEncaixe].Quantidade.Should().Be(1, "o encaixe do mesmo profissional no mesmo dia ocupa a vaga da falta");
        a[PerdaDoMes.OportunidadeNaoRecuperada].Quantidade.Should().Be(1);
        a[PerdaDoMes.OportunidadeNaoRecuperada].ValorFirme.Should().Be(180m);

        var falta = a[PerdaDoMes.Faltas].Linhas.Should().ContainSingle().Subject;
        falta.Origem.Should().Be("Falta");
        falta.Detalhe.Should().Be("Horário nº 2 · ocupado pelo encaixe nº 3");
        falta.Destino.Should().Be(VisaoExecutivaCalculo.DestinoAgenda, "a linha abre a agenda, como as dos seis números");
        a.Perdas.Values.SelectMany(p => p.Linhas)
            .Should().NotContain(l => (l.Detalhe + l.Pagador + l.Nota).Contains("fictíci"));
    }

    [Fact]
    public void Sem_preco_a_perda_conta_mas_o_valor_fica_nao_apurado_nunca_zero_inventado()
    {
        var a = Montar(MesFicticio(), Tabelas());

        a[PerdaDoMes.Faltas].Quantidade.Should().Be(1);
        a[PerdaDoMes.Faltas].ValorFirme.Should().Be(0m);
        a[PerdaDoMes.Faltas].SemValorCompleto.Should().Be(1);
        a[PerdaDoMes.Faltas].Linhas.Single().Valor.Should().BeNull();
        a[RecorteDaProducao.Convenio].Single().SemValorCompleto.Should().BeGreaterThan(0);
    }

    [Fact]
    public void Codigo_exato_da_variante_vence_a_familia_e_outra_variante_nao_serve()
    {
        var foto = Foto(
            [Horario(1, 10, new DateTime(2026, 12, 2, 9, 0, 0), StatusAgendamento.Realizado, sessao: 100)],
            [new Atendimento
            {
                Id = 100, PacienteId = 10, Data = new DateOnly(2026, 12, 2), Modalidade = ModalidadeAtendimento.AcupunturaSimples,
                ModalidadeCodigo = "AcupunturaAuricular", RealizadoEm = new DateTime(2026, 12, 2, 10, 0, 0),
            }],
            [Particular(10)]);

        Montar(foto, Tabelas(Preco(1, "AcupunturaSimples", 180m), Preco(2, "AcupunturaAuricular", 120m), Preco(3, "OutraVariante", 999m)))
            .Total.ProduzidoFirme.Should().Be(120m, "o código exato da sessão vence o preço da família");

        Montar(foto, Tabelas(Preco(1, "AcupunturaSimples", 180m), Preco(3, "OutraVariante", 999m)))
            .Total.ProduzidoFirme.Should().Be(180m, "variante sem preço próprio cai no da família, nunca no de outra variante");
    }

    [Fact]
    public void Linha_de_preco_sem_codigo_de_modalidade_fica_de_fora()
    {
        var leitura = MontagemDaLeituraDaAgenda.Montar(MesFicticio(), Tabelas(Preco(1, "  ", 50m), Preco(2, "AcupunturaSimples", 180m)));
        leitura.PrecosParticular.Should().ContainSingle().Which.ModalidadeCodigo.Should().Be("AcupunturaSimples");
    }

    [Fact]
    public void Pagador_segue_a_ficha_como_a_visao_executiva()
    {
        MontagemDaLeituraDaAgenda.Pagador(null, false).Should().Be(PagadorInformado.ADefinir);
        MontagemDaLeituraDaAgenda.Pagador(Particular(1), false).Should().Be(PagadorInformado.Particular);
        var unimed = new Paciente { Id = 2, Nome = "Paciente fictício 2", Convenio = Convenio.UnimedPadrao };
        MontagemDaLeituraDaAgenda.Pagador(unimed, true).Should().Be(PagadorInformado.Particular, "a sessão marcada como particular é particular");
        MontagemDaLeituraDaAgenda.Pagador(unimed, false).Should().NotBe(PagadorInformado.Particular);
    }

    [Theory]
    [InlineData("Unimed", "Unimed Costa do Sol")]
    [InlineData("Petrobras", "Saúde Petrobras")]
    [InlineData("SulAmérica", "SulAmérica")]
    [InlineData("Amil", "Amil")]
    [InlineData("Particular", "Particular")]
    public void Rotulo_do_pagador_e_o_nome_que_o_dono_usa(string grupo, string esperado)
        => AgendaDoCentroCalculo.RotuloDoPagador(grupo).Should().Be(esperado);

    [Fact]
    public void Detalhamento_que_nao_bate_com_o_cartao_mostra_a_diferenca()
    {
        var a = Montar(MesFicticio(), Tabelas(Preco(1, "AcupunturaSimples", 180m)), produzidoDoCartao: 400m);
        a.DiferencaDoCartaoProduzido.Should().Be(-40m);
        Montar(MesFicticio(), Tabelas(Preco(1, "AcupunturaSimples", 180m)), produzidoDoCartao: 360m)
            .DiferencaDoCartaoProduzido.Should().Be(0m);
    }
}

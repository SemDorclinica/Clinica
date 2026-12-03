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

/// <summary>
/// O DEMONSTRATIVO DO MÊS (dez/2026). O que estes testes prendem são as quatro honestidades
/// da conta: produção é das SESSÕES e perda é da AGENDA; guia sem preço fica fora e é contada;
/// o valor da agenda perdida é a média do que as sessões iguais valeram (e sem sessão igual
/// não há valor); e o particular não ganha valor de tabela.
/// </summary>
public class DemonstrativoDoMesTests
{
    private static readonly DateOnly Mes = new(2026, 11, 1);
    private static readonly DateTime Agora = new(2026, 11, 20, 12, 0, 0);
    private const string Petro = nameof(Convenio.Petrobras);
    private const string Amil = nameof(Convenio.Amil);

    private static readonly IReadOnlyList<PrecoConvenio> Tabela =
    [
        new() { ConvenioCodigo = Petro, Tipo = TipoCodigo.Acupuntura, Valor = 100m },
        new() { ConvenioCodigo = Petro, Tipo = TipoCodigo.Consulta, Valor = 60m },
        new() { ConvenioCodigo = Amil, Tipo = TipoCodigo.Acupuntura, Valor = 80m },
    ];

    private static int _id;

    private static SessaoDoDemonstrativo Sessao(string convenio, ModalidadeAtendimento modalidade, bool particular,
        params (TipoCodigo Tipo, StatusCodigo Status)[] guias)
        => new(++_id, new DateOnly(2026, 11, 10), modalidade, null, particular, null,
            Enum.Parse<Convenio>(convenio), convenio,
            guias.Select(g => new GuiaDoDemonstrativo(g.Tipo, null, g.Status)).ToList());

    private static HorarioDoDemonstrativo Horario(string convenio, StatusAgendamento status, int dia = 10,
        ModalidadeAtendimento modalidade = ModalidadeAtendimento.AcupunturaSimples, bool particular = false)
        => new(new DateTime(2026, 11, dia, 9, 0, 0), status, modalidade, null, particular,
            Enum.Parse<Convenio>(convenio), convenio);

    private static DemonstrativoDoMes Montar(IReadOnlyList<HorarioDoDemonstrativo> horarios,
        IReadOnlyList<SessaoDoDemonstrativo> sessoes, IReadOnlyDictionary<int, decimal>? recebidos = null)
        => DemonstrativoDoMesService.Montar(Mes, Agora, horarios, sessoes, Tabela, recebidos ?? new Dictionary<int, decimal>());

    [Fact]
    public void Produzido_soma_a_tabela_e_separa_com_guia_de_sem_guia()
    {
        var d = Montar([],
        [
            Sessao(Petro, ModalidadeAtendimento.AcupunturaSimples, false,
                (TipoCodigo.Consulta, StatusCodigo.Baixado), (TipoCodigo.Acupuntura, StatusCodigo.Aberto)),
            Sessao(Petro, ModalidadeAtendimento.AcupunturaSimples, false, (TipoCodigo.Acupuntura, StatusCodigo.Baixado)),
        ]);

        var petro = d.Linhas.Single();
        petro.Grupo.Should().Be(CatalogoConvenios.Nome(Petro, Convenio.Petrobras));
        petro.Sessoes.Should().Be(2);
        petro.Produzido.Should().Be(260m);
        petro.ComGuia.Should().Be(160m);
        petro.SemGuia.Should().Be(100m);
        (petro.ComGuia + petro.SemGuia).Should().Be(petro.Produzido);
    }

    [Fact]
    public void Guia_dispensada_ou_nao_conforme_nao_vale_nada()
    {
        var d = Montar([],
        [
            Sessao(Petro, ModalidadeAtendimento.AcupunturaSimples, false,
                (TipoCodigo.Acupuntura, StatusCodigo.NaoAplicavel), (TipoCodigo.Consulta, StatusCodigo.NaoConformidade)),
        ]);

        d.Total.Sessoes.Should().Be(1);
        d.Total.Produzido.Should().Be(0m);
        d.Total.GuiasSemPreco.Should().Be(0);
    }

    [Fact]
    public void Guia_sem_preco_fica_fora_do_produzido_e_e_contada()
    {
        var d = Montar([],
        [
            // A Amil não tem preço de consulta na tabela.
            Sessao(Amil, ModalidadeAtendimento.AcupunturaSimples, false,
                (TipoCodigo.Acupuntura, StatusCodigo.Aberto), (TipoCodigo.Consulta, StatusCodigo.Aberto)),
        ]);

        d.Total.Produzido.Should().Be(80m);
        d.Total.GuiasSemPreco.Should().Be(1);
    }

    [Fact]
    public void Sessao_particular_nao_ganha_valor_de_tabela_e_mostra_o_que_entrou()
    {
        var particular = Sessao(Petro, ModalidadeAtendimento.AcupunturaSimples, true, (TipoCodigo.Acupuntura, StatusCodigo.Aberto));
        var d = Montar([], [particular], new Dictionary<int, decimal> { [particular.AtendimentoId] = 250m });

        var linha = d.Linhas.Single();
        linha.Grupo.Should().Be(DemonstrativoDoMesService.GrupoParticular);
        linha.Particular.Should().BeTrue();
        linha.Produzido.Should().Be(0m);
        linha.Recebido.Should().Be(250m);
    }

    [Fact]
    public void A_agenda_separa_perdidos_sem_desfecho_e_por_acontecer_pelo_relogio()
    {
        var d = Montar(
        [
            Horario(Petro, StatusAgendamento.Realizado),
            Horario(Petro, StatusAgendamento.Substituido),
            Horario(Petro, StatusAgendamento.Cancelado),
            Horario(Petro, StatusAgendamento.Faltou),
            Horario(Petro, StatusAgendamento.Agendado, dia: 19), // já passou: sem desfecho
            Horario(Petro, StatusAgendamento.Agendado, dia: 25), // ainda vem
        ], []);

        var t = d.Total;
        t.Marcados.Should().Be(6);
        t.Aconteceram.Should().Be(2);
        t.Cancelados.Should().Be(1);
        t.Faltas.Should().Be(1);
        t.Perdidos.Should().Be(2);
        t.SemDesfecho.Should().Be(1);
        t.PorAcontecer.Should().Be(1);
        (t.Aconteceram + t.Perdidos + t.SemDesfecho + t.PorAcontecer).Should().Be(t.Marcados);
    }

    [Fact]
    public void Horario_perdido_vale_a_media_das_sessoes_do_mesmo_convenio_e_procedimento()
    {
        var d = Montar(
        [
            Horario(Petro, StatusAgendamento.Cancelado, modalidade: ModalidadeAtendimento.AcupunturaSimples),
            Horario(Petro, StatusAgendamento.Faltou, modalidade: ModalidadeAtendimento.AcupunturaSimples),
            // Não há sessão de consulta da Petrobras no mês: cai na média do convênio.
            Horario(Petro, StatusAgendamento.Agendado, dia: 25, modalidade: ModalidadeAtendimento.Consulta),
        ],
        [
            Sessao(Petro, ModalidadeAtendimento.AcupunturaSimples, false, (TipoCodigo.Acupuntura, StatusCodigo.Baixado)),
            Sessao(Petro, ModalidadeAtendimento.AcupunturaSimples, false,
                (TipoCodigo.Acupuntura, StatusCodigo.Aberto), (TipoCodigo.Consulta, StatusCodigo.Aberto)),
        ]);

        // Média da acupuntura na Petrobras: (100 + 160) / 2 = 130.
        d.Total.PerdaEstimada.Should().Be(260m);
        d.Total.PrevistoEstimado.Should().Be(130m);
        d.Total.SemBase.Should().Be(0);
    }

    [Fact]
    public void Sem_sessao_comparavel_o_horario_perdido_e_contado_e_nao_ganha_valor()
    {
        var d = Montar(
        [
            Horario(Amil, StatusAgendamento.Cancelado),
            Horario(Petro, StatusAgendamento.Faltou, particular: true),
        ],
        [Sessao(Petro, ModalidadeAtendimento.AcupunturaSimples, false, (TipoCodigo.Acupuntura, StatusCodigo.Baixado))]);

        d.Total.Perdidos.Should().Be(2);
        d.Total.PerdaEstimada.Should().Be(0m);
        // A Amil não teve sessão no mês; o particular nunca tem valor de tabela.
        d.Total.SemBase.Should().Be(2);
    }

    [Fact]
    public void Sessao_com_guia_sem_preco_nao_puxa_a_media_para_baixo()
    {
        var d = Montar([Horario(Amil, StatusAgendamento.Cancelado)],
        [
            Sessao(Amil, ModalidadeAtendimento.AcupunturaSimples, false, (TipoCodigo.Acupuntura, StatusCodigo.Aberto)),
            // Incompleta: a consulta da Amil não tem preço. Vale 80 no produzido, mas fica fora da média.
            Sessao(Amil, ModalidadeAtendimento.AcupunturaSimples, false,
                (TipoCodigo.Acupuntura, StatusCodigo.Aberto), (TipoCodigo.Consulta, StatusCodigo.Aberto)),
        ]);

        d.Total.Produzido.Should().Be(160m);
        d.Total.PerdaEstimada.Should().Be(80m);
    }

    [Fact]
    public void Linhas_saem_pela_maior_producao_com_o_particular_por_ultimo_e_o_total_soma_tudo()
    {
        var particular = Sessao(Petro, ModalidadeAtendimento.AcupunturaSimples, true);
        var d = Montar([],
        [
            particular,
            Sessao(Amil, ModalidadeAtendimento.AcupunturaSimples, false, (TipoCodigo.Acupuntura, StatusCodigo.Aberto)),
            Sessao(Petro, ModalidadeAtendimento.AcupunturaSimples, false, (TipoCodigo.Acupuntura, StatusCodigo.Baixado)),
        ], new Dictionary<int, decimal> { [particular.AtendimentoId] = 200m });

        d.Linhas.Select(l => l.Produzido).Should().Equal(100m, 80m, 0m);
        d.Linhas[^1].Particular.Should().BeTrue();
        d.Total.Grupo.Should().Be(DemonstrativoDoMesService.GrupoTotal);
        d.Total.Sessoes.Should().Be(3);
        d.Total.Produzido.Should().Be(180m);
        d.Total.Recebido.Should().Be(200m);
    }

    [Fact]
    public void Mes_sem_horario_nem_sessao_e_vazio()
        => Montar([], []).Vazio.Should().BeTrue();

    [Fact]
    public void A_escolha_do_preco_sobre_a_lista_ignora_o_inativo_e_respeita_a_vigencia()
    {
        IReadOnlyList<PrecoConvenio> lista =
        [
            new() { ConvenioCodigo = Petro, Tipo = TipoCodigo.Acupuntura, Valor = 90m, VigenteAte = new DateOnly(2026, 10, 31) },
            new() { ConvenioCodigo = Petro, Tipo = TipoCodigo.Acupuntura, Valor = 100m, VigenteDe = new DateOnly(2026, 11, 1) },
            new() { ConvenioCodigo = Petro, Tipo = TipoCodigo.Acupuntura, Valor = 999m, VigenteDe = new DateOnly(2026, 11, 1), Ativo = false },
        ];

        PrecoConvenioService.Escolher(lista, Petro, TipoCodigo.Acupuntura, new DateOnly(2026, 10, 15))!.Valor.Should().Be(90m);
        PrecoConvenioService.Escolher(lista, Petro, TipoCodigo.Acupuntura, new DateOnly(2026, 11, 15))!.Valor.Should().Be(100m);
        PrecoConvenioService.Escolher(lista, null, TipoCodigo.Acupuntura, new DateOnly(2026, 11, 15)).Should().BeNull();
    }

    // ==================== a leitura no banco ====================

    /// <summary>
    /// A consulta EXECUTADA (a tradução é em runtime): o mês lê só o que é dele, o estornado
    /// não é sessão, a guia vem com a situação, e a entrada cancelada ou "a receber" não é recebido.
    /// </summary>
    [Fact]
    public async Task O_servico_le_o_mes_no_banco_e_ignora_estornado_e_receita_nao_realizada()
    {
        using var conn = new SqliteConnection("DataSource=:memory:");
        conn.Open();
        using var db = new ClinicaDbContext(new DbContextOptionsBuilder<ClinicaDbContext>().UseSqlite(conn).Options);
        db.Database.EnsureCreated();

        var paciente = new Paciente { Nome = "Rui Carvalho", Convenio = Convenio.Petrobras, ConvenioCodigo = Petro, Sexo = Sexo.Masculino };
        db.Pacientes.Add(paciente);
        db.Add(new PrecoConvenio { ConvenioCodigo = Petro, Tipo = TipoCodigo.Acupuntura, Valor = 100m });
        db.SaveChanges();

        Atendimento Atendimento(DateOnly data, StatusCodigo guia, DateTime? estornadoEm = null)
        {
            var a = new Atendimento
            {
                PacienteId = paciente.Id, Data = data, Modalidade = ModalidadeAtendimento.AcupunturaSimples, EstornadoEm = estornadoEm,
                Codigos = { new CodigoFaturamento { Tipo = TipoCodigo.Acupuntura, Ordem = OrdemCodigo.Primeiro, DataPrevistaFaturamento = data, Status = guia } }
            };
            db.Add(a);
            db.SaveChanges();
            return a;
        }

        var baixada = Atendimento(new DateOnly(2026, 11, 5), StatusCodigo.Baixado);
        var aberta = Atendimento(new DateOnly(2026, 11, 30), StatusCodigo.Aberto);
        Atendimento(new DateOnly(2026, 11, 6), StatusCodigo.Baixado, estornadoEm: new DateTime(2026, 11, 7, 10, 0, 0));
        Atendimento(new DateOnly(2026, 12, 1), StatusCodigo.Baixado); // outro mês

        void Horario(DateTime quando, StatusAgendamento status) => db.Add(new Agendamento
        {
            PacienteId = paciente.Id, DataHora = quando, ModalidadePrevista = ModalidadeAtendimento.AcupunturaSimples, Status = status
        });
        Horario(new DateTime(2026, 11, 5, 9, 0, 0), StatusAgendamento.Realizado);
        Horario(new DateTime(2026, 11, 12, 9, 0, 0), StatusAgendamento.Cancelado);
        Horario(new DateTime(2026, 11, 30, 23, 30, 0), StatusAgendamento.Agendado); // última meia hora do mês: é de novembro
        Horario(new DateTime(2026, 12, 1, 0, 0, 0), StatusAgendamento.Faltou);       // meia-noite: já é dezembro

        void Entrada(int atendimentoId, decimal valor, StatusLancamento status) => db.Add(new LancamentoFinanceiro
        {
            Data = new DateOnly(2026, 11, 5), Tipo = TipoLancamento.Entrada, Descricao = "Guia", Valor = valor,
            Status = status, AtendimentoId = atendimentoId
        });
        Entrada(baixada.Id, 95m, StatusLancamento.Realizado);
        Entrada(baixada.Id, 40m, StatusLancamento.Cancelado);
        Entrada(aberta.Id, 100m, StatusLancamento.Previsto);
        db.SaveChanges();

        var repo = new ClinicaRepositorio(db);
        var d = await new DemonstrativoDoMesService(repo, new PrecoConvenioService(repo)).GerarAsync(Mes, Agora);

        d.Mes.Should().Be(Mes);
        var t = d.Total;
        t.Sessoes.Should().Be(2);
        t.Produzido.Should().Be(200m);
        t.ComGuia.Should().Be(100m);
        t.SemGuia.Should().Be(100m);
        t.Recebido.Should().Be(95m);
        t.Marcados.Should().Be(3);
        t.Aconteceram.Should().Be(1);
        t.Cancelados.Should().Be(1);
        t.PorAcontecer.Should().Be(1);
        t.PerdaEstimada.Should().Be(100m);
    }
}

/// <summary>As frases da aba, sob cultura INVARIANTE (a da prévia em Linux): o pt-BR sai fixo.</summary>
public class LeituraDoDemonstrativoTests
{
    private static LinhaDoDemonstrativo Linha(bool particular = false, int sessoes = 0, int semPreco = 0, int semBase = 0,
        int cancelados = 0, int faltas = 0, decimal perda = 0m)
        => new("X", particular, 0, 0, cancelados, faltas, 0, 0, perda, 0m, 0m, semBase, sessoes, 0m, 0m, 0m, semPreco, 0m);

    private static T SobInvariante<T>(Func<T> f)
    {
        var anterior = System.Globalization.CultureInfo.CurrentCulture;
        try
        {
            System.Globalization.CultureInfo.CurrentCulture = System.Globalization.CultureInfo.InvariantCulture;
            return f();
        }
        finally { System.Globalization.CultureInfo.CurrentCulture = anterior; }
    }

    [Fact]
    public void Estimativa_sem_base_e_traco_e_nao_zero()
    {
        LeituraDoDemonstrativo.Estimativa(0m, 0).Should().Be("—");
        LeituraDoDemonstrativo.Estimativa(0m, 3).Should().Be("—");
        SobInvariante(() => LeituraDoDemonstrativo.Estimativa(1300m, 10)).Should().Be("≈ R$ 1.300,00");
    }

    [Fact]
    public void Particular_nao_tem_valor_de_tabela_e_convenio_mostra_ate_o_zero()
    {
        LeituraDoDemonstrativo.Tabela(Linha(particular: true), 0m).Should().Be("—");
        SobInvariante(() => LeituraDoDemonstrativo.Tabela(Linha(), 0m)).Should().Be("R$ 0,00");
    }

    [Fact]
    public void Parte_do_produzido_some_sem_producao()
    {
        LeituraDoDemonstrativo.ParteDoProduzido(10m, 0m).Should().BeEmpty();
        SobInvariante(() => LeituraDoDemonstrativo.ParteDoProduzido(62m, 100m)).Should().Be("62% do produzido");
    }

    [Fact]
    public void Nota_do_produzido_diz_o_que_ficou_de_fora()
    {
        LeituraDoDemonstrativo.NotaDoProduzido(Linha(sessoes: 1)).Should().Be("1 sessão lançada, a preço de tabela");
        LeituraDoDemonstrativo.NotaDoProduzido(Linha(sessoes: 396, semPreco: 1)).Should().Be("396 sessões lançadas · 1 guia sem preço cadastrado ficou de fora");
        SobInvariante(() => LeituraDoDemonstrativo.NotaDoProduzido(Linha(sessoes: 1200, semPreco: 12)))
            .Should().Be("1.200 sessões lançadas · 12 guias sem preço cadastrado ficaram de fora");
    }

    [Fact]
    public void Aviso_sem_base_so_existe_quando_ha_horario_sem_estimativa()
    {
        LeituraDoDemonstrativo.AvisoSemBase(Linha()).Should().BeNull();
        LeituraDoDemonstrativo.AvisoSemBase(Linha(semBase: 1)).Should().StartWith("1 horário não realizado ficou");
        LeituraDoDemonstrativo.AvisoSemBase(Linha(semBase: 4)).Should().StartWith("4 horários não realizados ficaram");
    }

    [Fact]
    public void Detalhe_dos_perdidos_concorda_em_numero()
    {
        LeituraDoDemonstrativo.DetalheDosPerdidos(Linha(cancelados: 1, faltas: 1)).Should().Be("1 cancelado · 1 falta");
        LeituraDoDemonstrativo.DetalheDosPerdidos(Linha(cancelados: 8, faltas: 0)).Should().Be("8 cancelados · 0 faltas");
    }

    [Fact]
    public void Perdidos_mostram_contagem_e_valor_quando_ha()
    {
        LeituraDoDemonstrativo.Perdidos(Linha()).Should().Be("—");
        LeituraDoDemonstrativo.Perdidos(Linha(cancelados: 2, faltas: 1)).Should().Be("3");
        SobInvariante(() => LeituraDoDemonstrativo.Perdidos(Linha(cancelados: 8, faltas: 4, perda: 1560m))).Should().Be("12 · ≈ R$ 1.560,00");
    }
}

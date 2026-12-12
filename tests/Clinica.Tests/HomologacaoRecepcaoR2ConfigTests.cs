using Clinica.Application.Abstracoes;
using Clinica.Application.Formatacao;
using Clinica.Application.Modelos;
using Clinica.Application.Servicos;
using Clinica.Domain;
using Clinica.Domain.Entities;
using Clinica.Domain.Regras;
using Clinica.Infrastructure;
using Clinica.Infrastructure.Planejamento;
using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Clinica.Tests;

/// <summary>
/// Homologação da Recepção, rodada 2 — o lote de CONFIGURAÇÃO (horário de atendimento, nomes,
/// feriados, situação ativo/inativo e o cadastro novo de profissional). Um teste por achado,
/// contra a regra que a tela usa. Só dados fictícios.
/// </summary>
public sealed class HomologacaoRecepcaoR2ConfigTests : IDisposable
{
    private readonly SqliteConnection _conn = new("Data Source=:memory:");
    private readonly ClinicaDbContext _db;
    private readonly UsuarioSistema _recepcao = new() { Nome = "Recepção HML (fictícia)", Login = "r2config", Perfil = PerfilAcesso.Recepcao };
    private readonly Paciente _paciente = new() { Nome = "Paciente HML (fictício)" };

    // Uma semana inteira no futuro, sem feriado: segunda 11/01/2027 a domingo 17/01/2027.
    private static readonly DateOnly Segunda = new(2027, 1, 11);
    private static readonly DateOnly Domingo = Segunda.AddDays(6);

    public HomologacaoRecepcaoR2ConfigTests()
    {
        _conn.Open();
        _db = new(new DbContextOptionsBuilder<ClinicaDbContext>().UseSqlite(_conn).Options);
        _db.Database.EnsureCreated();
        _db.AddRange(_recepcao, _paciente);
        _db.SaveChanges();
    }

    public void Dispose() { _db.Dispose(); _conn.Dispose(); }

    private Agendamento Horario(Profissional p, DateOnly dia, int hora, int minuto = 0)
        => new() { PacienteId = _paciente.Id, ProfissionalId = p.Id, DataHora = dia.ToDateTime(new(hora, minuto)), DuracaoMinutos = 30, Status = StatusAgendamento.Agendado };

    // ==================== R9-A2 / R1-D25: uma regra para o horário de atendimento ====================

    [Fact]
    public async Task R9_A2_Visao_geral_Por_tipo_e_Grade_dao_a_mesma_resposta_para_quem_nao_cadastrou_horario()
    {
        var p = new Profissional { Nome = "Dra. Teste Homologação (fictícia)", NomeCurto = "Dra. Teste HML", Ativo = true,
            EspecialidadeCodigo = "Acupuntura", DuracaoPadraoMinutos = 30 };
        _db.Profissionais.Add(p);
        await _db.SaveChangesAsync();
        _db.Agendamentos.AddRange(Horario(p, Segunda, 8), Horario(p, Segunda, 9));
        await _db.SaveChangesAsync();
        var agendamentos = await _db.Agendamentos.AsNoTracking().ToListAsync();

        // A regra: sem horário cadastrado, vale o padrão da clínica — seg–sáb, 07:00–20:00.
        HorarioEfetivo.NoPadrao(p).Should().BeTrue();
        HorarioEfetivo.Descricao(p).Should().Be("horário padrão da clínica (segunda a sábado, 07:00–20:00)");

        // Visão geral: 6 dias × 13 h = 4680 min, 60 ocupados.
        var visao = await new OcupacaoAgendaService(_db).ConsultarAsync(_recepcao.Id, Segunda, Domingo);
        visao.Resumo.MinutosDisponiveis.Should().Be(4680);
        visao.Resumo.MinutosOcupados.Should().Be(60);
        visao.Resumo.SemJornada.Should().Be(0);
        visao.Resumo.Percentual.Should().Be(1.3m);
        var linha = visao.Profissionais.Should().ContainSingle().Subject;
        linha.HorarioPadrao.Should().BeTrue();
        linha.SemHorario.Should().BeFalse();
        linha.Nome.Should().Be("Dra. Teste HML", "R9-D2: a Visão geral usa o mesmo nome da agenda (o nome curto)");

        // Por tipo: os MESMOS horários, contados em vagas de 30 min.
        var mapa = OcupacaoPorEspecialidade.Montar([p], agendamentos, [], Segunda, Domingo);
        mapa.Total.Should().Be(4680 / 30);
        (mapa.Total - mapa.Livres).Should().Be(2);
        mapa.Percentual.Should().Be(visao.Resumo.Percentual);
        VisaoGeralDaAgendaNaTela.Percentual(mapa.Percentual).Should().Be(VisaoGeralDaAgendaNaTela.Percentual(visao.Resumo.Percentual));
        mapa.NoHorarioPadrao.Should().Equal("Dra. Teste HML");
        mapa.Nota.Should().Be("154 horários livres de 156 · no horário padrão da clínica (segunda a sábado, 07:00–20:00): Dra. Teste HML");

        // Grade (Próximas vagas): as mesmas 154 vagas, das 07:00 às 19:30, nenhuma no domingo.
        var vagas = BuscaDeVagas.Calcular(Segunda.ToDateTime(TimeOnly.MinValue), 30, p, agendamentos, [],
            quantidade: int.MaxValue, diasMaximos: 7);
        vagas.Should().HaveCount(mapa.Livres);
        vagas.First().Inicio.Should().Be(Segunda.ToDateTime(new(7, 0)));
        vagas.Last().Inicio.Should().Be(Segunda.AddDays(5).ToDateTime(new(19, 30)));
        vagas.Should().NotContain(v => DateOnly.FromDateTime(v.Inicio) == Domingo);

        // As pílulas do Marcar e os vãos da grade: a mesma janela, 07:00 a 19:30.
        var pilulas = PilulasDeHorario.Montar(p, Segunda.AddDays(1), [], 30, Segunda.ToDateTime(TimeOnly.MinValue));
        pilulas.First().Hora.Should().Be(TimeOnly.Parse("07:00"));
        pilulas.Last().Hora.Should().Be(TimeOnly.Parse("19:30"));
        PilulasDeHorario.Montar(p, Domingo, [], 30, Segunda.ToDateTime(TimeOnly.MinValue)).Should().BeEmpty();
        var vaos = VaosDaAgenda.Calcular(p, Segunda.AddDays(1), Segunda.AddDays(1), [], [], Segunda.ToDateTime(TimeOnly.MinValue));
        vaos.Should().NotBeEmpty();
        vaos.First().Inicio.Should().Be(Segunda.AddDays(1).ToDateTime(new(7, 0)));
    }

    [Fact]
    public async Task R9_A2_Com_horario_cadastrado_as_tres_telas_usam_o_cadastrado()
    {
        var p = new Profissional { Nome = "HML Enfermeira Noite (fictícia)", NomeCurto = "Enf HML", Ativo = true,
            EspecialidadeCodigo = "Acupuntura", DuracaoPadraoMinutos = 30,
            DiasDeAtendimento = Profissional.BitDe(DayOfWeek.Monday), AtendeDas = new(8, 0), AtendeAte = new(12, 0) };
        _db.Profissionais.Add(p);
        await _db.SaveChangesAsync();
        _db.Agendamentos.Add(Horario(p, Segunda, 8));
        await _db.SaveChangesAsync();
        var agendamentos = await _db.Agendamentos.AsNoTracking().ToListAsync();

        var visao = await new OcupacaoAgendaService(_db).ConsultarAsync(_recepcao.Id, Segunda, Domingo);
        visao.Resumo.MinutosDisponiveis.Should().Be(240);
        visao.Profissionais.Single().HorarioPadrao.Should().BeFalse();
        var mapa = OcupacaoPorEspecialidade.Montar([p], agendamentos, [], Segunda, Domingo);
        mapa.Total.Should().Be(8);
        mapa.Percentual.Should().Be(visao.Resumo.Percentual);
        mapa.NoHorarioPadrao.Should().BeEmpty();
        mapa.Nota.Should().Be("7 horários livres de 8");
        BuscaDeVagas.Calcular(Segunda.ToDateTime(TimeOnly.MinValue), 30, p, agendamentos, [], quantidade: int.MaxValue, diasMaximos: 7)
            .Should().HaveCount(7);
    }

    [Fact]
    public void R9_A2_As_frases_do_horario_padrao_sao_as_mesmas_em_todas_as_telas()
    {
        HorarioEfetivo.FraseDoPadrao.Should().Be("Sem horário cadastrado: vale o horário padrão da clínica (segunda a sábado, 07:00–20:00).");
        TelaDaEquipe.HorarioNaoCadastrado.Should().Be("horário não cadastrado — vale o padrão da clínica (segunda a sábado, 07:00–20:00)");
        EditorDeHorarios.SemHorario.Should().Contain("segunda a sábado, 07:00–20:00");
        PilulasDeHorario.AberturaPresumida.Should().Be(HorarioEfetivo.Abertura);
        PilulasDeHorario.FechamentoPresumido.Should().Be(HorarioEfetivo.Fechamento);
    }

    // ==================== R1-D14 / R27-D3: fechar sem salvar pergunta ====================

    [Fact]
    public void R1_D14_O_editor_sabe_que_o_horario_foi_mudado_e_nao_salvo()
    {
        var p = new Profissional { Nome = "Dra. Teste Homologação (fictícia)" };
        var editor = EditorDeHorarios.De(p);
        var lida = editor.Assinatura();
        editor.AlteradoDesde(lida).Should().BeFalse();
        editor.Alternar(DayOfWeek.Monday, true);
        editor.AlteradoDesde(lida).Should().BeTrue();
        editor.Alternar(DayOfWeek.Monday, false);
        editor.AlteradoDesde(lida).Should().BeFalse("voltar ao que estava não é alteração");
    }

    // ==================== R35-D1: proteção ligada e sem horário ====================

    [Fact]
    public void R35_D1_Salvar_sem_horario_com_protecao_ligada_diz_o_que_e_recusado()
    {
        EditorDeHorarios.MensagemDeSalvo("Dra. Teste HML", null, protegida: true).Should().Be(
            "Horário de Dra. Teste HML salvo para todos os postos. Sem horário cadastrado: só a sobreposição e a agenda fechada são recusadas.");
        EditorDeHorarios.MensagemDeSalvo("Dra. Teste HML", "seg, 08:00–12:00", protegida: true).Should().Be(
            "Horário de Dra. Teste HML salvo para todos os postos: seg, 08:00–12:00. Fora dele, a marcação é recusada.");
        EditorDeHorarios.MensagemDeSalvo("Dra. Teste HML", "seg, 08:00–12:00", protegida: false).Should().Be(
            "Horário de Dra. Teste HML salvo para todos os postos: seg, 08:00–12:00. Fora dele, a agenda avisa e não impede.");
    }

    // ==================== R27-D1 e R27-D2 / Clínico R8-D12: conciliação ====================

    [Fact]
    public void R27_D1_Menu_e_titulo_da_conferencia_tem_um_nome_so()
    {
        ConciliacaoAgendaNaTela.Titulo.Should().Be("Conferir horários parados");
        ConciliacaoAgendaNaTela.ItemDeMenu.Should().Be("Conferir horários parados…");
    }

    [Fact]
    public void R27_D2_O_periodo_explica_por_que_os_ultimos_dias_ficam_de_fora()
    {
        var c = new ConciliacaoDaAgenda([], [], new DateOnly(2026, 8, 13), new DateOnly(2026, 12, 10));
        ConciliacaoAgendaNaTela.Periodo(c).Should().Be(
            "Horários de 13/08/2026 a 09/12/2026. Os de 10/12/2026 até hoje ainda não entram: são recentes e ainda se resolvem na Agenda do dia (chegada, falta ou conclusão).");
    }

    // ==================== R9-D2 / R1-D15: o mesmo nome em todas as telas ====================

    [Fact]
    public void R9_D2_Seletor_de_horario_mostra_apelido_e_nome_juntos()
    {
        TelaDaEquipe.NomeNaLista(new Profissional { Nome = "Dra. Teste Homologação (fictícia)", NomeCurto = "Dra. Teste HML" })
            .Should().Be("Dra. Teste HML — Dra. Teste Homologação (fictícia)");
        TelaDaEquipe.NomeNaLista(new Profissional { Nome = "Dr. Só Nome (fictício)" }).Should().Be("Dr. Só Nome (fictício)");
    }

    // ==================== R6-D4: feriados avisam, não bloqueiam ====================

    [Fact]
    public void R6_D4_Feriado_fixo_e_movel_avisam()
    {
        FeriadosNaAgenda.Aviso(new DateOnly(2026, 12, 25)).Should().Be(
            "25/12/2026 é feriado nacional (Natal). A agenda não fecha sozinha e a marcação continua permitida: se a clínica não abre, feche a agenda em Profissionais e salas › Agenda fechada.");
        // Páscoa de 2027: 28/03 — a Paixão é 26/03, o Carnaval 08 e 09/02, Corpus Christi 27/05.
        FeriadosNaAgenda.Descricao(new DateOnly(2027, 3, 26)).Should().Be("26/03/2027 é feriado nacional (Paixão de Cristo).");
        FeriadosNaAgenda.Descricao(new DateOnly(2027, 2, 9)).Should().Be("09/02/2027 é ponto facultativo nacional (Carnaval).");
        FeriadosNaAgenda.Descricao(new DateOnly(2027, 2, 8)).Should().Be("08/02/2027 é ponto facultativo nacional (Carnaval).");
        FeriadosNaAgenda.Descricao(new DateOnly(2027, 5, 27)).Should().Be("27/05/2027 é ponto facultativo nacional (Corpus Christi).");
        FeriadosNaAgenda.Aviso(new DateOnly(2026, 12, 23)).Should().BeNull();
    }

    [Fact]
    public void R6_D4_A_semana_da_grade_avisa_os_feriados_dela_uma_vez()
    {
        FeriadosNaAgenda.AvisoDaGrade(new DateOnly(2026, 12, 23), modoSemana: false).Should().BeNull();
        FeriadosNaAgenda.AvisoDaGrade(new DateOnly(2026, 12, 23), modoSemana: true).Should().Be(
            "25/12/2026 é feriado nacional (Natal). " + FeriadosNaAgenda.NaoFecha);
    }

    // ==================== R6-D5: data fora do calendário ====================

    [Fact]
    public void R6_D5_Data_fora_do_calendario_e_recusada_com_a_frase()
    {
        var hoje = new DateOnly(2026, 12, 11);
        DataDaAgenda.RecusaDoCampo("9999-12-31", hoje).Should().Be(
            "Data fora do calendário da agenda (31/12/9999): use uma data de 01/01/1901 a 31/12/2199. A grade continua em 11/12/2026.");
        DataDaAgenda.RecusaDoCampo("2027-01-11", hoje).Should().BeNull();
        DataDaAgenda.RecusaDoCampo("", hoje).Should().BeNull();
        DataDaAgenda.RecusaDoCampo(null, hoje).Should().BeNull();
    }

    // ==================== Clínico R8-A11: a caixa diz o que faz ====================

    [Fact]
    public void R8_A11_A_caixa_de_situacao_tem_rotulo_fixo()
    {
        TelaDaEquipe.RotuloDaSituacao(ehSala: false).Should().Be("Ativo");
        TelaDaEquipe.RotuloDaSituacao(ehSala: true).Should().Be("Ativa");
        TelaDaEquipe.EfeitoDoAcesso(true).Should().Be("Marcada: pode entrar no sistema.");
        TelaDaEquipe.EfeitoDoAcesso(false).Should().Be("Desmarcada: não entra no sistema, mas continua na auditoria.");
    }

    // ==================== Clínico R5-D5 e R5-D6: novo profissional ====================

    [Fact]
    public void R5_D5_O_gravado_entra_na_lista_na_hora()
    {
        var a = new Profissional { Id = 1, Nome = "Dra. A (fictícia)", Ordem = 0 };
        var b = new Profissional { Id = 2, Nome = "Dr. B (fictício)", Ordem = 0 };
        var novo = new Profissional { Id = 3, Nome = "Dr. Aa (fictício)", Ordem = 0 };
        TelaDaEquipe.ComGravado([a, b], novo).Select(p => p.Id).Should().Equal(3, 1, 2);
        var editado = new Profissional { Id = 1, Nome = "Dra. Z (fictícia)", Ordem = 0 };
        TelaDaEquipe.ComGravado([a, b], editado).Select(p => p.Nome).Should().Equal("Dr. B (fictício)", "Dra. Z (fictícia)");
        TelaDaEquipe.MensagemDeGravado(true, "Enf HML", visivelNaLista: true).Should().Be("Enf HML cadastrado.");
        TelaDaEquipe.MensagemDeGravado(false, "Enf HML", visivelNaLista: false).Should().Be(
            "Enf HML salvo. Ele não aparece na lista por causa da busca ou do filtro de situação.");
    }

    [Fact]
    public void R5_D6_Enfermeira_nova_nao_vem_com_todas_as_modalidades()
    {
        var modalidades = Enum.GetValues<ModalidadeAtendimento>()
            .Select(m => new EntradaModalidade(m.ToString(), m.ToString(), m, true)).ToList();
        var especialidades = new List<EntradaEspecialidade>
        {
            new("Acupuntura", "Acupuntura", true), new("Enfermagem", "Enfermagem", true), new("Geriatria", "Geriatria", true),
        };
        var opcoes = TelaDaEquipe.OpcoesDeAtendimento(modalidades, especialidades);
        opcoes.Count(o => TelaDaEquipe.MarcadaNaAbertura(o, null, "Enfermagem")).Should().Be(opcoes.Count, "o comportamento antigo: tudo");

        var marcadas = opcoes.Where(o => TelaDaEquipe.MarcadaNaAberturaDoNovo(o, "Enfermagem")).ToList();
        marcadas.Should().ContainSingle().Which.EspecialidadeCodigo.Should().Be("Enfermagem");
        opcoes.Where(o => TelaDaEquipe.MarcadaNaAberturaDoNovo(o, null)).Should().BeEmpty();

        // O cadastro novo GRAVA a lista (não "sem restrição"): o JSON sai com só o que foi marcado.
        TelaDaEquipe.HabilitacoesParaGravar(true, alterou: true, originais: null, marcadas).Should().Contain("Enfermagem")
            .And.NotContain("AcupunturaSimples");
        TelaDaEquipe.HabilitacoesParaGravar(true, alterou: true, originais: null, []).Should().Be("[]");
    }
}

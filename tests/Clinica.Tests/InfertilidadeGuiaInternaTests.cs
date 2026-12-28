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

/// <summary>
/// O ATENDIMENTO DE INFERTILIDADE e a GUIA INTERNA em que ele é lançado (nov/2026). O pedido
/// da direção: "já no agendamento, sinalizar na guia de quem vai passar — geriatria ou
/// psiquiatria —, para a gente saber para onde está lançando e ficar rastreável".
///
/// O que estes testes prendem: a marca não existe sem a guia, ela sobrevive a quem remarca sem
/// saber dela, a troca fica na trilha — e, principalmente, que ela é SÓ classificação interna:
/// as guias que o sistema gera são as mesmas com ou sem a marca.
/// </summary>
public class InfertilidadeGuiaInternaTests : IDisposable
{
    private readonly SqliteConnection _conn;
    private readonly ClinicaDbContext _db;
    private readonly AgendaService _agenda;
    private readonly int _medica;

    private static readonly DateTime Segunda = new(2026, 11, 16, 14, 0, 0);

    public InfertilidadeGuiaInternaTests()
    {
        _conn = new SqliteConnection("DataSource=:memory:");
        _conn.Open();
        _db = new ClinicaDbContext(new DbContextOptionsBuilder<ClinicaDbContext>().UseSqlite(_conn).Options);
        _db.Database.EnsureCreated();
        var medica = new Profissional { Nome = "Dra. Patrícia" };
        _db.Profissionais.Add(medica);
        _db.SaveChanges();
        _medica = medica.Id;
        var repo = new ClinicaRepositorio(_db);
        var parametros = new ParametrosService(repo);
        _agenda = new AgendaService(repo, new AtendimentoService(repo, parametros: parametros), parametros);
        CatalogoConvenios.Atualizar(
        [
            new EntradaConvenio(nameof(Convenio.Petrobras), "Petrobras", Convenio.Petrobras, true, GeraGuia: true)
        ]);
    }

    public void Dispose()
    {
        CatalogoConvenios.Atualizar([]);
        CatalogoEspecialidades.Atualizar([]); // o cache é estático: não vaza a marca para o próximo teste
        _db.Dispose();
        _conn.Dispose();
        GC.SuppressFinalize(this);
    }

    private async Task<Paciente> PacienteAsync(string nome = "Rui Carvalho")
    {
        var p = new Paciente { Nome = nome, Convenio = Convenio.Petrobras, ConvenioCodigo = nameof(Convenio.Petrobras), Sexo = Sexo.Masculino };
        _db.Pacientes.Add(p);
        await _db.SaveChangesAsync();
        return p;
    }

    private Task<Agendamento> ConsultaAsync(int pacienteId, DateTime quando, string? guiaDe)
        => _agenda.AgendarAsync(pacienteId, quando, ModalidadeAtendimento.Consulta, null,
            especialidadeConsultaCodigo: nameof(Especialidade.Geriatria), profissionalId: _medica,
            operador: "recepcao", infertilidadeGuiaDe: guiaDe);

    // ==================== a regra ====================

    [Fact]
    public void As_guias_possiveis_sao_ginecologia_primeiro_geriatria_e_psiquiatria()
    {
        InfertilidadeNaTela.Opcoes.Select(o => o.Codigo).Should().Equal("Ginecologia", "Geriatria", "Psiquiatria");
        InfertilidadeNaTela.GuiaPadrao.Should().Be("Ginecologia");
        InfertilidadeNaTela.Normalizar(true, "ginecologia").Should().Be("Ginecologia");
    }

    [Fact]
    public void Sem_a_marca_nao_ha_guia_e_com_a_marca_a_guia_e_obrigatoria()
    {
        InfertilidadeNaTela.Normalizar(false, "Geriatria").Should().BeNull("sem a marca, a guia não se grava");
        InfertilidadeNaTela.Normalizar(true, " psiquiatria ").Should().Be("Psiquiatria", "normaliza caixa e espaço");
        FluentActions.Invoking(() => InfertilidadeNaTela.Normalizar(true, null))
            .Should().Throw<InvalidOperationException>().WithMessage("*escolha como o atendimento é classificado*");
        FluentActions.Invoking(() => InfertilidadeNaTela.Normalizar(true, "Endocrinologia"))
            .Should().Throw<InvalidOperationException>("guia fora da lista não é aceita");
    }

    [Fact]
    public void O_selo_diz_a_guia_e_a_dica_diz_que_e_controle_interno()
    {
        InfertilidadeNaTela.Selo("Psiquiatria").Should().Be("Classificado como Psiquiatria");
        InfertilidadeNaTela.DicaDoSelo("Psiquiatria").Should().Contain("controle interno");
        InfertilidadeNaTela.Selo(null).Should().BeNull();
        InfertilidadeNaTela.Selo(" ").Should().BeNull();
        // Convênio ou particular, o selo diz a classificação, sem falar de guia (dez/2026).
        InfertilidadeNaTela.Selo("Ginecologia", particular: true).Should().Be("Classificado como Ginecologia");
        InfertilidadeNaTela.DicaDoSelo("Ginecologia", particular: true).Should().Contain("particular").And.NotContainEquivalentOf("guia");
        InfertilidadeNaTela.DicaDoSelo("Ginecologia").Should().NotContainEquivalentOf("guia");
        InfertilidadeNaTela.Dica.Should().NotContainEquivalentOf("guia");
        // O cabeçalho do seletor: texto pronto, sem código vazando para a tela.
        InfertilidadeNaTela.Cabecalho(true).Should().Be("Classificar como");
        InfertilidadeNaTela.Cabecalho(false).Should().Be("Classificar como");
    }

    [Fact]
    public void A_guia_e_pedida_pelo_TIPO_de_atendimento_infertilidade_e_so_por_ele()
    {
        InfertilidadeNaTela.EhInfertilidade(ehConsulta: true, "Infertilidade").Should().BeTrue();
        InfertilidadeNaTela.EhInfertilidade(ehConsulta: true, "Ginecologia").Should().BeFalse();
        InfertilidadeNaTela.EhInfertilidade(ehConsulta: true, "SuplementacaoGestante").Should().BeTrue("dez/2026: suplementação também diz a guia");
        InfertilidadeNaTela.EhInfertilidade(ehConsulta: true, null).Should().BeFalse();
        InfertilidadeNaTela.EhInfertilidade(ehConsulta: false, "Infertilidade").Should().BeFalse("só consulta tem tipo de atendimento");
    }

    [Fact]
    public async Task Os_tres_tipos_de_atendimento_estao_no_catalogo_e_a_clinica_que_desativa_um_e_obedecida()
    {
        // A direção: "pode dividir o meu atendimento em três: infertilidade, ginecologia e
        // suplementação para gestante". Os dois novos entram pelo catálogo, nunca pelo enum.
        var catalogo = new EspecialidadeCatalogoService(new ClinicaRepositorio(_db));

        var tipos = await catalogo.ListarAsync();
        tipos.Should().Contain(e => e.Codigo == "Infertilidade" && e.Nome == "Infertilidade" && e.Ativo);
        tipos.Should().Contain(e => e.Codigo == "SuplementacaoGestante" && e.Nome == "Suplementação para gestante" && e.Ativo);
        tipos.Should().Contain(e => e.Codigo == nameof(Especialidade.Ginecologia));
        Enum.GetNames<Especialidade>().Should().NotContain("Infertilidade", "tipo novo não entra no enum embutido");

        await catalogo.SalvarAsync([new EspecialidadeCadastro { Codigo = "SuplementacaoGestante", Nome = "Suplementação", Ativo = false }]);
        _db.ChangeTracker.Clear();

        var depois = (await catalogo.ListarAsync()).Single(e => e.Codigo == "SuplementacaoGestante");
        depois.Ativo.Should().BeFalse();
        depois.Nome.Should().Be("Suplementação");
    }

    // ==================== o catálogo decide (dez/2026, fatia 5 do casal) ====================

    [Fact]
    public void Quem_pede_a_guia_e_a_marca_do_catalogo_e_os_codigos_fixos_so_valem_sem_catalogo()
    {
        CatalogoEspecialidades.Atualizar(
        [
            new EntradaEspecialidade("ESsono01", "Sono", true, PedeGuiaInterna: true),
            new EntradaEspecialidade("Infertilidade", "Infertilidade", true, PedeGuiaInterna: false),
            new EntradaEspecialidade("Ginecologia", "Ginecologia", true)
        ]);

        InfertilidadeNaTela.EhInfertilidade(true, "ESsono01").Should().BeTrue("tipo criado pela clínica e marcado na tela");
        InfertilidadeNaTela.EhInfertilidade(true, "Infertilidade").Should().BeFalse("a clínica desmarcou: é obedecida");
        InfertilidadeNaTela.EhInfertilidade(true, "Ginecologia").Should().BeFalse();
        InfertilidadeNaTela.EhInfertilidade(true, "SuplementacaoGestante").Should().BeTrue("fora do catálogo, vale o código fixo");
        InfertilidadeNaTela.EhInfertilidade(false, "ESsono01").Should().BeFalse("só consulta tem tipo de atendimento");
    }

    [Fact]
    public void A_guia_ja_vem_escolhida_so_para_paciente_mulher()
    {
        CatalogoEspecialidades.Atualizar(
        [
            new EntradaEspecialidade("Infertilidade", "Infertilidade", true, true, "Ginecologia", true),
            new EntradaEspecialidade("ESsem0001", "Sem padrão", true, PedeGuiaInterna: true),
            new EntradaEspecialidade("ESpsiq001", "Psiquiatria do casal", true, true, "psiquiatria"),
            new EntradaEspecialidade("ESfora001", "Padrão fora da lista", true, true, "Endocrinologia")
        ]);

        InfertilidadeNaTela.GuiaInicial("Infertilidade", Sexo.Feminino).Should().Be("Ginecologia");
        InfertilidadeNaTela.GuiaInicial("Infertilidade", Sexo.Masculino).Should().BeEmpty("homem: \"Escolha a guia\"");
        InfertilidadeNaTela.GuiaInicial("Infertilidade", null).Should().BeEmpty("sem paciente ainda, ninguém escolhe por ela");
        InfertilidadeNaTela.GuiaInicial("ESsem0001", Sexo.Feminino).Should().BeEmpty("tipo sem padrão");
        InfertilidadeNaTela.GuiaInicial("ESpsiq001", Sexo.Feminino).Should().Be("Psiquiatria", "normaliza para o código da lista");
        InfertilidadeNaTela.GuiaInicial("ESfora001", Sexo.Feminino).Should().BeEmpty("guia fora da lista não vem escolhida");
        InfertilidadeNaTela.GuiaInicial("SuplementacaoGestante", Sexo.Feminino).Should().Be("Ginecologia", "fora do catálogo, vale o código fixo");
    }

    [Fact]
    public void Sem_escolha_a_tela_manda_vazio_e_o_servico_recusa_nunca_grava_sem_guia()
    {
        // "" é "é infertilidade e falta escolher"; nulo seria "não é" — e gravaria sem guia.
        var inicial = InfertilidadeNaTela.GuiaInicial("Infertilidade", Sexo.Masculino);
        inicial.Should().NotBeNull();
        FluentActions.Invoking(() => InfertilidadeNaTela.Normalizar(true, inicial))
            .Should().Throw<InvalidOperationException>().WithMessage("*escolha como o atendimento é classificado*");
    }

    [Fact]
    public async Task Os_dois_tipos_da_casa_nascem_marcados_e_so_a_infertilidade_aceita_o_casal()
    {
        var tipos = await new EspecialidadeCatalogoService(new ClinicaRepositorio(_db)).ListarAsync();

        var infertilidade = tipos.Single(e => e.Codigo == "Infertilidade");
        infertilidade.PedeGuiaInterna.Should().BeTrue();
        infertilidade.GuiaInternaPadrao.Should().Be("Ginecologia");
        infertilidade.AceitaCasal.Should().BeTrue();
        var suplementacao = tipos.Single(e => e.Codigo == "SuplementacaoGestante");
        suplementacao.PedeGuiaInterna.Should().BeTrue();
        suplementacao.GuiaInternaPadrao.Should().Be("Ginecologia");
        suplementacao.AceitaCasal.Should().BeFalse();
        tipos.Single(e => e.Codigo == nameof(Especialidade.Ginecologia)).PedeGuiaInterna.Should().BeFalse();
    }

    [Fact]
    public async Task A_marca_salva_pela_tela_sobrevive_a_criacao_e_a_EDICAO_e_vai_ao_cache()
    {
        // Lugar 3: a criação funciona mesmo com a cópia incompleta; é a EDIÇÃO que apaga.
        var catalogo = new EspecialidadeCatalogoService(new ClinicaRepositorio(_db));
        var nova = ConfiguracoesFaturamentoNaTela.NovaEspecialidade([]);
        ConfiguracoesFaturamentoNaTela.MarcarPedeGuiaInterna(nova, true);
        nova.GuiaInternaPadrao = "Geriatria";
        await catalogo.SalvarAsync([ConfiguracoesFaturamentoNaTela.Copia(nova)]);
        _db.ChangeTracker.Clear();

        var lida = (await catalogo.ListarAsync()).Single(e => e.Codigo == nova.Codigo);
        lida.PedeGuiaInterna.Should().BeTrue();
        lida.GuiaInternaPadrao.Should().Be("Geriatria");
        CatalogoEspecialidades.Buscar(nova.Codigo)!.PedeGuiaInterna.Should().BeTrue("o cache relê depois de salvar");
        InfertilidadeNaTela.EhInfertilidade(true, nova.Codigo).Should().BeTrue();

        var editada = ConfiguracoesFaturamentoNaTela.Copia(lida);
        editada.GuiaInternaPadrao = "Psiquiatria";
        editada.AceitaCasal = true;
        await catalogo.SalvarAsync([ConfiguracoesFaturamentoNaTela.Copia(editada)]);
        _db.ChangeTracker.Clear();
        var reeditada = (await catalogo.ListarAsync()).Single(e => e.Codigo == nova.Codigo);
        reeditada.GuiaInternaPadrao.Should().Be("Psiquiatria");
        reeditada.AceitaCasal.Should().BeTrue();

        ConfiguracoesFaturamentoNaTela.MarcarPedeGuiaInterna(reeditada, false);
        reeditada.GuiaInternaPadrao.Should().BeNull("desmarcar limpa o padrão");
        await catalogo.SalvarAsync([ConfiguracoesFaturamentoNaTela.Copia(reeditada)]);
        _db.ChangeTracker.Clear();
        var desmarcada = (await catalogo.ListarAsync()).Single(e => e.Codigo == nova.Codigo);
        desmarcada.PedeGuiaInterna.Should().BeFalse();
        desmarcada.GuiaInternaPadrao.Should().BeNull();
        InfertilidadeNaTela.EhInfertilidade(true, nova.Codigo).Should().BeFalse();
    }

    [Fact]
    public void A_copia_da_tela_nao_guarda_padrao_sem_guia_interna_nem_padrao_em_branco()
    {
        ConfiguracoesFaturamentoNaTela.Copia(new EspecialidadeCadastro { Codigo = "x", PedeGuiaInterna = false, GuiaInternaPadrao = "Geriatria" })
            .GuiaInternaPadrao.Should().BeNull();
        ConfiguracoesFaturamentoNaTela.Copia(new EspecialidadeCadastro { Codigo = "x", PedeGuiaInterna = true, GuiaInternaPadrao = "  " })
            .GuiaInternaPadrao.Should().BeNull();
    }

    // ==================== a gravação ====================

    [Fact]
    public async Task Marcar_grava_a_guia_interna_e_ela_aparece_na_agenda_do_dia_e_na_grade()
    {
        var p = await PacienteAsync();
        var ag = await ConsultaAsync(p.Id, Segunda, "Geriatria");
        _db.ChangeTracker.Clear();

        var lido = await _db.Agendamentos.Include(a => a.Paciente).AsNoTracking().SingleAsync(a => a.Id == ag.Id);
        lido.InfertilidadeGuiaDe.Should().Be("Geriatria");
        lido.EhInfertilidade.Should().BeTrue();

        var linha = AgendaDoDiaNaTela.Montar(
            DadosDaAgendaDoDia.Vazio(DateOnly.FromDateTime(Segunda)) with { Horarios = [lido] }, Segunda.AddHours(-1)).Single();
        linha.SeloDaInfertilidade.Should().Be("Classificado como Geriatria");
        linha.Detalhe.Should().Contain("controle interno");
        GradeDaAgendaNaTela.Cartao(lido, new Dictionary<int, RespostaDeConfirmacao>())
            .SeloDaInfertilidade.Should().Be("Classificado como Geriatria");
    }

    [Fact]
    public async Task Marcar_infertilidade_sem_guia_valida_e_recusado_e_nada_e_gravado()
    {
        var p = await PacienteAsync();

        await FluentActions.Awaiting(() => ConsultaAsync(p.Id, Segunda, "Endocrinologia"))
            .Should().ThrowAsync<InvalidOperationException>();
        await FluentActions.Awaiting(() => ConsultaAsync(p.Id, Segunda, ""))
            .Should().ThrowAsync<InvalidOperationException>();
        (await _db.Agendamentos.CountAsync()).Should().Be(0);
    }

    [Fact]
    public async Task Quem_remarca_sem_saber_da_marca_a_preserva()
    {
        // O faturamento, o Empurrar e a grade (arrastar) remarcam sem o parâmetro.
        var p = await PacienteAsync();
        var ag = await ConsultaAsync(p.Id, Segunda, "Psiquiatria");
        _db.ChangeTracker.Clear();

        await _agenda.RemarcarAsync(ag.Id, Segunda.AddDays(1), null, operador: "recepcao");

        (await _db.Agendamentos.AsNoTracking().SingleAsync()).InfertilidadeGuiaDe.Should().Be("Psiquiatria");
    }

    [Fact]
    public async Task Trocar_e_limpar_a_guia_ficam_na_trilha()
    {
        var p = await PacienteAsync();
        var ag = await ConsultaAsync(p.Id, Segunda, "Geriatria");
        _db.ChangeTracker.Clear();

        await _agenda.RemarcarAsync(ag.Id, Segunda, null, operador: "ana", infertilidadeGuiaDe: "Psiquiatria");
        _db.ChangeTracker.Clear();
        (await _db.Agendamentos.AsNoTracking().SingleAsync()).InfertilidadeGuiaDe.Should().Be("Psiquiatria");

        await _agenda.RemarcarAsync(ag.Id, Segunda, null, operador: "ana", infertilidadeGuiaDe: "");
        _db.ChangeTracker.Clear();
        (await _db.Agendamentos.AsNoTracking().SingleAsync()).InfertilidadeGuiaDe.Should().BeNull();

        var trilha = await _db.Auditoria.AsNoTracking().Where(e => e.Acao == "InfertilidadeGuiaInterna").ToListAsync();
        trilha.Should().HaveCount(2);
        trilha.Should().OnlyContain(e => e.Operador == "ana");
        trilha[0].Detalhe.Should().Contain("Classificado como Geriatria").And.Contain("Classificado como Psiquiatria")
            .And.Contain("classificação da infertilidade").And.NotContainEquivalentOf("guia");
    }

    // ==================== o relatório ====================

    private Task<Agendamento> ConsultaDoTipoAsync(int pacienteId, DateTime quando, string tipo, string? guiaDe = null, bool particular = false)
        => _agenda.AgendarAsync(pacienteId, quando, ModalidadeAtendimento.Consulta, null,
            especialidadeConsultaCodigo: tipo, profissionalId: _medica, operador: "recepcao",
            particular: particular, infertilidadeGuiaDe: guiaDe);

    [Fact]
    public async Task O_relatorio_por_profissional_conta_por_tipo_de_atendimento_e_por_guia_interna()
    {
        // "Precisamos lastrear e deixar nos relatórios": o que foi marcado tem de sair contado.
        var catalogo = new EspecialidadeCatalogoService(new ClinicaRepositorio(_db));
        await catalogo.RecarregarCacheAsync();
        var p = await PacienteAsync();
        var horarios = new[]
        {
            await ConsultaDoTipoAsync(p.Id, Segunda, "Infertilidade", "Geriatria"),
            await ConsultaDoTipoAsync(p.Id, Segunda.AddDays(1), "Infertilidade", "Psiquiatria", particular: true),
            await ConsultaDoTipoAsync(p.Id, Segunda.AddDays(2), "Infertilidade", "Geriatria"),
            await ConsultaDoTipoAsync(p.Id, Segunda.AddDays(3), "Ginecologia"),
            await ConsultaDoTipoAsync(p.Id, Segunda.AddDays(4), "SuplementacaoGestante")
        };
        foreach (var h in horarios) await _agenda.ConfirmarPresencaAsync(h.Id, operador: "recepcao");
        _db.ChangeTracker.Clear();

        var repo = new ClinicaRepositorio(_db);
        var relatorio = await new AtendimentosPorProfissionalService(repo, new PrecoConvenioService(repo))
            .GerarAsync(DateOnly.FromDateTime(Segunda), DateOnly.FromDateTime(Segunda.AddDays(6)));

        relatorio.Quantidade.Should().Be(5);
        relatorio.PorTipo.Select(c => (c.Nome, c.Quantidade, c.Particulares)).Should().Equal(
            ("Infertilidade", 3, 1), ("Ginecologia", 1, 0), ("Suplementação para gestante", 1, 0));
        relatorio.PorGuiaInterna.Select(c => (c.Nome, c.Quantidade)).Should().Equal(("Geriatria", 2), ("Psiquiatria", 1));

        var linhas = relatorio.Profissionais.Single().Atendimentos;
        linhas[0].Procedimento.Should().Be("Consulta · Infertilidade");
        linhas[0].GuiaInterna.Should().Be("Geriatria");
        linhas[3].GuiaInterna.Should().BeNull("ginecologia não tem guia interna");
        AtendimentosPorProfissionalService.ProcedimentoComGuiaInterna(linhas[1])
            .Should().Be("Consulta · Infertilidade (classificado como Psiquiatria)");

        // A planilha: as duas colunas novas no FIM, sem deslocar as que já existiam.
        AtendimentosPorProfissionalService.CabecalhoCsv.TakeLast(2)
            .Should().Equal("Tipo de atendimento", "Classificação (infertilidade)");
        var csv = AtendimentosPorProfissionalService.LinhasCsv(relatorio);
        csv[0].TakeLast(2).Should().Equal("Infertilidade", "Geriatria");
        csv[4].TakeLast(2).Should().Equal("Suplementação para gestante", "");
        AtendimentosPorProfissionalService.ResumoDasContagens(relatorio.PorGuiaInterna).Should().Be("Geriatria 2 · Psiquiatria 1");
        AtendimentosPorProfissionalService.Pdf(relatorio, null, "Clínica").Should().NotBeEmpty();
    }

    [Fact]
    public async Task Sem_consulta_no_periodo_os_quadros_novos_ficam_vazios()
    {
        var p = await PacienteAsync();
        var ag = await _agenda.AgendarAsync(p.Id, Segunda, ModalidadeAtendimento.BsvApenas, null, profissionalId: _medica, operador: "recepcao");
        await _agenda.ConfirmarPresencaAsync(ag.Id, operador: "recepcao");
        _db.ChangeTracker.Clear();

        var repo = new ClinicaRepositorio(_db);
        var relatorio = await new AtendimentosPorProfissionalService(repo, new PrecoConvenioService(repo))
            .GerarAsync(DateOnly.FromDateTime(Segunda), DateOnly.FromDateTime(Segunda));

        relatorio.Quantidade.Should().Be(1);
        relatorio.PorTipo.Should().BeEmpty("BSV não é consulta: não tem tipo de atendimento");
        relatorio.PorGuiaInterna.Should().BeEmpty();
    }

    // ==================== o faturamento ====================

    [Fact]
    public async Task No_painel_do_faturamento_a_guia_pendente_diz_o_TIPO_do_atendimento_e_nunca_a_guia_interna()
    {
        // O selo que o faturista lê antes da baixa é o tipo ("Infertilidade"). A guia interna é
        // controle da agenda e do relatório: a linha de pendência nem a carrega.
        await new EspecialidadeCatalogoService(new ClinicaRepositorio(_db)).RecarregarCacheAsync();
        var p = await PacienteAsync();
        var horario = await ConsultaDoTipoAsync(p.Id, Segunda, "Infertilidade", "Geriatria");
        await _agenda.ConfirmarPresencaAsync(horario.Id, operador: "recepcao");
        _db.ChangeTracker.Clear();

        var pendencias = await new PendenciaService(new ClinicaRepositorio(_db))
            .PendenciasDoPacienteAsync(p.Id, DateOnly.FromDateTime(Segunda.AddDays(1)));

        var linha = pendencias.Single();
        linha.TipoDeAtendimento.Should().Be("Infertilidade");
        linha.Especialidade.Should().BeNull("o tipo novo não está no enum — por isso a linha lê o catálogo");
        typeof(PendenciaCodigo).GetProperties().Select(x => x.Name)
            .Should().NotContain(n => n.Contains("GuiaInterna") || n.Contains("InfertilidadeGuia"));
    }

    // ==================== a premissa ====================

    [Fact]
    public async Task A_marca_e_so_classificacao_interna_as_guias_geradas_sao_as_mesmas()
    {
        // A direção: "isso não vai para o convênio". O que o sistema gera para a operadora
        // (os códigos do atendimento) não pode depender desta marca — é este teste que quebra
        // se alguém um dia a ligar à regra de guia.
        var com = await PacienteAsync("Com a marca");
        var sem = await PacienteAsync("Sem a marca");
        var marcada = await ConsultaAsync(com.Id, Segunda, "Psiquiatria");
        var comum = await ConsultaAsync(sem.Id, Segunda.AddHours(1), null);

        var guiasDaMarcada = (await _agenda.ConfirmarPresencaAsync(marcada.Id, operador: "recepcao")).Atendimento;
        var guiasDaComum = (await _agenda.ConfirmarPresencaAsync(comum.Id, operador: "recepcao")).Atendimento;

        guiasDaMarcada.Codigos.Select(c => (c.Tipo, c.Status))
            .Should().BeEquivalentTo(guiasDaComum.Codigos.Select(c => (c.Tipo, c.Status)));
        guiasDaMarcada.EspecialidadeConsultaCodigo.Should().Be(guiasDaComum.EspecialidadeConsultaCodigo)
            .And.Be("Geriatria", "a especialidade do atendimento é a da consulta, não a da guia interna");
    }
}

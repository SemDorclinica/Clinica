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
/// O ATENDIMENTO DE CASAL (dez/2026, desenho do casal v2.3, fatia 1). O pedido da direção: o marido com ficha
/// própria no mesmo horário da esposa, e o casal pagando UMA vez. O que estes testes prendem: os dois horários
/// andam juntos (marcar, chegar, cancelar, faltar, remarcar), a entrada é única e fica na titular, o parceiro não
/// aparece como "particular sem dinheiro", e o que mexe num só é recusado até a fatia 2. Dados fictícios.
/// </summary>
public class CasalTests : IDisposable
{
    private const string Particular = "Particular";
    private const string Infertilidade = "Infertilidade";
    private const string Gineco = "Ginecologia";
    private readonly SqliteConnection _conn;
    private readonly ClinicaDbContext _db;
    private readonly ClinicaRepositorio _repo;
    private readonly AgendaService _agenda;
    private readonly CasalService _casal;
    private readonly int _medica;
    private static readonly DateTime Hora = new(2026, 12, 15, 10, 0, 0);

    public CasalTests()
    {
        _conn = new SqliteConnection("DataSource=:memory:"); _conn.Open();
        _db = new ClinicaDbContext(new DbContextOptionsBuilder<ClinicaDbContext>().UseSqlite(_conn).Options);
        _db.Database.EnsureCreated();
        var medica = new Profissional { Nome = "Dra. Fictícia", AgendaProtegida = true };
        _db.Profissionais.Add(medica); _db.SaveChanges(); _medica = medica.Id;
        _repo = new ClinicaRepositorio(_db);
        _agenda = new AgendaService(_repo, new AtendimentoService(_repo));
        _casal = new CasalService(_repo, _agenda);
        CatalogoConvenios.Atualizar(
        [
            new EntradaConvenio(Particular, "Particular", Convenio.Personalizado, true,
                new ConfiguracaoRegraGenerica(), FormatoNumeroGuia.SemValidacao, GeraGuia: false)
        ]);
        new PrecoParticularService(_repo).SalvarAsync(new PrecoParticular
        {
            ModalidadeCodigo = nameof(ModalidadeAtendimento.Consulta), EspecialidadeCodigo = Infertilidade, Valor = 700m
        }).GetAwaiter().GetResult();
    }

    public void Dispose()
    {
        CatalogoConvenios.Atualizar([]);
        _db.Dispose(); _conn.Dispose();
        GC.SuppressFinalize(this);
    }

    private async Task<int> PacienteAsync(string nome, Sexo sexo)
    {
        var p = new Paciente { Nome = nome, Convenio = Convenio.Personalizado, ConvenioCodigo = Particular, Sexo = sexo };
        _db.Pacientes.Add(p); await _db.SaveChangesAsync(); return p.Id;
    }

    private async Task<ResultadoDoCasal> CasalAsync(DateTime? quando = null)
    {
        var talita = await PacienteAsync("Talita dos Santos", Sexo.Feminino);
        var marcos = await PacienteAsync("Marcos Fictício", Sexo.Masculino);
        return await _casal.MarcarAsync(talita, quando ?? Hora, Infertilidade, new ParceiroDoCasal(marcos, InfertilidadeGuiaDe: Gineco),
            _medica, "recepcao", infertilidadeGuiaDe: Gineco);
    }

    private List<LancamentoFinanceiro> Entradas()
        => _db.Lancamentos.AsNoTracking().Where(l => l.Tipo == TipoLancamento.Entrada && l.Status != StatusLancamento.Cancelado).ToList();

    private List<Agendamento> Horarios() => _db.Agendamentos.AsNoTracking().OrderBy(a => a.Id).ToList();

    // ==================== a regra pura ====================

    [Fact]
    public void Cada_um_paga_a_metade_do_preco_na_sua_cobranca_e_o_centavo_impar_fica_na_titular()
    {
        CasalNaAgenda.ValorDoCasal(700m, 700m).Should().Be(700m, "350 + 350");
        CasalNaAgenda.ValorDoCasal(null, 700m).Should().Be(350m, "ela pelo plano (só a guia), ele particular");
        CasalNaAgenda.ValorDoCasal(700m, null).Should().Be(350m);
        CasalNaAgenda.ValorDoCasal(500m, 700m).Should().Be(600m, "o casal misto do dono: 250 + 350");
        CasalNaAgenda.ParteDaTitular(700.01m).Should().Be(350.01m);
        CasalNaAgenda.ParteDoParceiro(700.01m).Should().Be(350.00m);
        CasalNaAgenda.ValorDoCasal(null, null).Should().Be(0m);
    }

    [Fact]
    public void O_casal_conta_uma_vez_na_agenda_e_os_rotulos_dizem_quem_paga()
    {
        var a = new Agendamento { Id = 1, CasalId = "c1", DuracaoMinutos = 40 };
        var b = new Agendamento { Id = 2, CasalId = "c1", DuracaoMinutos = 40 };
        var c = new Agendamento { Id = 3, DuracaoMinutos = 30 };
        CasalNaAgenda.Consultas([a, b, c]).Should().Be(2);
        CasalNaAgenda.MinutosOcupados([a, b, c]).Should().Be(70);
        CasalNaAgenda.Rotulo("Talita dos Santos", "Marcos Fictício").Should().Be("Talita dos Santos + Marcos");
        CasalNaAgenda.AvisoDeDiferenca(350m, 700m).Should().Contain("Devolva a diferença");
        CasalNaAgenda.AvisoDeDiferenca(700m, 700m).Should().BeNull();
        CasalNaAgenda.DescricaoDaEntrada(new string('x', 190), "Talita", "Marcos").Length.Should().BeLessThanOrEqualTo(CasalNaAgenda.TetoDaDescricao);
    }

    // ==================== marcar ====================

    [Fact]
    public async Task Marcar_em_casal_grava_dois_horarios_no_mesmo_casal_e_o_par_nao_conflita_com_ele_mesmo()
    {
        var r = await CasalAsync();
        _db.ChangeTracker.Clear();

        var hs = Horarios();
        hs.Should().HaveCount(2);
        hs.Select(h => h.CasalId).Distinct().Should().ContainSingle().Which.Should().NotBeNull();
        hs.Single(h => h.Id == r.Titular.Id).CasalTitular.Should().BeTrue();
        hs.Single(h => h.Id == r.Parceiro.Id).CasalTitular.Should().BeFalse();
        hs.Should().OnlyContain(h => h.DataHora == Hora && h.ProfissionalId == _medica && h.InfertilidadeGuiaDe == Gineco);

        // Agenda protegida: o par passou; um terceiro paciente no mesmo horário continua impedido.
        var outra = await PacienteAsync("Outra Fictícia", Sexo.Feminino);
        await FluentActions.Awaiting(() => _agenda.AgendarAsync(outra, Hora, ModalidadeAtendimento.Consulta, null,
                especialidadeConsultaCodigo: Gineco, profissionalId: _medica))
            .Should().ThrowAsync<InvalidOperationException>().WithMessage("*Agenda protegida*");
    }

    [Fact]
    public async Task Marcar_em_casal_e_tudo_ou_nada_e_recusa_o_que_nao_e_casal()
    {
        var talita = await PacienteAsync("Talita dos Santos", Sexo.Feminino);
        var marcos = await PacienteAsync("Marcos Fictício", Sexo.Masculino);

        await FluentActions.Awaiting(() => _casal.MarcarAsync(talita, Hora, Infertilidade,
                new ParceiroDoCasal(marcos, InfertilidadeGuiaDe: "Endocrinologia"), _medica, "recepcao", infertilidadeGuiaDe: Gineco))
            .Should().ThrowAsync<InvalidOperationException>("a guia do parceiro é inválida");
        _db.ChangeTracker.Clear();
        Horarios().Should().BeEmpty("a titular não fica marcada sozinha quando o parceiro é recusado");

        await FluentActions.Awaiting(() => _casal.MarcarAsync(talita, Hora, Gineco, new ParceiroDoCasal(marcos), _medica, "recepcao"))
            .Should().ThrowAsync<InvalidOperationException>().WithMessage(CasalNaAgenda.RecusaTipo);
        await FluentActions.Awaiting(() => _casal.MarcarAsync(talita, Hora, Infertilidade, new ParceiroDoCasal(talita), _medica, "recepcao",
                infertilidadeGuiaDe: Gineco))
            .Should().ThrowAsync<InvalidOperationException>().WithMessage(CasalNaAgenda.RecusaMesmaFicha);
    }

    [Fact]
    public async Task Formar_o_casal_deixa_um_evento_na_trilha_de_cada_ficha()
    {
        var r = await CasalAsync();
        _db.ChangeTracker.Clear();
        var eventos = _db.Auditoria.AsNoTracking().Where(e => e.Acao == "CasalFormado").ToList();
        eventos.Select(e => e.PacienteId).Should().BeEquivalentTo([r.Titular.PacienteId, r.Parceiro.PacienteId]);
        eventos.Should().OnlyContain(e => e.Detalhe!.Contains("Talita dos Santos + Marcos") && e.Operador == "recepcao");
    }

    // ==================== o dia ====================

    [Fact]
    public async Task Chegou_cancelar_e_falta_valem_para_os_dois()
    {
        var r = await CasalAsync();
        await _agenda.RegistrarChegadaAsync(r.Titular.Id, "recepcao");
        _db.ChangeTracker.Clear();
        Horarios().Should().OnlyContain(h => h.ChegadaEm != null);

        await _agenda.CancelarAsync(r.Parceiro.Id, "recepcao");
        _db.ChangeTracker.Clear();
        Horarios().Should().OnlyContain(h => h.Status == StatusAgendamento.Cancelado);

        var outro = await CasalAsync(Hora.AddDays(1));
        await _agenda.MarcarFaltaAsync(outro.Titular.Id, "recepcao");
        _db.ChangeTracker.Clear();
        _db.Agendamentos.AsNoTracking().Where(a => a.CasalId == outro.Titular.CasalId)
            .Should().OnlyContain(h => h.Status == StatusAgendamento.Faltou);
    }

    [Fact]
    public async Task Remarcar_move_os_dois_juntos_e_trocar_a_forma_de_um_so_e_recusado()
    {
        var r = await CasalAsync();
        var nova = Hora.AddDays(2).AddHours(1);
        await _agenda.RemarcarAsync(r.Titular.Id, nova, null, operador: "recepcao");
        _db.ChangeTracker.Clear();
        Horarios().Should().OnlyContain(h => h.DataHora == nova && h.CasalId == r.Titular.CasalId);

        await FluentActions.Awaiting(() => _agenda.DefinirParticularAsync(r.Parceiro.Id, true, "recepcao"))
            .Should().ThrowAsync<InvalidOperationException>().WithMessage(CasalNaAgenda.RecusaSoUm);
        await FluentActions.Awaiting(() => _agenda.RemarcarAsync(r.Parceiro.Id, nova, null, operador: "recepcao", particular: true))
            .Should().ThrowAsync<InvalidOperationException>().WithMessage(CasalNaAgenda.RecusaSoUm);
    }

    // ==================== o dinheiro ====================

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task O_casal_paga_uma_vez_na_titular_em_qualquer_ordem_de_lancamento(bool titularPrimeiro)
    {
        var r = await CasalAsync();
        var (primeiro, segundo) = titularPrimeiro ? (r.Titular.Id, r.Parceiro.Id) : (r.Parceiro.Id, r.Titular.Id);
        await _agenda.ConfirmarPresencaAsync(primeiro, default, "medica");
        await _agenda.ConfirmarPresencaAsync(segundo, default, "medica");
        _db.ChangeTracker.Clear();

        var hs = Horarios();
        var daTitular = hs.Single(h => h.Id == r.Titular.Id).AtendimentoId!.Value;
        var doParceiro = hs.Single(h => h.Id == r.Parceiro.Id).AtendimentoId!.Value;

        var entrada = Entradas().Should().ContainSingle().Subject;
        entrada.Valor.Should().Be(700m, "350 + 350, numa entrada só");
        entrada.AtendimentoId.Should().Be(daTitular);
        entrada.Descricao.Should().Contain("casal: Talita dos Santos + Marcos");
        _db.Atendimentos.AsNoTracking().Single(a => a.Id == doParceiro).CasalTitularAtendimentoId.Should().Be(daTitular);

        var semDinheiro = await _repo.SessoesParticularesSemReceitaAsync(DateOnly.FromDateTime(Hora), DateOnly.FromDateTime(Hora));
        semDinheiro.Should().BeEmpty("o parceiro não é sessão particular sem receita: o dinheiro está na titular");
    }

    [Fact]
    public async Task Casal_misto_ela_particular_ele_pelo_plano_paga_a_metade_dela()
    {
        CatalogoConvenios.Atualizar(
        [
            new EntradaConvenio(Particular, "Particular", Convenio.Personalizado, true,
                new ConfiguracaoRegraGenerica(), FormatoNumeroGuia.SemValidacao, GeraGuia: false),
            new EntradaConvenio("Plano", "Plano Fictício", Convenio.Personalizado, true,
                new ConfiguracaoRegraGenerica(), FormatoNumeroGuia.SemValidacao, GeraGuia: true)
        ]);
        var talita = await PacienteAsync("Talita dos Santos", Sexo.Feminino);
        var marcos = new Paciente { Nome = "Marcos Fictício", Convenio = Convenio.Personalizado, ConvenioCodigo = "Plano", Sexo = Sexo.Masculino };
        _db.Pacientes.Add(marcos); await _db.SaveChangesAsync();

        var r = await _casal.MarcarAsync(talita, Hora, Infertilidade, new ParceiroDoCasal(marcos.Id, InfertilidadeGuiaDe: Gineco),
            _medica, "recepcao", infertilidadeGuiaDe: Gineco);
        await _agenda.ConfirmarPresencaAsync(r.Titular.Id, default, "medica");
        await _agenda.ConfirmarPresencaAsync(r.Parceiro.Id, default, "medica");
        _db.ChangeTracker.Clear();

        Entradas().Should().ContainSingle().Which.Valor.Should().Be(350m, "0 (plano) + 350");
    }

    [Fact]
    public async Task Pagar_ao_marcar_so_no_horario_da_titular()
    {
        var r = await CasalAsync();
        var pagamentos = new PagamentoNaMarcacaoService(_repo, new FinanceiroService(_repo));
        await FluentActions.Awaiting(() => pagamentos.ReceberAsync(r.Parceiro.Id,
                new PagamentoNaMarcacao(700m, FormaPagamento.Pix), "recepcao"))
            .Should().ThrowAsync<InvalidOperationException>().WithMessage("O pagamento do casal fica no horário de Talita.");
    }

    [Fact]
    public async Task Estornar_um_so_e_recusado_e_desfazer_o_casal_e_a_saida()
    {
        var r = await CasalAsync();
        await _agenda.ConfirmarPresencaAsync(r.Titular.Id, default, "medica");
        await _agenda.ConfirmarPresencaAsync(r.Parceiro.Id, default, "medica");
        _db.ChangeTracker.Clear();
        var doParceiro = Horarios().Single(h => h.Id == r.Parceiro.Id).AtendimentoId!.Value;

        var estorno = new EstornoAtendimentoService(_repo);
        (await estorno.PreverAsync(doParceiro)).Impedimento.Should().Be(CasalNaAgenda.RecusaSoUm);

        var avisos = await _casal.DesfazerAsync(r.Parceiro.Id, "recepcao");
        _db.ChangeTracker.Clear();
        avisos.Should().ContainSingle().Which.Should().Contain("Marcos");
        Horarios().Should().OnlyContain(h => h.CasalId == null && h.CasalTitular == null);
        _db.Atendimentos.AsNoTracking().Single(a => a.Id == doParceiro).CasalTitularAtendimentoId.Should().BeNull();
        (await estorno.PreverAsync(doParceiro)).Impedimento.Should().BeNull();
        _db.Auditoria.AsNoTracking().Count(e => e.Acao == "CasalDesfeito").Should().Be(2);
    }

    [Fact]
    public async Task Acrescentar_o_parceiro_depois_do_atendimento_nao_cria_entrada_nova()
    {
        var talita = await PacienteAsync("Talita dos Santos", Sexo.Feminino);
        var marcos = await PacienteAsync("Marcos Fictício", Sexo.Masculino);
        var ag = await _agenda.AgendarAsync(talita, Hora, ModalidadeAtendimento.Consulta, null,
            especialidadeConsultaCodigo: Infertilidade, profissionalId: _medica, infertilidadeGuiaDe: Gineco);
        await _agenda.ConfirmarPresencaAsync(ag.Id, default, "medica");

        var r = await _casal.AcrescentarParceiroAsync(ag.Id, new ParceiroDoCasal(marcos, InfertilidadeGuiaDe: Gineco), "recepcao");
        _db.ChangeTracker.Clear();

        r.Avisos.Should().NotContain(a => a.Contains("diferença"), "700 sozinha = 350 + 350 em casal");
        Horarios().Should().HaveCount(2).And.OnlyContain(h => h.Status == StatusAgendamento.Realizado && h.CasalId != null);
        Entradas().Should().ContainSingle().Which.Valor.Should().Be(700m);
    }

    [Fact]
    public async Task Juntar_dois_horarios_que_ja_pagaram_e_recusado()
    {
        var talita = await PacienteAsync("Talita dos Santos", Sexo.Feminino);
        var marcos = await PacienteAsync("Marcos Fictício", Sexo.Masculino);
        var a = await _agenda.AgendarAsync(talita, Hora, ModalidadeAtendimento.Consulta, null,
            especialidadeConsultaCodigo: Infertilidade, profissionalId: _medica, infertilidadeGuiaDe: Gineco);
        var b = await _agenda.AgendarAsync(marcos, Hora.AddMinutes(40), ModalidadeAtendimento.Consulta, null,
            especialidadeConsultaCodigo: Infertilidade, profissionalId: _medica, infertilidadeGuiaDe: Gineco);
        await _agenda.ConfirmarPresencaAsync(a.Id, default, "medica");
        await _agenda.ConfirmarPresencaAsync(b.Id, default, "medica");

        await FluentActions.Awaiting(() => _casal.JuntarAsync(a.Id, b.Id, "recepcao"))
            .Should().ThrowAsync<InvalidOperationException>().WithMessage("Marcos já tem R$*no caixa*");
    }

    [Fact]
    public async Task Juntar_dois_horarios_soltos_forma_o_casal()
    {
        var talita = await PacienteAsync("Talita dos Santos", Sexo.Feminino);
        var marcos = await PacienteAsync("Marcos Fictício", Sexo.Masculino);
        var a = await _agenda.AgendarAsync(talita, Hora, ModalidadeAtendimento.Consulta, null,
            especialidadeConsultaCodigo: Infertilidade, profissionalId: _medica, infertilidadeGuiaDe: Gineco);
        var b = await _agenda.AgendarAsync(marcos, Hora.AddMinutes(40), ModalidadeAtendimento.Consulta, null,
            especialidadeConsultaCodigo: Infertilidade, profissionalId: _medica, infertilidadeGuiaDe: Gineco);

        var r = await _casal.JuntarAsync(a.Id, b.Id, "recepcao");
        _db.ChangeTracker.Clear();
        r.Titular.Id.Should().Be(a.Id);
        Horarios().Select(h => h.CasalId).Distinct().Should().ContainSingle().Which.Should().NotBeNull();
    }
}

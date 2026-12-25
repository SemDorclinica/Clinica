using Clinica.Application.Formatacao;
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
/// aparece como "particular sem dinheiro". Fatia 2: o "só um" (falta, cancelar, remarcar, forma, estorno) separa a
/// pessoa do casal e o dinheiro segue quem fica, sem mudar de valor; o recibo do casal. Dados fictícios.
/// </summary>
[Collection(ColecaoDiagnostico.Nome)]
public class CasalTests : IDisposable
{
    private readonly bool _semLogin = SessaoSemLogin.Zerar();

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
    // Falta só de horário que JÁ aconteceu (RegraDaFalta, homologação 11/12: R15-B1). Os testes que
    // marcam falta ou "só um compareceu" usam um dia passado; os demais seguem com a data fixa.
    private static readonly DateTime Passado = DateTime.Today.AddDays(-7).AddHours(10);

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
    public void A_linha_do_parceiro_mostra_o_telefone_com_mascara_mesmo_de_ficha_antiga_sem_ela()
    {
        var semMascara = new Paciente { Nome = "Beto Ficticio", Telefone = "22999990002", Convenio = Convenio.UnimedPadrao };
        CasalNaTela.LinhaDoParceiro(semMascara, particular: true).Should().Be($"(22) 99999-0002 · {FormaDeAtendimentoNaTela.RotuloParticular}");

        var semTelefone = new Paciente { Nome = "Beto Ficticio", Convenio = Convenio.UnimedPadrao };
        CasalNaTela.LinhaDoParceiro(semTelefone, particular: true).Should().Be(FormaDeAtendimentoNaTela.RotuloParticular);
    }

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
    public async Task Postgres_casal_com_agenda_protegida_e_marcado_e_um_terceiro_no_intervalo_continua_recusado()
    {
        // A médica destes testes tem AgendaProtegida ligada: no Postgres o gatilho CK_Agenda_Protegida recusava o
        // segundo horário do casal (bateria da Jade no Postgres, 08/12). O par do mesmo casal não conflita entre si.
        var r = await CasalAsync();
        Horarios().Count(h => h.CasalId == r.Titular.CasalId && h.Status == StatusAgendamento.Agendado).Should().Be(2);
        if (!BancoDosTestes.NoPostgres) return; // o gatilho só existe no Postgres (migration real)

        // Gravado direto, sem passar pela conferência do serviço: quem recusa é o banco.
        foreach (var casal in new string?[] { null, "outro-casal-ficticio" })
        {
            var terceiro = await PacienteAsync($"Pessoa Terceira {casal ?? "sozinha"}", Sexo.Feminino);
            _db.Add(new Agendamento { PacienteId = terceiro, ProfissionalId = _medica, DataHora = Hora, DuracaoMinutos = 40,
                Status = StatusAgendamento.Agendado, CasalId = casal, CasalTitular = casal is null ? null : true });
            var gravar = () => _repo.SalvarAsync();
            await gravar.Should().ThrowAsync<InvalidOperationException>().WithMessage("*já tem atendimento*");
        }
        Horarios().Count(h => h.Status == StatusAgendamento.Agendado).Should().Be(2);
    }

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

        var outro = await CasalAsync(Passado);
        await _agenda.MarcarFaltaAsync(outro.Titular.Id, "recepcao");
        _db.ChangeTracker.Clear();
        _db.Agendamentos.AsNoTracking().Where(a => a.CasalId == outro.Titular.CasalId)
            .Should().OnlyContain(h => h.Status == StatusAgendamento.Faltou);
    }

    [Fact]
    public async Task Remarcar_move_os_dois_juntos_e_trocar_a_forma_de_um_so_troca_so_aquele_horario()
    {
        var r = await CasalAsync();
        var nova = Hora.AddDays(2).AddHours(1);
        await _agenda.RemarcarAsync(r.Titular.Id, nova, null, operador: "recepcao");
        _db.ChangeTracker.Clear();
        Horarios().Should().OnlyContain(h => h.DataHora == nova && h.CasalId == r.Titular.CasalId);

        await _agenda.DefinirParticularAsync(r.Parceiro.Id, true, "recepcao");
        _db.ChangeTracker.Clear();
        var hs = Horarios();
        hs.Single(h => h.Id == r.Parceiro.Id).Particular.Should().BeTrue();
        hs.Single(h => h.Id == r.Titular.Id).Particular.Should().BeFalse("só aquele horário muda");
        hs.Should().OnlyContain(h => h.CasalId == r.Titular.CasalId, "o casal continua");
    }

    [Fact]
    public async Task Trocar_a_forma_de_um_no_casal_misto_ja_pago_avisa_a_diferenca_sem_mexer_no_dinheiro()
    {
        var (r, _) = await CasalMistoAsync();
        await new PagamentoNaMarcacaoService(_repo, new FinanceiroService(_repo))
            .ReceberAsync(r.Titular.Id, new PagamentoNaMarcacao(350m, FormaPagamento.Pix), "recepcao");

        var avisos = await _agenda.DefinirParticularAsync(r.Parceiro.Id, true, "recepcao");

        avisos.Should().Contain(a => a.Contains("O casal passa a custar R$ 700,00") && a.Contains("Cobre a diferença"));
        _db.ChangeTracker.Clear();
        Entradas().Should().ContainSingle().Which.Valor.Should().Be(350m, "o dinheiro nunca muda sozinho");
    }

    private async Task<(ResultadoDoCasal Casal, int Marcos)> CasalMistoAsync()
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
        return (r, marcos.Id);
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

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Fechar_a_sessao_do_casal_mostra_a_divisao_e_grava_a_forma_na_entrada_unica(bool pelaTitular)
    {
        // Bateria leiga da homologação (dez/2026): o "Fechar sessão" do casal propunha o total sem dizer que era
        // casal e pedia a forma (PIX) sem gravá-la. Sessão no passado: pagamento futuro não é "pago agora".
        var r = await CasalAsync(DateTime.Today.AddDays(-7).AddHours(10));
        await _agenda.ConfirmarPresencaAsync(r.Titular.Id, default, "medica");
        await _agenda.ConfirmarPresencaAsync(r.Parceiro.Id, default, "medica");
        _db.ChangeTracker.Clear();
        var entrada = Entradas().Should().ContainSingle().Subject;

        var financeiro = new FinanceiroService(_repo);
        var fechamento = new FechamentoSessaoService(_repo, _agenda, new PacoteService(_repo), new EstoqueService(_repo),
            financeiro, new PrecoParticularService(_repo), new ContasService(_repo));
        var horario = pelaTitular ? r.Titular.Id : r.Parceiro.Id;

        var proposta = await fechamento.PrepararAsync(horario);
        proposta.EntradaSemForma.Should().Be(new EntradaSemFormaNoCaixa(entrada.Id, 700m),
            "o parceiro não tem entrada própria: a do casal está na titular");
        proposta.SugereLancamento.Should().BeFalse("o casal já está no caixa; cobrar de novo seria cobrar duas vezes");
        proposta.PartesDoCasal.Should().Equal(350m, 350m);
        FechamentoSessaoNaTela.RotuloDoCasal(proposta).Should().Be("Casal · 350,00 + 350,00");

        var resultado = await fechamento.ConcluirAsync(new DecisaoFechamento(horario, GerarLancamento: true, Valor: 700m,
            Forma: FormaPagamento.Pix, DataPagamento: DateOnly.FromDateTime(DateTime.Today)), "recepcao");
        resultado.Avisos.Should().BeEmpty();
        _db.ChangeTracker.Clear();
        var gravada = Entradas().Should().ContainSingle("a forma entra na entrada do casal, sem uma segunda").Subject;
        gravada.Id.Should().Be(entrada.Id);
        gravada.FormaPagamento.Should().Be(FormaPagamento.Pix);
        gravada.Valor.Should().Be(700m);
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
    public async Task Pagar_ao_marcar_no_parceiro_registra_no_horario_da_titular_uma_vez_so()
    {
        var r = await CasalAsync();
        var pagamentos = new PagamentoNaMarcacaoService(_repo, new FinanceiroService(_repo));
        var entrada = await pagamentos.ReceberAsync(r.Parceiro.Id, new PagamentoNaMarcacao(700m, FormaPagamento.Pix), "recepcao");

        entrada.AgendamentoId.Should().Be(r.Titular.Id);
        entrada.PacienteId.Should().Be(r.Titular.PacienteId);
        await FluentActions.Awaiting(() => pagamentos.ReceberAsync(r.Titular.Id,
                new PagamentoNaMarcacao(700m, FormaPagamento.Pix), "recepcao"))
            .Should().ThrowAsync<InvalidOperationException>().WithMessage("*já tem pagamento*");
        CasalNaTela.AvisoNaEdicao("Talita dos Santos", ehTitular: false, "Talita dos Santos")
            .Should().EndWith("o que você receber aqui é registrado lá.");
    }

    private async Task<(int DaTitular, int DoParceiro)> LancarOsDoisAsync(ResultadoDoCasal r)
    {
        await _agenda.ConfirmarPresencaAsync(r.Titular.Id, default, "medica");
        await _agenda.ConfirmarPresencaAsync(r.Parceiro.Id, default, "medica");
        _db.ChangeTracker.Clear();
        var hs = Horarios();
        return (hs.Single(h => h.Id == r.Titular.Id).AtendimentoId!.Value, hs.Single(h => h.Id == r.Parceiro.Id).AtendimentoId!.Value);
    }

    [Fact]
    public async Task Desfazer_o_casal_depois_de_atendidos_avisa_quem_fica_sem_entrada()
    {
        var r = await CasalAsync();
        var (_, doParceiro) = await LancarOsDoisAsync(r);

        var avisos = await _casal.DesfazerAsync(r.Parceiro.Id, "recepcao");
        _db.ChangeTracker.Clear();
        avisos.Should().ContainSingle().Which.Should().Contain("Marcos");
        Horarios().Should().OnlyContain(h => h.CasalId == null && h.CasalTitular == null);
        _db.Atendimentos.AsNoTracking().Single(a => a.Id == doParceiro).CasalTitularAtendimentoId.Should().BeNull();
        _db.Auditoria.AsNoTracking().Count(e => e.Acao == "CasalDesfeito").Should().Be(2);
    }

    // ==================== o "só um" (fatia 2) ====================

    [Fact]
    public async Task Estornar_o_parceiro_desfaz_o_casal_e_o_dinheiro_fica_na_titular()
    {
        var r = await CasalAsync();
        var (daTitular, doParceiro) = await LancarOsDoisAsync(r);
        var estorno = new EstornoAtendimentoService(_repo, financeiro: new FinanceiroService(_repo));

        var previa = await estorno.PreverAsync(doParceiro);
        previa.Pode.Should().BeTrue();
        previa.Casal!.EhTitular.Should().BeFalse();
        previa.Casal.Pergunta.Should().BeFalse("no parceiro não há o que perguntar");
        previa.Casal.FraseSoUm.Should().Be("A consulta de Marcos é desfeita. Os R$ 700,00 continuam com Talita: a consulta individual custa o mesmo.");

        var resultado = await estorno.EstornarAsync(doParceiro, new DecisaoDeEstorno("lançado por engano", DesfazerCaixa: true), "recepcao");
        _db.ChangeTracker.Clear();

        resultado.Avisos.Should().Contain(previa.Casal.FraseSoUm);
        _db.Atendimentos.AsNoTracking().Single(a => a.Id == doParceiro).EstornadoEm.Should().NotBeNull();
        _db.Atendimentos.AsNoTracking().Single(a => a.Id == daTitular).EstornadoEm.Should().BeNull();
        Horarios().Should().OnlyContain(h => h.CasalId == null);
        Entradas().Should().ContainSingle().Which.AtendimentoId.Should().Be(daTitular, "o dinheiro fica com quem foi atendida");
        _db.Auditoria.AsNoTracking().Count(e => e.Acao == "CasalDesfeito").Should().Be(2);
    }

    [Fact]
    public async Task Estornar_so_a_titular_passa_a_entrada_ao_parceiro_sem_cancelar_nada()
    {
        var r = await CasalAsync();
        var (daTitular, doParceiro) = await LancarOsDoisAsync(r);
        var estorno = new EstornoAtendimentoService(_repo, financeiro: new FinanceiroService(_repo));

        var previa = await estorno.PreverAsync(daTitular);
        previa.Casal!.Pergunta.Should().BeTrue();
        previa.Casal.FraseSoUm.Should().Be("A consulta de Talita é desfeita. Os R$ 700,00 passam para Marcos: a consulta individual custa o mesmo.");
        previa.Casal.FraseCasalInteiro.Should().Be("Desfaz a consulta de Talita e Marcos.");
        EstornoNaTela.FraseDoCasal(previa, casalInteiro: true, desfazerCaixa: true)
            .Should().Be("Desfaz a consulta de Talita e Marcos. Os R$ 700,00 saem do caixa.");
        EstornoNaTela.Horario(previa, casalInteiro: true).Should().StartWith("Os horários de Talita e Marcos voltam");
        EstornoNaTela.OfereceCaixa(previa, casalInteiro: false).Should().BeFalse("o dinheiro passa ao parceiro");
        EstornoNaTela.OfereceCaixa(previa, casalInteiro: true).Should().BeTrue();

        // Mesmo marcando o caixa, o "só ela" não cancela entrada nenhuma.
        await estorno.EstornarAsync(daTitular, new DecisaoDeEstorno("engano", DesfazerCaixa: true), "recepcao");
        _db.ChangeTracker.Clear();

        _db.Atendimentos.AsNoTracking().Single(a => a.Id == daTitular).EstornadoEm.Should().NotBeNull();
        _db.Atendimentos.AsNoTracking().Single(a => a.Id == doParceiro).EstornadoEm.Should().BeNull();
        var entrada = Entradas().Should().ContainSingle().Subject;
        entrada.AtendimentoId.Should().Be(doParceiro);
        entrada.Valor.Should().Be(700m);
        Horarios().Should().OnlyContain(h => h.CasalId == null);
        _db.Auditoria.AsNoTracking().Count(e => e.Acao == "CasalTitularTrocada").Should().Be(2);
        var semDinheiro = await _repo.SessoesParticularesSemReceitaAsync(DateOnly.FromDateTime(Hora), DateOnly.FromDateTime(Hora));
        semDinheiro.Should().BeEmpty("Marcos tem a entrada agora");
    }

    [Fact]
    public async Task Estornar_so_a_titular_passa_a_cobranca_para_a_ficha_do_parceiro()
    {
        // Bateria da Jade (08/12): a entrada mudava de horário, mas continuava na FICHA da titular — em Pagamentos
        // Luana seguia com os R$ 700,00 e Diego aparecia com "Nenhuma cobrança registrada".
        var r = await CasalAsync();
        var (daTitular, _) = await LancarOsDoisAsync(r);
        var estorno = new EstornoAtendimentoService(_repo, financeiro: new FinanceiroService(_repo));
        await estorno.EstornarAsync(daTitular, new DecisaoDeEstorno("engano"), "recepcao");
        _db.ChangeTracker.Clear();

        var doParceiro = await _repo.CobrancasDoPacienteAsync(r.Parceiro.PacienteId);
        var daFicha = doParceiro.Should().ContainSingle(l => l.Tipo == TipoLancamento.Entrada && l.Status != StatusLancamento.Cancelado).Subject;
        daFicha.Valor.Should().Be(700m);
        daFicha.Descricao.Should().Contain("Marcos Fictício").And.Contain("casal: Marcos Fictício + Talita")
            .And.NotContain("Talita dos Santos)");
        (await _repo.CobrancasDoPacienteAsync(r.Titular.PacienteId))
            .Should().NotContain(l => l.Tipo == TipoLancamento.Entrada && l.Status != StatusLancamento.Cancelado);
    }

    [Fact]
    public void A_descricao_da_entrada_troca_quem_paga_quando_a_titular_muda()
    {
        var antes = CasalNaAgenda.DescricaoDaEntrada("Sessão de 08/12 — Consulta (Luana Ferraz Couto)", "Luana Ferraz Couto", "Diego Couto Ramos");
        CasalNaAgenda.DescricaoAposTrocaDeTitular(antes, "Luana Ferraz Couto", "Diego Couto Ramos")
            .Should().Be("Sessão de 08/12 — Consulta (Diego Couto Ramos) — casal: Diego Couto Ramos + Luana");
    }

    [Fact]
    public async Task Estornar_o_casal_inteiro_estorna_os_dois_e_cancela_a_entrada_marcada()
    {
        var r = await CasalAsync();
        var (daTitular, doParceiro) = await LancarOsDoisAsync(r);
        var estorno = new EstornoAtendimentoService(_repo, financeiro: new FinanceiroService(_repo));

        var resultado = await estorno.EstornarAsync(daTitular,
            new DecisaoDeEstorno("casal lançado no dia errado", DesfazerCaixa: true, CasalInteiro: true), "recepcao");
        _db.ChangeTracker.Clear();

        resultado.CaixaDesfeito.Should().BeTrue();
        resultado.Avisos.Should().Contain("Desfaz a consulta de Talita e Marcos. Os R$ 700,00 saem do caixa.",
            "o recado final repete o que a janela prometeu sobre o caixa");
        _db.Atendimentos.AsNoTracking().Where(a => a.Id == daTitular || a.Id == doParceiro)
            .Should().OnlyContain(a => a.EstornadoEm != null);
        Entradas().Should().BeEmpty();
        Horarios().Should().OnlyContain(h => h.Status == StatusAgendamento.Agendado && h.CasalId == r.Titular.CasalId,
            "os dois voltam a estar marcados, ainda em casal");
    }

    [Fact]
    public async Task Trocar_a_titular_e_recusado_com_a_entrada_num_repasse_fechado()
    {
        var r = await CasalAsync();
        var (daTitular, _) = await LancarOsDoisAsync(r);
        _db.RepassesFechamentos.Add(new RepasseFechamento
        {
            ProfissionalId = _medica, Competencia = new DateOnly(2026, 12, 1), RecebidosAte = new DateOnly(2026, 12, 31),
            ProfissionalNome = "Dra. Fictícia", ConferidoPor = "financeiro",
            Itens = [new ItemRepasse { AtendimentoId = daTitular, Origem = OrigemItemRepasse.Particular, Chave = $"P:{daTitular}",
                PacienteNome = "Talita dos Santos", Descricao = "Consulta" }]
        });
        await _db.SaveChangesAsync();
        _db.ChangeTracker.Clear();

        var previa = await new EstornoAtendimentoService(_repo).PreverAsync(daTitular);
        previa.Casal!.ImpedimentoSoUm.Should().Be("A consulta de Talita já entrou num repasse fechado. Estorne o repasse antes, ou estorne a entrada.");
        EstornoNaTela.PodeEstornar(previa, "engano", temPermissao: true, casalInteiro: false).Should().BeFalse();
        await FluentActions.Awaiting(() => _casal.TrocarTitularAsync(r.Titular.Id, "recepcao"))
            .Should().ThrowAsync<InvalidOperationException>().WithMessage("*repasse fechado*");
    }

    [Fact]
    public async Task So_um_compareceu_faltou_a_titular_o_pagamento_passa_ao_parceiro()
    {
        var r = await CasalAsync(Passado);
        await new PagamentoNaMarcacaoService(_repo, new FinanceiroService(_repo))
            .ReceberAsync(r.Titular.Id, new PagamentoNaMarcacao(700m, FormaPagamento.Pix), "recepcao");
        _db.ChangeTracker.Clear();

        var avisos = await _casal.SoUmCompareceuAsync(r.Titular.Id, "recepcao");
        _db.ChangeTracker.Clear();

        avisos.Should().Contain(CasalNaAgenda.SoUmFicou("Marcos Fictício", "Talita dos Santos"));
        var hs = Horarios();
        hs.Single(h => h.Id == r.Titular.Id).Status.Should().Be(StatusAgendamento.Faltou);
        hs.Single(h => h.Id == r.Parceiro.Id).Status.Should().Be(StatusAgendamento.Agendado);
        hs.Should().OnlyContain(h => h.CasalId == null);
        Entradas().Should().ContainSingle().Which.AgendamentoId.Should().Be(r.Parceiro.Id);
        var trilha = _db.Auditoria.AsNoTracking().Select(e => e.Acao).ToList();
        trilha.Count(a => a == "CasalSoUmCompareceu").Should().Be(2, "um evento por ficha");
        trilha.Should().Contain("CasalTitularTrocada").And.Contain("CasalDesfeito");

        // E o parceiro, lançado sozinho, leva a entrada que veio da titular: nada de entrada nova.
        await _agenda.ConfirmarPresencaAsync(r.Parceiro.Id, default, "medica");
        _db.ChangeTracker.Clear();
        Entradas().Should().ContainSingle().Which.Valor.Should().Be(700m);
    }

    [Fact]
    public async Task So_um_compareceu_faltou_o_parceiro_e_cancelar_so_um()
    {
        var r = await CasalAsync(Passado);
        await _casal.SoUmCompareceuAsync(r.Parceiro.Id, "recepcao");
        _db.ChangeTracker.Clear();
        var hs = Horarios();
        hs.Single(h => h.Id == r.Parceiro.Id).Status.Should().Be(StatusAgendamento.Faltou);
        hs.Single(h => h.Id == r.Titular.Id).Status.Should().Be(StatusAgendamento.Agendado);
        _db.Auditoria.AsNoTracking().Count(e => e.Acao == "CasalTitularTrocada").Should().Be(0);

        var outro = await CasalAsync(Passado.AddDays(1));
        await _casal.CancelarSoUmAsync(outro.Parceiro.Id, "pediu para remarcar depois", "recepcao");
        _db.ChangeTracker.Clear();
        _db.Agendamentos.AsNoTracking().Single(a => a.Id == outro.Parceiro.Id).Status.Should().Be(StatusAgendamento.Cancelado);
        _db.Agendamentos.AsNoTracking().Single(a => a.Id == outro.Titular.Id).Should().Match<Agendamento>(a =>
            a.Status == StatusAgendamento.Agendado && a.CasalId == null);
    }

    [Fact]
    public async Task Foi_falta_na_conciliacao_com_o_parceiro_atendido_e_o_so_um_compareceu()
    {
        var r = await CasalAsync(Passado);
        await new PagamentoNaMarcacaoService(_repo, new FinanceiroService(_repo))
            .ReceberAsync(r.Titular.Id, new PagamentoNaMarcacao(700m, FormaPagamento.Pix), "recepcao");
        await _agenda.ConfirmarPresencaAsync(r.Parceiro.Id, default, "medica");
        _db.ChangeTracker.Clear();
        var doParceiro = Horarios().Single(h => h.Id == r.Parceiro.Id).AtendimentoId!.Value;

        await _agenda.MarcarFaltaAsync(r.Titular.Id, "recepcao");
        _db.ChangeTracker.Clear();

        var hs = Horarios();
        hs.Single(h => h.Id == r.Titular.Id).Status.Should().Be(StatusAgendamento.Faltou);
        hs.Single(h => h.Id == r.Parceiro.Id).Status.Should().Be(StatusAgendamento.Realizado);
        hs.Should().OnlyContain(h => h.CasalId == null);
        Entradas().Should().ContainSingle().Which.AtendimentoId.Should().Be(doParceiro, "o dinheiro vai com quem foi atendido");
        _db.Auditoria.AsNoTracking().Count(e => e.Acao == "CasalSoUmCompareceu").Should().Be(2);
    }

    [Fact]
    public void As_perguntas_do_so_um_dizem_quem_fica_quem_sai_e_o_pagamento_em_tres_linhas()
    {
        CasalNaTela.PerguntaSoVeio("Talita dos Santos", "Marcos Fictício")
            .Should().Be("Falta só para Marcos.\nTalita fica no horário, sem casal.\nPagamento: fica com Talita.");
        CasalNaTela.PerguntaCancelarSo("Talita dos Santos", "Marcos Fictício", "15:00–15:40")
            .Should().Be("Talita sai (15:00–15:40).\nMarcos fica, sem casal.\nPagamento: fica com Marcos.");
        CasalNaTela.PerguntaRemarcarSo("Talita dos Santos", "Marcos Fictício")
            .Should().Be("Talita vai para outra data.\nMarcos fica neste horário, sem casal.\nPagamento: fica com Marcos.\nSe desistir, nada muda.");
        CasalNaTela.CobrancaDoCasal(CasalNaTela.NomesCurtos("Luana Ferraz Couto", "Diego Couto Ramos"))
            .Should().Be("Consulta de casal · Luana e Diego");
        CasalNaTela.CobrancaDoCasalDetalhe(new DateTime(2026, 12, 8, 14, 0, 0)).Should().Be("Sessão 08/12/2026 às 14:00");
        PagamentosNaTela.Situacao(new LancamentoFinanceiro { Status = StatusLancamento.Realizado, DataPagamento = new DateOnly(2026, 12, 8) },
            new DateOnly(2026, 12, 8)).Should().Be("Recebido em 08/12/2026", "sem forma, nada de \"·\" solto");
    }

    [Fact]
    public async Task So_um_e_recusado_em_quem_ja_foi_atendido()
    {
        var r = await CasalAsync();
        await _agenda.ConfirmarPresencaAsync(r.Titular.Id, default, "medica");
        _db.ChangeTracker.Clear();
        await FluentActions.Awaiting(() => _casal.CancelarSoUmAsync(r.Titular.Id, null, "recepcao"))
            .Should().ThrowAsync<InvalidOperationException>().WithMessage("*estorne o atendimento*");
    }

    [Fact]
    public async Task Remarcar_so_um_move_so_ele_e_a_entrada_fica_com_quem_fica()
    {
        var r = await CasalAsync();
        await new PagamentoNaMarcacaoService(_repo, new FinanceiroService(_repo))
            .ReceberAsync(r.Titular.Id, new PagamentoNaMarcacao(700m, FormaPagamento.Pix), "recepcao");
        _db.ChangeTracker.Clear();
        var nova = Hora.AddDays(3);

        var (movido, avisos) = await _casal.RemarcarSoUmAsync(r.Titular.Id, nova, "recepcao");
        _db.ChangeTracker.Clear();

        movido.DataHora.Should().Be(nova);
        avisos.Should().Contain(a => a.Contains("Marcos segue com o horário"));
        var hs = Horarios();
        hs.Single(h => h.Id == r.Titular.Id).DataHora.Should().Be(nova);
        hs.Single(h => h.Id == r.Parceiro.Id).DataHora.Should().Be(Hora);
        hs.Should().OnlyContain(h => h.CasalId == null);
        Entradas().Should().ContainSingle().Which.AgendamentoId.Should().Be(r.Parceiro.Id);
    }

    [Fact]
    public async Task D27_a_cobranca_do_casal_diz_o_horario_e_a_ficha_do_parceiro_diz_onde_ela_esta()
    {
        var r = await CasalAsync();
        await LancarOsDoisAsync(r);
        var entrada = Entradas().Single();
        var documentos = new DocumentoFinanceiroService(_repo);

        var (nomes, sessao) = (await documentos.EntradasDeCasalComHorarioAsync([entrada]))[entrada.Id];
        nomes.Should().Be("Talita e Marcos");
        CasalNaTela.CobrancaDoCasalDetalhe(sessao).Should().Be("Sessão 15/12/2026 às 10:00");

        (await documentos.CasaisCobradosNaFichaDaTitularAsync(r.Parceiro.PacienteId)).Should().ContainSingle()
            .Which.Should().Be("A consulta de casal de 15/12/2026 às 10:00 é cobrada na ficha de Talita dos Santos: "
                               + "escolha essa ficha para receber ou emitir o recibo.");
        (await documentos.CasaisCobradosNaFichaDaTitularAsync(r.Titular.PacienteId)).Should().BeEmpty();
    }

    // ==================== o recibo (fatia 2, §3.9) ====================

    [Fact]
    public async Task O_recibo_do_casal_tem_uma_linha_por_pessoa_no_nome_de_quem_pagou()
    {
        var r = await CasalAsync();
        await LancarOsDoisAsync(r);
        var entrada = Entradas().Single();
        var documentos = new DocumentoFinanceiroService(_repo);

        (await documentos.EntradasDeCasalAsync([entrada])).Should().ContainKey(entrada.Id).WhoseValue.Should().Be("Talita e Marcos");
        var recibo = await documentos.EmitirReciboDoLancamentoAsync(entrada.Id, operador: "recepcao");

        recibo.PacienteId.Should().Be(r.Titular.PacienteId);
        recibo.Itens.Select(i => (i.Descricao, i.ValorUnitario)).Should().Equal(
            ("Consulta de casal — Talita dos Santos", 350m), ("Consulta de casal — Marcos Fictício", 350m));
        await FluentActions.Awaiting(() => documentos.EmitirRecibosDeCadaUmAsync(entrada.Id, "recepcao"))
            .Should().ThrowAsync<InvalidOperationException>().WithMessage($"*{recibo.Numero}*cancele antes*Documentos*O que já saiu*");
    }

    [Fact]
    public async Task Recibo_de_cada_um_sao_dois_recibos_da_mesma_entrada_e_o_cancelamento_leva_os_dois()
    {
        var r = await CasalAsync();
        await LancarOsDoisAsync(r);
        var entrada = Entradas().Single();
        var documentos = new DocumentoFinanceiroService(_repo);

        var dois = await documentos.EmitirRecibosDeCadaUmAsync(entrada.Id, "recepcao");
        dois.Select(d => (d.PacienteId, d.ValorTotal)).Should().Equal((r.Titular.PacienteId, 350m), (r.Parceiro.PacienteId, 350m));
        (await documentos.EmitirRecibosDeCadaUmAsync(entrada.Id, "recepcao")).Select(d => d.Id)
            .Should().Equal(dois.Select(d => d.Id), "a segunda vez devolve os mesmos");
        (await documentos.EmitirReciboDoLancamentoAsync(entrada.Id)).Id.Should().Be(dois[0].Id, "a segunda via é a de quem pagou");

        await new FinanceiroService(_repo).CancelarAsync(entrada.Id, "pagamento devolvido", "financeiro");
        _db.ChangeTracker.Clear();
        _db.DocumentosFinanceiros.AsNoTracking().Where(d => d.LancamentoFinanceiroId == entrada.Id)
            .Should().HaveCount(2).And.OnlyContain(d => d.CanceladoEm != null);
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

    // ==================== as telas (fatia 1b) ====================

    [Fact]
    public void O_quadro_do_total_diz_quanto_em_nome_de_quem_e_quem_vai_pelo_convenio()
    {
        var particular = CasalNaTela.Resumo(true, "Cecília Moura Brandão", "Rafael Teles Brandão", true, true, 700m);
        particular.Rotulo.Should().Be("Casal · particular");
        particular.Destaque.Should().Be("R$ 700,00");
        particular.Partes.Should().Be("350,00 + 350,00");
        particular.Consequencia.Should().Be(
            "Ao marcar: nada no caixa ainda. Quando a sessão for concluída, 1 lançamento de R$ 700,00 em nome de Cecília.");

        CasalNaTela.Resumo(false, "Cecília", "Rafael", true, true, 700m).Consequencia
            .Should().StartWith("Ao lançar: 1 lançamento de R$ 700,00 em nome de Cecília, agora.");

        // Titular pelo plano e parceiro particular: o parceiro paga a SUA metade no próprio atendimento (até a fatia 4).
        var misto = CasalNaTela.Resumo(true, "Cecília", "Rafael", false, true, 700m);
        misto.Rotulo.Should().Be("Casal misto");
        misto.Total.Should().Be(350m);
        misto.Consequencia.Should().Contain("em nome de Rafael").And.Contain("Cecília vai pelo convênio.");

        var plano = CasalNaTela.Resumo(true, "Cecília", "Rafael", false, false, 700m);
        plano.Destaque.Should().Be("pelo convênio");
        plano.Consequencia.Should().Be("Ao marcar: nada no caixa. Os dois vão pelo convênio.");
        foreach (var r in new[] { particular, misto, plano })
            (r.Destaque + " " + r.Consequencia).Should().NotContainEquivalentOf("guia");

        CasalNaTela.Resumo(true, "Cecília", "Rafael", true, true, null).Consequencia
            .Should().Contain("não está na tabela", "sem preço não se promete valor no caixa");
        // No horário novo com o "Recebido agora" ligado, o dinheiro entra na marcação: a frase não diz "nada no caixa".
        CasalNaTela.Resumo(true, "Cecília", "Rafael", true, true, 700m, recebidoAgora: true).Consequencia
            .Should().Be("Ao marcar: o valor recebido no balcão entra no caixa agora, no horário de Cecília.");
    }

    [Fact]
    public void Os_textos_do_QA_do_Design_nomes_curtos_janela_e_avisos()
    {
        CasalNaTela.NomesCurtos("Cecília Moura Brandão", "Rafael Teles Brandão").Should().Be("Cecília e Rafael Brandão");
        CasalNaTela.NomesCurtos("Talita dos Santos Prado", "Marcos Prado Lima").Should().Be("Talita e Marcos");
        // O sucesso usa a MESMA forma do resumo (QA do Design).
        CasalNaTela.Desfecho(false, new DateTime(2026, 12, 8, 16, 30, 0), "Cecília Moura Brandão", "Rafael Teles Brandão")
            .Should().StartWith("Casal lançado: Cecília e Rafael Brandão.");
        CasalNaTela.SubtituloDaJanela("15:00–15:40", "Marcos Prado Lima").Should().Be("15:00–15:40 · Com Marcos Prado Lima · mesmo horário");
        CasalNaTela.SubtituloDaJanela("15:00–15:40", null).Should().Be("15:00–15:40");

        // Um aviso de particular só, dizendo a quem vale; o resto fica, sem repetição.
        var renovacao = AtendimentoService.PrefixoRenovacao + " a consulta vale 30 dias.";
        CasalNaTela.AvisosDoCasal([AtendimentoService.AvisoParticular, renovacao, AtendimentoService.AvisoParticular],
                "Cecília Moura Brandão", "Rafael Teles Brandão", true, true)
            .Should().Equal("Atendimento particular para os dois: não vai ao convênio. O registro das sessões fica; o pagamento é no caixa, ou sai do pacote quando o paciente tem um.", renovacao);
        CasalNaTela.AvisosDoCasal([AtendimentoService.AvisoParticular], "Cecília", "Rafael Teles", false, true).Single()
            .Should().StartWith("Atendimento particular para Rafael:");
        AtendimentoDoBalcaoNaTela.TomDoAviso(renovacao).Should().Be("tom-info");
        AtendimentoDoBalcaoNaTela.TomDoAviso(AtendimentoService.AvisoParticular).Should().Be("tom-aviso");
        // "Editar o horário" de um horário de casal (bateria da Jade): diz com quem e, no parceiro, que não se recebe ali.
        CasalNaTela.AvisoNaEdicao("Talita dos Santos Prado", ehTitular: false, "Talita dos Santos Prado")
            .Should().Contain("Horário de casal com Talita dos Santos Prado").And.Contain("no horário de Talita: o que você receber aqui é registrado lá");
        CasalNaTela.AvisoNaEdicao("Marcos Prado Lima", ehTitular: true, "Talita dos Santos Prado")
            .Should().Contain("fica neste horário");
    }

    [Fact]
    public void A_forma_do_parceiro_segue_a_titular_quando_ele_tem_plano_e_e_particular_sem_plano()
    {
        CatalogoConvenios.Atualizar(
        [
            new EntradaConvenio(Particular, "Particular", Convenio.Personalizado, true,
                new ConfiguracaoRegraGenerica(), FormatoNumeroGuia.SemValidacao, GeraGuia: false),
            new EntradaConvenio("PlanoFicticio", "Plano Fictício", Convenio.Personalizado, true,
                new ConfiguracaoRegraGenerica(), FormatoNumeroGuia.SemValidacao)
        ]);
        var comPlano = new Paciente { Nome = "Rafael", Convenio = Convenio.Personalizado, ConvenioCodigo = "PlanoFicticio" };
        var semPlano = new Paciente { Nome = "Rafael", Convenio = Convenio.Personalizado, ConvenioCodigo = Particular };

        CasalNaTela.FormaInicialDoParceiro(comPlano, titularParticular: false).Should().BeFalse();
        CasalNaTela.FormaInicialDoParceiro(comPlano, titularParticular: true).Should().BeTrue();
        CasalNaTela.ParceiroEhParticular(semPlano, escolheuParticular: false).Should().BeTrue("ficha sem plano é sempre particular");
        CasalNaTela.RotuloDaGuia(true, true).Should().Be(CasalNaTela.ClassificarComo);
        CasalNaTela.RotuloDaGuia(false, true).Should().Be(CasalNaTela.ClassificarComo, "pelo plano também não se fala de guia");
        CasalNaTela.DicaDaGuia(false, true, "Amil").Should().NotContainEquivalentOf("guia");
    }

    [Fact]
    public void O_que_falta_no_casal_vem_depois_da_especialidade_e_antes_da_hora()
    {
        FaltasDoCasal Casal(bool semParceiro = false, bool titularSemGuia = false, bool parceiroSemGuia = false, bool parceiroParticular = true)
            => new(semParceiro, "Cecília Moura Brandão", true, titularSemGuia, semParceiro ? null : "Rafael Teles Brandão",
                parceiroParticular, parceiroSemGuia);

        AtendimentoDoBalcaoNaTela.OQueFalta(true, false, true, false, false, horaValida: false, false, false, false,
                casal: Casal(semParceiro: true))!.Onde.Should().Be(OndeFalta.Casal);
        // O que falta é CLASSIFICAR, no particular e pelo plano (dez/2026).
        var soRafael = AtendimentoDoBalcaoNaTela.OQueFalta(true, false, true, false, false, true, false, false, false,
            casal: Casal(parceiroSemGuia: true))!;
        soRafael.Botao.Should().Be("Falta: classificar Rafael");
        soRafael.Mensagem.Should().Contain("Rafael").And.Contain("Classificar como");
        AtendimentoDoBalcaoNaTela.OQueFalta(true, false, true, false, false, true, false, false, false,
            casal: Casal(parceiroSemGuia: true, parceiroParticular: false))!.Botao.Should().Be("Falta: classificar Rafael");
        // No casal o botão diz TODAS as faltas, na ordem da tela; a frase do clique é a da primeira.
        var duas = AtendimentoDoBalcaoNaTela.OQueFalta(false, false, true, false, false, true, semProfissional: true, false, false,
            casal: Casal(parceiroSemGuia: true))!;
        duas.Botao.Should().Be("Falta: classificar\u00A0Rafael · quem\u00A0atende", "cada item não quebra no meio");
        duas.Onde.Should().Be(OndeFalta.Casal);
        // Fora do casal continua a primeira só (MarcarHorarioOQueFaltaTests).
        AtendimentoDoBalcaoNaTela.OQueFalta(false, false, true, false, false, false, true, false, false)!.Botao
            .Should().Be("Falta: a hora da sessão");
        AtendimentoDoBalcaoNaTela.OQueFalta(true, false, true, false, false, true, false, false, false).Should().BeNull();
    }

    [Fact]
    public async Task O_selo_diz_com_quem_e_a_dica_diz_onde_fica_o_pagamento()
    {
        var r = await CasalAsync();
        _db.ChangeTracker.Clear();
        var dois = _db.Agendamentos.AsNoTracking().Include(a => a.Paciente).ToList();
        var titular = dois.Single(a => a.Id == r.Titular.Id);
        var parceiro = dois.Single(a => a.Id == r.Parceiro.Id);

        CasalNaAgenda.Selo(titular, dois).Should().Be("Casal com Marcos");
        CasalNaAgenda.Selo(parceiro, dois).Should().Be("Casal com Talita");
        CasalNaAgenda.DicaDoSelo(parceiro, dois).Should().Contain("no horário de Talita");
        CasalNaAgenda.Selo(titular, null).Should().Be("Casal", "sem o par lido, o selo não inventa nome");
        CasalNaAgenda.Selo(new Agendamento(), dois).Should().BeNull();
    }

    [Fact]
    public async Task A_janela_le_o_par_e_os_horarios_que_podem_ser_juntados()
    {
        var talita = await PacienteAsync("Talita dos Santos", Sexo.Feminino);
        var marcos = await PacienteAsync("Marcos Fictício", Sexo.Masculino);
        var outra = await PacienteAsync("Outra Fictícia", Sexo.Feminino);
        var a = await _agenda.AgendarAsync(talita, Hora, ModalidadeAtendimento.Consulta, null,
            especialidadeConsultaCodigo: Infertilidade, profissionalId: _medica, infertilidadeGuiaDe: Gineco);
        var b = await _agenda.AgendarAsync(marcos, Hora.AddMinutes(40), ModalidadeAtendimento.Consulta, null,
            especialidadeConsultaCodigo: Infertilidade, profissionalId: _medica, infertilidadeGuiaDe: Gineco);
        var c = await _agenda.AgendarAsync(outra, Hora.AddDays(1), ModalidadeAtendimento.Consulta, null,
            especialidadeConsultaCodigo: Infertilidade, profissionalId: _medica, infertilidadeGuiaDe: Gineco);
        _db.ChangeTracker.Clear();

        var candidatos = await _casal.CandidatosParaJuntarAsync(a.Id);
        candidatos.Select(x => x.Id).Should().BeEquivalentTo([b.Id], "só o mesmo profissional, no mesmo dia, de outra ficha");
        candidatos[0].Paciente!.Nome.Should().Be("Marcos Fictício");
        (await _casal.DoCasalAsync(a.Id)).Should().BeEmpty();

        await _casal.JuntarAsync(a.Id, b.Id, "recepcao");
        _db.ChangeTracker.Clear();
        (await _casal.DoCasalAsync(b.Id)).Select(x => x.Id).Should().Equal(a.Id, b.Id);
        (await _casal.CandidatosParaJuntarAsync(a.Id)).Should().BeEmpty("quem já é casal não junta de novo");
        c.Id.Should().BePositive();
    }

    [Fact]
    public async Task O_comprovante_do_casal_leva_os_dois_nomes()
    {
        var r = await CasalAsync();
        _db.ChangeTracker.Clear();
        var dois = _db.Agendamentos.AsNoTracking().Include(a => a.Paciente).ToList();
        CasalNaAgenda.NomesDoComprovante(dois.Single(a => a.Id == r.Parceiro.Id), dois)
            .Should().Be("Talita dos Santos e Marcos Fictício", "a titular primeiro, mesmo pedido pelo horário do parceiro");
        var bytes = await new AgendaPdfService(_repo, _agenda).ComprovanteAsync(r.Parceiro.Id);
        System.Text.Encoding.ASCII.GetString(bytes, 0, 4).Should().Be("%PDF");
    }

    // ==================== o nome curto do casal (bateria leiga, 08/12/2026) ====================
    // "Só HML veio" duas vezes, "HML e HML", "Casal com HML": com o mesmo primeiro nome nos dois, o rótulo
    // não dizia QUEM. A regra mora em CasalNaAgenda.NomeCurto; os rótulos todos passam por ela.

    [Theory]
    [InlineData("Talita dos Santos", "Marcos Fictício", "Talita")]
    [InlineData("HML Ana Teste", "HML Beto Teste", "HML Ana")]
    [InlineData("HML Beto Teste", "HML Ana Teste", "HML Beto")]
    [InlineData("Maria de Souza", "Maria da Silva", "Maria Souza")]
    [InlineData("Ana Lima", "ana lima souza", "Ana Lima")]
    [InlineData("José Fictício", "Jose Outro", "José Fictício")]
    [InlineData("Ana Lima", "Ana Lima", "Ana Lima")]
    [InlineData("Ana Lima", null, "Ana")]
    [InlineData("  Ana   Lima ", "", "Ana")]
    [InlineData(null, "Ana Lima", "")]
    public void O_nome_curto_diferencia_quem_tem_o_mesmo_primeiro_nome(string? nome, string? doOutro, string esperado)
        => CasalNaAgenda.NomeCurto(nome, doOutro).Should().Be(esperado);

    [Fact]
    public void Os_rotulos_do_casal_com_o_mesmo_primeiro_nome_dizem_quem_e_quem()
    {
        const string ana = "HML Ana Teste", beto = "HML Beto Teste";
        CasalNaTela.RotuloSoVeio(ana, beto).Should().Be("Só HML Ana veio");
        CasalNaTela.RotuloSoVeio(beto, ana).Should().Be("Só HML Beto veio");
        CasalNaTela.RotuloCancelarSo(ana, beto).Should().NotBe(CasalNaTela.RotuloCancelarSo(beto, ana));
        CasalNaAgenda.Rotulo(ana, beto).Should().Be("HML Ana Teste + HML Beto");
        var (a, b) = CasalNaAgenda.NomesCurtos(ana, beto);
        a.Should().NotBe(b);

        var titular = new Agendamento { Id = 1, CasalId = "c1", CasalTitular = true, Paciente = new Paciente { Nome = ana } };
        var parceiro = new Agendamento { Id = 2, CasalId = "c1", CasalTitular = false, Paciente = new Paciente { Nome = beto } };
        CasalNaAgenda.Selo(titular, [titular, parceiro]).Should().Be("Casal com HML Beto");
        CasalNaAgenda.Selo(parceiro, [titular, parceiro]).Should().Be("Casal com HML Ana");

        // Nomes que já diferem no primeiro continuam curtos como antes.
        CasalNaTela.RotuloSoVeio("Talita dos Santos", "Marcos Fictício").Should().Be("Só Talita veio");
    }

    // ==================== a contagem da rodada de confirmações bate com a lista ====================

    [Fact]
    public async Task A_rodada_de_confirmacoes_conta_o_casal_uma_vez_como_a_lista_mostra()
    {
        // Bateria leiga, 08/12: "as 6 sessão(ões) do dia já estavam na rodada" com 5 linhas na lista.
        await CasalAsync();
        var sozinha = await PacienteAsync("Paciente Sozinha Fictícia", Sexo.Feminino);
        await _agenda.AgendarAsync(sozinha, Hora.AddHours(2), ModalidadeAtendimento.Consulta, null,
            especialidadeConsultaCodigo: Infertilidade, profissionalId: _medica, operador: "recepcao", particular: true);
        var dia = DateOnly.FromDateTime(Hora);
        var campanhas = new CampanhaService(_repo);

        var primeira = await campanhas.GerarConfirmacoesAsync(dia);
        var linhas = ConfirmacoesNaTela.Montar(await campanhas.ContatosAsync(TipoContato.ConfirmacaoSessao, null, dia, dia), dia);
        linhas.Should().HaveCount(2, "o casal é uma linha, a paciente sozinha outra");
        primeira.Gerados.Should().Be(linhas.Count);

        var segunda = await campanhas.GerarConfirmacoesAsync(dia);
        segunda.Gerados.Should().Be(0);
        segunda.JaExistiam.Should().Be(linhas.Count);
        ConfirmacoesNaTela.ResultadoDaGeracao(segunda.Gerados, segunda.JaExistiam).Should().Contain("2");
    }

    // ==================== Consultas de convênio não lista particular ====================

    [Fact]
    public void Consultas_de_convenio_nao_lista_paciente_particular()
    {
        var particular = new StatusConsultaPaciente(1, "Particular Fictícia", Convenio.Personalizado, true, null, null, null, false,
            true, NivelUrgencia.Vermelho) { ConvenioCodigo = Particular };
        var unimed = new StatusConsultaPaciente(2, "Unimed Fictícia", Convenio.UnimedPadrao, true, null, null, null, false,
            true, NivelUrgencia.Vermelho) { ConvenioCodigo = "UnimedPadrao" };

        ConsultasNaTela.EhDeConvenio(particular).Should().BeFalse();
        ConsultasNaTela.EhDeConvenio(unimed).Should().BeTrue();
        ConsultasNaTela.Ordenar([particular, unimed]).Select(l => l.Paciente).Should().Equal("Unimed Fictícia");
    }
}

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
/// O CASAL PARTICULAR DA HOMOLOGAÇÃO (dez/2026), reproduzido com dados fictícios: as duas fichas com
/// ConvenioCodigo = "Particular", o horário da TITULAR SEM a marca Particular e o do parceiro COM ela, e o banco SEM
/// a linha "Particular" na tabela de convênios (o catálogo em memória a garante na leitura, como na gestão web).
///
/// Defeito: a Minha agenda do Clínico mostrava a titular com "Lançado na guia de Ginecologia". A leitura leve do dia
/// trazia o paciente só com Id e Nome, então o convênio da ficha virava o enum padrão, que gera guia. E, com o parceiro
/// fechando primeiro, o fechamento da Recepção oferecia cobrar o parceiro sozinho, o que dá duas entradas quando a
/// titular for concluída.
/// </summary>
[Collection(ColecaoDiagnostico.Nome)]
public sealed class TitularParticularSemCatalogoTests : IDisposable
{
    private readonly bool _semLogin = SessaoSemLogin.Zerar();

    private const string Infertilidade = "Infertilidade";
    private const string Gineco = "Ginecologia";
    private readonly SqliteConnection _conn;
    private readonly ClinicaDbContext _db;
    private readonly ClinicaRepositorio _repo;
    private readonly AgendaService _agenda;
    private readonly int _medica;
    private readonly ResultadoDoCasal _casal;
    private static readonly DateTime Hora = DateTime.Today.AddDays(-7).AddHours(10);

    public TitularParticularSemCatalogoTests()
    {
        _conn = new SqliteConnection("DataSource=:memory:"); _conn.Open();
        _db = new ClinicaDbContext(new DbContextOptionsBuilder<ClinicaDbContext>().UseSqlite(_conn).Options);
        _db.Database.EnsureCreated();
        var medica = new Profissional { Nome = "Dra. Fictícia", AgendaProtegida = true };
        _db.Profissionais.Add(medica); _db.SaveChanges(); _medica = medica.Id;
        _repo = new ClinicaRepositorio(_db);
        _agenda = new AgendaService(_repo, new AtendimentoService(_repo));

        // O catálogo como a gestão web o carrega: do BANCO, que não tem a linha "Particular".
        _db.Convenios.Any(c => c.Codigo == ConvenioCadastro.CodigoParticular).Should().BeFalse();
        new ConvenioCatalogoService(_repo).RecarregarCacheAsync().GetAwaiter().GetResult();

        new PrecoParticularService(_repo).SalvarAsync(new PrecoParticular
        {
            ModalidadeCodigo = nameof(ModalidadeAtendimento.Consulta), EspecialidadeCodigo = Infertilidade, Valor = 300m
        }).GetAwaiter().GetResult();

        var ana = Paciente("HML Casal Ana Ficticia", Sexo.Feminino);
        var beto = Paciente("HML Casal Beto Ficticio", Sexo.Masculino);
        _casal = new CasalService(_repo, _agenda).MarcarAsync(ana, Hora, Infertilidade,
            new ParceiroDoCasal(beto, InfertilidadeGuiaDe: Gineco), _medica, "recepcao", infertilidadeGuiaDe: Gineco)
            .GetAwaiter().GetResult();

        // As marcas exatamente como estão na homologação.
        _db.ChangeTracker.Clear();
        _db.Agendamentos.Single(a => a.Id == _casal.Titular.Id).Particular = false;
        _db.Agendamentos.Single(a => a.Id == _casal.Parceiro.Id).Particular = true;
        _db.SaveChanges();
        _db.ChangeTracker.Clear();
    }

    public void Dispose()
    {
        CatalogoConvenios.Atualizar([]);
        _db.Dispose(); _conn.Dispose();
    }

    private int Paciente(string nome, Sexo sexo)
    {
        var p = new Paciente
        {
            Nome = nome, Convenio = Convenio.Personalizado, ConvenioCodigo = ConvenioCadastro.CodigoParticular, Sexo = sexo
        };
        _db.Pacientes.Add(p); _db.SaveChanges(); return p.Id;
    }

    private FechamentoSessaoService Fechamento() => new(_repo, _agenda, new PacoteService(_repo), new EstoqueService(_repo),
        new FinanceiroService(_repo), new PrecoParticularService(_repo), new ContasService(_repo));

    private List<LancamentoFinanceiro> Entradas()
        => _db.Lancamentos.AsNoTracking().Where(l => l.Tipo == TipoLancamento.Entrada && l.Status != StatusLancamento.Cancelado).ToList();

    [Fact]
    public async Task A_minha_agenda_diz_particular_para_a_titular_sem_a_marca_no_horario()
    {
        var dia = await new ConsultorioService(_repo).DoDiaAsync(DateOnly.FromDateTime(Hora), _medica);

        var linhas = dia.Sessoes.ToDictionary(s => s.AgendamentoId, s => MeuDiaNaTela.Linha(s, DateOnly.FromDateTime(Hora)));
        linhas[_casal.Titular.Id].SeloDaInfertilidade.Should().Be("Classificado como Ginecologia",
            "a ficha dela é Particular: a falta da marca no horário não cria guia");
        linhas[_casal.Parceiro.Id].SeloDaInfertilidade.Should().Be("Classificado como Ginecologia");
    }

    [Fact]
    public async Task Titular_fecha_primeiro_a_entrada_do_casal_nasce_nela_e_o_caixa_nao_fala_em_guia()
    {
        await _agenda.ConfirmarPresencaAsync(_casal.Titular.Id, default, "medica");
        _db.ChangeTracker.Clear();
        var entrada = Entradas().Should().ContainSingle().Subject;
        entrada.AgendamentoId.Should().Be(_casal.Titular.Id);
        entrada.Valor.Should().Be(300m, "150 + 150");

        var daTitular = await Fechamento().PrepararAsync(_casal.Titular.Id);
        daTitular.EhParticular.Should().BeTrue();
        FechamentoSessaoNaTela.Resumo(daTitular.TemPacote, false, true, false, daTitular.EhParticular, daTitular.EntradaSemForma is not null)
            .Should().StartWith("Particular · lançado no caixa.");

        await _agenda.ConfirmarPresencaAsync(_casal.Parceiro.Id, default, "medica");
        _db.ChangeTracker.Clear();
        Entradas().Should().ContainSingle("o parceiro não gera entrada própria");
        var doParceiro = await Fechamento().PrepararAsync(_casal.Parceiro.Id);
        doParceiro.EntradaSemForma.Should().Be(new EntradaSemFormaNoCaixa(entrada.Id, 300m));
        doParceiro.CaixaDoCasalNaTitular.Should().BeNull();
        FechamentoSessaoNaTela.RotuloDoCasal(doParceiro).Should().Be("Casal · 150,00 + 150,00");
    }

    [Fact]
    public async Task Parceiro_fecha_primeiro_nao_e_cobrado_sozinho_e_o_casal_paga_uma_vez_na_titular()
    {
        await _agenda.ConfirmarPresencaAsync(_casal.Parceiro.Id, default, "medica");
        _db.ChangeTracker.Clear();
        Entradas().Should().BeEmpty("a entrada do casal nasce na sessão da titular");

        var proposta = await Fechamento().PrepararAsync(_casal.Parceiro.Id);
        proposta.SugereLancamento.Should().BeFalse("cobrar o parceiro agora daria duas entradas");
        proposta.CaixaDoCasalNaTitular.Should().Be(FechamentoSessaoService.CasalPagaNaTitular("HML Casal Ana Ficticia"));
        FechamentoSessaoNaTela.GerarLancamentoInicial(proposta, podeCaixa: true).Should().BeFalse();

        // Mesmo forçando a cobrança, o serviço recusa e não grava.
        var resultado = await Fechamento().ConcluirAsync(new DecisaoFechamento(_casal.Parceiro.Id, GerarLancamento: true,
            Valor: 300m, Forma: FormaPagamento.Pix, DataPagamento: DateOnly.FromDateTime(DateTime.Today)), "recepcao");
        resultado.Avisos.Should().Contain(a => a.Contains("O casal paga uma vez, na sessão de HML Casal Ana Ficticia"));
        _db.ChangeTracker.Clear();
        Entradas().Should().BeEmpty();

        await _agenda.ConfirmarPresencaAsync(_casal.Titular.Id, default, "medica");
        _db.ChangeTracker.Clear();
        var doCasal = Entradas().Should().ContainSingle("o casal paga UMA vez").Subject;
        doCasal.AgendamentoId.Should().Be(_casal.Titular.Id);
        doCasal.Valor.Should().Be(300m);
    }
}

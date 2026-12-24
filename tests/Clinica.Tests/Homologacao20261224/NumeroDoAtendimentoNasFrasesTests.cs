using Clinica.Application.Formatacao;
using Clinica.Application.Modelos;
using Clinica.Application.Servicos;
using Clinica.Domain;
using Clinica.Domain.Entities;
using Clinica.Infrastructure;
using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Clinica.Tests.Homologacao20261224;

/// <summary>
/// D296 (achado ao medir o D293): o aviso depois de estornar um atendimento sem número gravado dizia "Atendimento
/// nº #419 estornado", e a recusa e a trilha, "atendimento nº" seguido de nada. A regra que o título da janela já
/// tinha vale agora em todas as frases: "nº 2026/0042" com número, "#419" sem ele.
/// </summary>
public sealed class NumeroDoAtendimentoNasFrasesTests : IDisposable
{
    private static readonly DateOnly Dia = new(2026, 9, 3);
    private readonly SqliteConnection _conn = new("DataSource=:memory:");
    private readonly ClinicaDbContext _db;
    private readonly AgendaService _agenda;
    private readonly PacoteService _pacotes;
    private readonly FinanceiroService _financeiro;
    private readonly EstoqueService _estoque;
    private readonly EstornoAtendimentoService _estorno;

    public NumeroDoAtendimentoNasFrasesTests()
    {
        _conn.Open();
        _db = new ClinicaDbContext(new DbContextOptionsBuilder<ClinicaDbContext>().UseSqlite(_conn).Options);
        _db.Database.EnsureCreated();
        var repo = new ClinicaRepositorio(_db);
        var parametros = new ParametrosService(repo);
        _agenda = new AgendaService(repo, new AtendimentoService(repo, parametros: parametros), parametros);
        _pacotes = new PacoteService(repo);
        _financeiro = new FinanceiroService(repo);
        _estoque = new EstoqueService(repo);
        _estorno = new EstornoAtendimentoService(repo, _pacotes, _financeiro, _estoque);
    }

    public void Dispose()
    {
        _db.Dispose();
        _conn.Dispose();
    }

    [Theory]
    [InlineData("2026/0042", "2026/0042", "nº 2026/0042")]
    [InlineData(null, "#419", "#419")]
    [InlineData(" ", "#419", "#419")]
    public void As_frases_da_tela_escrevem_o_numero_de_um_jeito_so(string? gravado, string naLista, string escrito)
    {
        var atendimento = new Atendimento { Id = 419, Numero = gravado };
        var previa = new PreviaDoEstorno(419, naLista, "Maria", Dia, "Acupuntura", 1, null, null, null, 0, null, null);
        var sessao = new SessaoLancadaNoDia(419, naLista, "Acupuntura", 1);
        CapaDoDia[] capas = [new(419, naLista, "Acupuntura", "lançado por ana às 09:10", 2, 1)];

        NumeroDoAtendimento.Escrever(atendimento).Should().Be(escrito);
        EstornoNaTela.Titulo(previa).Should().Be($"Estornar o atendimento {escrito}");
        LancamentosNaTela.RecadoDoEstorno(naLista, []).Should().StartWith($"Atendimento {escrito} estornado.");
        ConciliacaoAgendaNaTela.DesfechoLancamento(atendimento, []).Should().StartWith($"Atendimento {escrito} lançado com");
        ConciliacaoAgendaNaTela.DesfechoSubstituicao(sessao, []).Should().Be($"Horário encerrado pela sessão {escrito}.");
        sessao.Resumo.Should().Be($"{escrito} · Acupuntura");
        AgendamentoNaTela.AvisoJaLancado(capas, Dia).Should().StartWith($"Já lançado em 03/09: {escrito} (Acupuntura");
        AtendimentoDoBalcaoNaTela.AvisoJaLancado(capas, Dia).Should().StartWith($"Já lançado em 03/09: {escrito} (Acupuntura");
        AtendimentoDoBalcaoNaTela.AvisoJaLancado(capas, Dia, marcar: true, criaAtendimento: false)
            .Should().StartWith($"Já tem atendimento em 03/09: {escrito} (Acupuntura");

        // Na pergunta, o número abre a linha da lista, com maiúscula; nos dois modos.
        var naLinha = $"\n  • {escrito.Replace("nº", "Nº")}: Acupuntura";
        AtendimentoDoBalcaoNaTela.PerguntaDeRepetido("Maria", capas, Dia, marcar: true, criaAtendimento: false).Should().Contain(naLinha);
        AtendimentoDoBalcaoNaTela.PerguntaDeRepetido("Maria", capas, Dia, marcar: false, criaAtendimento: true).Should().Contain(naLinha);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task O_estorno_escreve_o_numero_certo_na_recusa_e_em_cada_registro(bool comNumero)
    {
        var paciente = await PacienteAsync();
        var (id, escrito) = await SessaoAsync(paciente, 9, comNumero);

        await _financeiro.LancarAsync(Dia, TipoLancamento.Entrada, "Sessão", 120m, pacienteId: paciente, atendimentoId: id);
        var pacote = new PacoteCatalogo { Nome = "10 sessões", SessoesIncluidas = 10, ValidadeDias = 180, Valor = 1000m, Ativo = true };
        _db.PacotesCatalogo.Add(pacote);
        await _db.SaveChangesAsync();
        await _pacotes.VenderAsync(paciente, pacote.Id, Dia);
        await _pacotes.ConsumirPorAtendimentoAsync(paciente, id, Dia, operador: "ana");
        var item = await _estoque.SalvarItemAsync(new ItemEstoque { Nome = "Agulha", Unidade = "un", Ativo = true });
        await _estoque.EntrarAsync(item.Id, 100m, operador: "ana");
        await _estoque.BaixarAsync(item.Id, 8m, id, paciente, operador: "ana");

        var decisao = new DecisaoDeEstorno("Engano", DesfazerCaixa: true, DevolverSessaoDoPacote: true, DevolverInsumoAoEstoque: true);
        await _estorno.EstornarAsync(id, decisao, "ana");
        var recusa = await Assert.ThrowsAsync<InvalidOperationException>(() => _estorno.EstornarAsync(id, decisao, "ana"));

        recusa.Message.Should().StartWith($"O atendimento {escrito} já foi estornado em ");
        (await _db.Auditoria.SingleAsync(e => e.Acao == "AtendimentoEstornado")).Detalhe
            .Should().StartWith($"Atendimento {escrito} (03/09/2026) — ");
        (await _db.ConsumosPacote.SingleAsync()).MotivoCancelamento.Should().Be($"Atendimento {escrito} estornado — Engano");
        (await _db.MovimentosEstoque.Select(m => m.Observacao).ToListAsync())
            .Should().Contain($"Devolução — atendimento {escrito} estornado: Engano");
        (await _db.Lancamentos.SingleAsync(l => l.AtendimentoId == id)).Observacoes
            .Should().Be($"Cancelado: Atendimento {escrito} estornado — Engano");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_conciliacao_escreve_o_numero_certo_nas_recusas_e_no_registro(bool comNumero)
    {
        var paciente = await PacienteAsync();
        var horario = new Agendamento
        {
            PacienteId = paciente, DataHora = Dia.ToDateTime(new TimeOnly(8, 0)), Status = StatusAgendamento.Agendado,
            ModalidadePrevista = ModalidadeAtendimento.Consulta, ModalidadeCodigo = ModalidadeAtendimento.Consulta.ToString()
        };
        _db.Agendamentos.Add(horario);
        await _db.SaveChangesAsync();
        var (doDia, escrito) = await SessaoAsync(paciente, 9, comNumero);
        var (deOutroDia, escritoDeOutroDia) = await SessaoAsync(paciente, 9, comNumero, Dia.AddDays(1));

        var outroDia = await Assert.ThrowsAsync<InvalidOperationException>(() => _agenda.SubstituirPorSessaoAsync(horario.Id, deOutroDia));
        outroDia.Message.Should().StartWith($"A sessão {escritoDeOutroDia} é de 04/09/2026");

        await MarcarEstornoAsync(doDia, DateTime.Now);
        var estornada = await Assert.ThrowsAsync<InvalidOperationException>(() => _agenda.SubstituirPorSessaoAsync(horario.Id, doDia));
        estornada.Message.Should().StartWith($"A sessão {escrito} foi ESTORNADA");

        await MarcarEstornoAsync(doDia, null);
        await _agenda.SubstituirPorSessaoAsync(horario.Id, doDia, "ana");
        (await _db.Auditoria.SingleAsync(e => e.Acao == "AgendamentoSubstituido")).Detalhe
            .Should().Contain($"encerrado pela sessão {escrito} lançada por fora");
    }

    private async Task<int> PacienteAsync()
    {
        var p = new Paciente { Nome = "Severino da Silva", Convenio = Convenio.UnimedIntercambio, Sexo = Sexo.Masculino };
        _db.Pacientes.Add(p);
        await _db.SaveChangesAsync();
        return p.Id;
    }

    /// <summary>Uma sessão lançada de verdade; sem número, é a que perdeu o segundo save ou veio de uma importação.</summary>
    private async Task<(int Id, string Escrito)> SessaoAsync(int paciente, int hora, bool comNumero, DateOnly? dia = null)
    {
        var (_, lancamento) = await _agenda.LancarAvulsoAsync(paciente, (dia ?? Dia).ToDateTime(new TimeOnly(hora, 0)),
            ModalidadeAtendimento.AcupunturaComEletro, null, operador: "ana");
        var atendimento = await _db.Atendimentos.SingleAsync(a => a.Id == lancamento.Atendimento.Id);
        if (!comNumero) atendimento.Numero = null;
        await _db.SaveChangesAsync();
        return (atendimento.Id, comNumero ? $"nº {atendimento.Numero}" : $"#{atendimento.Id}");
    }

    private async Task MarcarEstornoAsync(int id, DateTime? quando)
    {
        (await _db.Atendimentos.SingleAsync(a => a.Id == id)).EstornadoEm = quando;
        await _db.SaveChangesAsync();
    }
}

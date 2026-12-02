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
/// A SENHA OPCIONAL NA CHEGADA (dez/2026, "Guias sem senha"): a senha que o paciente trouxe fica no
/// horário e vira baixa quando a guia nasce — ou na hora, quando a guia já existe. Dados fictícios.
/// </summary>
public sealed class SenhaNaChegadaTests : IDisposable
{
    private const string Operador = "Recepcionista Teste";
    private readonly SqliteConnection _conn;
    private readonly ClinicaDbContext _db;
    private readonly ClinicaRepositorio _repo;
    private readonly AgendaService _agenda;
    private readonly SenhaNaChegadaService _senhas;
    private readonly int _prof;

    public SenhaNaChegadaTests()
    {
        _conn = new SqliteConnection("DataSource=:memory:");
        _conn.Open();
        _db = new ClinicaDbContext(new DbContextOptionsBuilder<ClinicaDbContext>().UseSqlite(_conn).Options);
        _db.Database.EnsureCreated();
        var prof = new Profissional { Nome = "Dra. Ficticia" };
        _db.Profissionais.Add(prof);
        _db.SaveChanges();
        _prof = prof.Id;
        _repo = new ClinicaRepositorio(_db);
        _agenda = new AgendaService(_repo, new AtendimentoService(_repo));
        _senhas = new SenhaNaChegadaService(_repo, new FaturamentoService(_repo));
    }

    public void Dispose()
    {
        _db.Dispose();
        _conn.Dispose();
    }

    private async Task<Agendamento> HorarioAsync(bool particular = false)
    {
        var p = new Paciente { Nome = "Paciente Ficticio", Convenio = Convenio.UnimedIntercambio, Sexo = Sexo.Feminino };
        _db.Pacientes.Add(p);
        await _db.SaveChangesAsync();
        var ag = await _agenda.AgendarAsync(p.Id, DateTime.Today.AddHours(9), ModalidadeAtendimento.AcupunturaComEletro, null, profissionalId: _prof);
        if (particular)
        {
            ag.Particular = true;
            await _db.SaveChangesAsync();
        }
        return ag;
    }

    private async Task<Agendamento> Relido(int id) => await _db.Agendamentos.AsNoTracking().SingleAsync(a => a.Id == id);

    [Fact]
    public async Task A_senha_guardada_vira_baixa_do_1o_codigo_quando_a_guia_nasce_e_sai_do_horario()
    {
        var ag = await HorarioAsync();
        var r = await _senhas.InformarAsync(ag.Id, " 123456 ", Operador);
        r.Desfecho.Should().Be(DesfechoSenhaNaChegada.Guardada);
        (await Relido(ag.Id)).SenhaNaChegada.Should().Be("123456");
        (await _db.Auditoria.CountAsync(a => a.Acao == "SenhaNaChegadaGuardada" && a.Operador == Operador)).Should().Be(1);

        var lancado = await _agenda.ConfirmarPresencaAsync(ag.Id, operador: "Dra. Ficticia");

        lancado.Avisos.Should().Contain("A senha informada na chegada deu baixa em 1 guia(s).");
        var codigos = await _db.Codigos.AsNoTracking().Where(c => c.AtendimentoId == lancado.Atendimento.Id).ToListAsync();
        codigos.Single(c => c.Ordem == OrdemCodigo.Primeiro).NumeroGuiaReal.Should().Be("123456");
        // O 2º código (+24h) tem a senha dele: não recebe a da chegada.
        codigos.Where(c => c.Ordem == OrdemCodigo.Segundo).Should().OnlyContain(c => c.NumeroGuiaReal == null);
        (await Relido(ag.Id)).SenhaNaChegada.Should().BeNull();
        (await _db.Auditoria.CountAsync(a => a.Acao == "BaixaGuia")).Should().Be(1);
    }

    [Fact]
    public async Task Com_a_guia_ja_nascida_a_baixa_e_na_hora_e_sem_o_acesso_de_baixa_a_senha_espera()
    {
        var ag = await HorarioAsync();
        var lancado = await _agenda.ConfirmarPresencaAsync(ag.Id, operador: "Dra. Ficticia");
        // A presença confirmada deixa o horário Realizado; a guia na marcação é o caso de verdade.
        // O que importa aqui: o horário aponta para um atendimento com 1º código em aberto.
        var primeiro = lancado.Atendimento.Codigos.Single(c => c.Ordem == OrdemCodigo.Primeiro);

        var semAcesso = await _senhas.InformarAsync(ag.Id, "777", Operador, baixarAgora: false);
        semAcesso.Desfecho.Should().Be(DesfechoSenhaNaChegada.Guardada);

        var comAcesso = await _senhas.InformarAsync(ag.Id, "888", Operador);
        comAcesso.Desfecho.Should().Be(DesfechoSenhaNaChegada.Baixada);
        comAcesso.GuiasBaixadas.Should().Be(1);
        (await _db.Codigos.AsNoTracking().SingleAsync(c => c.Id == primeiro.Id)).NumeroGuiaReal.Should().Be("888");
        // A baixa tirou a senha que estava esperando.
        (await Relido(ag.Id)).SenhaNaChegada.Should().BeNull();
    }

    [Fact]
    public async Task O_formato_errado_e_recusado_no_balcao_e_em_branco_retira()
    {
        var ag = await HorarioAsync();
        var errado = () => _senhas.InformarAsync(ag.Id, "12O45", Operador);
        (await errado.Should().ThrowAsync<InvalidOperationException>()).WithMessage("*só com números*");
        (await Relido(ag.Id)).SenhaNaChegada.Should().BeNull();

        await _senhas.InformarAsync(ag.Id, "12045", Operador);
        (await _senhas.InformarAsync(ag.Id, "  ", Operador)).Desfecho.Should().Be(DesfechoSenhaNaChegada.Retirada);
        (await Relido(ag.Id)).SenhaNaChegada.Should().BeNull();
        (await _db.Auditoria.CountAsync(a => a.Acao == "SenhaNaChegadaRetirada")).Should().Be(1);

        var semLogin = () => _senhas.InformarAsync(ag.Id, "1", " ");
        await semLogin.Should().ThrowAsync<InvalidOperationException>();
    }

    [Fact]
    public async Task Horario_particular_nao_aceita_senha()
    {
        var ag = await HorarioAsync(particular: true);
        SenhaNaChegadaService.Impedimento(ag).Should().NotBeNull();
        var acao = () => _senhas.InformarAsync(ag.Id, "123", Operador);
        await acao.Should().ThrowAsync<InvalidOperationException>();
    }

    [Fact]
    public async Task A_recusa_da_baixa_nao_derruba_o_lancamento_e_vai_para_a_observacao_da_pendencia()
    {
        var ag = await HorarioAsync();
        // Uma senha que a baixa recusa (guardada por uma versão sem a crítica, ou com o convênio trocado depois).
        var tracked = await _db.Agendamentos.SingleAsync(a => a.Id == ag.Id);
        tracked.SenhaNaChegada = "12O45";
        await _db.SaveChangesAsync();

        var lancado = await _agenda.ConfirmarPresencaAsync(ag.Id, operador: "Dra. Ficticia");

        lancado.Atendimento.Id.Should().BeGreaterThan(0);
        lancado.Avisos.Should().Contain(a => a.Contains("não entrou em 1 guia"));
        var primeiro = await _db.Codigos.AsNoTracking()
            .SingleAsync(c => c.AtendimentoId == lancado.Atendimento.Id && c.Ordem == OrdemCodigo.Primeiro);
        primeiro.Status.Should().Be(StatusCodigo.Aberto);
        primeiro.ObservacaoPendencia.Should().StartWith("Senha da chegada 12O45 não entrou:");
        // Fica guardada para alguém corrigir.
        (await Relido(ag.Id)).SenhaNaChegada.Should().Be("12O45");
    }
}

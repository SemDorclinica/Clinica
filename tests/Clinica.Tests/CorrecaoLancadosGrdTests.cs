using Clinica.Application.Servicos;
using Clinica.Domain;
using Clinica.Domain.Entities;
using Clinica.Infrastructure;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Clinica.Tests;

/// <summary>
/// Correção dos atendimentos lançados por SQL na conferência das GRDs (dez/2026): refeitos pela regra,
/// mantendo baixa e senha. O atendimento de teste nasce como o SQL o gravou — um código baixado, a categoria
/// errada, RealizadoEm 12:00, horário e evolução soltos. Dados FICTÍCIOS.
/// </summary>
public sealed class CorrecaoLancadosGrdTests : IDisposable
{
    private readonly SqliteConnection connection = new("Data Source=:memory:");
    private readonly ClinicaDbContext db;
    private readonly ClinicaRepositorio repo;
    private readonly CorrecaoLancadosGrdService svc;
    private static readonly DateOnly Dia = new(2026, 9, 14);
    private const string Senha = "CO1234567890123";

    public CorrecaoLancadosGrdTests()
    {
        connection.Open();
        db = new(new DbContextOptionsBuilder<ClinicaDbContext>().UseSqlite(connection).Options);
        db.Database.EnsureCreated();
        repo = new ClinicaRepositorio(db);
        svc = new(db, repo, new AtendimentoService(repo));
    }

    public void Dispose() { db.Dispose(); connection.Dispose(); }

    /// <summary>O que o SQL da conferência gravou: atendimento + UM código baixado + a trilha, sem o motor.</summary>
    private async Task<(int Atendimento, int Codigo, int Paciente, int Horario, int Evolucao)> LancadoPorSqlAsync(
        ModalidadeAtendimento modalidade = ModalidadeAtendimento.Consulta, TipoCodigo tipo = TipoCodigo.Consulta, Categoria categoria = Categoria.Vermelha)
    {
        var p = new Paciente { Nome = "Paciente Fictícia GRD", Convenio = Convenio.Amil, ConvenioCodigo = "Amil", Carteirinha = "000111", Categoria = categoria };
        db.Pacientes.Add(p);
        await db.SaveChangesAsync();
        var a = new Atendimento
        {
            PacienteId = p.Id, Data = Dia, Modalidade = modalidade, ModalidadeCodigo = modalidade.ToString(), Categoria = categoria,
            EspecialidadeConsulta = modalidade == ModalidadeAtendimento.Consulta ? Especialidade.Ginecologia : null,
            EspecialidadeConsultaCodigo = modalidade == ModalidadeAtendimento.Consulta ? nameof(Especialidade.Ginecologia) : null,
            LancadoPor = "Servidor (GRD)", LancadoEm = DateTime.Now, RealizadoEm = Dia.ToDateTime(new(12, 0)), Numero = "2026-000001"
        };
        a.Codigos.Add(new CodigoFaturamento
        {
            Tipo = tipo, Ordem = OrdemCodigo.Primeiro, DataPrevistaFaturamento = Dia, FormaObtencao = FormaObtencao.NaoAplica,
            Status = StatusCodigo.Baixado, DataBaixa = new DateOnly(2026, 12, 2), NumeroGuiaReal = Senha, UsuarioBaixa = "Servidor (GRD)"
        });
        db.Atendimentos.Add(a);
        var h = new Agendamento { PacienteId = p.Id, DataHora = Dia.ToDateTime(new(9, 30)), ModalidadePrevista = modalidade, Status = StatusAgendamento.Agendado };
        db.Agendamentos.Add(h);
        await db.SaveChangesAsync();
        var ev = new Evolucao { PacienteId = p.Id, Data = Dia, TextoEvolucao = "Evolução fictícia", CriadoEm = Dia.ToDateTime(new(10, 5)), CriadoPor = "Médica Fictícia" };
        db.Evolucoes.Add(ev);
        db.Auditoria.Add(new EventoAuditoria { Operador = "Servidor (GRD)", Acao = CorrecaoLancadosGrdService.AcaoDoLancamentoPorFora,
            CodigoId = a.Codigos[0].Id, PacienteId = p.Id, Detalhe = "lançado pela GRD (fictício)" });
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        return (a.Id, a.Codigos[0].Id, p.Id, h.Id, ev.Id);
    }

    [Fact]
    public async Task Simular_mostra_a_regra_o_horario_e_a_evolucao_e_nao_grava()
    {
        var x = await LancadoPorSqlAsync();
        Assert.Equal([x.Atendimento], await svc.CandidatosAsync());

        var regra = await new AtendimentoService(repo).PreverParaExistenteAsync(
            await db.Atendimentos.AsNoTracking().Include(a => a.Codigos).SingleAsync(a => a.Id == x.Atendimento));
        db.ChangeTracker.Clear();
        var a = await svc.AnalisarAsync(x.Atendimento);

        Assert.True(a.Pode, a.Recusa);
        Assert.Equal(regra.Categoria, a.CategoriaDaRegra);
        Assert.Equal(Dia.ToDateTime(new(9, 30)), a.RealizadoNovo);
        Assert.Equal(x.Horario, a.HorarioParaLigar);
        Assert.Equal([x.Evolucao], a.EvolucoesParaLigar);
        Assert.Equal(regra.Codigos.Count, a.Codigos.Count(c => c.Acao != "sem par"));
        Assert.Contains(a.Codigos, c => c.Id == x.Codigo && c.Senha == Senha);
        Assert.True(a.MudaAlgo);

        // Nada gravado.
        Assert.Null((await db.Agendamentos.AsNoTracking().SingleAsync()).AtendimentoId);
        Assert.Null((await db.Evolucoes.AsNoTracking().SingleAsync()).AtendimentoId);
        Assert.Equal(Dia.ToDateTime(new(12, 0)), (await db.Atendimentos.AsNoTracking().SingleAsync()).RealizadoEm);
    }

    [Fact]
    public async Task Aplicar_corrige_pela_regra_mantendo_baixa_e_senha_com_trilha_e_rodar_de_novo_nao_muda_nada()
    {
        var x = await LancadoPorSqlAsync();
        var antes = await svc.AnalisarAsync(x.Atendimento);

        var (ok, msg) = await svc.AplicarAsync(x.Atendimento, "Servidor (GRD)");
        Assert.True(ok, msg);

        var a = await db.Atendimentos.AsNoTracking().Include(z => z.Codigos).SingleAsync(z => z.Id == x.Atendimento);
        Assert.Equal(antes.CategoriaDaRegra, a.Categoria);
        Assert.Equal(Dia.ToDateTime(new(9, 30)), a.RealizadoEm);
        var baixado = a.Codigos.Single(c => c.Id == x.Codigo);
        Assert.Equal(StatusCodigo.Baixado, baixado.Status);
        Assert.Equal(Senha, baixado.NumeroGuiaReal);
        Assert.Equal(new DateOnly(2026, 12, 2), baixado.DataBaixa);
        Assert.Equal(antes.Codigos.Count, a.Codigos.Count);
        var h = await db.Agendamentos.AsNoTracking().SingleAsync();
        Assert.Equal(x.Atendimento, h.AtendimentoId);
        Assert.Equal(StatusAgendamento.Realizado, h.Status);
        Assert.Equal(x.Atendimento, (await db.Evolucoes.AsNoTracking().SingleAsync()).AtendimentoId);
        Assert.Equal(1, await db.Auditoria.CountAsync(t => t.Acao == "AtendimentoCorrigidoPeloMotor" && t.Operador == "Servidor (GRD)"));

        var depois = await svc.AnalisarAsync(x.Atendimento);
        Assert.False(depois.MudaAlgo);
        Assert.Equal((true, "Nada a corrigir."), await svc.AplicarAsync(x.Atendimento, "Servidor (GRD)"));
        Assert.Equal(1, await db.Auditoria.CountAsync(t => t.Acao == "AtendimentoCorrigidoPeloMotor"));
    }

    [Fact]
    public async Task Com_outro_atendimento_no_dia_a_evolucao_fica_para_a_pessoa()
    {
        var x = await LancadoPorSqlAsync();
        db.Atendimentos.Add(new Atendimento { PacienteId = x.Paciente, Data = Dia, Modalidade = ModalidadeAtendimento.AcupunturaSimples,
            ModalidadeCodigo = nameof(ModalidadeAtendimento.AcupunturaSimples), Categoria = Categoria.Verde });
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        var a = await svc.AnalisarAsync(x.Atendimento);
        Assert.Empty(a.EvolucoesParaLigar);
        Assert.Contains(a.Avisos, v => v.Contains("outro atendimento no dia"));
    }
}

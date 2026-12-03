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
/// O segundo atendimento IGUAL no mesmo dia é recusado na montagem (dez/2026) — a conferência das
/// GRDs achou dois pacientes com dois atendimentos iguais no mesmo dia, de números seguidos. A
/// pergunta da tela continua; o "sim" dela é o <see cref="RepeticaoDoAtendimento"/>. Dados fictícios.
/// </summary>
public class AtendimentoRepetidoTests : IDisposable
{
    private static readonly DateOnly Dia = new(2026, 10, 5);

    private readonly SqliteConnection _conn;
    private readonly ClinicaDbContext _db;
    private readonly ClinicaRepositorio _repo;

    public AtendimentoRepetidoTests()
    {
        _conn = new SqliteConnection("DataSource=:memory:");
        _conn.Open();
        _db = new ClinicaDbContext(new DbContextOptionsBuilder<ClinicaDbContext>().UseSqlite(_conn).Options);
        _db.Database.EnsureCreated();
        _repo = new ClinicaRepositorio(_db);
    }

    private AtendimentoService Servico => new(_repo);

    [Fact]
    public async Task O_segundo_igual_no_dia_e_recusado_e_nada_e_gravado()
    {
        var paciente = await PacienteAsync();
        await Servico.LancarAsync(paciente, Dia, ModalidadeAtendimento.AcupunturaComEletro);
        var codigosAntes = await _db.Codigos.CountAsync();

        var acao = () => Servico.LancarAsync(paciente, Dia, ModalidadeAtendimento.AcupunturaComEletro);

        var erro = (await acao.Should().ThrowAsync<AtendimentoRepetidoException>()).Which;
        erro.Message.Should().Contain("Paciente Exemplo").And.Contain("05/10/2026").And.Contain("guia em dobro");
        erro.Numeros.Should().ContainSingle();
        (await _db.Atendimentos.CountAsync()).Should().Be(1);
        (await _db.Codigos.CountAsync()).Should().Be(codigosAntes);
    }

    [Fact]
    public async Task Confirmado_pela_tela_o_segundo_passa_e_o_escopo_acaba_no_using()
    {
        var paciente = await PacienteAsync();
        await Servico.LancarAsync(paciente, Dia, ModalidadeAtendimento.AcupunturaSimples);

        using (RepeticaoDoAtendimento.Confirmar())
            await Servico.LancarAsync(paciente, Dia, ModalidadeAtendimento.AcupunturaSimples);

        (await _db.Atendimentos.CountAsync()).Should().Be(2);
        RepeticaoDoAtendimento.Confirmada.Should().BeFalse("o salvo-conduto vale só dentro do using");
        await FluentActions.Awaiting(() => Servico.LancarAsync(paciente, Dia, ModalidadeAtendimento.AcupunturaSimples))
            .Should().ThrowAsync<AtendimentoRepetidoException>();
    }

    [Fact]
    public async Task Outra_modalidade_outro_dia_ou_outro_paciente_nao_sao_repeticao()
    {
        var paciente = await PacienteAsync();
        var outro = await PacienteAsync("Outro Exemplo");
        await Servico.LancarAsync(paciente, Dia, ModalidadeAtendimento.AcupunturaSimples);

        await Servico.LancarAsync(paciente, Dia, ModalidadeAtendimento.BsvApenas);
        await Servico.LancarAsync(paciente, Dia.AddDays(1), ModalidadeAtendimento.AcupunturaSimples);
        await Servico.LancarAsync(outro, Dia, ModalidadeAtendimento.AcupunturaSimples);

        (await _db.Atendimentos.CountAsync()).Should().Be(4);
    }

    [Fact]
    public async Task Consulta_compara_a_especialidade()
    {
        var paciente = await PacienteAsync();
        await Servico.LancarAsync(paciente, Dia, ModalidadeAtendimento.Consulta, especialidadeConsulta: Especialidade.Psiquiatria);

        await Servico.LancarAsync(paciente, Dia, ModalidadeAtendimento.Consulta, especialidadeConsulta: Especialidade.Geriatria);
        await FluentActions.Awaiting(() => Servico.LancarAsync(paciente, Dia, ModalidadeAtendimento.Consulta,
                especialidadeConsulta: Especialidade.Psiquiatria))
            .Should().ThrowAsync<AtendimentoRepetidoException>();
    }

    [Fact]
    public async Task Estornado_ou_sessao_que_caiu_nao_contam()
    {
        var paciente = await PacienteAsync();
        var estornado = await Servico.LancarAsync(paciente, Dia, ModalidadeAtendimento.AcupunturaSimples);
        var a = await _db.Atendimentos.SingleAsync(x => x.Id == estornado.Atendimento.Id);
        a.EstornadoEm = new DateTime(2026, 10, 5, 12, 0, 0);
        await _db.SaveChangesAsync();

        var caiu = await Servico.LancarAsync(paciente, Dia, ModalidadeAtendimento.AcupunturaSimples);
        foreach (var c in await _db.Codigos.Where(c => c.AtendimentoId == caiu.Atendimento.Id).ToListAsync())
        {
            c.Status = StatusCodigo.NaoAplicavel;
            c.ObservacaoPendencia = $"{AtendimentoService.MarcaSuspensao} (falta) em 05/10/2026 — guia suspensa";
        }
        await _db.SaveChangesAsync();
        _db.ChangeTracker.Clear();

        await Servico.LancarAsync(paciente, Dia, ModalidadeAtendimento.AcupunturaSimples);
        (await _db.Atendimentos.CountAsync()).Should().Be(3);
    }

    private async Task<int> PacienteAsync(string nome = "Paciente Exemplo")
    {
        var p = new Paciente { Nome = nome, Convenio = Convenio.UnimedPadrao, Sexo = Sexo.Feminino };
        _db.Add(p);
        await _db.SaveChangesAsync();
        return p.Id;
    }

    public void Dispose()
    {
        _db.Dispose();
        _conn.Dispose();
    }
}

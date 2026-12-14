using System.Data;
using System.Data.Common;
using Clinica.Application.CentroDeComando;
using Clinica.Domain;
using Clinica.Domain.Entities;
using Clinica.Domain.Regras;
using Clinica.Infrastructure;
using Clinica.Infrastructure.CentroDeComando;
using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Xunit;

namespace Clinica.Tests.CentroDeComando;

/// <summary>
/// A leitura do centro EXECUTADA (a tradução LINQ só se prova rodando): no SQLite dos testes (ou
/// no Postgres, com CLINICA_TESTES_POSTGRES) e compilada pelo Npgsql com um interceptor que não
/// deixa abrir conexão. Dados fictícios.
/// </summary>
public sealed class LeituraDoCentroDeComandoTests : IDisposable
{
    private readonly SqliteConnection _conexao = new("DataSource=:memory:");
    private readonly ClinicaDbContext _db;

    public LeituraDoCentroDeComandoTests()
    {
        _conexao.Open();
        _db = new(new DbContextOptionsBuilder<ClinicaDbContext>().UseSqlite(_conexao).Options);
        _db.Database.EnsureCreated();
    }

    public void Dispose()
    {
        _db.Dispose();
        _conexao.Dispose();
    }

    [Fact]
    public async Task Le_o_mes_com_os_vinculos_de_fora_e_sem_rastrear()
    {
        var paciente = new Paciente { Nome = "Paciente fictício", Convenio = Convenio.Personalizado, ConvenioCodigo = ConvenioCadastro.CodigoParticular };
        var outro = new Paciente { Nome = "Outro fictício", Convenio = Convenio.UnimedPadrao };
        _db.Pacientes.AddRange(paciente, outro);
        await _db.SaveChangesAsync();

        // Sessão de NOVEMBRO apontada por um horário de dezembro (remarcação): entra pela ligação.
        var novembro = new Atendimento { PacienteId = paciente.Id, Data = new(2026, 11, 28), Modalidade = ModalidadeAtendimento.AcupunturaSimples };
        var dezembro = new Atendimento
        {
            PacienteId = outro.Id, Data = new(2026, 12, 9), Modalidade = ModalidadeAtendimento.AcupunturaSimples,
            RealizadoEm = new DateTime(2026, 12, 9, 10, 0, 0),
        };
        var janeiro = new Atendimento { PacienteId = outro.Id, Data = new(2027, 1, 4), Modalidade = ModalidadeAtendimento.AcupunturaSimples };
        _db.Atendimentos.AddRange(novembro, dezembro, janeiro);
        await _db.SaveChangesAsync();
        _db.Codigos.Add(new CodigoFaturamento
        {
            AtendimentoId = dezembro.Id, Tipo = TipoCodigo.Acupuntura, DataPrevistaFaturamento = new(2026, 12, 10),
        });

        _db.Agendamentos.AddRange(
            new Agendamento { PacienteId = paciente.Id, DataHora = new DateTime(2026, 12, 1, 0, 0, 0), AtendimentoId = novembro.Id },
            new Agendamento { PacienteId = paciente.Id, DataHora = new DateTime(2026, 12, 31, 23, 30, 0) },
            new Agendamento { PacienteId = paciente.Id, DataHora = new DateTime(2027, 1, 1, 0, 0, 0) }, // fora: fim exclusivo
            new Agendamento { PacienteId = outro.Id, DataHora = new DateTime(2026, 11, 30, 9, 0, 0), AtendimentoId = dezembro.Id }); // de fora, ligado
        _db.Lancamentos.AddRange(
            new LancamentoFinanceiro { Data = new(2026, 12, 9), Tipo = TipoLancamento.Entrada, Descricao = "Sessão", Valor = 80m,
                Status = StatusLancamento.Realizado, AtendimentoId = dezembro.Id, FormaPagamento = FormaPagamento.Pix },
            new LancamentoFinanceiro { Data = new(2026, 11, 20), DataPagamento = new(2026, 12, 2), Tipo = TipoLancamento.Entrada,
                Descricao = "Recebida em dezembro", Valor = 50m, Status = StatusLancamento.Realizado },
            new LancamentoFinanceiro { Data = new(2026, 12, 3), Tipo = TipoLancamento.Saida, Descricao = "Saída", Valor = 10m,
                Status = StatusLancamento.Realizado });
        var profissional = new Profissional { Nome = "Profissional fictício" };
        _db.Profissionais.Add(profissional);
        await _db.SaveChangesAsync();
        _db.RepassesFechamentos.AddRange(
            new RepasseFechamento { ProfissionalId = profissional.Id, Competencia = new(2026, 11, 1), RecebidosAte = new(2026, 11, 30),
                ProfissionalNome = "Profissional fictício", Quantidade = 2, Valor = 120m, ConferidoPor = "teste" },
            new RepasseFechamento { ProfissionalId = profissional.Id, Competencia = new(2026, 10, 1), RecebidosAte = new(2026, 10, 31),
                ProfissionalNome = "Profissional fictício", Quantidade = 1, Valor = 60m, ConferidoPor = "teste",
                CanceladoEm = new DateTime(2026, 11, 2) });
        await _db.SaveChangesAsync();
        _db.ChangeTracker.Clear();

        await using var leitura = new ClinicaDbContext(new DbContextOptionsBuilder<ClinicaDbContext>().UseSqlite(_conexao).Options);
        var foto = await new LeituraDoCentroDeComando(leitura).LerAsync(new(2026, 12, 1), new(2027, 1, 1));

        foto.Agendamentos.Should().HaveCount(3, "o de 01/01 fica fora e o de novembro entra pela sessão");
        foto.Atendimentos.Select(a => a.Data).Should().BeEquivalentTo(new DateOnly[] { new(2026, 11, 28), new(2026, 12, 9) });
        foto.Atendimentos.Single(a => a.Id == dezembro.Id).Codigos.Should().ContainSingle();
        foto.Pacientes.Keys.Should().BeEquivalentTo(new[] { paciente.Id, outro.Id });
        foto.EntradasLigadas.Should().ContainSingle().Which.Valor.Should().Be(80m);
        foto.RecebidosNoPeriodo.Select(l => l.Valor).Should().BeEquivalentTo(new[] { 80m, 50m });
        foto.RepassesEmAberto.Should().ContainSingle().Which.Valor.Should().Be(120m);
        leitura.ChangeTracker.Entries().Should().BeEmpty("a leitura é só consulta, sem rastreamento");

        // E a foto vira a visão sem tocar o banco de novo.
        var visao = await VisaoExecutivaCalculo.CalcularAsync(foto, new(2026, 12, 13), new SemPrecos(), new RegistroRegras());
        visao[IndicadorExecutivo.Produzido].Quantidade.Should().Be(1);
        visao[IndicadorExecutivo.RepasseDevido].Conhecido.Should().Be(120m);
    }

    [Fact]
    public async Task Mes_vazio_le_sem_erro()
    {
        var foto = await new LeituraDoCentroDeComando(_db).LerAsync(new(2026, 12, 1), new(2027, 1, 1));
        foto.Agendamentos.Should().BeEmpty();
        foto.RepassesEmAberto.Should().BeEmpty();
    }

    /// <summary>
    /// As consultas TRADUZEM para o Npgsql (os testes rodam em SQLite, a clínica em Postgres). O
    /// interceptor não deixa abrir conexão e responde vazio: o que se prova aqui é a compilação.
    /// </summary>
    [Fact]
    public async Task A_leitura_traduz_para_o_postgres()
    {
        var sql = new List<string>();
        await using var db = new ClinicaDbContext(new DbContextOptionsBuilder<ClinicaDbContext>()
            .UseNpgsql("Host=nao-conecta;Database=x;Username=u;Password=p")
            .AddInterceptors(new SemConexao(), new RespostaVazia(sql))
            .Options);

        var foto = await new LeituraDoCentroDeComando(db).LerAsync(new(2026, 12, 1), new(2027, 1, 1));

        foto.Agendamentos.Should().BeEmpty();
        sql.Should().HaveCountGreaterThanOrEqualTo(7);
        sql.Should().Contain(s => s.Contains("RepassesFechamentos") && s.Contains("CanceladoEm"));
    }

    [Fact]
    public async Task As_tabelas_da_agenda_leem_precos_ativos_pacotes_do_mes_e_o_nome_curto()
    {
        var paciente = new Paciente { Nome = "Paciente fictício", Convenio = Convenio.Personalizado, ConvenioCodigo = ConvenioCadastro.CodigoParticular };
        var fora = new Paciente { Nome = "Outro fictício", Convenio = Convenio.UnimedPadrao };
        _db.Pacientes.AddRange(paciente, fora);
        _db.Profissionais.AddRange(new Profissional { Nome = "Profissional Exemplo Completo", NomeCurto = "Dra. Exemplo" },
            new Profissional { Nome = "Sem Nome Curto" });
        _db.PrecosParticular.AddRange(new PrecoParticular { ModalidadeCodigo = "AcupunturaSimples", Valor = 180m, Ativo = true },
            new PrecoParticular { ModalidadeCodigo = "AcupunturaSimples", Valor = 90m, Ativo = false });
        await _db.SaveChangesAsync();
        _db.PacotesPaciente.AddRange(
            new PacotePaciente { PacienteId = paciente.Id, Nome = "Pacote fictício", SessoesContratadas = 10, Valor = 1000m, DataCompra = new(2026, 12, 1) },
            new PacotePaciente { PacienteId = fora.Id, Nome = "Pacote de fora", SessoesContratadas = 5, Valor = 500m, DataCompra = new(2026, 12, 1) });
        await _db.SaveChangesAsync();
        _db.ChangeTracker.Clear();

        var t = await new LeituraDasTabelasDoCentro(_db).LerAsync([paciente.Id]);

        t.PrecosParticular.Should().ContainSingle().Which.Valor.Should().Be(180m, "só preço ativo entra");
        t.Pacotes.Should().ContainSingle().Which.PacienteId.Should().Be(paciente.Id, "só os pacotes dos pacientes do mês");
        t.Profissionais.Values.Should().BeEquivalentTo(["Dra. Exemplo", "Sem Nome Curto"]);
        _db.ChangeTracker.Entries().Should().BeEmpty("só consulta, sem rastrear");

        (await new LeituraDasTabelasDoCentro(_db).LerAsync([])).Pacotes.Should().BeEmpty();
    }

    [Fact]
    public async Task As_tabelas_da_agenda_traduzem_para_o_postgres()
    {
        var sql = new List<string>();
        await using var db = new ClinicaDbContext(new DbContextOptionsBuilder<ClinicaDbContext>()
            .UseNpgsql("Host=nao-conecta;Database=x;Username=u;Password=p")
            .AddInterceptors(new SemConexao(), new RespostaVazia(sql))
            .Options);

        var t = await new LeituraDasTabelasDoCentro(db).LerAsync([1, 2]);

        t.Pacotes.Should().BeEmpty();
        sql.Should().HaveCount(4);
        sql.Should().Contain(s => s.Contains("PacotesPaciente"));
    }

    private sealed class SemPrecos : IPrecosDoCentro
    {
        public Task<decimal?> ParticularAsync(string? m, ModalidadeAtendimento f, string? e, DateOnly d, int? p, CancellationToken ct = default)
            => Task.FromResult<decimal?>(null);

        public Task<decimal?> ConvenioAsync(string? c, TipoCodigo t, DateOnly d, Especialidade? e, CancellationToken ct = default)
            => Task.FromResult<decimal?>(null);
    }

    private sealed class SemConexao : DbConnectionInterceptor
    {
        public override InterceptionResult ConnectionOpening(DbConnection c, ConnectionEventData e, InterceptionResult r)
            => InterceptionResult.Suppress();

        public override ValueTask<InterceptionResult> ConnectionOpeningAsync(DbConnection c, ConnectionEventData e, InterceptionResult r,
            CancellationToken ct = default) => ValueTask.FromResult(InterceptionResult.Suppress());

        public override InterceptionResult ConnectionClosing(DbConnection c, ConnectionEventData e, InterceptionResult r)
            => InterceptionResult.Suppress();

        public override ValueTask<InterceptionResult> ConnectionClosingAsync(DbConnection c, ConnectionEventData e, InterceptionResult r)
            => ValueTask.FromResult(InterceptionResult.Suppress());
    }

    private sealed class RespostaVazia(List<string> sql) : DbCommandInterceptor
    {
        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command, CommandEventData eventData,
            InterceptionResult<DbDataReader> result, CancellationToken ct = default)
        {
            sql.Add(command.CommandText);
            return ValueTask.FromResult(InterceptionResult<DbDataReader>.SuppressWithResult(new DataTable().CreateDataReader()));
        }
    }
}

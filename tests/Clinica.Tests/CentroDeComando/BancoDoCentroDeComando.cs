using Clinica.Application.Servicos;
using Clinica.Domain;
using Clinica.Domain.Entities;
using Clinica.Infrastructure;
using Clinica.Infrastructure.CentroDeComando;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Clinica.Tests.CentroDeComando;

/// <summary>
/// O banco dos testes da parte Guia TISS: o <c>ClinicaDbContext</c> de sempre com a tabela nova
/// ligada pela MESMA configuração que o dono do branch chama no <c>OnModelCreating</c>.
/// SQLite em memória COMPARTILHADA, para abrir um segundo contexto (consultas simultâneas).
/// Tudo fictício.
/// </summary>
public sealed class ContextoDoCentro(DbContextOptions<ClinicaDbContext> o) : ClinicaDbContext(o)
{
    protected override void OnModelCreating(ModelBuilder b)
    {
        base.OnModelCreating(b);
        ConfiguracaoRecebimentoConvenio.Aplicar(b);
    }
}

public abstract class BancoDoCentroDeComando : IDisposable
{
    private readonly string _nome = $"centro-{Guid.NewGuid():N}";
    private readonly SqliteConnection _conn;
    protected readonly ClinicaDbContext Db;
    protected readonly ClinicaRepositorio Repo;
    protected readonly FinanceiroService Financeiro;
    protected readonly RepasseService Regras;
    protected readonly FechamentoRepasseService Fechamento;

    protected static readonly DateOnly Novembro = new(2026, 11, 1);
    protected static readonly DateOnly Dezembro = new(2026, 12, 1);

    protected BancoDoCentroDeComando()
    {
        _conn = new SqliteConnection($"Data Source={_nome};Mode=Memory;Cache=Shared");
        _conn.Open();
        Db = NovoContexto(_conn);
        Db.Database.EnsureCreated();
        Repo = new ClinicaRepositorio(Db);
        Financeiro = new FinanceiroService(Repo);
        Regras = new RepasseService(Repo);
        Fechamento = new FechamentoRepasseService(Repo);
        Fechamento.DefinirRecebidosDesdeAsync(new DateOnly(2026, 1, 1), "direção").GetAwaiter().GetResult();
    }

    private static ContextoDoCentro NovoContexto(SqliteConnection c)
        => new(new DbContextOptionsBuilder<ClinicaDbContext>().UseSqlite(c).Options);

    /// <summary>Outro contexto (outra conexão) sobre o MESMO banco — como duas telas abertas.</summary>
    protected (ClinicaDbContext Db, IDisposable Fim) OutroContexto()
    {
        // No Postgres (BancoDosTestes), cada SqliteConnection NOVA vira um banco NOVO e vazio: o segundo
        // contexto tem de partir da conexão do fixture, e o Npgsql abre a conexão própria dele no MESMO banco.
        // No SQLite, a mesma conexão não aceita duas consultas ao mesmo tempo: abre outra na memória compartilhada.
        if (BancoDosTestes.NoPostgres)
        {
            var dbPg = NovoContexto(_conn);
            return (dbPg, new Fechar(dbPg, null));
        }
        var c = new SqliteConnection($"Data Source={_nome};Mode=Memory;Cache=Shared");
        c.Open();
        var db = NovoContexto(c);
        return (db, new Fechar(db, c));
    }

    private sealed class Fechar(ClinicaDbContext db, SqliteConnection? c) : IDisposable
    {
        public void Dispose() { db.Dispose(); c?.Dispose(); }
    }

    public void Dispose()
    {
        Db.Dispose();
        _conn.Dispose();
    }

    // ==================== Montagem ====================

    protected async Task<int> ProfissionalAsync(string nome)
    {
        var p = new Profissional { Nome = nome, RegistroConselho = "CRM-XX 000000" };
        Db.Profissionais.Add(p);
        await Db.SaveChangesAsync();
        return p.Id;
    }

    protected async Task<Paciente> PacienteAsync(string nome, Convenio familia = Convenio.Amil, string? codigo = "Amil")
    {
        var p = new Paciente { Nome = nome, Convenio = familia, ConvenioCodigo = codigo, Sexo = Sexo.Feminino };
        Db.Pacientes.Add(p);
        await Db.SaveChangesAsync();
        return p;
    }

    protected async Task<Atendimento> AtendimentoAsync(Paciente p, DateOnly dia, bool particular = false, bool realizado = true)
    {
        var a = new Atendimento
        {
            PacienteId = p.Id, Data = dia, Modalidade = ModalidadeAtendimento.Consulta, Particular = particular,
            RealizadoEm = realizado ? dia.ToDateTime(new TimeOnly(10, 0)) : null
        };
        Db.Atendimentos.Add(a);
        await Db.SaveChangesAsync();
        return a;
    }

    protected async Task HorarioAsync(int atendimentoId, int pacienteId, int? profissionalId, DateOnly dia, bool substituido = false)
    {
        Db.Agendamentos.Add(new Agendamento
        {
            PacienteId = pacienteId, ProfissionalId = profissionalId,
            AtendimentoId = substituido ? null : atendimentoId,
            AtendimentoSubstitutoId = substituido ? atendimentoId : null,
            DataHora = dia.ToDateTime(new TimeOnly(substituido ? 9 : 10, 0)),
            Status = substituido ? StatusAgendamento.Substituido : StatusAgendamento.Realizado
        });
        await Db.SaveChangesAsync();
    }

    protected async Task<CodigoFaturamento> CodigoAsync(Atendimento a, TipoCodigo tipo = TipoCodigo.Consulta,
        StatusCodigo status = StatusCodigo.Aberto, decimal? conferido = null)
    {
        var c = new CodigoFaturamento
        {
            AtendimentoId = a.Id, Tipo = tipo, Ordem = OrdemCodigo.Primeiro, DataPrevistaFaturamento = a.Data,
            Status = status, DataBaixa = status == StatusCodigo.Baixado ? a.Data : null,
            NumeroGuiaReal = status == StatusCodigo.Baixado ? $"GF{a.Id:0000}" : null
        };
        Db.Codigos.Add(c);
        await Db.SaveChangesAsync();
        if (conferido is { } v)
        {
            Db.GuiasTissConsulta.Add(new GuiaTissConsulta
            {
                CodigoId = c.Id, DataAtendimento = a.Data, ValorProcedimento = v,
                ConferidaPor = "teste", ConferidaEm = a.Data.ToDateTime(new TimeOnly(12, 0))
            });
            await Db.SaveChangesAsync();
        }
        c.Atendimento = a;
        return c;
    }

    /// <summary>Sessão de convênio realizada, com uma guia e o horário do profissional.</summary>
    protected async Task<CodigoFaturamento> SessaoConvenioAsync(Paciente p, int? profissionalId, DateOnly dia,
        StatusCodigo status = StatusCodigo.Aberto, decimal? conferido = null)
    {
        var a = await AtendimentoAsync(p, dia);
        var c = await CodigoAsync(a, TipoCodigo.Consulta, status, conferido);
        await HorarioAsync(a.Id, p.Id, profissionalId, dia);
        return c;
    }

    protected async Task<Atendimento> SessaoParticularAsync(Paciente p, int profissionalId, DateOnly dia)
    {
        var a = await AtendimentoAsync(p, dia, particular: true);
        Db.Codigos.Add(new CodigoFaturamento
        {
            AtendimentoId = a.Id, Tipo = TipoCodigo.Consulta, Ordem = OrdemCodigo.Primeiro,
            DataPrevistaFaturamento = dia, Status = StatusCodigo.NaoAplicavel
        });
        await Db.SaveChangesAsync();
        await HorarioAsync(a.Id, p.Id, profissionalId, dia);
        return a;
    }

    protected Task<RegraRepasse> RegraPercentualAsync(int profissionalId, decimal pct, string? convenio = null,
        DateOnly? de = null, DateOnly? ate = null)
        => Regras.SalvarRegraAsync(new RegraRepasse
        {
            ProfissionalId = profissionalId, Base = BaseRepasse.PercentualDaReceita, Percentual = pct,
            ConvenioCodigo = convenio, VigenteDe = de, VigenteAte = ate, Ativa = true
        }, "gerente");

    protected Task<RegraRepasse> RegraFixaAsync(int profissionalId, decimal valor, string? convenio = null)
        => Regras.SalvarRegraAsync(new RegraRepasse
        {
            ProfissionalId = profissionalId, Base = BaseRepasse.ValorPorAtendimento, ValorPorAtendimento = valor,
            ConvenioCodigo = convenio, Ativa = true
        }, "gerente");

    protected async Task PrecoConvenioAsync(string codigo, decimal valor, DateOnly? de = null, DateOnly? ate = null,
        TipoCodigo tipo = TipoCodigo.Consulta)
    {
        Db.PrecosConvenio.Add(new PrecoConvenio
        {
            ConvenioCodigo = codigo, Tipo = tipo, Valor = valor, VigenteDe = de, VigenteAte = ate, Ativo = true
        });
        await Db.SaveChangesAsync();
    }

    protected async Task PrecoParticularAsync(decimal valor, int? profissionalId = null)
    {
        Db.PrecosParticular.Add(new PrecoParticular
        {
            ModalidadeCodigo = nameof(ModalidadeAtendimento.Consulta), ProfissionalId = profissionalId, Valor = valor, Ativo = true
        });
        await Db.SaveChangesAsync();
    }

    /// <summary>
    /// O fluxo real da Conciliação (Financeiro): a guia é baixada e a receita é lançada já
    /// recebida na data informada. Só para MONTAR o cenário: o serviço do Gerente não escreve aqui.
    /// </summary>
    protected async Task<LancamentoFinanceiro> ReceberAsync(CodigoFaturamento codigo, Paciente p, decimal valor, DateOnly recebidoEm)
    {
        if (codigo.Status != StatusCodigo.Baixado)
        {
            codigo.Status = StatusCodigo.Baixado;
            codigo.DataBaixa = codigo.Atendimento!.Data;
            codigo.NumeroGuiaReal ??= $"GF{codigo.AtendimentoId:0000}";
            await Db.SaveChangesAsync();
        }
        var guia = new GuiaSemLancamento(codigo.Id, codigo.AtendimentoId, p.Id, p.Nome,
            codigo.DataBaixa!.Value, codigo.NumeroGuiaReal, p.Convenio, codigo.Tipo)
        { ConvenioCodigo = p.ConvenioCodigo ?? p.Convenio.ToString() };
        return await Financeiro.LancarReceitaDaGuiaAsync(guia, valor, operador: "financeiro", recebidoEm: recebidoEm);
    }

    /// <summary>Entrada realizada de uma sessão particular (o Caixa), só para montar o cenário.</summary>
    protected Task<LancamentoFinanceiro> EntradaParticularAsync(Atendimento a, Paciente p, decimal valor, DateOnly dia)
        => Financeiro.LancarAsync(dia, TipoLancamento.Entrada, "sessão particular", valor,
            StatusLancamento.Realizado, FormaPagamento.Pix, atendimentoId: a.Id, pacienteId: p.Id);

    protected (int Lancamentos, int Itens, int Fechamentos) Contagem()
        => (Db.Lancamentos.Count(), Db.ItensRepasse.Count(), Db.RepassesFechamentos.Count());

    /// <summary>Um crédito já fechado pelo recebido (como o FechamentoRepasseService gravaria).</summary>
    protected async Task<ItemRepasse> FechadoAsync(int profissionalId, DateOnly competencia, string chave, int atendimentoId,
        decimal valor, decimal recebido, int? codigoId = null, bool fechamentoCancelado = false)
    {
        var f = new RepasseFechamento
        {
            ProfissionalId = profissionalId, Competencia = competencia, RecebidosAte = competencia.AddMonths(1).AddDays(-1),
            ProfissionalNome = (await Db.Profissionais.FindAsync(profissionalId))!.Nome, Quantidade = 1, Valor = valor,
            ConferidoPor = "gerente", ConferidoEm = competencia.ToDateTime(new TimeOnly(18, 0)),
            CanceladoEm = fechamentoCancelado ? competencia.ToDateTime(new TimeOnly(19, 0)) : null,
            CanceladoPor = fechamentoCancelado ? "gerente" : null,
            MotivoCancelamento = fechamentoCancelado ? "teste" : null
        };
        var item = new ItemRepasse
        {
            Origem = chave.StartsWith("P:") ? OrigemItemRepasse.Particular : OrigemItemRepasse.Convenio,
            Natureza = NaturezaItemRepasse.Credito, Chave = chave, AtendimentoId = atendimentoId, CodigoFaturamentoId = codigoId,
            PacienteNome = "Paciente fictício", DataAtendimento = competencia, ConvenioCodigo = "Amil", ConvenioNome = "Amil",
            Descricao = "Consulta", DataRecebimento = competencia, ValorRecebido = recebido, RegraDescricao = "regra", Valor = valor,
            CanceladoEm = fechamentoCancelado ? competencia.ToDateTime(new TimeOnly(19, 0)) : null
        };
        f.Itens.Add(item);
        Db.RepassesFechamentos.Add(f);
        await Db.SaveChangesAsync();
        return item;
    }
}

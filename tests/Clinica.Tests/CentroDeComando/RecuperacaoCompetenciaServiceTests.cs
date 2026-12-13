using Clinica.Application.CentroDeComando;
using Clinica.Application.Servicos;
using Clinica.Domain;
using Clinica.Domain.Entities;
using Clinica.Infrastructure;
using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Clinica.Tests.CentroDeComando;

/// <summary>
/// O serviço da recuperação por competência contra o banco (SQLite) — dados fictícios. Protege:
/// 1. **Só a operadora pedida, só o mês do ATENDIMENTO**, sem estornado nem particular.
/// 2. **Lote, lançamentos e preço chegam à guia** (o que a conta pura recebe).
/// 3. **O prazo vem do histórico** (mediana da baixa ao pagamento).
/// 4. **Nada é gravado**: nem mudança rastreada, nem linha a mais.
/// </summary>
public sealed class RecuperacaoCompetenciaServiceTests : IDisposable
{
    private readonly SqliteConnection _conn;
    private readonly ClinicaDbContext _db;
    private readonly ClinicaRepositorio _repo;
    private static readonly DateOnly Hoje = new(2026, 12, 13);
    private static readonly DateOnly Mes = new(2026, 10, 1);

    public RecuperacaoCompetenciaServiceTests()
    {
        _conn = new SqliteConnection("DataSource=:memory:");
        _conn.Open();
        _db = new ClinicaDbContext(new DbContextOptionsBuilder<ClinicaDbContext>().UseSqlite(_conn).Options);
        _db.Database.EnsureCreated();
        _repo = new ClinicaRepositorio(_db);
    }

    public void Dispose()
    {
        _db.Dispose();
        _conn.Dispose();
    }

    private LoteTiss Lote(int numero, DateOnly? envio, StatusLoteTiss status)
    {
        var lote = new LoteTiss
        {
            Numero = numero, DataGeracao = envio ?? Mes, RegistroAnsOperadora = "326305", ConvenioCodigo = "Amil",
            Status = status, DataEnvio = envio, ProtocoloOperadora = envio is null ? null : $"PROT-{numero}"
        };
        _db.Add(lote);
        _db.SaveChanges();
        return lote;
    }

    private CodigoFaturamento Guia(DateOnly dia, string? numero, LoteTiss? lote, Convenio familia = Convenio.Amil,
        bool baixada = true, DateOnly? baixa = null, bool estornado = false, bool particular = false)
    {
        var paciente = new Paciente
        {
            Nome = $"Paciente fictício {Guid.NewGuid():N}", Convenio = familia, ConvenioCodigo = familia.ToString(),
            Carteirinha = "0 999 " + Random.Shared.Next(100000, 999999)
        };
        _db.Add(paciente);
        _db.SaveChanges();
        var atendimento = new Atendimento
        {
            PacienteId = paciente.Id, Data = dia, Modalidade = ModalidadeAtendimento.AcupunturaSimples,
            RealizadoEm = dia.ToDateTime(new TimeOnly(9, 0)), Particular = particular,
            EstornadoEm = estornado ? dia.ToDateTime(new TimeOnly(18, 0)) : null
        };
        var codigo = new CodigoFaturamento
        {
            Tipo = TipoCodigo.Acupuntura, Ordem = OrdemCodigo.Primeiro, DataPrevistaFaturamento = dia,
            Status = baixada ? StatusCodigo.Baixado : StatusCodigo.Aberto,
            DataBaixa = baixada ? baixa ?? dia : null, NumeroGuiaReal = numero, Lote = lote
        };
        atendimento.Codigos.Add(codigo);
        _db.Add(atendimento);
        _db.SaveChanges();
        return codigo;
    }

    private void Lancamento(CodigoFaturamento c, decimal valor, StatusLancamento status, DateOnly? pagamento = null,
        DateOnly? vencimento = null, bool conciliado = false)
    {
        _db.Add(new LancamentoFinanceiro
        {
            Data = Mes, Tipo = TipoLancamento.Entrada, Valor = valor, Descricao = "Amil (fictício)", Status = status,
            DataPagamento = pagamento, DataVencimento = vencimento ?? pagamento, CodigoFaturamentoId = c.Id,
            AtendimentoId = c.AtendimentoId, ConvenioCodigo = "Amil",
            ConciliadoEm = conciliado ? pagamento!.Value.ToDateTime(new TimeOnly(10, 0)) : null,
            IdBancario = conciliado ? "OFX-FICT-1" : null
        });
        _db.SaveChanges();
    }

    private async Task<RecuperacaoCompetenciaService> MontarAsync()
    {
        _db.Add(new PrecoConvenio { ConvenioCodigo = nameof(Convenio.Amil), Tipo = TipoCodigo.Acupuntura, Valor = 60m });
        await _db.SaveChangesAsync();

        // Histórico (junho): pagas 20, 25 e 30 dias depois da baixa → mediana 25.
        var antigo = Lote(8001, new DateOnly(2026, 6, 20), StatusLoteTiss.Processado);
        foreach (var (dia, atraso) in new[] { (2, 20), (5, 25), (8, 30) })
        {
            var d = new DateOnly(2026, 6, dia);
            Lancamento(Guia(d, $"H-{dia}", antigo), 60m, StatusLancamento.Realizado, d.AddDays(atraso));
        }

        var enviado = Lote(8002, new DateOnly(2026, 10, 25), StatusLoteTiss.Enviado);
        var gerado = Lote(8003, null, StatusLoteTiss.Gerado);

        var recebida = Guia(new DateOnly(2026, 10, 1), "A-1", enviado);
        Lancamento(recebida, 60m, StatusLancamento.Realizado, new DateOnly(2026, 11, 20), conciliado: true);
        var aReceber = Guia(new DateOnly(2026, 10, 2), "A-2", enviado);
        Lancamento(aReceber, 60m, StatusLancamento.Previsto, vencimento: Hoje.AddDays(10));
        Lancamento(aReceber, 60m, StatusLancamento.Cancelado, vencimento: Hoje.AddDays(10));
        Guia(new DateOnly(2026, 10, 3), "A-3", enviado);                                     // baixa 03/10 + 25 → sem explicação
        Guia(new DateOnly(2026, 10, 31), "A-4", enviado, baixa: new DateOnly(2026, 11, 25)); // até 20/12 → aguardando
        Guia(new DateOnly(2026, 10, 15), "A-5", gerado);
        Guia(new DateOnly(2026, 10, 16), null, null, baixada: false);

        // Fora: outra operadora, estornado, particular, outro mês.
        Guia(new DateOnly(2026, 10, 4), "P-1", enviado, familia: Convenio.Petrobras);
        Guia(new DateOnly(2026, 10, 5), "E-1", enviado, estornado: true);
        Guia(new DateOnly(2026, 10, 6), "PART-1", null, particular: true);
        Guia(new DateOnly(2026, 11, 1), "N-1", enviado);

        _db.ChangeTracker.Clear();
        return new RecuperacaoCompetenciaService(_repo, new PrecoConvenioService(_repo));
    }

    [Fact]
    public async Task Fecha_a_competencia_so_da_operadora_e_do_mes()
    {
        var servico = await MontarAsync();

        var f = await servico.FecharAsync(OperadoraRecuperacao.Amil, Mes.AddDays(9), Hoje);

        f.Prazo.Should().Be(new PrazoDeReferencia(25, 3, true));
        f.Linhas.Select(l => l.Guia.NumeroGuia).Should().BeEquivalentTo(["A-1", "A-2", "A-3", "A-5", null, "A-4"]);
        Situacao(f, "A-1").Should().Be(SituacaoDaGuia.Recebida);
        Situacao(f, "A-2").Should().Be(SituacaoDaGuia.PrevistaNoFinanceiro);
        Situacao(f, "A-3").Should().Be(SituacaoDaGuia.SemExplicacao);
        Situacao(f, "A-4").Should().Be(SituacaoDaGuia.AguardandoOperadora);
        Situacao(f, "A-5").Should().Be(SituacaoDaGuia.NaoEnviada);
        Situacao(f, null).Should().Be(SituacaoDaGuia.NaoEnviada);

        var a1 = f.Linhas.Single(l => l.Guia.NumeroGuia == "A-1").Guia;
        a1.Conciliado.Should().BeTrue();
        a1.LoteNumero.Should().Be(8002);
        a1.Protocolo.Should().Be("PROT-8002");
        a1.ValorDeTabela.Should().Be(60m);
        f.Linhas.Single(l => l.Guia.NumeroGuia == "A-2").Guia.Previsto.Should().Be(60m, "o lançamento cancelado não conta");

        f.Producao.Should().Be(new Parcela(6, 360m, 0));
        f.GuiasEmitidas.Should().Be(5);
        f.GuiasEnviadas.Should().Be(4); // A-1 a A-4; A-5 está num lote só gerado
        f.ValorSemExplicacao.Should().Be(60m);

        var p = CalculoDaPrevisao.Calcular(f, Hoje);
        p.EmAte(7).Valor.Should().Be(60m);   // A-4 pelo histórico, em 20/12
        p.EmAte(15).Valor.Should().Be(120m); // + A-2 a receber, em 23/12
    }

    [Fact]
    public async Task Nao_grava_nada()
    {
        var servico = await MontarAsync();
        var antes = (await _db.Set<CodigoFaturamento>().CountAsync(), await _db.Set<LancamentoFinanceiro>().CountAsync(), await _db.Set<LoteTiss>().CountAsync());
        var statusAntes = await _db.Set<CodigoFaturamento>().AsNoTracking().Select(c => new { c.Id, c.Status, c.DataBaixa, c.Glosa }).ToListAsync();
        _db.ChangeTracker.Clear();

        foreach (var op in OperadorasDaRecuperacao.Todas)
            await servico.FecharAsync(op, Mes, Hoje);

        _db.ChangeTracker.HasChanges().Should().BeFalse();
        (await _db.Set<CodigoFaturamento>().CountAsync(), await _db.Set<LancamentoFinanceiro>().CountAsync(), await _db.Set<LoteTiss>().CountAsync())
            .Should().Be(antes);
        (await _db.Set<CodigoFaturamento>().AsNoTracking().Select(c => new { c.Id, c.Status, c.DataBaixa, c.Glosa }).ToListAsync())
            .Should().BeEquivalentTo(statusAntes);
    }

    [Fact]
    public async Task Mes_sem_guias_devolve_fechamento_vazio()
    {
        var servico = await MontarAsync();
        var f = await servico.FecharAsync(OperadoraRecuperacao.SulAmerica, Mes, Hoje);
        f.Linhas.Should().BeEmpty();
        f.Producao.Should().Be(Parcela.Vazia);
        f.Prazo.PorHistorico.Should().BeFalse();
    }

    private static SituacaoDaGuia Situacao(FechamentoDaCompetencia f, string? numero)
        => f.Linhas.Single(l => l.Guia.NumeroGuia == numero).Situacao;
}

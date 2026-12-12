using Clinica.Application.Modelos;
using Clinica.Application.Servicos;
using Clinica.Domain;
using Clinica.Domain.Entities;
using Clinica.Infrastructure;
using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Clinica.Tests.Homologacao20261211;

/// <summary>
/// Achados do Faturamento de guias na homologação de 11/12/2026 (rodada 2): D5, D9, D23, D29, D44,
/// a glosa com data de 01/01/0001 ("VENCIDO 739930 dias") e a baixa com data impossível que
/// puxava o tempo médio para "-2839,7 dias". Dados fictícios.
/// </summary>
public class FaturamentoRodada2Tests : IDisposable
{
    private readonly SqliteConnection _conn;
    private readonly ClinicaDbContext _db;
    private readonly ClinicaRepositorio _repo;
    private static readonly DateOnly Hoje = new(2026, 12, 11);

    public FaturamentoRodada2Tests()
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

    private async Task<CodigoFaturamento> CodigoBaixadoAsync(DateOnly atendimento, DateOnly baixa, string numero = "900000001")
    {
        var p = new Paciente { Nome = "Paciente Ficticio", Convenio = Convenio.UnimedIntercambio, Sexo = Sexo.Feminino };
        _db.Pacientes.Add(p);
        await _db.SaveChangesAsync();
        var r = await new AtendimentoService(_repo).LancarAsync(p.Id, atendimento, ModalidadeAtendimento.AcupunturaComEletro);
        var codigo = r.Atendimento.Codigos.First();
        await new FaturamentoService(_repo).DarBaixaAsync(codigo.Id, baixa, numero, "hml", null);
        return codigo;
    }

    private static CodigoFaturamento GlosadaEm(DateOnly dataGlosa, DateOnly? limite = null) => new()
    {
        Id = 1,
        Tipo = TipoCodigo.Acupuntura,
        DataBaixa = new DateOnly(2026, 11, 4),
        NumeroGuiaReal = "900000002",
        Status = StatusCodigo.Baixado,
        Glosa = StatusGlosa.Glosada,
        DataGlosa = dataGlosa,
        DataLimiteRecurso = limite ?? dataGlosa.AddDays(30)
    };

    // ---------- Clínico: glosa com data de 01/01/0001 ----------

    [Fact]
    public void Glosa_com_data_antes_de_2000_nao_conta_dias_e_diz_data_invalida()
    {
        var antiga = GlosadaEm(default);

        antiga.DataGlosaInvalida.Should().BeTrue();
        antiga.DiasParaFimRecurso(Hoje).Should().BeNull("contar de 01/01/0001 dava 739930 dias");

        var naTela = GlosasNaTela.Montar([antiga], Hoje).Single();
        naTela.DataInvalida.Should().BeTrue();
        naTela.PrazoRotulo.Should().Be("data inválida — corrija");

        var valida = GlosadaEm(new DateOnly(2026, 12, 1));
        valida.DataGlosaInvalida.Should().BeFalse();
        valida.DiasParaFimRecurso(Hoje).Should().Be(20);
    }

    [Fact]
    public async Task Pendencias_de_recurso_marcam_a_glosa_com_data_invalida()
    {
        var c = await CodigoBaixadoAsync(new DateOnly(2026, 11, 3), new DateOnly(2026, 11, 4));
        var codigo = await _db.Codigos.FirstAsync(x => x.Id == c.Id);
        codigo.Glosa = StatusGlosa.Glosada;
        codigo.DataGlosa = new DateOnly(1, 1, 1);
        codigo.DataLimiteRecurso = new DateOnly(1, 1, 31);
        await _db.SaveChangesAsync();

        var recursos = await new PendenciaService(_repo).GlosasARecorrerAsync(Hoje);

        recursos.Should().ContainSingle(r => r.CodigoId == c.Id).Which.DataInvalida.Should().BeTrue();
    }

    // ---------- D23: desfazer a reapresentação ----------

    [Fact]
    public async Task D23_reapresentacao_por_engano_se_desfaz_com_trilha()
    {
        var c = await CodigoBaixadoAsync(new DateOnly(2026, 11, 3), new DateOnly(2026, 11, 4));
        var glosas = new GlosaService(_repo);
        await glosas.RegistrarAsync(c.Id, new DateOnly(2026, 11, 20), "quantidade divergente");
        await glosas.ReapresentarAsync(c.Id, new DateOnly(2026, 12, 11), "hml.faturista");

        await glosas.DesfazerReapresentacaoAsync(c.Id, "hml.faturista");

        var lido = await _db.Codigos.AsNoTracking().FirstAsync(x => x.Id == c.Id);
        lido.Glosa.Should().Be(StatusGlosa.Glosada);
        lido.DataReapresentacao.Should().BeNull();
        (await _db.Auditoria.AsNoTracking().Where(a => a.CodigoId == c.Id).Select(a => a.Acao).ToListAsync())
            .Should().Contain("GlosaReapresentacaoDesfeita");
        GlosasNaTela.Montar([lido], Hoje).Single().PodeDesfazerReapresentacao.Should().BeFalse();

        // Só a reapresentada se desfaz.
        await FluentActions.Awaiting(() => glosas.DesfazerReapresentacaoAsync(c.Id, "hml.faturista"))
            .Should().ThrowAsync<InvalidOperationException>();
    }

    // ---------- Clínico: baixa com data impossível fora do tempo médio ----------

    [Fact]
    public async Task Baixa_antes_do_atendimento_ou_antes_de_2000_sai_do_tempo_medio_e_e_contada()
    {
        await CodigoBaixadoAsync(new DateOnly(2026, 11, 3), new DateOnly(2026, 11, 7)); // 4 dias
        var ruim = await CodigoBaixadoAsync(new DateOnly(2026, 11, 5), new DateOnly(2026, 11, 6), "900000003");
        var codigo = await _db.Codigos.FirstAsync(x => x.Id == ruim.Id);
        codigo.DataBaixa = new DateOnly(1, 1, 1); // gravada antes da trava do B10
        await _db.SaveChangesAsync();

        var rel = await new RelatorioService(_repo).GerarAsync(new DateOnly(2026, 11, 1), new DateOnly(2026, 11, 30), Hoje);

        rel.Resumo.TempoMedioBaixaDias.Should().Be(4);
        rel.Resumo.BaixasForaDaMedia.Should().Be(1);
        rel.Resumo.NotaForaDaMedia.Should().Contain("1 baixa com data impossível");
        new ResumoFaturamento(1, 1, 0, 100).NotaForaDaMedia.Should().BeNull();
    }

    // ---------- D44: a guia de baixa estornada se distingue ----------

    [Fact]
    public async Task D44_pendencia_de_guia_estornada_traz_a_data_e_o_numero_antigo()
    {
        var c = await CodigoBaixadoAsync(new DateOnly(2026, 11, 3), new DateOnly(2026, 11, 4), "777000111");
        await new FaturamentoService(_repo).EstornarBaixaAsync(c.Id, "baixa na guia errada", "hml");

        var pendencias = await new PendenciaService(_repo).CodigosPendentesAsync(Hoje);
        var linha = pendencias.Single(p => p.CodigoId == c.Id);

        linha.BaixaEstornadaEm.Should().Be(DateOnly.FromDateTime(DateTime.Today));
        linha.GuiaAnteriorEstornada.Should().Be("777000111");
        linha.NumeroAtendimento.Should().NotBeNullOrWhiteSpace();
        linha.DetalheDoEstorno.Should().Contain("Baixa estornada em").And.Contain("guia anterior 777000111")
            .And.Contain($"atendimento nº {linha.NumeroAtendimento}");
        pendencias.Where(p => p.CodigoId != c.Id).Should().OnlyContain(p => p.DetalheDoEstorno == null);
    }

    // ---------- D29: justificativa da não conformidade ----------

    [Theory]
    [InlineData(null, "Informe uma justificativa")]
    [InlineData("   ", "Informe uma justificativa")]
    [InlineData("a", "ao menos umas palavras")]
    [InlineData("sem guia", "ao menos umas palavras")]
    public void D29_justificativa_curta_e_recusada(string? texto, string frase)
        => RodadaPendenciasService.CriticarJustificativa(texto).Should().Contain(frase);

    [Fact]
    public void D29_justificativa_com_umas_palavras_serve()
        => RodadaPendenciasService.CriticarJustificativa("  paciente não retornou  ").Should().BeNull();

    // ---------- D5: a rodada diz o que gravou e recusa o que é ambíguo ----------

    [Fact]
    public void D5_numero_e_justificativa_na_mesma_linha_e_recusado()
    {
        var linhas = new List<LinhaDaRodada>
        {
            new() { CodigoId = 1, Descricao = "Maria Ficticia", Situacao = "", NumeroGuia = "123", Justificativa = "não veio" },
            new() { CodigoId = 2, Descricao = "Joana Ficticia", Situacao = "", NumeroGuia = "456" }
        };
        DecisoesDaRodada.ImpedimentoParaConcluir(linhas, bloqueante: false)
            .Should().Contain("1 guia(s)").And.Contain("Maria Ficticia").And.Contain("Nada foi gravado").And.NotContain("Joana");
    }

    [Fact]
    public void D5_concluir_sem_preencher_nada_avisa()
    {
        var linhas = new List<LinhaDaRodada> { new() { CodigoId = 1, Descricao = "a", Situacao = "" } };
        DecisoesDaRodada.ImpedimentoParaConcluir(linhas, bloqueante: false).Should().Be(DecisoesDaRodada.NadaPreenchido);
    }

    [Fact]
    public void D5_frase_da_rodada_conta_o_que_mudou()
    {
        new ContagemDaRodada { Baixadas = 1, NaoConformidades = 1, Anotadas = 2 }.Frase(baixadasPeloFormulario: 1)
            .Should().Be("Rodada de pendências concluída: 2 guias baixadas, 1 em não conformidade, 2 pendências anotadas.");
        new ContagemDaRodada().Frase().Should().Be("Rodada de pendências concluída. Nenhuma guia mudou.");
    }

    // ---------- D9: no fechamento, a prevista para hoje não é vencida ----------

    [Fact]
    public void D9_prevista_para_hoje_fica_fora_das_vencidas()
    {
        CodigoFaturamento Aberto(int id, DateOnly prevista) => new()
        {
            Id = id, Tipo = TipoCodigo.Acupuntura, Status = StatusCodigo.Aberto, DataPrevistaFaturamento = prevista
        };
        var (vencidas, hoje) = FechamentoPdfService.SepararPendencias(
            [Aberto(1, Hoje.AddDays(-3)), Aberto(2, Hoje), Aberto(3, Hoje.AddDays(2))], Hoje);

        vencidas.Select(c => c.Id).Should().Equal(1);
        hoje.Select(c => c.Id).Should().Equal(2);
    }
}

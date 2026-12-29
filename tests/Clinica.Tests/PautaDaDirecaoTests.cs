using Clinica.Application.Modelos;
using Clinica.Application.Servicos;
using Clinica.Infrastructure;
using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Clinica.Tests;

/// <summary>
/// Adiar e dispensar na pauta da Visão geral (dez/2026): nada some para sempre, e o que piora volta na hora. A regra é
/// pura; a decisão mora numa configuração da clínica, sem tabela nova.
/// </summary>
public class PautaDaDirecaoTests
{
    private static readonly DateOnly Hoje = new(2026, 12, 21);

    private static ItemDaPauta Item(string titulo = "3 pacientes devendo", GravidadeDirecao gravidade = GravidadeDirecao.Aviso,
        AssuntoDirecao assunto = AssuntoDirecao.PacientesDevendo, string detalhe = "R$ 900,00", string? referencia = null) =>
        new(assunto, titulo, detalhe, gravidade, "Contas", "contas-receber", "Ver") { Referencia = referencia };

    private static DecisaoDaPauta Decisao(ItemDaPauta item, DateOnly quando, DateOnly? ate = null) =>
        new(item.Chave, item.Titulo, RegraDaPauta.Retrato(item, quando), item.Gravidade, quando, "ana", ate, ate is null ? "já negociado" : null);

    [Fact]
    public void O_adiado_some_ate_o_dia_escolhido_mesmo_que_o_numero_mude()
    {
        var item = Item();
        var adiado = Decisao(item, Hoje, Hoje.AddDays(3));

        var agora = RegraDaPauta.Separar([item, Item(assunto: AssuntoDirecao.ContasVencidas)], [adiado], Hoje);
        agora.AVista.Should().ContainSingle().Which.Assunto.Should().Be(AssuntoDirecao.ContasVencidas);
        agora.Fora.Should().ContainSingle().Which.Decisao.Should().Be(adiado);

        RegraDaPauta.Vale(adiado, Item("4 pacientes devendo"), Hoje.AddDays(2)).Should().BeTrue();
        RegraDaPauta.Vale(adiado, item, Hoje.AddDays(3)).Should().BeFalse("no dia escolhido ele volta");
    }

    [Fact]
    public void O_dispensado_volta_quando_o_problema_muda_ou_depois_do_prazo()
    {
        var item = Item();
        var dispensado = Decisao(item, Hoje);

        RegraDaPauta.Vale(dispensado, item, Hoje.AddDays(RegraDaPauta.DiasDaDispensa - 1)).Should().BeTrue();
        RegraDaPauta.Vale(dispensado, item, Hoje.AddDays(RegraDaPauta.DiasDaDispensa)).Should().BeFalse();
        RegraDaPauta.Vale(dispensado, Item(detalhe: "R$ 1.200,00"), Hoje).Should().BeFalse("o valor mudou: é outro problema");
    }

    [Fact]
    public void O_que_piora_volta_na_hora_nos_dois_casos()
    {
        var pior = Item(gravidade: GravidadeDirecao.Perigo);
        RegraDaPauta.Vale(Decisao(Item(), Hoje, Hoje.AddDays(30)), pior, Hoje).Should().BeFalse();
        RegraDaPauta.Vale(Decisao(Item(), Hoje), pior, Hoje).Should().BeFalse();
        RegraDaPauta.Vale(Decisao(pior, Hoje, Hoje.AddDays(30)), Item(), Hoje).Should().BeTrue("melhorar não traz de volta");
    }

    [Fact]
    public void Cada_meta_e_cada_teto_se_decide_sozinho_e_a_projecao_do_dia_nao_o_traz_de_volta()
    {
        var bsv = Item("Meta em risco: BSV", assunto: AssuntoDirecao.MetaEmRisco, detalhe: "projeção R$ 40.000", referencia: "7");
        var clinica = Item("Meta em risco: clínica", assunto: AssuntoDirecao.MetaEmRisco, referencia: "8");
        var decisao = Decisao(bsv, Hoje);

        RegraDaPauta.Separar([bsv, clinica], [decisao], Hoje).AVista.Should().Equal(clinica);
        RegraDaPauta.Vale(decisao, bsv with { Detalhe = "projeção R$ 41.500" }, Hoje.AddDays(1)).Should().BeTrue();
        RegraDaPauta.Vale(decisao, bsv, new DateOnly(2027, 1, 2)).Should().BeFalse("mês novo, meta nova");
    }

    [Fact]
    public void A_data_e_o_motivo_sao_conferidos_com_frase_que_diz_o_que_fazer()
    {
        RegraDaPauta.ErroDaData(null, Hoje).Should().Be("Escolha o dia em que o item volta.");
        RegraDaPauta.ErroDaData(Hoje, Hoje).Should().Be("Escolha um dia depois de hoje.");
        RegraDaPauta.ErroDaData(Hoje.AddDays(61), Hoje).Should().Be("Adie por no máximo 60 dias.");
        RegraDaPauta.ErroDaData(Hoje.AddDays(60), Hoje).Should().BeNull();

        RegraDaPauta.ErroDoMotivo("  a ").Should().Be("Escreva o motivo, em poucas palavras.");
        RegraDaPauta.ErroDoMotivo(new string('x', 201)).Should().Be("O motivo passa de 200 letras.");
        RegraDaPauta.ErroDoMotivo("já negociado").Should().BeNull();
    }

    [Fact]
    public void A_frase_diz_quem_e_ate_quando()
    {
        RegraDaPauta.Frase(Decisao(Item(), Hoje, new DateOnly(2026, 12, 28))).Should().Be("adiado até 28/12/2026 por ana");
        RegraDaPauta.Frase(Decisao(Item(), Hoje)).Should().Be("dispensado em 21/12/2026 por ana: já negociado");
    }
}

/// <summary>A gravação: uma configuração, sem as vencidas, e com a trilha de quem decidiu.</summary>
public sealed class PautaDaDirecaoServiceTests : IDisposable
{
    private static readonly DateOnly Hoje = new(2026, 12, 21);
    private static readonly ItemDaPauta Devendo = new(AssuntoDirecao.PacientesDevendo, "3 pacientes devendo", "R$ 900,00", GravidadeDirecao.Aviso, "Contas", "contas-receber", "Ver");
    private static readonly ItemDaPauta Estoque = new(AssuntoDirecao.EstoqueMinimo, "2 itens no mínimo", "", GravidadeDirecao.Aviso, "Estoque", "estoque-minimo", "Ver");

    private readonly SqliteConnection _conn;
    private readonly ClinicaDbContext _db;
    private readonly ClinicaRepositorio _repo;
    private readonly PautaDaDirecaoService _pauta;

    public PautaDaDirecaoServiceTests()
    {
        _conn = new("DataSource=:memory:");
        _conn.Open();
        _db = new(new DbContextOptionsBuilder<ClinicaDbContext>().UseSqlite(_conn).Options);
        _db.Database.EnsureCreated();
        _repo = new(_db);
        _pauta = new(_repo);
    }

    public void Dispose() { _db.Dispose(); _conn.Dispose(); }

    [Fact]
    public async Task Adiar_dispensar_e_trazer_de_volta_ficam_gravados_e_na_auditoria()
    {
        (await _pauta.LerAsync()).Should().BeEmpty();

        await _pauta.AdiarAsync(Devendo, Hoje.AddDays(7), Hoje, "ana");
        await _pauta.DispensarAsync(Estoque, "  compra já feita ", Hoje, "ana");

        var gravadas = await new PautaDaDirecaoService(_repo).LerAsync();
        gravadas.Should().HaveCount(2);
        RegraDaPauta.Separar([Devendo, Estoque], gravadas, Hoje).AVista.Should().BeEmpty();
        gravadas.Single(d => d.Dispensado).Motivo.Should().Be("compra já feita");

        await _pauta.TrazerDeVoltaAsync(Devendo, Hoje, "bia");
        RegraDaPauta.Separar([Devendo, Estoque], await _pauta.LerAsync(), Hoje).AVista.Should().Equal(Devendo);

        var trilha = await _db.Auditoria.AsNoTracking().OrderBy(e => e.Id).ToListAsync();
        trilha.Select(e => e.Acao).Should().Equal("PautaAdiada", "PautaDispensada", "PautaTrazidaDeVolta");
        trilha[1].Detalhe.Should().Contain("compra já feita");
        trilha[2].Operador.Should().Be("bia");
    }

    [Fact]
    public async Task Decidir_de_novo_troca_a_decisao_e_a_vencida_sai_do_registro()
    {
        await _pauta.AdiarAsync(Devendo, Hoje.AddDays(1), Hoje, "ana");
        await _pauta.AdiarAsync(Devendo, Hoje.AddDays(3), Hoje, "ana");
        (await _pauta.LerAsync()).Should().ContainSingle().Which.AdiadoAte.Should().Be(Hoje.AddDays(3));

        await _pauta.AdiarAsync(Estoque, Hoje.AddDays(20), Hoje.AddDays(5), "ana");
        (await _pauta.LerAsync()).Should().ContainSingle().Which.Chave.Should().Be(Estoque.Chave);
    }

    /// <summary>
    /// Duas pessoas com a Visão geral aberta: a segunda leu a lista ANTES da primeira gravar, e ainda a tem guardada. As
    /// duas decisões ficam. Antes, a segunda regravava a lista velha e a decisão da primeira sumia sem aviso.
    /// </summary>
    [Fact]
    public async Task Duas_pessoas_decidindo_ao_mesmo_tempo_nao_apagam_a_decisao_uma_da_outra()
    {
        await using var outroDb = new ClinicaDbContext(new DbContextOptionsBuilder<ClinicaDbContext>().UseSqlite(_conn).Options);
        var bia = new PautaDaDirecaoService(new ClinicaRepositorio(outroDb));
        (await bia.LerAsync()).Should().BeEmpty();

        await _pauta.AdiarAsync(Devendo, Hoje.AddDays(7), Hoje, "ana");
        await bia.DispensarAsync(Estoque, "compra já feita", Hoje, "bia");
        (await bia.LerAsync()).Select(d => d.Quem).Should().BeEquivalentTo("ana", "bia");

        // E o desfazer com a lista velha na mão tira só o item dele.
        await _pauta.LerAsync();
        await bia.TrazerDeVoltaAsync(Estoque, Hoje, "bia");
        await _pauta.AdiarAsync(Devendo, Hoje.AddDays(9), Hoje, "ana");
        (await bia.LerAsync()).Should().NotContain(d => d.Chave == Estoque.Chave);
        await using var leitura = new ClinicaDbContext(new DbContextOptionsBuilder<ClinicaDbContext>().UseSqlite(_conn).Options);
        (await new PautaDaDirecaoService(new ClinicaRepositorio(leitura)).LerAsync())
            .Should().ContainSingle().Which.AdiadoAte.Should().Be(Hoje.AddDays(9));
    }

    [Fact]
    public async Task Trazer_de_volta_o_que_ja_voltou_nao_escreve_nada()
    {
        await _pauta.TrazerDeVoltaAsync(Devendo, Hoje, "ana");
        (await _db.Auditoria.CountAsync()).Should().Be(0);
        (await _db.Configuracoes.AnyAsync(c => c.Chave == PautaDaDirecaoService.Chave)).Should().BeFalse();
    }

    [Fact]
    public async Task Sem_data_valida_ou_sem_motivo_nada_e_gravado()
    {
        await _pauta.Invoking(s => s.AdiarAsync(Devendo, Hoje, Hoje, "ana")).Should().ThrowAsync<InvalidOperationException>();
        await _pauta.Invoking(s => s.DispensarAsync(Devendo, " ", Hoje, "ana")).Should().ThrowAsync<InvalidOperationException>();
        (await _pauta.LerAsync()).Should().BeEmpty();
        (await _db.Auditoria.CountAsync()).Should().Be(0);
    }

    [Fact]
    public async Task Registro_ilegivel_mostra_tudo_em_vez_de_esconder()
    {
        await _repo.SalvarConfiguracaoAsync(PautaDaDirecaoService.Chave, "{isto não é uma lista");
        await _repo.SalvarAsync();
        (await _pauta.LerAsync()).Should().BeEmpty();
    }
}

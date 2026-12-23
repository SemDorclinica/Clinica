using System.Globalization;
using Clinica.Application.Modelos;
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
/// A consulta de especialidade no Repasse (homologação do PR 112, dez/2026, pedido do dono: "em repasse, quando é
/// consulta por especialidade, não está tendo o seletor da especialidade para defini-la"). O valor da consulta de UMA
/// especialidade vale para a consulta daquela especialidade, seja o código "Consulta" ou "Consulta de especialidade"
/// (a acupuntura que a Petrobras fatura como consulta de psiquiatria, geriatria ou ginecologia), e a consulta da
/// especialidade sem valor próprio cai no valor padrão da consulta.
/// </summary>
public sealed class RepasseConsultaDeEspecialidadeTests : IDisposable
{
    private static readonly DateOnly Novembro = new(2026, 11, 1);
    private static readonly DateOnly Dezembro = new(2026, 12, 1);
    private static readonly DateOnly Dia = new(2026, 12, 10);
    private const string Psiquiatria = nameof(Especialidade.Psiquiatria);
    private const string Geriatria = nameof(Especialidade.Geriatria);

    // ============================== a escolha da regra, pura ==============================

    private static int _id;

    private static RegraRepasse Valor(TipoCodigo? tipo, decimal valor, string? convenio = null, string? especialidade = null)
        => new()
        {
            Id = ++_id, ProfissionalId = 1, Base = BaseRepasse.ValorPorAtendimento, ValorPorAtendimento = valor,
            TipoGuia = tipo, ConvenioCodigo = convenio, EspecialidadeCodigo = especialidade, VigenteDe = Dezembro, Ativa = true
        };

    private static decimal? Escolhido(IEnumerable<RegraRepasse> regras, TipoCodigo tipo, string? especialidade, string convenio = "Amil")
        => RegraDoRepasse.EscolherRegra(regras, 1, Dia, [convenio], tipo, nameof(ModalidadeAtendimento.Consulta), especialidade)
            ?.ValorPorAtendimento;

    [Fact]
    public void A_consulta_da_especialidade_X_paga_o_valor_de_X_e_a_sem_regra_propria_cai_no_padrao_da_consulta()
    {
        var regras = new[] { Valor(TipoCodigo.Consulta, 40m), Valor(TipoCodigo.ConsultaEspecialidade, 70m, especialidade: Psiquiatria) };

        Escolhido(regras, TipoCodigo.ConsultaEspecialidade, Psiquiatria).Should().Be(70m);
        Escolhido(regras, TipoCodigo.ConsultaEspecialidade, Geriatria).Should().Be(40m, "sem valor próprio, vale o padrão da consulta");
        Escolhido(regras, TipoCodigo.ConsultaEspecialidade, null).Should().Be(40m);
        Escolhido(regras, TipoCodigo.Consulta, Psiquiatria).Should().Be(70m, "a especialidade é da consulta, seja qual for o código");
        Escolhido(regras, TipoCodigo.Consulta, null).Should().Be(40m);
        Escolhido(regras, TipoCodigo.Acupuntura, Psiquiatria).Should().BeNull("a especialidade só alcança a consulta");
    }

    [Fact]
    public void A_especialidade_vence_a_excecao_do_convenio_da_consulta_e_a_excecao_dela_vence_o_padrao_dela()
    {
        var regras = new List<RegraRepasse>
        {
            Valor(TipoCodigo.Consulta, 40m), Valor(TipoCodigo.Consulta, 65m, "Amil"),
            Valor(TipoCodigo.ConsultaEspecialidade, 70m, especialidade: Psiquiatria)
        };
        Escolhido(regras, TipoCodigo.ConsultaEspecialidade, Psiquiatria).Should().Be(70m, "é o valor que a grade mostra para a psiquiatria");
        Escolhido(regras, TipoCodigo.ConsultaEspecialidade, Geriatria).Should().Be(65m, "sem valor próprio, a exceção da consulta na Amil");

        regras.Add(Valor(TipoCodigo.ConsultaEspecialidade, 75m, "Amil", Psiquiatria));
        Escolhido(regras, TipoCodigo.ConsultaEspecialidade, Psiquiatria).Should().Be(75m);
        Escolhido(regras, TipoCodigo.ConsultaEspecialidade, Psiquiatria, "Petrobras").Should().Be(70m);
    }

    [Fact]
    public void A_consulta_de_especialidade_gravada_antes_do_seletor_continua_valendo_so_para_ela()
    {
        var regras = new[] { Valor(TipoCodigo.Consulta, 40m), Valor(TipoCodigo.ConsultaEspecialidade, 60m) };

        Escolhido(regras, TipoCodigo.ConsultaEspecialidade, Geriatria).Should().Be(60m, "a regra própria do tipo vence a da consulta");
        Escolhido(regras, TipoCodigo.Consulta, Geriatria).Should().Be(40m, "e não alcança a consulta comum, como antes");
    }

    [Fact]
    public void D224_a_consulta_de_especialidade_sem_regra_propria_vence_a_excecao_do_convenio_da_consulta()
    {
        // O Dr. Marcos da prévia: Consulta 60,00, Petrobras 80,00 na Consulta e "Qualquer especialidade" 90,00.
        var regras = new List<RegraRepasse>
        {
            Valor(TipoCodigo.Consulta, 60m), Valor(TipoCodigo.Consulta, 80m, "Petrobras"),
            Valor(TipoCodigo.ConsultaEspecialidade, 90m)
        };

        Escolhido(regras, TipoCodigo.ConsultaEspecialidade, Geriatria, "Petrobras").Should().Be(90m,
            "a consulta de especialidade cai na regra dela antes da exceção da Consulta");
        Escolhido(regras, TipoCodigo.ConsultaEspecialidade, Geriatria, "SulAmerica").Should().Be(90m);
        Escolhido(regras, TipoCodigo.Consulta, null, "Petrobras").Should().Be(80m, "a consulta comum segue com a exceção dela");
        Escolhido(regras, TipoCodigo.Consulta, null, "SulAmerica").Should().Be(60m);

        regras.Add(Valor(TipoCodigo.ConsultaEspecialidade, 85m, "Petrobras"));
        Escolhido(regras, TipoCodigo.ConsultaEspecialidade, Geriatria, "Petrobras").Should().Be(85m,
            "a exceção da consulta de especialidade no convênio vence o padrão dela");
        regras.Add(Valor(TipoCodigo.ConsultaEspecialidade, 70m, especialidade: Psiquiatria));
        Escolhido(regras, TipoCodigo.ConsultaEspecialidade, Psiquiatria, "Petrobras").Should().Be(70m,
            "o valor da especialidade continua acima de tudo");
    }

    [Fact]
    public void A_regra_sem_tipo_continua_perdendo_para_a_do_tipo_e_a_do_convenio_como_sempre()
    {
        var geral = Valor(null, 30m);
        var doConvenio = Valor(null, 50m, "Amil");
        var daConsulta = Valor(TipoCodigo.Consulta, 40m);

        Escolhido([geral, daConsulta], TipoCodigo.ConsultaEspecialidade, Geriatria).Should().Be(40m,
            "a consulta alcança a consulta de especialidade acima da regra sem tipo");
        Escolhido([doConvenio, daConsulta], TipoCodigo.ConsultaEspecialidade, Geriatria).Should().Be(50m,
            "a regra do convênio, sem tipo, pesa mais que a consulta alcançando a de especialidade");
        Escolhido([geral, daConsulta], TipoCodigo.Acupuntura, null).Should().Be(30m, "a consulta não alcança outro tipo");
    }

    [Fact]
    public void A_especialidade_do_codigo_vem_do_codigo_e_sem_ela_da_consulta_no_atendimento()
    {
        var atendimento = new Atendimento { EspecialidadeConsulta = Especialidade.Geriatria };
        RegraDoRepasse.EspecialidadeDoCodigo(new CodigoFaturamento
        {
            Tipo = TipoCodigo.ConsultaEspecialidade, Especialidade = Especialidade.Psiquiatria, Atendimento = atendimento
        }).Should().Be(Psiquiatria);
        RegraDoRepasse.EspecialidadeDoCodigo(new CodigoFaturamento { Tipo = TipoCodigo.Consulta, Atendimento = atendimento })
            .Should().Be(Geriatria);
        RegraDoRepasse.EspecialidadeDoCodigo(new CodigoFaturamento { Tipo = TipoCodigo.Acupuntura, Atendimento = atendimento })
            .Should().BeNull();
        new RegraRepasse
        {
            Base = BaseRepasse.ValorPorAtendimento, ValorPorAtendimento = 70m, TipoGuia = TipoCodigo.ConsultaEspecialidade,
            EspecialidadeCodigo = Psiquiatria
        }.Descricao.Should().Be("R$ 70,00 por consulta de psiquiatria");
    }

    // ============================== a grade e o seletor ==============================

    private static T SobInvariante<T>(Func<T> f)
    {
        var anterior = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
            return f();
        }
        finally { CultureInfo.CurrentCulture = anterior; }
    }

    [Fact]
    public void A_celula_da_consulta_mostra_o_padrao_e_as_especialidades_com_valor_proprio()
    {
        var regras = new[]
        {
            Valor(TipoCodigo.Consulta, 40m), Valor(TipoCodigo.Consulta, 65m, "Amil"),
            Valor(TipoCodigo.ConsultaEspecialidade, 70m, especialidade: Psiquiatria),
            Valor(TipoCodigo.ConsultaEspecialidade, 62m, especialidade: Geriatria),
            Valor(TipoCodigo.ConsultaEspecialidade, 66m, "Petrobras", Geriatria)
        };
        var lucas = new Profissional { Id = 1, Nome = "Dr. Lucas", Ordem = 1 };

        var consulta = SobInvariante(() => ValoresDoRepasseNaTela.Montar([lucas], regras, Dezembro)).Single()
            .Celulas.Single(c => c.Tipo == TipoCodigo.Consulta);

        SobInvariante(() => consulta.Texto).Should().Be("40,00", "o valor da especialidade não toma o lugar do padrão");
        consulta.Selo.Should().Be("+1 convênio", "a exceção da geriatria é da geriatria, não da consulta");
        SobInvariante(() => consulta.TextoDasEspecialidades).Should().Be("Geriatria 62,00 +1 convênio · Psiquiatria 70,00");
        SobInvariante(() => ValoresDoRepasseNaTela.NomeDoBotao("Dr. Lucas", consulta))
            .Should().Be("Dr. Lucas · Consulta: 40,00 por atendimento, +1 convênio, 2 especialidades com valor próprio");
        SobInvariante(() => ValoresDoRepasseNaTela.NomeDoBotao("Dr. Lucas", consulta.DasEspecialidades[1]))
            .Should().Be("Dr. Lucas · Consulta de especialidade, Psiquiatria: 70,00 por atendimento");

        var geriatria = ValoresDoRepasseNaTela.Celula(regras, TipoCodigo.ConsultaEspecialidade, especialidade: Geriatria);
        geriatria.Valor.Should().Be(62m);
        geriatria.Excecoes.Single().Valor.Should().Be(66m);
        ValoresDoRepasseNaTela.Celula(regras, TipoCodigo.ConsultaEspecialidade).Valor.Should().BeNull("sem a especialidade, nada");
    }

    [Fact]
    public void O_formulario_lista_todas_as_especialidades_ativas_com_o_valor_de_cada_e_a_de_antes_do_seletor()
    {
        var regras = new[]
        {
            Valor(TipoCodigo.ConsultaEspecialidade, 70m, especialidade: Psiquiatria),
            Valor(TipoCodigo.ConsultaEspecialidade, 75m, "Amil", Psiquiatria),
            Valor(TipoCodigo.ConsultaEspecialidade, 55m, especialidade: "Neurocirurgia"),
            Valor(TipoCodigo.ConsultaEspecialidade, 48m, especialidade: "CodigoSolto"),
            Valor(TipoCodigo.ConsultaEspecialidade, 60m)
        };
        var catalogo = new[]
        {
            (Psiquiatria, "Psiquiatria", true), (Geriatria, "Geriatria", true), ("Neurocirurgia", "Neurocirurgia", false),
            ("Pediatria", "Pediatria", false)
        };

        var linhas = ValoresDoRepasseNaTela.EspecialidadesDoFormulario(catalogo, regras);

        linhas.Select(l => l.Codigo).Should().Equal(Geriatria, "Neurocirurgia", Psiquiatria, "CodigoSolto", null);
        linhas.Select(l => l.Nome).Should().Equal(
            "Geriatria", "Neurocirurgia (desativada)", "Psiquiatria", "CodigoSolto", ValoresDoRepasseNaTela.NomeDaQualquerEspecialidade);
        linhas.Select(l => l.Celula.Valor).Should().Equal(null, 55m, 70m, 48m, 60m);
        linhas.Single(l => l.Codigo == Psiquiatria).Celula.Excecoes.Single().Valor.Should().Be(75m, "a exceção da linha é da especialidade");
        linhas.Should().NotContain(l => l.Codigo == "Pediatria", "a desativada sem valor fica de fora");
    }

    // ============================== gravar e apurar ==============================

    private readonly SqliteConnection _conn;
    private readonly ClinicaDbContext _db;
    private readonly RepasseService _repasses;
    private readonly int _profissional;

    public RepasseConsultaDeEspecialidadeTests()
    {
        _conn = new SqliteConnection("DataSource=:memory:");
        _conn.Open();
        _db = new ClinicaDbContext(new DbContextOptionsBuilder<ClinicaDbContext>().UseSqlite(_conn).Options);
        _db.Database.EnsureCreated();
        _repasses = new RepasseService(new ClinicaRepositorio(_db));
        var pro = new Profissional { Nome = "Dr. Lucas Teste", RegistroConselho = "CRM-RJ 2" };
        _db.Add(pro);
        _db.SaveChanges();
        _profissional = pro.Id;
    }

    public void Dispose() { _db.Dispose(); _conn.Dispose(); }

    private Task<List<RegraRepasse>> RegrasAsync() => _db.RegrasRepasse.AsNoTracking().OrderBy(r => r.Id).ToListAsync();

    [Fact]
    public async Task Salvar_a_consulta_de_especialidade_grava_a_especialidade_do_catalogo_e_sem_ela_recusa()
    {
        await _repasses.DefinirValorAsync(_profissional, TipoCodigo.ConsultaEspecialidade, null, 70m, Dia, "gerente", "psiquiatria");

        var r = (await RegrasAsync()).Single();
        r.TipoGuia.Should().Be(TipoCodigo.ConsultaEspecialidade);
        r.EspecialidadeCodigo.Should().Be(Psiquiatria, "o código como o catálogo o escreve");
        r.ConvenioCodigo.Should().BeNull();
        r.VigenteDe.Should().Be(Dezembro);

        var semEspecialidade = () => _repasses.DefinirValorAsync(_profissional, TipoCodigo.ConsultaEspecialidade, null, 60m, Dia, "gerente");
        await semEspecialidade.Should().ThrowAsync<InvalidOperationException>().WithMessage(ValoresDoRepasseNaTela.MensagemSemEspecialidade);
        var foraDoCatalogo = () => _repasses.DefinirValorAsync(_profissional, TipoCodigo.ConsultaEspecialidade, null, 60m, Dia, "gerente", "Inventada");
        await foraDoCatalogo.Should().ThrowAsync<InvalidOperationException>().WithMessage("*não está no cadastro de especialidades*");
        var naAcupuntura = () => _repasses.DefinirValorAsync(_profissional, TipoCodigo.Acupuntura, null, 60m, Dia, "gerente", Psiquiatria);
        await naAcupuntura.Should().ThrowAsync<InvalidOperationException>().WithMessage("*só vale para a consulta*");
        (await RegrasAsync()).Should().HaveCount(1);
    }

    [Fact]
    public async Task Mudar_e_tirar_o_valor_da_especialidade_mexe_so_nela_e_guarda_a_especialidade_no_reajuste()
    {
        await _repasses.DefinirValorAsync(_profissional, TipoCodigo.Consulta, null, 40m, Novembro, "gerente");
        await _repasses.DefinirValorAsync(_profissional, TipoCodigo.ConsultaEspecialidade, null, 70m, Novembro, "gerente", Psiquiatria);
        await _repasses.DefinirValorAsync(_profissional, TipoCodigo.ConsultaEspecialidade, null, 62m, Novembro, "gerente", Geriatria);

        // Dezembro: a psiquiatria sobe para 75 (reajuste: novembro continua 70).
        await _repasses.DefinirValorAsync(_profissional, TipoCodigo.ConsultaEspecialidade, null, 75m, Dezembro, "gerente", Psiquiatria);
        var regras = await RegrasAsync();
        regras.Single(r => r.ValorPorAtendimento == 70m).VigenteAte.Should().Be(new DateOnly(2026, 11, 30));
        regras.Single(r => r.ValorPorAtendimento == 75m).EspecialidadeCodigo.Should().Be(Psiquiatria, "o reajuste não perde a especialidade");
        regras.Single(r => r.ValorPorAtendimento == 62m).VigenteAte.Should().BeNull("a geriatria não mudou");
        regras.Single(r => r.ValorPorAtendimento == 40m).VigenteAte.Should().BeNull("a consulta não mudou");

        // Tirar a geriatria em dezembro: só ela encerra.
        await _repasses.RemoverValorAsync(_profissional, TipoCodigo.ConsultaEspecialidade, null, Dezembro, "gerente", Geriatria);
        regras = await RegrasAsync();
        regras.Single(r => r.ValorPorAtendimento == 62m).VigenteAte.Should().Be(new DateOnly(2026, 11, 30));
        regras.Single(r => r.ValorPorAtendimento == 75m).VigenteAte.Should().BeNull();
        regras.Single(r => r.ValorPorAtendimento == 40m).VigenteAte.Should().BeNull();
    }

    private static ValorDaCelulaNoLote DaEspecialidade(string? especialidade, decimal? valor, string? convenio = null)
        => new(TipoCodigo.ConsultaEspecialidade, especialidade, convenio, valor);

    private Task<int> TrilhaAsync() => _db.Set<EventoAuditoria>().CountAsync();

    [Fact]
    public async Task O_salvar_grava_varias_especialidades_com_valores_diferentes_de_uma_vez()
    {
        var trilha = await TrilhaAsync();
        var mudaram = await _repasses.DefinirValoresAsync(_profissional,
        [
            new ValorDaCelulaNoLote(TipoCodigo.Consulta, null, null, 40m),
            DaEspecialidade(Psiquiatria, 70m), DaEspecialidade("geriatria", 62m), DaEspecialidade(Geriatria, 66m, "Petrobras"),
            DaEspecialidade(nameof(Especialidade.Ginecologia), null)
        ], Dezembro, "gerente");

        mudaram.Should().Be(4, "a ginecologia em branco não tinha valor: segue a consulta, nada a gravar");
        var regras = await RegrasAsync();
        regras.Should().HaveCount(4);
        regras.Should().OnlyContain(r => r.VigenteDe == Dezembro && r.Ativa && r.VigenteAte == null);
        regras.Single(r => r.EspecialidadeCodigo == Psiquiatria).ValorPorAtendimento.Should().Be(70m);
        regras.Single(r => r.EspecialidadeCodigo == Geriatria && r.ConvenioCodigo == null).ValorPorAtendimento.Should().Be(62m,
            "o código como o catálogo o escreve");
        regras.Single(r => r.ConvenioCodigo == "Petrobras").EspecialidadeCodigo.Should().Be(Geriatria);
        regras.Single(r => r.TipoGuia == TipoCodigo.Consulta).EspecialidadeCodigo.Should().BeNull();
        (await TrilhaAsync()).Should().Be(trilha + 4, "cada regra nova vai à trilha, no mesmo SaveChanges");

        var celulas = ValoresDoRepasseNaTela.Montar([new Profissional { Id = _profissional, Nome = "Dr. Lucas Teste" }], regras, Dezembro)
            .Single().Celulas.Single(c => c.Tipo == TipoCodigo.Consulta);
        celulas.DasEspecialidades.Select(e => e.Codigo).Should().Equal(Geriatria, Psiquiatria);
    }

    [Fact]
    public async Task Limpar_uma_especialidade_encerra_so_a_regra_dela_e_o_reajuste_guarda_o_passado()
    {
        await _repasses.DefinirValoresAsync(_profissional,
            [DaEspecialidade(Psiquiatria, 70m), DaEspecialidade(Geriatria, 62m), DaEspecialidade(Geriatria, 66m, "Petrobras")],
            Novembro, "gerente");

        // Dezembro: a psiquiatria sobe para 75, a geriatria fica sem valor próprio (e sem a exceção da Petrobras).
        var mudaram = await _repasses.DefinirValoresAsync(_profissional,
            [DaEspecialidade(Psiquiatria, 75m), DaEspecialidade(Geriatria, null), DaEspecialidade(Geriatria, null, "Petrobras")],
            Dezembro, "gerente");

        mudaram.Should().Be(3);
        var regras = await RegrasAsync();
        regras.Should().HaveCount(4, "limpar encerra a regra, não apaga");
        regras.Single(r => r.ValorPorAtendimento == 70m).VigenteAte.Should().Be(new DateOnly(2026, 11, 30), "novembro continua 70");
        regras.Single(r => r.ValorPorAtendimento == 75m).Should().Match<RegraRepasse>(r =>
            r.EspecialidadeCodigo == Psiquiatria && r.VigenteDe == Dezembro && r.VigenteAte == null);
        regras.Single(r => r.ValorPorAtendimento == 62m).VigenteAte.Should().Be(new DateOnly(2026, 11, 30));
        regras.Single(r => r.ValorPorAtendimento == 66m).VigenteAte.Should().Be(new DateOnly(2026, 11, 30));

        var dezembro = regras.Where(r => r.Ativa && ValoresDoRepasseNaTela.ValeNoMes(r, Dezembro)).ToList();
        ValoresDoRepasseNaTela.EspecialidadesDaConsulta(dezembro).Select(e => e.Codigo).Should().Equal(Psiquiatria);
    }

    [Fact]
    public async Task O_lote_no_mes_apurado_e_recusado_inteiro_e_sem_mudanca_nao_grava_nem_recusa()
    {
        await _repasses.DefinirValoresAsync(_profissional, [DaEspecialidade(Psiquiatria, 70m)], Novembro, "gerente");
        var trilha = await TrilhaAsync();
        _db.RepassesApurados.Add(new RepasseApurado
        {
            ProfissionalId = _profissional, Inicio = Dezembro, Fim = new DateOnly(2026, 12, 31), Valor = 100m, Atendimentos = 1
        });
        await _db.SaveChangesAsync();

        var mudar = () => _repasses.DefinirValoresAsync(_profissional,
            [DaEspecialidade(Geriatria, 62m), DaEspecialidade(Psiquiatria, 80m)], Dezembro, "gerente");
        await mudar.Should().ThrowAsync<InvalidOperationException>().WithMessage("*já foi fechado*");
        (await RegrasAsync()).Should().ContainSingle("nada do lote foi gravado").Which.ValorPorAtendimento.Should().Be(70m);

        // O formulário salvo sem mexer em nada: nada a gravar, e o mês apurado nem é motivo de recusa.
        (await _repasses.DefinirValoresAsync(_profissional,
            [DaEspecialidade(Psiquiatria, 70m), DaEspecialidade(Geriatria, null), new ValorDaCelulaNoLote(TipoCodigo.Consulta, null, null, null)],
            Dezembro, "gerente")).Should().Be(0);
        (await RegrasAsync()).Should().ContainSingle();
        (await TrilhaAsync()).Should().Be(trilha, "sem mudança, nem a trilha");
    }

    [Fact]
    public async Task O_lote_confere_tudo_antes_de_gravar_um_valor_errado_nao_deixa_a_metade()
    {
        var invalido = () => _repasses.DefinirValoresAsync(_profissional,
            [DaEspecialidade(Psiquiatria, 70m), DaEspecialidade(Geriatria, 62.555m)], Dezembro, "gerente");
        await invalido.Should().ThrowAsync<InvalidOperationException>().WithMessage("*reais e centavos*");
        var foraDoCatalogo = () => _repasses.DefinirValoresAsync(_profissional,
            [DaEspecialidade(Psiquiatria, 70m), DaEspecialidade("Inventada", 50m)], Dezembro, "gerente");
        await foraDoCatalogo.Should().ThrowAsync<InvalidOperationException>().WithMessage("*não está no cadastro de especialidades*");
        var repetida = () => _repasses.DefinirValoresAsync(_profissional,
            [DaEspecialidade(Psiquiatria, 70m), DaEspecialidade("psiquiatria", 72m)], Dezembro, "gerente");
        await repetida.Should().ThrowAsync<InvalidOperationException>().WithMessage("*duas vezes*");
        var semEspecialidade = () => _repasses.DefinirValoresAsync(_profissional, [DaEspecialidade(null, 60m)], Dezembro, "gerente");
        await semEspecialidade.Should().ThrowAsync<InvalidOperationException>().WithMessage(ValoresDoRepasseNaTela.MensagemSemEspecialidade);
        (await RegrasAsync()).Should().BeEmpty();
    }

    [Fact]
    public async Task No_lote_a_regra_de_percentual_da_celula_da_lugar_a_de_valor_no_mesmo_SaveChanges()
    {
        _db.RegrasRepasse.Add(new RegraRepasse
        {
            ProfissionalId = _profissional, Base = BaseRepasse.PercentualDaReceita, Percentual = 30m,
            TipoGuia = TipoCodigo.ConsultaEspecialidade, EspecialidadeCodigo = Psiquiatria, VigenteDe = Novembro, Ativa = true
        });
        await _db.SaveChangesAsync();

        (await _repasses.DefinirValoresAsync(_profissional, [DaEspecialidade(Psiquiatria, 70m)], Dezembro, "gerente")).Should().Be(1);

        var regras = await RegrasAsync();
        regras.Single(r => r.Base == BaseRepasse.PercentualDaReceita).VigenteAte.Should().Be(new DateOnly(2026, 11, 30));
        regras.Single(r => r.Base == BaseRepasse.ValorPorAtendimento).Should().Match<RegraRepasse>(r =>
            r.ValorPorAtendimento == 70m && r.EspecialidadeCodigo == Psiquiatria && r.VigenteDe == Dezembro);
    }

    [Fact]
    public async Task Repasse_do_mes_aplica_o_valor_da_especialidade_e_a_sem_valor_proprio_segue_a_consulta()
    {
        await _repasses.DefinirValorAsync(_profissional, TipoCodigo.Consulta, null, 40m, Dia, "gerente");
        await _repasses.DefinirValorAsync(_profissional, TipoCodigo.ConsultaEspecialidade, null, 70m, Dia, "gerente", Psiquiatria);
        await SessaoDeConvenioAsync("Petrobras", Convenio.Petrobras, TipoCodigo.ConsultaEspecialidade, Especialidade.Psiquiatria);
        await SessaoDeConvenioAsync("Petrobras", Convenio.Petrobras, TipoCodigo.ConsultaEspecialidade, Especialidade.Ginecologia);
        await SessaoDeConvenioAsync("Amil", Convenio.Amil, TipoCodigo.Consulta, null, Especialidade.Psiquiatria);
        await ConsultaParticularAsync(Especialidade.Psiquiatria, pago: 300m);

        var itens = (await _repasses.DoMesAsync(Dezembro)).Single().Itens;

        var petrobras = itens.Where(i => i.TipoCodigo == TipoCodigo.ConsultaEspecialidade).ToList();
        petrobras.Single(i => i.Valor == 70m).Tipo.Should().Be("Consulta de especialidade · Psiquiatria",
            "o demonstrativo mostra por que o valor é outro");
        petrobras.Single(i => i.Valor == 40m).Tipo.Should().Be("Consulta de especialidade",
            "a ginecologia não tem valor próprio e segue a consulta");
        itens.Single(i => i.ConvenioCodigo == "Amil").Valor.Should().Be(70m, "a consulta comum de psiquiatria também é de psiquiatria");
        var particular = itens.Single(i => i.ConvenioCodigo == RegraDoRepasse.CodigoParticular);
        particular.Valor.Should().Be(70m, "o valor padrão vale para todos os convênios e o particular");
        particular.Regra.Should().Be("R$ 70,00 por consulta de psiquiatria");
        itens.Sum(i => i.Valor).Should().Be(250m);
    }

    private async Task SessaoDeConvenioAsync(string codigo, Convenio familia, TipoCodigo tipo, Especialidade? doCodigo,
        Especialidade? doAtendimento = null)
    {
        var paciente = new Paciente { Nome = $"Paciente {codigo} {tipo} {doCodigo}", Convenio = familia, ConvenioCodigo = codigo, Sexo = Sexo.Feminino };
        _db.Pacientes.Add(paciente);
        await _db.SaveChangesAsync();
        var modalidade = tipo is TipoCodigo.Consulta ? ModalidadeAtendimento.Consulta : ModalidadeAtendimento.AcupunturaSimples;
        var atendimento = new Atendimento
        {
            PacienteId = paciente.Id, Data = Dia, Modalidade = modalidade, RealizadoEm = Dia.ToDateTime(new TimeOnly(9, 30)),
            EspecialidadeConsulta = doAtendimento
        };
        _db.Atendimentos.Add(atendimento);
        await _db.SaveChangesAsync();
        _db.Codigos.Add(new CodigoFaturamento
        {
            AtendimentoId = atendimento.Id, Tipo = tipo, Ordem = OrdemCodigo.Primeiro, Especialidade = doCodigo,
            EspecialidadeCodigo = doCodigo?.ToString(), DataPrevistaFaturamento = Dia, Status = StatusCodigo.Baixado, DataBaixa = Dia
        });
        _db.Agendamentos.Add(new Agendamento
        {
            PacienteId = paciente.Id, ProfissionalId = _profissional, AtendimentoId = atendimento.Id,
            DataHora = Dia.ToDateTime(new TimeOnly(9, 0)), Status = StatusAgendamento.Realizado, ModalidadePrevista = modalidade
        });
        await _db.SaveChangesAsync();
    }

    private async Task ConsultaParticularAsync(Especialidade especialidade, decimal pago)
    {
        var paciente = new Paciente
        {
            Nome = "Paciente particular da consulta", Sexo = Sexo.Feminino, Convenio = Convenio.Personalizado,
            ConvenioCodigo = ConvenioCadastro.CodigoParticular
        };
        _db.Pacientes.Add(paciente);
        await _db.SaveChangesAsync();
        var atendimento = new Atendimento
        {
            PacienteId = paciente.Id, Data = Dia, Modalidade = ModalidadeAtendimento.Consulta, EspecialidadeConsulta = especialidade,
            RealizadoEm = Dia.ToDateTime(new TimeOnly(11, 30))
        };
        _db.Atendimentos.Add(atendimento);
        await _db.SaveChangesAsync();
        _db.Codigos.Add(new CodigoFaturamento
        {
            AtendimentoId = atendimento.Id, Tipo = TipoCodigo.Consulta, Ordem = OrdemCodigo.Primeiro,
            DataPrevistaFaturamento = Dia, Status = StatusCodigo.NaoAplicavel
        });
        _db.Agendamentos.Add(new Agendamento
        {
            PacienteId = paciente.Id, ProfissionalId = _profissional, AtendimentoId = atendimento.Id,
            DataHora = Dia.ToDateTime(new TimeOnly(11, 0)), Status = StatusAgendamento.Realizado,
            ModalidadePrevista = ModalidadeAtendimento.Consulta
        });
        _db.Lancamentos.Add(new LancamentoFinanceiro
        {
            Tipo = TipoLancamento.Entrada, Status = StatusLancamento.Realizado, Valor = pago, Data = Dia, DataPagamento = Dia,
            Descricao = "Consulta particular", AtendimentoId = atendimento.Id, FormaPagamento = FormaPagamento.Pix
        });
        await _db.SaveChangesAsync();
    }
}

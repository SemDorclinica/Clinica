using Bunit;
using Clinica.Application;
using Clinica.Application.Modelos;
using Clinica.Application.Servicos;
using Clinica.Domain;
using Clinica.Domain.Entities;
using Clinica.Infrastructure;
using Clinica.Ui.Blazor.Componentes;
using Clinica.Ui.Blazor.Formularios;
using Clinica.Ui.Blazor.Hospedagem;
using Microsoft.Data.Sqlite;
using Microsoft.AspNetCore.Components;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Clinica.Tests;

/// <summary>
/// O formulário do valor do repasse (homologação do PR 112). D214: a recusa se lê bem. D226: salvar sem
/// mudar nada só fecha. D225: a dica da especialidade em branco diz as exceções por convênio.
/// D220: a recusa sai no campo errado, e o link da especialidade leva até a linha dela.
/// </summary>
[Collection(ColecaoDiagnostico.Nome)]
public sealed class ValorDoRepasseFormBlazorTests : IDisposable
{
    private static readonly TimeSpan Prazo = TimeSpan.FromSeconds(20);
    private static readonly DateOnly Mes = new(HoraDaClinica.Agora().Year, HoraDaClinica.Agora().Month, 1);
    private readonly SqliteConnection _conexao = new("Data Source=:memory:");
    private readonly Profissional _medica = new() { Nome = "Dra. Helena Fictícia", Ativo = true };
    private int _gravou, _fechou;

    public ValorDoRepasseFormBlazorTests()
    {
        var ptBr = new System.Globalization.CultureInfo("pt-BR");
        System.Globalization.CultureInfo.CurrentCulture = ptBr;
        System.Globalization.CultureInfo.CurrentUICulture = ptBr;
        _conexao.Open();
        using var db = Banco();
        db.Database.EnsureCreated();
        var gerente = new UsuarioSistema
        {
            Nome = "Gestão fictícia", Login = "gestao.repasse", Perfil = PerfilAcesso.Gerente,
            SenhaHash = "-", SenhaSalt = "-", Ativo = true, DeveTrocarSenha = false
        };
        db.Add(gerente);
        db.Add(_medica);
        db.SaveChanges();
        new SessaoUsuario().Entrar(gerente);
    }

    public void Dispose()
    {
        new SessaoUsuario().Entrar(new UsuarioSistema());
        _conexao.Dispose();
    }

    [Fact]
    public async Task D214_letras_no_valor_padrao_e_na_excecao_dao_frases_que_se_leem()
    {
        await ValorAsync(TipoCodigo.Acupuntura, 40m);
        await ValorAsync(TipoCodigo.Acupuntura, 80m, "Petrobras");
        using var ctx = Contexto();
        var form = Abrir(ctx, TipoCodigo.Acupuntura);

        form.Find("input[aria-label='Valor padrão']").Input("abc");
        Salvar(form);
        Esperar(() => form.Markup.Contains("Informe o valor padrão em reais e centavos (ex.: 80,00)."));
        Assert.DoesNotContain("valor de valor", form.Markup);

        form.Find("input[aria-label='Valor padrão']").Input("40,00");
        form.Find("input[aria-label='Valor Petrobras']").Input("abc");
        Salvar(form);
        Esperar(() => form.Markup.Contains("Informe o valor de Petrobras em reais e centavos (ex.: 80,00)."));
        Assert.Equal(0, _gravou);
    }

    [Fact]
    public async Task D226_salvar_sem_mudar_nada_so_fecha_e_nao_grava_regra()
    {
        using var ctx = Contexto();
        // A célula vazia.
        var vazia = Abrir(ctx, TipoCodigo.Acupuntura);
        Salvar(vazia);
        Esperar(() => _fechou == 1);
        Assert.Equal(0, _gravou);
        Assert.Empty(Regras());

        // A célula com valor, salva como está.
        await ValorAsync(TipoCodigo.Bsv, 150m);
        var comValor = Abrir(ctx, TipoCodigo.Bsv);
        Salvar(comValor);
        Esperar(() => _fechou == 2);
        Assert.Equal(0, _gravou);
        Assert.Single(Regras());

        // Com mudança, quem abriu a gaveta é avisado, como sempre.
        comValor.Find("input[aria-label='Valor padrão']").Input("160,00");
        Salvar(comValor);
        Esperar(() => _gravou == 1);
        Assert.Equal(2, _fechou);
        Assert.Equal(160m, Regras().Single(r => r.Ativa && r.VigenteAte is null).ValorPorAtendimento);
    }

    [Fact]
    public void D226_o_convenio_escolhido_sem_tocar_em_adicionar_tambem_e_gravado()
    {
        using var ctx = Contexto();
        var form = Abrir(ctx, TipoCodigo.Acupuntura);
        form.FindAll("button").First(b => b.TextContent.Contains("Valor diferente por convênio")).Click();
        form.Find("select[aria-label='Convênio da exceção']").Change("Amil");
        form.Find("input[aria-label='Valor da exceção']").Input("65,00");

        Salvar(form);

        Esperar(() => _gravou + _fechou > 0);
        Assert.Equal(1, _gravou);
        var regra = Assert.Single(Regras());
        Assert.Equal(("Amil", 65m), (regra.ConvenioCodigo, regra.ValorPorAtendimento));
    }

    [Fact]
    public async Task D225_a_dica_da_especialidade_diz_as_excecoes_por_convenio_e_acompanha_o_digitado()
    {
        await ValorAsync(TipoCodigo.Consulta, 40m);
        await ValorAsync(TipoCodigo.Consulta, 80m, "Petrobras");
        using var ctx = Contexto();
        var form = Abrir(ctx, TipoCodigo.Consulta, "Geriatria");
        const string campo = "input[aria-label='Valor da consulta de Geriatria']";

        Assert.Contains("(40,00)", form.Markup);
        Assert.Contains("Petrobras 80,00", form.Find(".modal-corpo > p.suave").TextContent);
        Assert.NotEqual("segue 40,00", form.Find(campo).GetAttribute("placeholder"));

        // Sem a exceção, digitada fora aqui mesmo, a dica e o campo voltam ao valor único.
        form.FindAll(".segmentado button").First(b => b.TextContent.Trim() == ValoresDoRepasseNaTela.Rotulo(TipoCodigo.Consulta)).Click();
        form.Find("button[aria-label='Tirar o valor de Petrobras']").Click();
        form.FindAll(".segmentado button").First(b => b.TextContent.Trim() == ValoresDoRepasseNaTela.Rotulo(TipoCodigo.ConsultaEspecialidade)).Click();
        Assert.DoesNotContain("Petrobras", form.Find(".modal-corpo > p.suave").TextContent);
        Assert.Equal("segue 40,00", form.Find(campo).GetAttribute("placeholder"));
    }

    [Fact]
    public async Task D239_a_janela_diz_a_quem_vale_a_regra_de_antes_da_lista()
    {
        await ValorAsync(TipoCodigo.Consulta, 60m);
        using (var db = Banco())
        {
            db.Add(new RegraRepasse
            {
                ProfissionalId = _medica.Id, TipoGuia = TipoCodigo.ConsultaEspecialidade, Ativa = true, VigenteDe = Mes,
                Base = BaseRepasse.ValorPorAtendimento, ValorPorAtendimento = 90m
            });
            await db.SaveChangesAsync();
        }
        using var ctx = Contexto();
        var form = Abrir(ctx, TipoCodigo.Consulta, "Geriatria");

        var dica = form.Find(".modal-corpo > p.suave").TextContent;
        Assert.Contains("(a da Petrobras) segue o valor de Qualquer especialidade (90,00).", dica);
        Assert.Contains("de convênio ou particular, segue o valor padrão da consulta (60,00).", dica);
        Assert.Equal("por convênio", form.Find("input[aria-label='Valor da consulta de Geriatria']").GetAttribute("placeholder"));
        Assert.Contains("segue o valor de Consulta", form.Find(".repasse-especialidade .campo-dica").TextContent);
    }

    [Fact]
    public async Task D220_a_recusa_sai_no_campo_errado_que_recebe_o_foco_e_some_ao_digitar()
    {
        await ValorAsync(TipoCodigo.Consulta, 40m);
        await ValorAsync(TipoCodigo.Consulta, 80m, "Petrobras");
        using var ctx = Contexto();
        // Aberto na consulta, com a exceção errada e a pessoa já na outra aba: a exceção da consulta.
        var form = Abrir(ctx, TipoCodigo.Consulta);
        const string campo = "input[aria-label='Valor Petrobras']";
        form.Find(campo).Input("abc");
        form.FindAll(".segmentado button").First(b => b.TextContent.Trim() == ValoresDoRepasseNaTela.Rotulo(TipoCodigo.ConsultaEspecialidade)).Click();
        Assert.Empty(form.FindAll(campo));

        Salvar(form);

        Esperar(() => form.FindAll(campo).Count == 1 && Focos(ctx) > 0);
        Assert.Equal("true", form.Find(campo).GetAttribute("aria-invalid"));
        var erro = form.Find($"#{form.Find(campo).GetAttribute("aria-describedby")}");
        Assert.Equal("Informe o valor de Petrobras em reais e centavos (ex.: 80,00).", erro.TextContent);
        Assert.Single(form.FindAll(".campo-erro"));
        FocoEm(ctx, form, "Valor Petrobras");

        form.Find(campo).Input("85,00");
        Assert.Empty(form.FindAll(".campo-erro"));
        Assert.Null(form.Find(campo).GetAttribute("aria-invalid"));
        Assert.Equal(0, _gravou);
    }

    [Fact]
    public void D220_o_link_da_especialidade_rola_ate_a_linha_e_foca_o_valor_dela()
    {
        using var ctx = Contexto();
        var form = Abrir(ctx, TipoCodigo.Consulta, "Geriatria");

        Esperar(() => ctx.JSInterop.Invocations.Any(i => i.Identifier == "clinicaChat.rolarAte" && Equals(i.Arguments[0], "repasse-especialidade-Geriatria")));
        Assert.Single(form.FindAll("#repasse-especialidade-Geriatria"));
        FocoEm(ctx, form, "Valor da consulta de Geriatria");
    }

    // ---------------------------------------------------------------------------------------- apoio

    private const string Foco = "Blazor._internal.domWrapper.focus";

    private static int Focos(TestContext ctx) => ctx.JSInterop.Invocations.Count(i => i.Identifier == Foco);

    /// <summary>
    /// O último foco pedido ao navegador foi para este campo (a janela, ao abrir, também pede o dela). A comparação é com a
    /// referência guardada no próprio componente: o bUnit perde a do elemento a cada redesenho.
    /// </summary>
    private static void FocoEm(TestContext ctx, IRenderedComponent<ValorDoRepasseForm> form, string rotulo)
        => Esperar(() =>
        {
            var campo = form.FindComponents<ValorOuPercentual>().Single(c => c.Instance.Rotulo == rotulo).Instance;
            var elemento = (ElementReference)typeof(ValorOuPercentual)
                .GetField("_campo", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(campo)!;
            return ctx.JSInterop.Invocations.LastOrDefault(i => i.Identifier == Foco).Arguments is [ElementReference focado, ..] && focado.Id == elemento.Id;
        });

    private async Task ValorAsync(TipoCodigo tipo, decimal valor, string? convenio = null)
    {
        using var db = Banco();
        await new RepasseService(new ClinicaRepositorio(db)).DefinirValorAsync(_medica.Id, tipo, convenio, valor, Mes, "teste");
    }

    private List<RegraRepasse> Regras()
    {
        using var db = Banco();
        return db.RegrasRepasse.AsNoTracking().Where(r => r.ProfissionalId == _medica.Id).ToList();
    }

    private IRenderedComponent<ValorDoRepasseForm> Abrir(TestContext ctx, TipoCodigo tipo, string? especialidade = null)
    {
        var form = ctx.RenderComponent<ValorDoRepasseForm>(p => p
            .Add(x => x.ProfissionalId, _medica.Id)
            .Add(x => x.Profissional, _medica.Nome)
            .Add(x => x.Tipo, tipo)
            .Add(x => x.Mes, Mes)
            .Add(x => x.Regras, Regras())
            .Add(x => x.Especialidade, especialidade)
            .Add(x => x.AoConcluir, () => { _gravou++; })
            .Add(x => x.AoFechar, () => { _fechou++; }));
        Esperar(() => form.FindAll(".esqueleto").Count == 0 && form.FindAll(".modal-corpo input").Count > 0);
        return form;
    }

    private static void Salvar(IRenderedComponent<ValorDoRepasseForm> form) => form.Find(".modal-rodape button.botao.primario").Click();

    private ClinicaDbContext Banco() => new(new DbContextOptionsBuilder<ClinicaDbContext>().UseSqlite(_conexao).Options);

    private TestContext Contexto()
    {
        var ctx = new TestContext();
        ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        ctx.Services.AddClinica("Host=teste;Database=teste");
        foreach (var d in ctx.Services.Where(d =>
                     d.ServiceType == typeof(DbContextOptions<ClinicaDbContext>) ||
                     d.ServiceType == typeof(DbContextOptions) ||
                     d.ServiceType == typeof(ClinicaDbContext)).ToList())
            ctx.Services.Remove(d);
        ctx.Services.AddDbContext<ClinicaDbContext>(o => o.UseSqlite(_conexao));
        ctx.Services.AddTelasBlazor();
        return ctx;
    }

    private static void Esperar(Func<bool> condicao)
    {
        var prazo = DateTime.UtcNow + Prazo;
        while (DateTime.UtcNow < prazo)
        {
            if (condicao()) return;
            Thread.Sleep(50);
        }
        throw new TimeoutException("A condição não aconteceu a tempo.");
    }
}

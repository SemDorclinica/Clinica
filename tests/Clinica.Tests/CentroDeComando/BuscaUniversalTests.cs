using Bunit;
using Clinica.Ui.Blazor.Hospedagem;
using Clinica.Ui.Blazor.Telas;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Clinica.Application.CentroDeComando;
using Clinica.Domain;
using Clinica.Domain.Entities;
using Clinica.Domain.Entities.CentroDeComando;
using Clinica.Infrastructure;
using Clinica.Infrastructure.CentroDeComando;
using Xunit;

namespace Clinica.Tests.CentroDeComando;

public class BuscaUniversalTests : BancoDoCentroDeComando
{
    private BuscaUniversalService Busca => new(Db);
    private readonly UsuarioSistema _usuario = new() { Login = "busca.ficticia", Nome = "Teste", Perfil = PerfilAcesso.Gerente };
    private IDisposable Entrar()
    {
        Db.Add(_usuario);
        Db.SaveChanges();
        return SessaoUsuario.UsarNesteFluxo(SessaoUsuario.Fotografar(_usuario));
    }

    [Fact]
    public async Task Abre_somente_destinos_permitidos_e_revalida_o_registro()
    {
        using var login = Entrar();
        var p = await PacienteAsync("Paciente de teste");
        var c = await CodigoAsync(await AtendimentoAsync(p, Dezembro), status: StatusCodigo.Baixado);
        var r = new RecebimentoConvenio { ConvenioNome = "Convênio Fictício", ConvenioCodigo = "Amil",
            DataRecebimento = Dezembro, Valor = 50, RegistradoEm = Dezembro.ToDateTime(TimeOnly.MinValue) };
        Db.Add(r);
        await Db.SaveChangesAsync();
        foreach (var (termo, tipo, id) in new[] { ("glosas", TipoDaBusca.Funcao, 0),
            (c.NumeroGuiaReal!, TipoDaBusca.Guia, c.Id), ("ficticio", TipoDaBusca.Recebimento, r.Id) })
        {
            var grupo = Assert.Single((await Busca.BuscarAsync(termo, _ => true)).Grupos.Where(g => g.Tipo == tipo));
            var d = grupo.Itens.First().Destino;
            Assert.Equal(id, d.Id);
            Assert.True(await Busca.ConferirAsync(d, _ => true));
            Assert.False(await Busca.ConferirAsync(d, _ => false));
            // Chave inexistente ou de outro tipo dá a mesma recusa que falta de acesso.
            Assert.False(await Busca.ConferirAsync(d with { Chave = tipo == TipoDaBusca.Funcao ? "chave-ficticia" : "equipe" }, _ => true));
            if (tipo == TipoDaBusca.Funcao)
            {
                Assert.False(await Busca.ConferirAsync(d with { Id = 7 }, _ => true));
                Assert.False(await Busca.ConferirAsync(d, _ => true, "ficha-balcao"));
                continue;
            }
            c.Status = StatusCodigo.Aberto;
            if (tipo == TipoDaBusca.Recebimento) r.CanceladoEm = DateTime.Today;
            await Db.SaveChangesAsync();
            Assert.False(await Busca.ConferirAsync(d, _ => true));
        }
    }

    [Fact]
    public async Task Ficha_so_na_escolha_privada_mascarada_e_sem_reaproveitar_permissao()
    {
        using var login = Entrar();
        var p = await PacienteAsync("Ágata Fictícia");
        const string ficha = "ficha-balcao";
        Assert.Empty((await Busca.BuscarAsync("agata", _ => true)).Grupos);
        Assert.Empty((await Busca.BuscarAsync("ag", _ => true, ficha)).Grupos);
        var item = Assert.Single(Assert.Single((await Busca.BuscarAsync("agata", _ => true, ficha)).Grupos).Itens);
        Assert.Equal(p.Id, item.Destino.Id);
        Assert.DoesNotContain("gata", item.ToString());
        Assert.False(await Busca.ConferirAsync(item.Destino, _ => true));
        Assert.True(await Busca.ConferirAsync(item.Destino, _ => true, ficha));
        _usuario.PermissoesNegadas = Permissao.VerFichaPaciente;
        await Db.SaveChangesAsync();
        Assert.False(await Busca.ConferirAsync(item.Destino, _ => true, ficha));
        Assert.Empty((await Busca.BuscarAsync("agata", _ => true, ficha)).Grupos);
    }

    [Fact]
    public async Task Vinculo_limita_a_escolha_e_cancelamento_remove_acesso()
    {
        _usuario.ProfissionalId = await ProfissionalAsync("Profissional de teste");
        using var login = Entrar();
        var p = await PacienteAsync("Pessoa vinculada");
        await PacienteAsync("Pessoa diferente");
        var a = new Agendamento { PacienteId = p.Id, ProfissionalId = _usuario.ProfissionalId, DataHora = DateTime.Today };
        Db.Add(a);
        await Db.SaveChangesAsync();
        const string chave = "consultorio-prontuario";
        var item = Assert.Single(Assert.Single((await Busca.BuscarAsync("pessoa", _ => true, chave)).Grupos).Itens);
        Assert.Equal(p.Id, item.Destino.Id);
        a.Status = StatusAgendamento.Cancelado;
        await Db.SaveChangesAsync();
        Assert.False(await Busca.ConferirAsync(item.Destino, _ => true, chave));
    }

    [Fact]
    public async Task Limita_pagina_cancela_e_recusa_perfil_e_tela_exclusiva()
    {
        using var login = Entrar();
        for (int i = 0; i < 6; i++) await ProfissionalAsync($"Médica Exemplo {i}");
        async Task<GrupoDaBusca> Pagina(int pagina) => Assert.Single((await Busca.BuscarAsync(
            "medica", _ => true, somente: TipoDaBusca.Profissional, pagina: pagina)).Grupos);
        var primeira = await Pagina(0);
        Assert.True(primeira.Mais);
        Assert.Equal(5, primeira.Itens.Count);
        Assert.DoesNotContain(Assert.Single((await Pagina(1)).Itens), primeira.Itens);
        Assert.False(await Busca.ConferirAsync(new(TipoDaBusca.Funcao, "consultorio-sessoes-enfermagem"), _ => true));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Busca.BuscarAsync("medica", _ => true, ct: new(true)));
        using var negado = SessaoUsuario.UsarNesteFluxo(SessaoUsuario.SemLoginNoServidor);
        Assert.Empty((await Busca.BuscarAsync("medica", _ => true)).Grupos);
    }

    [Fact]
    public async Task Escolha_exige_confirmacao_e_envia_so_o_destino()
    {
        using var login = Entrar();
        var paciente = await PacienteAsync("Flor Fictícia");
        using var ctx = new Bunit.TestContext();
        ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        ctx.Services.AddSingleton<IHostDaTela>(new HostQueAnota());
        ctx.Services.AddSingleton<IBuscaUniversal>(Busca);
        DestinoDaBusca? recebido = null;
        var tela = ctx.RenderComponent<BuscaUniversal>(p => p.Add(x => x.AoAbrir, d =>
        {
            recebido = d;
            return Task.FromResult(true);
        }));
        var prazo = TimeSpan.FromSeconds(10);
        void Clicar(string texto)
        {
            tela.WaitForAssertion(() => Assert.Contains(texto, tela.Markup), prazo);
            tela.FindAll("button").Single(b => b.TextContent.Trim().StartsWith(texto, StringComparison.Ordinal)).Click();
        }
        Clicar("Escolher paciente");
        tela.Find("input").Input("Flor");
        Clicar($"Ficha #{paciente.Id}");
        Assert.Null(recebido);
        Assert.DoesNotContain("Flor", tela.Markup);
        Clicar("Confirmar ficha");
        tela.WaitForAssertion(() => Assert.Equal(new DestinoDaBusca(TipoDaBusca.Paciente, "ficha-balcao", paciente.Id), recebido), prazo);
    }

    [Fact]
    public async Task Numero_com_zeros_a_esquerda_e_guia_e_nao_codigo_interno()
    {
        using var login = Entrar();
        var p = await PacienteAsync("Paciente de teste");
        var a = await AtendimentoAsync(p, Dezembro);
        var c1 = await CodigoAsync(a, status: StatusCodigo.Baixado);
        var c2 = await CodigoAsync(a, status: StatusCodigo.Baixado);
        c1.NumeroGuiaReal = "99999999";
        c2.NumeroGuiaReal = $"{c1.Id:D6}01";
        await Db.SaveChangesAsync();
        var comZeros = Assert.Single((await Busca.BuscarAsync($"{c1.Id:D6}", _ => true)).Grupos.Where(g => g.Tipo == TipoDaBusca.Guia));
        Assert.Equal(c2.Id, Assert.Single(comZeros.Itens).Destino.Id);
        var codigo = Assert.Single((await Busca.BuscarAsync($"#{c1.Id}", _ => true)).Grupos.Where(g => g.Tipo == TipoDaBusca.Guia));
        Assert.Equal(c1.Id, codigo.Itens.First().Destino.Id);
    }

    // Os testes rodam em SQLite e a clínica em Postgres: as consultas da busca precisam COMPILAR
    // no Npgsql, inclusive a cadeia de REPLACE sem acento e o recorte da inicial na escolha privada.
    [Theory]
    [InlineData(null)]
    [InlineData(4)]
    public void As_consultas_da_busca_traduzem_para_o_postgres(int? vinculo)
    {
        using var db = new ClinicaDbContext(new DbContextOptionsBuilder<ClinicaDbContext>()
            .UseNpgsql("Host=nao-conecta;Database=x;Username=u;Password=p").Options);
        var sql = new BuscaUniversalService(db).ConsultasParaTraducao(vinculo)
            .Select(q => q.ToQueryString()).ToList();
        Assert.Equal(4, sql.Count);
        Assert.All(sql, s => Assert.Contains("replace", s, StringComparison.OrdinalIgnoreCase));
        Assert.Contains("substring", sql[0], StringComparison.OrdinalIgnoreCase);
        Assert.Equal(vinculo != null, sql[0].Contains("Agendamentos"));
    }

    [Fact]
    public void Enter_durante_a_consulta_abre_o_primeiro_resultado_quando_ela_responde()
    {
        var lenta = new BuscaQueSegura();
        using var ctx = new Bunit.TestContext();
        ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        ctx.Services.AddSingleton<IHostDaTela>(new HostQueAnota());
        ctx.Services.AddSingleton<IBuscaUniversal>(lenta);
        DestinoDaBusca? recebido = null;
        var tela = ctx.RenderComponent<BuscaUniversal>(p => p.Add(x => x.AoAbrir, d => { recebido = d; return Task.FromResult(true); }));
        tela.WaitForAssertion(() => Assert.Equal(1, lenta.Chamadas), TimeSpan.FromSeconds(10));
        lenta.Responder();
        tela.Find("input").Input("glosas");
        tela.Find("input").KeyDown("Enter");
        Assert.Null(recebido);
        tela.WaitForAssertion(() => Assert.Equal(2, lenta.Chamadas), TimeSpan.FromSeconds(10));
        lenta.Responder();
        tela.WaitForAssertion(() => Assert.Equal(new DestinoDaBusca(TipoDaBusca.Funcao, "faturamento-glosas"), recebido), TimeSpan.FromSeconds(10));
    }

    private sealed class BuscaQueSegura : IBuscaUniversal
    {
        private TaskCompletionSource _sinal = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public int Chamadas;
        public void Responder() { var s = _sinal; _sinal = new(TaskCreationOptions.RunContinuationsAsynchronously); s.TrySetResult(); }
        public async Task<ResultadoDaBusca> BuscarAsync(string termo, Func<string, bool> temTela, string? escolhaPrivada = null,
            TipoDaBusca? somente = null, int pagina = 0, IReadOnlyList<string>? favoritos = null, CancellationToken ct = default)
        {
            var sinal = _sinal;
            Interlocked.Increment(ref Chamadas);
            await sinal.Task.WaitAsync(ct);
            return new([new(TipoDaBusca.Funcao, [new(new(TipoDaBusca.Funcao, "faturamento-glosas"), "Glosas", "Faturamento")], false)], false);
        }
        public Task<bool> ConferirAsync(DestinoDaBusca destino, Func<string, bool> temTela, string? escolhaPrivada = null,
            CancellationToken ct = default) => Task.FromResult(true);
    }

    private sealed class HostQueAnota : IHostDaTela
    {
        public List<string> Navegacoes { get; } = [];
        public bool TemTela(string chave) => true;
        public Task<string?> ExportarCsvAsync(IReadOnlyList<string> cabecalho, IReadOnlyList<IReadOnlyList<string>> linhas, string nomeArquivo) => Task.FromResult<string?>(null);
        public Task<string?> SalvarEAbrirAsync(byte[] conteudo, string nomeSugerido, string filtro, string extensao) => Task.FromResult<string?>(null);
        public Task<ArquivoEscolhido?> EscolherArquivoAsync(string filtro, string titulo) => Task.FromResult<ArquivoEscolhido?>(null);
        public Task<bool> CopiarAsync(string texto) => Task.FromResult(true);
        public Task<bool> NavegarAsync(string chave) { Navegacoes.Add(chave); return Task.FromResult(true); }
        public Task<bool> AbrirEnderecoAsync(string url) => Task.FromResult(false);
        public Task<bool> AbrirFichaDoPacienteAsync(int pacienteId) => Task.FromResult(false);
        public Task<string?> PerguntarOndeSalvarAsync(string n, string f, string e) => Task.FromResult<string?>(null);
        public Task<string?> PerguntarPastaAsync(string t) => Task.FromResult<string?>(null);
        public Task<string?> GravarArquivoAsync(string c, byte[] b) => Task.FromResult<string?>(null);
    }
}

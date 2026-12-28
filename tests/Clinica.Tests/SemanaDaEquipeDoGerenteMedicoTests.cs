using Bunit;
using Clinica.Application.Modelos;
using Clinica.Application.Servicos;
using Clinica.Domain;
using Clinica.Domain.Entities;
using Clinica.Infrastructure;
using Clinica.Ui.Blazor.Componentes;
using Clinica.Ui.Blazor.Hospedagem;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Clinica.Tests;

/// <summary>
/// D69 e D166 (homologação do PR 108, 19/12/2026, casos F11.3 e F11.4): o Gerente geral com médico
/// ligado ao acesso abria a Agenda › Semana da equipe e via "Minha semana" com só as sessões dele (33
/// contra 117 do gerente sem médico), e o "Ver sessões" do cartão "Sessões sem evolução" da Mesa abria
/// 53 com o cartão dizendo 177. A porta da EQUIPE (<c>agenda-semana-equipe</c>, <c>agenda-sem-evolucao</c>)
/// mostra a clínica inteira aos dois logins; a do Clínico (<c>consultorio-semana</c>) segue com as dele,
/// e quem atende (o Prof. Teste) continua vendo só as dele pelas duas.
/// </summary>
[Collection(ColecaoDiagnostico.Nome)]
public sealed class SemanaDaEquipeDoGerenteMedicoTests : IClassFixture<BancoDasTelas>, IDisposable
{
    private static readonly TimeSpan Prazo = TimeSpan.FromSeconds(20);
    private readonly BancoDasTelas _banco;

    public SemanaDaEquipeDoGerenteMedicoTests(BancoDasTelas banco)
    {
        _banco = banco;
        var ptBr = new System.Globalization.CultureInfo("pt-BR");
        System.Globalization.CultureInfo.CurrentCulture = ptBr;
        System.Globalization.CultureInfo.CurrentUICulture = ptBr;
    }

    public void Dispose() => new SessaoUsuario().Entrar(new UsuarioSistema());

    private static SessaoUsuario Sessao(PerfilAcesso perfil, int? profissionalId)
    {
        var s = new SessaoUsuario();
        s.Entrar(new UsuarioSistema { Nome = "Teste", Login = "teste", Perfil = perfil, Ativo = true, ProfissionalId = profissionalId });
        return s;
    }

    [Fact]
    public void A_porta_da_equipe_lista_a_clinica_para_o_gerente_com_medico_e_a_dele_para_quem_atende()
    {
        var gerenteMedico = Sessao(PerfilAcesso.Gerente, 7);
        Assert.Null(MinhaSemanaNaTela.ProfissionalDaLista(gerenteMedico, entradaDaEquipe: true));
        Assert.True(MinhaSemanaNaTela.DaEquipe(gerenteMedico, entradaDaEquipe: true));
        Assert.Null(MinhaSemanaNaTela.MotivoDaLista(gerenteMedico, entradaDaEquipe: true));
        // Pelo Clínico (Minha agenda), a lista continua a dele.
        Assert.Equal(7, MinhaSemanaNaTela.ProfissionalDaLista(gerenteMedico, entradaDaEquipe: false));
        Assert.False(MinhaSemanaNaTela.DaEquipe(gerenteMedico, entradaDaEquipe: false));

        // O gerente sem médico: a clínica pelas duas portas, sem o aviso de vincular pela da equipe.
        var gerente = Sessao(PerfilAcesso.Gerente, null);
        Assert.Null(MinhaSemanaNaTela.ProfissionalDaLista(gerente, entradaDaEquipe: true));
        Assert.Null(MinhaSemanaNaTela.MotivoDaLista(gerente, entradaDaEquipe: true));

        // O Prof. Teste continua vendo só as dele, por qualquer porta.
        var profissional = Sessao(PerfilAcesso.Profissional, 7);
        Assert.Equal(7, MinhaSemanaNaTela.ProfissionalDaLista(profissional, entradaDaEquipe: true));
        Assert.False(MinhaSemanaNaTela.DaEquipe(profissional, entradaDaEquipe: true));
    }

    [Fact]
    public void A_semana_da_equipe_mostra_o_mesmo_ao_gerente_com_e_sem_medico_e_o_clinico_mostra_a_dele()
    {
        var comMedico = _banco.GerenteVinculadoAProfissional();
        AssegurarSessaoDeOutroProfissional(comMedico.ProfissionalId!.Value);

        new SessaoUsuario().Entrar(_banco.Gerente);
        var (tituloSem, resumoSem) = Abrir(typeof(Clinica.Ui.Blazor.Telas.SemanaDaEquipe));

        new SessaoUsuario().Entrar(comMedico);
        var (tituloCom, resumoCom) = Abrir(typeof(Clinica.Ui.Blazor.Telas.SemanaDaEquipe));
        var (tituloClinico, resumoClinico) = Abrir(typeof(Clinica.Ui.Blazor.Telas.MinhaSemana));

        Assert.Equal(MinhaSemanaNaTela.TituloDaEquipe, tituloCom);
        Assert.Equal(resumoSem, resumoCom);
        Assert.Equal(MinhaSemanaNaTela.TituloDaEquipe, tituloSem);
        // O Clínico (Minha agenda › Semana) continua com as dele — e é OUTRO número.
        Assert.Equal("Minha semana", tituloClinico);
        Assert.NotEqual(resumoCom, resumoClinico);
    }

    /// <summary>A mesma tela mora em dois setores: na Gestão o título é o nome da aba; na Recepção, o de sempre.</summary>
    [Theory]
    [InlineData(typeof(Clinica.Ui.Blazor.Telas.SemanaDaEquipe), "Equipe na semana", "Equipe na semana")]
    [InlineData(typeof(Clinica.Ui.Blazor.Telas.SemanaDaEquipe), "Semana da equipe", "Semana da equipe")]
    [InlineData(typeof(Clinica.Ui.Blazor.Telas.VisaoGeralDaAgenda), "Ocupação", "Ocupação")]
    [InlineData(typeof(Clinica.Ui.Blazor.Telas.VisaoGeralDaAgenda), "Visão geral", "Visão geral da agenda")]
    public void Na_Gestao_o_titulo_e_o_nome_da_aba(Type tela, string aba, string titulo)
    {
        new SessaoUsuario().Entrar(_banco.Gerente);
        using var ctx = Contexto();
        ctx.RenderTree.TryAdd<Microsoft.AspNetCore.Components.CascadingValue<string>>(p => p
            .Add(x => x.Name, CabecalhoPagina.AbaDaNavegacao).Add(x => x.Value, aba));
        var raiz = ctx.RenderComponent<Raiz>(p => p.Add(x => x.Tela, tela));
        Assert.Equal(titulo, raiz.Find("header.cabecalho h1").TextContent.Trim());
    }

    [Fact]
    public void O_sem_evolucao_da_equipe_diz_o_mesmo_numero_que_o_cartao_da_mesa()
    {
        var comMedico = _banco.GerenteVinculadoAProfissional();
        AssegurarSessaoDeOutroProfissional(comMedico.ProfissionalId!.Value);
        var hoje = DateOnly.FromDateTime(DateTime.Today);

        int daClinica, dele;
        using (var ctx = Contexto())
        {
            var servico = ctx.Services.GetRequiredService<ConsultorioService>();
            // O cartão da Mesa conta RegistrosPendentesAsync(hoje, null) (PainelDirecaoService).
            daClinica = servico.RegistrosPendentesAsync(hoje, null).GetAwaiter().GetResult().Count;
            dele = servico.RegistrosPendentesAsync(hoje, comMedico.ProfissionalId).GetAwaiter().GetResult().Count;
        }
        Assert.True(daClinica > dele, "as sementes precisam de sessão sem evolução de outro profissional");

        new SessaoUsuario().Entrar(comMedico);
        var (titulo, resumo) = Abrir(typeof(Clinica.Ui.Blazor.Telas.SessoesSemEvolucaoDaEquipe), sobretitulo: true);
        Assert.Equal(MinhaSemanaNaTela.SobretituloSemEvolucaoDaEquipe, titulo);
        Assert.Equal(RegistrosPendentesNaTela.Resumo(daClinica, daClinica, false), resumo);
    }

    [Fact]
    public void D166_pela_semana_da_equipe_o_gerente_medico_abre_a_sessao_do_outro_medico_ligada_ao_horario()
    {
        var comMedico = _banco.GerenteVinculadoAProfissional();
        var (agendamento, paciente) = AssegurarSessaoDeOutroProfissional(comMedico.ProfissionalId!.Value);
        new SessaoUsuario().Entrar(comMedico);

        var posto = new PostoEspiao();
        using var ctx = Contexto();
        ctx.Services.AddSingleton<IPostoDoConsultorio>(posto);
        var raiz = ctx.RenderComponent<Raiz>(p => p.Add(x => x.Tela, typeof(Clinica.Ui.Blazor.Telas.SemanaDaEquipe)));
        Assentar(raiz);

        // O cartão da sessão de HOJE do outro médico está na semana da equipe e abre o paciente COM o horário:
        // a tela do paciente fica ligada a ele (não "Escolhido na busca"), e o finalizar segue o critério 6.
        raiz.FindAll("button.cs-cartao").First(b => b.TextContent.Contains(paciente)).Click();
        var aberto = Assert.Single(posto.Abertos);
        Assert.NotNull(aberto.AgendamentoId);
        Assert.Contains(aberto.AgendamentoId!.Value, agendamento);
        Assert.True(FinalizacaoDaSessao.ComoGerente(PerfilAcesso.Gerente, comMedico.ProfissionalId, OutroProfissional(comMedico.ProfissionalId!.Value)));
    }

    private int OutroProfissional(int profissionalDoGerente)
    {
        using var db = new ClinicaDbContext(new DbContextOptionsBuilder<ClinicaDbContext>().UseSqlite(_banco.Conexao).Options);
        return db.Profissionais.Where(p => p.Id != profissionalDoGerente).Select(p => p.Id).First();
    }

    private sealed class PostoEspiao : IPostoDoConsultorio
    {
        public List<PacienteNoPosto> Abertos { get; } = [];
        public bool Disponivel => true;
        public Task<bool> AbrirNoPostoAsync(PacienteNoPosto paciente, DestinoNoPosto destino) { Abertos.Add(paciente); return Task.FromResult(true); }
        public IDisposable? EscutarAgenda(Func<Task> reler) => null;
    }

    /// <summary>
    /// A guarda da prova: OUTRO profissional tem uma sessão realizada ontem, sem evolução, e uma marcada hoje
    /// (a semana de hoje sempre a mostra). Sem isso, "a clínica" e "a dele" poderiam ser o mesmo número.
    /// </summary>
    private (IReadOnlyList<int> Agendamentos, string Paciente) AssegurarSessaoDeOutroProfissional(int profissionalDoGerente)
    {
        using var db = new ClinicaDbContext(new DbContextOptionsBuilder<ClinicaDbContext>().UseSqlite(_banco.Conexao).Options);
        var outro = db.Profissionais.Where(p => p.Id != profissionalDoGerente).Select(p => p.Id).First();
        var paciente = db.Pacientes.OrderBy(p => p.Id).Select(p => new { p.Id, p.Nome }).First();
        var ontem = DateTime.Today.AddDays(-1).AddHours(6).AddMinutes(5);
        var hoje = DateTime.Today.AddHours(6).AddMinutes(5);
        (IReadOnlyList<int>, string) Resultado() => (db.Agendamentos
            .Where(a => a.ProfissionalId == outro && (a.DataHora == ontem || a.DataHora == hoje)).Select(a => a.Id).ToList(), paciente.Nome);
        if (db.Agendamentos.Any(a => a.ProfissionalId == outro && a.DataHora == ontem)) return Resultado();
        Agendamento Novo(DateTime quando, StatusAgendamento status) => new()
        {
            PacienteId = paciente.Id, ProfissionalId = outro, DataHora = quando, DuracaoMinutos = 30, Status = status,
            ModalidadePrevista = ModalidadeAtendimento.AcupunturaSimples, ModalidadeCodigo = nameof(ModalidadeAtendimento.AcupunturaSimples),
            CriadoPor = "recepcao", CriadoEm = quando.AddDays(-2)
        };
        db.Add(Novo(ontem, StatusAgendamento.Realizado));
        db.Add(Novo(hoje, StatusAgendamento.Agendado));
        db.SaveChanges();
        return Resultado();
    }

    private (string Titulo, string Resumo) Abrir(Type tela, bool sobretitulo = false)
    {
        using var ctx = Contexto();
        var raiz = ctx.RenderComponent<Raiz>(p => p.Add(x => x.Tela, tela));
        Assentar(raiz);
        var titulo = sobretitulo ? raiz.Find("header.cabecalho .sobretitulo").TextContent : raiz.Find("header.cabecalho h1").TextContent;
        var resumo = sobretitulo
            ? raiz.Find("header.cabecalho .subtitulo").TextContent
            : raiz.FindAll("p.con-contexto").Select(p => p.TextContent).FirstOrDefault() ?? string.Empty;
        return (titulo.Trim(), resumo.Trim());
    }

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
        ctx.Services.AddDbContext<ClinicaDbContext>(o => o.UseSqlite(_banco.Conexao));
        ctx.Services.AddTelasBlazor();
        ctx.Services.AddSingleton<IHostDaTela>(new HostMudo());
        return ctx;
    }

    private static void Assentar(IRenderedComponent<Raiz> tela)
    {
        var prazo = DateTime.UtcNow + Prazo;
        var anterior = string.Empty;
        var estavel = 0;
        while (DateTime.UtcNow < prazo)
        {
            Thread.Sleep(50);
            var agora = tela.Markup;
            estavel = agora == anterior ? estavel + 1 : 0;
            anterior = agora;
            if (estavel >= 3 && !agora.Contains("class=\"esqueleto\"")) return;
        }
        throw new TimeoutException("A tela não terminou de carregar.");
    }

    private sealed class HostMudo : IHostDaTela
    {
        public Task<string?> ExportarCsvAsync(IReadOnlyList<string> c, IReadOnlyList<IReadOnlyList<string>> l, string n) => Task.FromResult<string?>(null);
        public Task<string?> SalvarEAbrirAsync(byte[] c, string n, string f, string e) => Task.FromResult<string?>(null);
        public Task<ArquivoEscolhido?> EscolherArquivoAsync(string f, string t) => Task.FromResult<ArquivoEscolhido?>(null);
        public Task<bool> CopiarAsync(string texto) => Task.FromResult(true);
        public Task<bool> NavegarAsync(string chave) => Task.FromResult(false);
        public Task<bool> AbrirEnderecoAsync(string url) => Task.FromResult(false);
        public Task<bool> AbrirFichaDoPacienteAsync(int pacienteId) => Task.FromResult(false);
        public Task<string?> PerguntarOndeSalvarAsync(string n, string f, string e) => Task.FromResult<string?>(null);
        public Task<string?> PerguntarPastaAsync(string t) => Task.FromResult<string?>(null);
        public Task<string?> GravarArquivoAsync(string c, byte[] b) => Task.FromResult<string?>(null);
    }
}

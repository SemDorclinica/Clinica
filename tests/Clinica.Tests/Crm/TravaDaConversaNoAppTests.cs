using Clinica.Application.Abstracoes;
using Clinica.Application.Servicos;
using Clinica.Crm.Contracts;
using PreviaBlazor;
using Xunit;
using Ids = PreviaBlazor.CrmDeMentira.Ids;

namespace Clinica.Tests.Crm;

/// <summary>
/// A TRAVA DA CONVERSA NOS APPS (dez/2026, decisão do dono: "duas pessoas diferentes não podem responder a mesma
/// conversa"). O que a tela MOSTRA dela (<see cref="TravaDaConversaNoApp"/>), a última notícia que ela guarda
/// (<see cref="TravasNaTela"/>), o menu do balão e o CRM de mentira, que tem de recusar como o CRM recusa.
/// </summary>
public sealed class TravaDaConversaNoAppTests
{
    private const int Usuario = 1;
    private static readonly DateTimeOffset Agora = new(2026, 12, 16, 17, 20, 0, TimeSpan.Zero); // 14:20 na clínica

    private static AppConversationLock Trava(string nome = "Bruna Reis", int segundos = 12 * 60 + 20)
        => new("bruna", nome, Agora.AddSeconds(segundos));

    private static string NovoId() => Guid.NewGuid().ToString("D");

    // ---------------------------------------------------------------- o que a tela mostra

    [Fact]
    public void A_faixa_diz_quem_responde_e_a_hora_em_que_solta_arredondada_para_cima()
    {
        var t = Trava(); // 14:32:20
        Assert.Equal("Bruna está respondendo esta conversa", TravaDaConversaNoApp.Titulo(t));
        Assert.Equal("Libera às 14:33 se parar de responder", TravaDaConversaNoApp.Libera(t));
        Assert.Equal("Bruna respondendo", TravaDaConversaNoApp.Selo(t));
        Assert.Equal("Tira a conversa da lista, mas não solta a trava: Bruna continua respondendo", TravaDaConversaNoApp.ResolverSemSoltar(t));
        Assert.Equal("14:32", TravaDaConversaNoApp.Hora(Agora.AddMinutes(12))); // em cima do minuto, não sobe
        Assert.Equal("Bruna está respondendo esta conversa. Libera às 14:33 se parar de responder. Use a nota interna para falar com a equipe.",
            TravaDaConversaNoApp.Frase(t));
    }

    [Fact]
    public void Sem_nome_a_faixa_nao_fica_em_branco()
    {
        Assert.Equal("Outra pessoa da equipe respondendo", TravaDaConversaNoApp.Selo(Trava(nome: " ")));
    }

    [Fact]
    public void A_trava_vencida_vale_como_nenhuma()
    {
        Assert.NotNull(TravaDaConversaNoApp.Vigente(Trava(segundos: 1), Agora));
        Assert.Null(TravaDaConversaNoApp.Vigente(Trava(segundos: 0), Agora));
        Assert.Null(TravaDaConversaNoApp.Vigente(null, Agora));
    }

    // ---------------------------------------------------------------- a última notícia

    private static AppConversationSummary Linha(string id, AppConversationLock? trava)
        => new(id, "Maria", "5522", "whatsapp", "5522", "Recepção", null, false, 1, Agora, Agora, null, "", 0, "Oi", false, false, null, null, Lock: trava);

    [Fact]
    public void A_batida_so_conta_as_linhas_que_o_desde_trouxe()
    {
        var travas = new TravasNaTela();
        var velha = Linha("a", null);
        travas.DaLista(null, [velha, Linha("b", Trava())]);
        Assert.Null(travas.De("a", Agora));
        Assert.Equal("bruna", travas.De("b", Agora)?.AgentId);

        // O 409 chegou depois da leitura: a linha "a" que a batida manteve (MESMA referência) não o desfaz…
        travas.Souber("a", Trava());
        travas.DaLista([velha], [velha]);
        Assert.NotNull(travas.De("a", Agora));

        // …mas a linha nova do ?desde= (a trava soltou no Resolver) desfaz.
        travas.DaLista([velha], [Linha("a", null)]);
        Assert.Null(travas.De("a", Agora));
        Assert.Null(travas.De(null, Agora));
    }

    // ---------------------------------------------------------------- o menu do balão

    [Fact]
    public void Com_a_trava_o_menu_do_balao_nao_leva_nada_ao_paciente_e_a_nota_continua()
    {
        var m = new ItemDaConversa(TipoNaLinhaDoTempo.Recebida, "Posso remarcar?", "10:00", Id: "m1");
        var acesso = new AcessoNoMenu(PodeEscrever: true, PodeVerFicha: true, PodeGuardarNaFicha: true, SemDor: true);
        var menu = MenuDoWhatsApp.DaMensagem(m, "", janelaLivre: true, sms: false, fichaConferida: true, acesso, Agora,
            travada: "Bruna está respondendo esta conversa");

        Assert.Equal("Bruna está respondendo esta conversa", menu.Single(i => i.Acao == AcaoNaMensagem.Responder).Motivo);
        Assert.Equal("Bruna está respondendo esta conversa", menu.Single(i => i.Acao == AcaoNaMensagem.Reagir).Motivo);
        Assert.Null(menu.Single(i => i.Acao == AcaoNaMensagem.NotaSobre).Motivo);
        Assert.Null(menu.Single(i => i.Acao == AcaoNaMensagem.CopiarTexto).Motivo);
    }

    // ---------------------------------------------------------------- o CRM de mentira recusa como o CRM

    private static async Task<T> Como<T>(string quem, Func<Task<T>> ato)
    {
        using var _ = CrmDeMentira.ComoNaAba(() => quem);
        return await ato();
    }

    [Fact]
    public async Task A_segunda_pessoa_toma_409_com_a_frase_em_todo_envio_e_a_nota_passa()
    {
        var crm = new CrmDeMentira(null);
        var maria = await crm.AbrirConversaAsync(Usuario, Ids.Maria);
        var depois = await Como("ana", () => crm.ResponderAsync(Usuario, Ids.Maria, new AppReply(maria.Version, NovoId(), "Oi, Maria!")));
        Assert.Null(depois.Lock); // a trava é de quem pergunta: não vem

        var vista = await Como("bruna", () => crm.AbrirConversaAsync(Usuario, Ids.Maria));
        Assert.Equal("ana", vista.Lock?.AgentId);
        Assert.Equal("ana", (await Como("bruna", () => crm.ListarConversasAsync(Usuario))).Single(c => c.Id == Ids.Maria).Lock?.AgentId);

        var recebida = vista.Messages.Last(x => x.Direction == "in").Id;
        foreach (var envio in new Func<Task<AppConversation>>[]
                 {
                     () => crm.ResponderAsync(Usuario, Ids.Maria, new AppReply(vista.Version, NovoId(), "Oi de novo")),
                     () => crm.CompartilharAsync(Usuario, Ids.Maria, new AppShare(vista.Version, NovoId(), "location", null)),
                     () => crm.AgendarAsync(Usuario, Ids.Maria, new AppSchedule(NovoId(), "Mais tarde", DateTimeOffset.UtcNow.AddHours(1))),
                     () => crm.ReagirAsync(Usuario, Ids.Maria, new AppReact(recebida, "👍")),
                 })
        {
            var recusa = await Assert.ThrowsAsync<RecusaDoCrm>(() => Como("bruna", envio));
            Assert.Equal(409, recusa.Status);
            Assert.False(recusa.Conflito); // não é "alguém mexeu": reler não resolve
            Assert.Equal("ana", recusa.Trava?.AgentId);
            Assert.StartsWith("Ana está respondendo esta conversa. Libera às ", recusa.Message);
        }

        var atual = await crm.AbrirConversaAsync(Usuario, Ids.Maria); // o envio da Ana avança (sending → accepted) e muda a versão
        var anotada = await Como("bruna", () => crm.AnotarAsync(Usuario, Ids.Maria, new AppNoteRequest(atual.Version, NovoId(), "Ana, ela pediu a tarde.")));
        Assert.Contains(anotada.Notes, n => n.AgentId == "bruna");
        Assert.Single(anotada.Messages, x => x.Text == "Oi, Maria!");
    }

    [Fact]
    public async Task O_pulso_de_quem_digita_toma_a_trava_e_o_da_outra_pessoa_so_a_ve()
    {
        var crm = new CrmDeMentira(null);
        Assert.Null((await Como("ana", () => crm.EscrevendoAsync(Usuario, Ids.Carlos))).Lock);
        Assert.Equal("ana", (await Como("bruna", () => crm.EscrevendoAsync(Usuario, Ids.Carlos))).Lock?.AgentId);
        Assert.Null((await Como("ana", () => crm.QuemEscreveAsync(Usuario, Ids.Carlos))).Lock);
    }

    [Fact]
    public async Task Quinze_minutos_e_o_Resolver_de_quem_tem_soltam()
    {
        var crm = new CrmDeMentira(null);
        crm.Travar(Ids.Carlos, "ana");
        crm.PassarTempo(TimeSpan.FromMinutes(15));
        Assert.Null((await Como("bruna", () => crm.AbrirConversaAsync(Usuario, Ids.Carlos))).Lock);

        crm.Travar(Ids.Carlos, "ana");
        var carlos = await crm.AbrirConversaAsync(Usuario, Ids.Carlos);
        // O Resolver de OUTRA pessoa não solta.
        carlos = await Como("bruna", () => crm.MarcarResolvidaAsync(Usuario, Ids.Carlos, new AppResolved(carlos.Version, true)));
        carlos = await Como("bruna", () => crm.MarcarResolvidaAsync(Usuario, Ids.Carlos, new AppResolved(carlos.Version, false)));
        Assert.Equal("ana", (await Como("bruna", () => crm.AbrirConversaAsync(Usuario, Ids.Carlos))).Lock?.AgentId);

        await Como("ana", () => crm.MarcarResolvidaAsync(Usuario, Ids.Carlos, new AppResolved(carlos.Version, true)));
        Assert.Null((await Como("bruna", () => crm.AbrirConversaAsync(Usuario, Ids.Carlos))).Lock);
    }

    [Fact]
    public async Task Na_semente_a_Bruna_esta_respondendo_a_Alzira()
    {
        var crm = new CrmDeMentira(null);
        var alzira = (await crm.ListarConversasAsync(Usuario)).Single(c => c.Id == Ids.Alzira);
        Assert.Equal("bruna", alzira.Lock?.AgentId);
        Assert.Equal("Bruna Reis", alzira.Lock?.Name);
    }
}

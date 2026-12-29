using Clinica.Application.Servicos;
using Clinica.Crm.Contracts;
using FluentAssertions;
using Xunit;

namespace Clinica.Tests;

/// <summary>
/// A CAIXA ÚNICA DO WHATSAPP (dez/2026, proposta "Conversas do WhatsApp" aprovada pelo dono): uma lista só, sem dono da
/// conversa; os filtros são Todas, Não lidas e as opções da saudação; resolver tira da caixa e a busca ainda acha; a linha
/// diz há quanto o paciente espera. As regras moram em <see cref="ConversasNaTela"/> (ConversasNaTela.CaixaUnica.cs).
/// Dados fictícios.
/// </summary>
public sealed class CaixaUnicaDoWhatsAppTests
{
    static readonly DateTimeOffset Agora = new(2026, 12, 1, 15, 0, 0, TimeSpan.FromHours(-3));

    const string Semdor = "setor-clinica-semdor";
    const string Acupuntura = "setor-semdor-acupuntura";
    const string MaterYang = "setor-clinica-mater-yang";
    const string Outras = "setor-outras-especialidades";

    static readonly AppGreeting Saudacao = new(true, "Olá! Sobre o que você quer falar?", 3,
    [
        new("Clínica SemDor", Semdor),
        new("SemDor Acupuntura", Acupuntura),
        new("Clínica Mater Yang", MaterYang),
        new("Outras especialidades", Outras)
    ]);

    static readonly IReadOnlyList<OpcaoDoFiltro> Opcoes = ConversasNaTela.Opcoes(Saudacao);

    static AppConversationSummary Linha(string id, string? estado = "attend", DateTimeOffset? resolvida = null, bool fechada = false,
        int naoLidas = 0, string[]? etiquetas = null, int minutos = 10, string direcao = "in", string previa = "Oi",
        bool menu = false, string contato = "5522988880000", string nome = "", bool recebeu = true, DateTimeOffset? fechadaEm = null)
        => new(id, nome.Length > 0 ? nome : "Paciente " + id, contato, "whatsapp", "remetente", "Recepção", null, fechada, 1,
            Agora.AddMinutes(-minutos), recebeu ? Agora.AddMinutes(-minutos) : default, null, "", naoLidas, previa, menu, false,
            null, fechadaEm, PreviewDirection: direcao, Labels: etiquetas, InboxState: estado, ResolvedAt: resolvida);

    static AppConversation Conversa(string? estado = "attend", DateTimeOffset? resolvida = null, params AppMessage[] mensagens)
        => new("c1", "Helena Costa", "5522990000000", "whatsapp", "5522333300000", "Recepção", null, false, 1, Agora, Agora,
            null, "", mensagens, [], [], [], null, InboxState: estado, ResolvedAt: resolvida);

    static AppMessage Mensagem(string id, string status, string direcao = "out")
        => new(id, direcao, "Pode vir às 14h", "TEXT", null, Agora, status);

    // ---------------------------------------------------------------- o que fica na caixa

    [Fact]
    public void Na_caixa_fica_a_aberta_e_nao_resolvida_e_a_janela_fechada_nao_tira_ninguem()
    {
        ConversasNaTela.EstaNaCaixa(Linha("a", "attend")).Should().BeTrue();
        ConversasNaTela.EstaNaCaixa(Linha("b", "window-closed")).Should().BeTrue("a janela de 24 h avisa só ao enviar");
        ConversasNaTela.EstaNaCaixa(Linha("c", "resolved")).Should().BeFalse();
        ConversasNaTela.EstaNaCaixa(Linha("d", fechada: true)).Should().BeFalse("a fechada por inatividade, só a busca acha");
        // CRM antigo, sem InboxState: vale a marca ResolvedAt.
        ConversasNaTela.EstaNaCaixa(Linha("e", estado: null, resolvida: Agora)).Should().BeFalse();
        ConversasNaTela.EstaNaCaixa(Linha("f", estado: null)).Should().BeTrue();
        // InboxState do CRM vence a marca: "attend" com ResolvedAt antigo é conversa reaberta.
        ConversasNaTela.EstaNaCaixa(Linha("g", "attend", resolvida: Agora.AddDays(-2))).Should().BeTrue();

        ConversasNaTela.EstaResolvida(Conversa("resolved", Agora)).Should().BeTrue();
        ConversasNaTela.EstaResolvida(Conversa("attend")).Should().BeFalse();
        ConversasNaTela.EstaResolvida(Conversa(estado: null, resolvida: Agora)).Should().BeTrue();
    }

    // ---------------------------------------------------------------- as opções da saudação

    [Fact]
    public void As_opcoes_da_saudacao_viram_filtros_na_ordem_da_mensagem_e_so_com_a_saudacao_ligada()
    {
        Opcoes.Select(o => o.Rotulo).Should().Equal("Clínica SemDor", "SemDor Acupuntura", "Clínica Mater Yang", "Outras especialidades");
        Opcoes.Select(o => o.EtiquetaId).Should().Equal(Semdor, Acupuntura, MaterYang, Outras);

        ConversasNaTela.Opcoes(null).Should().BeEmpty("um CRM antigo não manda a saudação");
        ConversasNaTela.Opcoes(Saudacao with { Enabled = false }).Should().BeEmpty("saudação desligada: ninguém escolhe opção");
        ConversasNaTela.Opcoes(Saudacao with { Options = null }).Should().BeEmpty();
        ConversasNaTela.Opcoes(Saudacao with { Options = [new(" Clínica SemDor ", $" {Semdor} "), new("Repetida", Semdor), new("Sem etiqueta", " "), new(" ", Outras)] })
            .Should().Equal([new OpcaoDoFiltro("Clínica SemDor", Semdor)], "sem etiqueta ou sem nome não há o que filtrar, e a etiqueta repetida vale uma vez");
    }

    [Fact]
    public void A_opcao_da_conversa_e_a_primeira_da_saudacao_e_quem_nao_escolheu_fica_sem_opcao()
    {
        ConversasNaTela.OpcaoDa([Outras, "vip", MaterYang], Opcoes)!.Rotulo.Should().Be("Clínica Mater Yang", "vale a ordem da saudação");
        ConversasNaTela.TextoDaOpcao(["vip"], Opcoes).Should().Be(ConversasNaTela.SemOpcao);
        ConversasNaTela.TextoDaOpcao(null, Opcoes).Should().Be("Sem opção escolhida");
        ConversasNaTela.TextoDaOpcao([Semdor], []).Should().BeNull("sem saudação configurada a linha não fala de opção");
    }

    // ---------------------------------------------------------------- os filtros e os números

    [Fact]
    public void Um_filtro_por_vez_a_mais_recente_no_topo_e_os_numeros_sao_da_caixa_inteira()
    {
        var lista = new[]
        {
            Linha("antiga", etiquetas: [Acupuntura], minutos: 90),
            Linha("nova", naoLidas: 2, etiquetas: [Semdor], minutos: 2),
            Linha("sem-opcao", naoLidas: 1, minutos: 30),
            Linha("resolvida", "resolved", Agora, etiquetas: [Acupuntura], naoLidas: 1),
            Linha("fechada", fechada: true, etiquetas: [Semdor])
        };

        ConversasNaTela.Filtrar(lista, FiltroDaCaixa.Todas).Select(c => c.Id).Should().Equal("nova", "sem-opcao", "antiga");
        ConversasNaTela.Filtrar(lista, FiltroDaCaixa.NaoLidas).Select(c => c.Id).Should().Equal("nova", "sem-opcao");
        ConversasNaTela.Filtrar(lista, FiltroDaCaixa.DaOpcao(Acupuntura)).Select(c => c.Id).Should().Equal("antiga");
        ConversasNaTela.Filtrar(lista, FiltroDaCaixa.DaOpcao(Outras)).Should().BeEmpty();

        var n = ConversasNaTela.Contar(lista, Opcoes);
        (n.Todas, n.NaoLidas).Should().Be((3, 2), "a resolvida e a fechada não contam");
        Opcoes.Select(o => n.DaOpcao(o.EtiquetaId)).Should().Equal(1, 1, 0, 0);
        n.DaOpcao("etiqueta-que-nao-existe").Should().Be(0);

        ConversasNaTela.NumeroDoFiltro(0).Should().BeNull("zero não vira número");
        ConversasNaTela.NumeroDoFiltro(7).Should().Be("7");
        ConversasNaTela.NumeroDoFiltro(120).Should().Be("99+");
    }

    // ---------------------------------------------------------------- a busca

    [Fact]
    public void A_busca_traz_tambem_as_resolvidas_e_acha_pelo_nome_pelo_telefone_e_pela_ultima_mensagem()
    {
        var lista = new[]
        {
            Linha("aberta", nome: "Fernanda Souza", contato: "5522981110000", previa: "Bom dia"),
            Linha("resolvida", "resolved", Agora.AddDays(-3), nome: "Fernanda Lima", etiquetas: [MaterYang], minutos: 60 * 24 * 3),
            Linha("encerrada", fechada: true, fechadaEm: Agora.AddDays(-10), nome: "Joana Prado", previa: "Qual o endereço da clínica?"),
            Linha("outra", nome: "Rita Alves", contato: "5522977770000", previa: "Obrigada")
        };

        ConversasNaTela.Filtrar(lista, FiltroDaCaixa.Todas, "fernanda").Select(c => c.Id).Should().Equal("aberta", "resolvida");
        ConversasNaTela.Filtrar(lista, FiltroDaCaixa.Todas, "endereco").Select(c => c.Id).Should().Equal(["encerrada"], "sem caixa nem acento, na última mensagem");
        ConversasNaTela.Filtrar(lista, FiltroDaCaixa.Todas, "7777").Select(c => c.Id).Should().Equal("outra");
        ConversasNaTela.Filtrar(lista, FiltroDaCaixa.Todas, "777").Should().BeEmpty("três dígitos ainda não buscam telefone");
        ConversasNaTela.Filtrar(lista, FiltroDaCaixa.DaOpcao(MaterYang), "fernanda").Select(c => c.Id)
            .Should().Equal(["resolvida"], "a busca continua dentro do filtro escolhido");

        ConversasNaTela.ForaDaCaixa(lista[1], Agora).Should().Be(new SeloDoWhatsApp("Resolvido", "sucesso", "check", "Resolvido em 28/11 às 15:00"));
        ConversasNaTela.ForaDaCaixa(lista[2], Agora).Should().Be(new SeloDoWhatsApp("Encerrada", "neutro", null, "Encerrada por inatividade em 21/11 às 15:00"));
        ConversasNaTela.ForaDaCaixa(lista[0], Agora).Should().BeNull("na caixa, nada");
        ConversasNaTela.ForaDaCaixa(Linha("ano-passado", "resolved", new DateTimeOffset(2025, 11, 28, 12, 0, 0, TimeSpan.Zero)), Agora)!
            .Dica.Should().Be("Resolvido em 28/11/2025 às 09:00");
    }

    // ---------------------------------------------------------------- o rodapé da linha

    [Fact]
    public void Aguardando_so_quando_a_ultima_fala_e_do_paciente_e_a_recepcao_ja_abriu_a_conversa()
    {
        ConversasNaTela.Aguardando(Linha("espera", minutos: 27), Agora).Should().Be("27 min");
        ConversasNaTela.Aguardando(Linha("horas", minutos: 130), Agora).Should().Be("2 h");
        ConversasNaTela.Aguardando(Linha("nao-lida", minutos: 27, naoLidas: 1), Agora).Should().BeNull("a não lida já se destaca pelo número");
        ConversasNaTela.Aguardando(Linha("respondida", minutos: 27, direcao: "out"), Agora).Should().BeNull();
        ConversasNaTela.Aguardando(Linha("no-menu", minutos: 27, menu: true), Agora).Should().BeNull("ainda escolhendo a opção da saudação");
        ConversasNaTela.Aguardando(Linha("agora", minutos: 0), Agora).Should().BeNull("menos de um minuto, nada");
        ConversasNaTela.Aguardando(Linha("resolvida", "resolved", Agora, minutos: 27), Agora).Should().BeNull();
        ConversasNaTela.Aguardando(Linha("nunca-escreveu", minutos: 27, recebeu: false), Agora).Should().BeNull();
    }

    // ---------------------------------------------------------------- os vazios

    [Fact]
    public void O_vazio_diz_por_que_e_o_centro_diz_quantas_estao_abertas()
    {
        ConversasNaTela.Vazio(FiltroDaCaixa.Todas, null, comBusca: true).Titulo.Should().Be("Nenhuma conversa encontrada");
        ConversasNaTela.Vazio(FiltroDaCaixa.NaoLidas, null, comBusca: false).Titulo.Should().Be("Tudo lido");
        ConversasNaTela.Vazio(FiltroDaCaixa.DaOpcao(MaterYang), "Clínica Mater Yang", comBusca: false).Titulo
            .Should().Be("Nenhuma conversa em Clínica Mater Yang");
        ConversasNaTela.Vazio(FiltroDaCaixa.Todas, null, comBusca: false).Titulo.Should().Be("Nenhuma conversa aberta");

        ConversasNaTela.SemConversaAberta(0).Should().Be(("Escolha uma conversa", "Nenhuma conversa aberta"));
        ConversasNaTela.SemConversaAberta(1).Texto.Should().Be("1 conversa aberta");
        ConversasNaTela.SemConversaAberta(12).Texto.Should().Be("12 conversas abertas");

        // Com filtro ou busca, a conta continua a da caixa inteira e diz isso.
        ConversasNaTela.SemConversaAberta(12, comFiltro: true).Texto.Should().Be("12 abertas no total");
        ConversasNaTela.SemConversaAberta(1, comFiltro: true).Texto.Should().Be("1 aberta no total");
        ConversasNaTela.SemConversaAberta(0, comFiltro: true).Texto.Should().Be("Nenhuma conversa aberta");
    }

    // ---------------------------------------------------------------- resolver

    [Fact]
    public void Resolver_espera_o_envio_em_andamento_e_o_aviso_diz_resolvida_antes_do_nome()
    {
        ConversasNaTela.EnvioEmAndamento(Conversa(mensagens: [Mensagem("m1", "delivered"), Mensagem("m2", "sending")])).Should()
            .BeTrue("o CRM recusa resolver enquanto um envio está a caminho");
        ConversasNaTela.EnvioEmAndamento(Conversa(mensagens: [Mensagem("m1", "delivered"), Mensagem("m2", "received", "in")])).Should().BeFalse();
        ConversasNaTela.EnvioEmAndamento(Conversa()).Should().BeFalse();

        ConversasNaTela.AvisoDaResolvida(Conversa()).Should().Be(("Conversa resolvida", "Helena Costa"),
            "no celular o nome cede com reticências; o que aconteceu e o Desfazer ficam inteiros");
    }

    [Fact]
    public void Resolver_e_reabrir_aparecem_na_trilha_com_o_nome_de_quem_fez()
    {
        // As três frases que o CRM grava (SituacaoDaConversa.cs): nenhuma vira "movimentação registrada no CRM".
        ConversasNaTela.Evento(new AppAudit(Agora, "Bruna", "Marcou como resolvido"), Agora)!.Texto.Should().Be("Bruna marcou como resolvida");
        ConversasNaTela.Evento(new AppAudit(Agora, "Bruna", "Marcou como resolvido (agendado)"), Agora)!.Texto
            .Should().Be("Bruna marcou como resolvida (agendado)");
        ConversasNaTela.Evento(new AppAudit(Agora, "Bruna", "Marcou como não resolvido"), Agora)!.Texto.Should().Be("Bruna reabriu a conversa");
    }

    [Fact]
    public void A_faixa_do_cabecalho_mostra_so_as_etiquetas_alem_da_opcao()
    {
        AppLabel[] daClinica = [new(MaterYang, "Clínica Mater Yang", false, 1), new("vip", "Retorno", false, 1), new("outra", "Convênio", false, 1)];

        ConversasNaTela.EtiquetasAlemDaOpcao([MaterYang, "vip"], daClinica, Opcoes).Select(e => e.Id)
            .Should().Equal(["vip"], "a opção já aparece sob o nome");
        ConversasNaTela.EtiquetasAlemDaOpcao([MaterYang], daClinica, Opcoes).Should().BeEmpty("sem nenhuma, a faixa não aparece");
        ConversasNaTela.EtiquetasAlemDaOpcao(null, daClinica, Opcoes).Should().BeEmpty();
        ConversasNaTela.EtiquetasAlemDaOpcao([MaterYang, "vip"], daClinica, []).Select(e => e.Id)
            .Should().Equal([MaterYang, "vip"], "sem saudação, toda etiqueta é da faixa");
    }

    // ---------------------------------------------------------------- a entrega (vinha de SituacaoNoAppTests)

    [Fact]
    public void Sem_confirmacao_da_Meta_e_o_relogio_e_so_a_falha_tem_erro()
    {
        ConversasNaTela.Tick("uncertain")!.Estado.Should().Be(EstadoDaEntrega.Enviando);
        ConversasNaTela.ErroDaEntrega(ConversasNaTela.Tick("uncertain"), "Resposta inconclusiva da Meta.").Should().BeNull();
        ConversasNaTela.ErroDaEntrega(ConversasNaTela.Tick("failed"), "A Meta não confirmou o envio.").Should().NotBeNull();
    }
}

using Clinica.Application.Abstracoes;
using Clinica.Application.Servicos;
using Clinica.Crm.Contracts;
using Xunit;
using static Clinica.Tests.WhatsAppDeTeste;

namespace Clinica.Tests;

/// <summary>
/// O acabamento profissional da tela do WhatsApp (25/10/2026, docs/whatsapp-nativo-implementacao.md §15):
/// a linha do tempo limpa, a linha logo depois de escrever e as frases de falha sem o nome do sistema. Há quanto o
/// paciente espera, na caixa única de dez/2026, está em <see cref="CaixaUnicaDoWhatsAppTests"/>.
/// </summary>
public sealed class ConversasNaTelaAcabamentoTests
{
    private static IReadOnlyList<(TipoNaLinhaDoTempo Tipo, string Texto)> Itens(AppConversation c)
        => ConversasNaTela.LinhaDoTempo(c, int.MaxValue, Agora, Agentes).Select(i => (i.Tipo, i.Texto)).ToList();

    // ------------------------------------------------------------ a linha do tempo limpa

    [Fact]
    public void O_pendente_sai_quando_a_agenda_ja_registrou_o_fim()
    {
        // O João confirmou: a ponte grava "pendente" e, segundos depois, a agenda registra (semdor-crm, ClinicFlow.cs).
        var c = Conversa([Recebida("m1", Em(24, 9, 40), "Confirmado, obrigado!")], trilha:
        [
            new AppAudit(Em(24, 9, 40).AddSeconds(5), "Paciente", "Confirmação recebida; atualização da agenda pendente"),
            new AppAudit(Em(24, 9, 40).AddSeconds(30), "Agenda da clínica", "A agenda da clínica registrou a confirmação do horário"),
        ]);
        var eventos = Itens(c).Where(i => i.Tipo == TipoNaLinhaDoTempo.Evento).Select(i => i.Texto).ToList();
        Assert.Equal(["A agenda da clínica registrou a confirmação do horário"], eventos);

        // Sem a resposta da agenda, o pendente é a notícia: fica.
        var semAgenda = Conversa([Recebida("m1", Em(24, 9, 40))], trilha:
            [new AppAudit(Em(24, 9, 41), "Paciente", "Paciente pediu remarcação; horário original mantido até a equipe combinar o novo")]);
        Assert.Contains(Itens(semAgenda), i => i.Texto.StartsWith("Paciente pediu remarcação", StringComparison.Ordinal));
    }

    [Fact]
    public void Cada_resposta_da_agenda_resolve_um_pendente_so()
    {
        var c = Conversa([Recebida("m1", Em(24, 8, 0))], trilha:
        [
            new AppAudit(Em(24, 8, 1), "Paciente", "Cancelamento solicitado; atualização da agenda pendente"),
            new AppAudit(Em(24, 9, 0), "Paciente", "Confirmação recebida; atualização da agenda pendente"),
            new AppAudit(Em(24, 9, 1), "Agenda da clínica", "Confirmação registrada"),
        ]);
        var eventos = Itens(c).Where(i => i.Tipo == TipoNaLinhaDoTempo.Evento).Select(i => i.Texto).ToList();
        Assert.Equal(["Cancelamento solicitado; atualização da agenda pendente", "Confirmação registrada"], eventos);
    }

    [Fact]
    public void Responder_nao_vira_evento_na_caixa_unica_nem_ao_lado_do_balao_de_outra_pessoa()
    {
        // Caixa única (dez/2026): ninguém é dono da conversa, então o "assumiu ao responder" que o CRM grava por baixo não é
        // notícia — o nome de quem respondeu já está no balão.
        var c = Conversa(
            [Recebida("m1", Em(24, 9, 40)), Enviada("m2", Em(24, 9, 41), "ana", "seen", "Perfeito, João!")],
            trilha: [new AppAudit(Em(24, 9, 41), "Ana Paula", "Assumiu ao escrever para o paciente")]);
        Assert.DoesNotContain(Itens(c), i => i.Tipo == TipoNaLinhaDoTempo.Evento);

        // Nem com o balão de OUTRA pessoa ao lado (antes, era a notícia de quem pegou a conversa), nem no "respondeu na
        // conversa de…" que o CRM grava quando duas pessoas respondem.
        var outra = Conversa(
            [Enviada("m2", Em(24, 9, 41), "bruna", "seen", "Oi")],
            trilha: [new AppAudit(Em(24, 9, 41), "Ana Paula", "Reabriu ao escrever para o paciente"),
                     new AppAudit(Em(24, 9, 42), "Ana Paula", "Respondeu na conversa de Bruna Reis")]);
        Assert.DoesNotContain(Itens(outra), i => i.Tipo == TipoNaLinhaDoTempo.Evento);
    }

    [Fact]
    public void Eventos_seguidos_no_mesmo_minuto_viram_uma_nota_com_o_tom_mais_forte()
    {
        var c = Conversa([Recebida("m1", Em(24, 9, 0))], trilha:
        [
            new AppAudit(Em(24, 10, 0), "Bruna", "Encerrou o atendimento"),
            new AppAudit(Em(24, 10, 0).AddSeconds(20), "Bruna", "Desligou a ficha Maria desta conversa."),
            new AppAudit(Em(24, 10, 5), "Sistema", "Reaberta após nova mensagem"),
        ]);
        var eventos = ConversasNaTela.LinhaDoTempo(c, 1, Agora, Agentes).Where(i => i.Tipo == TipoNaLinhaDoTempo.Evento).ToList();
        // Encerrar e reabrir não aparecem (24/11, pedido do dono): sobra a ficha desligada, com o tom dela.
        Assert.Single(eventos);
        Assert.Equal(("Bruna desligou a ficha de Maria desta conversa", "aviso", "10:00"), (eventos[0].Texto, eventos[0].Tom, eventos[0].Hora));
    }

    [Fact]
    public void O_caso_sem_conversa_nao_mostra_o_separador_de_dia_sozinho()
    {
        var dados = new DadosDaConversa(null, "5522991204477", "Sebastião Ramos", Agentes, 0, [], [], null, [], [],
            Caso(), [], new Dictionary<string, string>());
        Assert.Empty(WhatsAppDaRecepcaoService.Compor(dados, Agora).LinhaDoTempo);
    }

    [Fact]
    public void O_erro_de_entrega_e_frase_da_clinica_nunca_o_texto_do_provedor()
    {
        var falhou = ConversasNaTela.Tick("failed");
        Assert.Equal("Não entregue. Confira o número ou envie de novo.", ConversasNaTela.ErroDaEntrega(falhou, "(#131026) Receiver is incapable of receiving"));
        // Dez/2026: sem confirmação é o relógio, sem frase de erro — o CRM confere sozinho e só a falha pede ação.
        Assert.Null(ConversasNaTela.ErroDaEntrega(ConversasNaTela.Tick("uncertain"), "timeout"));
        Assert.Null(ConversasNaTela.ErroDaEntrega(falhou, " ")); // sem o CRM dizer por quê, o tick já diz
        Assert.Null(ConversasNaTela.ErroDaEntrega(ConversasNaTela.Tick("seen"), "qualquer"));
    }

    // ------------------------------------------------------------ a linha depois de escrever

    [Fact]
    public void Respondeu_a_linha_deixa_de_esperar_na_hora_e_mostra_o_que_a_clinica_mandou()
    {
        var linha = Resumo(ultimaRecebida: Agora.AddMinutes(-8), naoLidas: 1);
        Assert.Equal("8 min", ConversasNaTela.Aguardando(linha with { Unread = 0 }, Agora));
        var nova = Conversa([Recebida("m1", Agora.AddMinutes(-8), "Terça fica ótimo"),
                             Enviada("m2", Agora, "ana", "sending", "Combinado, Maria!")]);
        var depois = ConversasNaTela.LinhaDepoisDaEscrita(linha, nova);
        Assert.Equal(("Combinado, Maria!", "out", 0), (depois.Preview, depois.PreviewDirection, depois.Unread));
        Assert.Null(ConversasNaTela.Aguardando(depois, Agora));
        Assert.Equal(EstadoDaEntrega.Enviando, ConversasNaTela.TickDaPrevia(depois)!.Estado);
        // A nota interna não é mensagem: a prévia continua a do paciente.
        var comNota = nova with { Messages = [Recebida("m1", Agora.AddMinutes(-8), "Terça fica ótimo")], Notes = [new AppNote("n1", "ligar à tarde", "ana", Agora)] };
        Assert.Equal(("Terça fica ótimo", "in"), (ConversasNaTela.LinhaDepoisDaEscrita(linha, comNota).Preview, ConversasNaTela.LinhaDepoisDaEscrita(linha, comNota).PreviewDirection));
        // A figurinha tem a prévia do CRM ("Figurinha").
        var figurinha = Recebida("m3", Agora, "") with { Type = "IMAGE", Sticker = true };
        Assert.Equal("Figurinha", ConversasNaTela.LinhaDepoisDaEscrita(linha, nova with { Messages = [figurinha] }).Preview);
    }

    [Fact]
    public void Resolver_tira_a_linha_da_caixa_na_hora_e_o_desfazer_a_devolve_com_a_opcao()
    {
        // Caixa única (dez/2026): a escrita que resolve devolve a situação e as etiquetas, e a linha sai da caixa antes da releitura.
        var linha = Resumo(ultimaRecebida: Agora.AddMinutes(-8)) with { Labels = ["setor-clinica-mater-yang"], InboxState = "attend" };
        var resolvida = ConversasNaTela.LinhaDepoisDaEscrita(linha, Conversa() with { InboxState = "resolved", ResolvedAt = Agora, ResolvedBy = "ana" });
        Assert.False(ConversasNaTela.EstaNaCaixa(resolvida));
        Assert.Equal(("resolved", Agora, "ana"), (resolvida.InboxState, resolvida.ResolvedAt, resolvida.ResolvedBy));
        Assert.Equal(["setor-clinica-mater-yang"], resolvida.Labels!); // a conversa sem Labels na resposta mantém as da linha

        var reaberta = ConversasNaTela.LinhaDepoisDaEscrita(resolvida, Conversa() with { InboxState = "attend", Labels = ["setor-clinica-semdor"] });
        Assert.True(ConversasNaTela.EstaNaCaixa(reaberta));
        Assert.Equal(["setor-clinica-semdor"], reaberta.Labels!);
    }

    // ------------------------------------------------------------ frases

    [Fact]
    public void O_centro_vazio_tem_uma_frase_sem_detalhe_tecnico()
    {
        var (titulo, texto) = ConversasNaTela.SemConversaAberta(3);
        Assert.Equal(("Escolha uma conversa", "3 conversas abertas"), (titulo, texto));
        Assert.DoesNotContain("segundos", texto);
    }

    [Fact]
    public void Sem_ligacao_a_frase_nao_fala_do_sistema_e_diz_o_que_fazer()
    {
        var foraDoAr = new CrmIndisponivel("O CRM não respondeu. Tente de novo em instantes.");
        Assert.Equal("Sem ligação com o WhatsApp da clínica agora. Nada foi alterado; tente de novo em instantes.",
            ConversasNaTela.FalhaNaEscrita(foraDoAr, "Nada foi alterado; tente de novo em instantes."));
        var abertura = ConversasNaTela.FalhaDeAbertura(foraDoAr);
        Assert.Contains("atenda pelo celular da recepção", abertura);
        Assert.Equal("O WhatsApp da clínica não aceitou o seu acesso. Fale com a direção.",
            ConversasNaTela.SemLigacao(new CrmIndisponivel(CrmIndisponivel.AcessoRecusado)));
        // A falha do próprio app (o banco) não vira "sem ligação com o WhatsApp".
        Assert.StartsWith("Os dados da clínica não puderam ser lidos", ConversasNaTela.FalhaDeAbertura(new TimeoutException("db")));
        var faixa = ConversasNaTela.FaixaSemLigacao(new DateTimeOffset(2026, 10, 24, 13, 14, 0, TimeSpan.Zero), Agora);
        Assert.Equal("Sem ligação com o WhatsApp desde 10:14. O que você enviar agora pode não sair; tentando de novo…", faixa);
        foreach (var frase in new[] { abertura, faixa, ConversasNaTela.FalhaDaConversa(foraDoAr), ConversasNaTela.SemLigacao(foraDoAr) })
            Assert.DoesNotContain("CRM", frase);
    }

    [Fact]
    public void O_rodape_da_lista_diz_o_estado_da_ligacao()
    {
        Assert.Equal(("Conectado", false), ConversasNaTela.EstadoDaLigacao(false, null, Agora));
        Assert.Equal(("WhatsApp desligado", true), ConversasNaTela.EstadoDaLigacao(true, null, Agora));
        Assert.Equal(("Sem ligação desde 10:05", true), ConversasNaTela.EstadoDaLigacao(false, Agora.AddMinutes(-7), Agora));
    }
}

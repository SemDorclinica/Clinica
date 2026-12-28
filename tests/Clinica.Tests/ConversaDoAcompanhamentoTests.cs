using Clinica.Application.Abstracoes;
using Clinica.Application.Servicos;
using Clinica.Domain;
using Clinica.Domain.Entities;
using Xunit;

namespace Clinica.Tests;

/// <summary>
/// O "Como foi?" de um caso do acompanhamento (a conversa do WhatsApp): o que ele recusa antes de
/// chamar o serviço e o pedido que ele monta.
/// </summary>
public sealed class ConversaDoAcompanhamentoTests
{
    private static readonly DateOnly Hoje = new(2026, 10, 16); // sexta-feira

    private static LinhaAcompanhamento L(int? responsavel = 7, bool pendente = true, string? telefone = "21999990000",
        bool consentimento = true, int tentativas = 0, DateTime? agendado = null, DateOnly? voltou = null,
        string? motivoEncerramento = null, string? motivo = null, int dias = 75, DateTime? ultimoContato = null,
        EtapaAcompanhamento etapa = EtapaAcompanhamento.AContatar, string responsavelNome = "Ana Lima", bool atrasado = false,
        TipoAcompanhamento tipo = TipoAcompanhamento.Recall)
        => new(1, 11, "Maria Souza", telefone, "Unimed", tipo, ModalidadeAtendimento.AcupunturaComEletro, "Dr. Gustavo", 3,
            responsavel, responsavel is null ? "A assumir" : responsavelNome, new DateTime(2026, 8, 2), dias, "A contatar", pendente, atrasado,
            Hoje, etapa, tentativas, ultimoContato, null, consentimento, false, agendado, false, false, Guid.NewGuid(),
            motivoEncerramento, motivo, 12, voltou);

    [Fact]
    public void Nao_respondeu_sem_canal_e_recusado_porque_a_tentativa_nao_contaria()
    {
        var (pedido, impedimento) = ConversaDoAcompanhamento.Pedido(L(), DesfechoContato.NaoRespondeu, Hoje, null, null, null, null, 7, Guid.NewGuid());
        Assert.Null(pedido);
        Assert.Contains("por onde", impedimento);
        // D90: o erro cita os canais que a tela oferece, e não o Telefone que saiu.
        Assert.Equal("Diga por onde foi o contato: WhatsApp, presencial ou e-mail.", impedimento);
    }

    [Fact]
    public void Nao_respondeu_com_canal_grava_sem_resposta_em_dois_dias_uteis_e_observacao_opcional()
    {
        var idem = Guid.NewGuid();
        var linha = L();
        var (pedido, impedimento) = ConversaDoAcompanhamento.Pedido(linha, DesfechoContato.NaoRespondeu, Hoje, null, CanalContato.WhatsApp, "  ", null, 7, idem);
        Assert.Null(impedimento);
        Assert.NotNull(pedido);
        Assert.Equal(EtapaAcompanhamento.SemResposta, pedido!.Etapa);
        Assert.Equal(new DateOnly(2026, 10, 20), pedido.ProximoContato); // sexta + 2 úteis = terça
        Assert.Equal(CanalContato.WhatsApp, pedido.Canal);
        Assert.Equal(string.Empty, pedido.Observacao);
        Assert.Equal(idem, pedido.Idempotencia);
        Assert.Equal(linha.Versao, pedido.Versao);
        Assert.False(pedido.Encerrar);
    }

    [Fact]
    public void Aguardando_o_plano_pode_ser_sem_canal()
    {
        var (pedido, _) = ConversaDoAcompanhamento.Pedido(L(), DesfechoContato.AguardandoPlano, Hoje, null, null, null, null, 7, Guid.NewGuid());
        Assert.Equal(EtapaAcompanhamento.AguardandoPlano, pedido!.Etapa);
        Assert.Null(pedido.Canal);
    }

    [Fact]
    public void Pediu_outra_data_sem_data_nao_inventa_uma()
    {
        var (pedido, impedimento) = ConversaDoAcompanhamento.Pedido(L(), DesfechoContato.PediuOutraData, Hoje, null, CanalContato.Telefone, null, null, 7, Guid.NewGuid());
        Assert.Null(pedido);
        Assert.Contains("dia do próximo contato", impedimento);
    }

    [Fact]
    public void Nao_quer_voltar_exige_motivo_e_justificativa_e_encerra()
    {
        Assert.Contains("motivo", ConversaDoAcompanhamento.Pedido(L(), DesfechoContato.NaoQuerVoltar, Hoje, null, null, "Mudou de cidade", null, 7, Guid.NewGuid()).Impedimento);
        Assert.Contains("justificativa", ConversaDoAcompanhamento.Pedido(L(), DesfechoContato.NaoQuerVoltar, Hoje, null, null, "não", 4, 7, Guid.NewGuid()).Impedimento);
        var (pedido, _) = ConversaDoAcompanhamento.Pedido(L(), DesfechoContato.NaoQuerVoltar, Hoje, null, null, "Mudou de cidade", 4, 7, Guid.NewGuid());
        Assert.True(pedido!.Encerrar);
        Assert.Null(pedido.ProximoContato);
        Assert.Equal(4, pedido.MotivoId);
    }

    [Fact]
    public void A_legenda_que_o_caso_ja_tem_vai_no_pedido_e_nao_some_num_nao_respondeu()
    {
        var (pedido, _) = ConversaDoAcompanhamento.Pedido(L(motivo: "Pediu adiamento"), DesfechoContato.NaoRespondeu, Hoje, null, CanalContato.Telefone, null, 9, 7, Guid.NewGuid());
        Assert.Equal(9, pedido!.MotivoId);
    }

    [Fact]
    public void Caso_encerrado_nao_recebe_registro_e_a_frase_nao_promete_reabrir()
    {
        var encerrado = L(pendente: false, motivoEncerramento: "Mudou-se");
        var (pedido, impedimento) = ConversaDoAcompanhamento.Pedido(encerrado, DesfechoContato.NaoRespondeu, Hoje, null, CanalContato.WhatsApp, null, null, 7, Guid.NewGuid());
        Assert.Null(pedido);
        Assert.Contains("está encerrado", impedimento);
        Assert.DoesNotContain("reabr", impedimento);
    }

    [Fact]
    public void Iniciais_e_dono_da_linha()
    {
        Assert.Equal("AL", ConversaDoAcompanhamento.Iniciais("Ana Lima"));
        Assert.Equal("MS", ConversaDoAcompanhamento.Iniciais("Maria da Silva"));
        Assert.Equal("BC", ConversaDoAcompanhamento.Iniciais("Bruno Castro (inativo)"));
        Assert.Equal("Você", ConversaDoAcompanhamento.Dono(L(responsavel: 7), 7));
        Assert.Equal("ninguém", ConversaDoAcompanhamento.Dono(L(responsavel: null), 7));
        Assert.Equal("Ana", ConversaDoAcompanhamento.Dono(L(responsavel: 9), 7));
    }
}

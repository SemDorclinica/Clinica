using Clinica.Application.Abstracoes;
using Clinica.Application.Servicos;
using Clinica.Domain;
using Clinica.Domain.Entities;
using Xunit;

namespace Clinica.Tests;

/// <summary>
/// O que se afirma de um caso do acompanhamento na conversa do WhatsApp: o selo e o que cada
/// "Como foi?" grava.
/// </summary>
public sealed class AcompanhamentoNaTelaTests
{
    private static readonly DateOnly Hoje = new(2026, 10, 16); // sexta-feira

    private static LinhaAcompanhamento L(int id = 1, int? responsavel = 7, bool pendente = true, string? telefone = "21999990000",
        bool consentimento = true, EtapaAcompanhamento etapa = EtapaAcompanhamento.AContatar, int tentativas = 0,
        DateOnly? proximo = null, bool atrasado = false, string situacao = "A contatar", DateTime? agendado = null,
        DateOnly? voltou = null, DateTime? ultimoContato = null, string? motivoEncerramento = null,
        TipoAcompanhamento tipo = TipoAcompanhamento.Recall, string paciente = "Maria Souza", bool cancelou = false)
        => new(id, 10 + id, paciente, telefone, "Unimed", tipo, ModalidadeAtendimento.AcupunturaComEletro, "Dr. Gustavo", 3,
            responsavel, responsavel is null ? "A assumir" : "Ana", new DateTime(2026, 8, 2), 75, situacao, pendente, atrasado,
            proximo ?? Hoje, etapa, tentativas, ultimoContato, null, consentimento, false, agendado, cancelou, false, Guid.NewGuid(),
            motivoEncerramento, null, 0, voltou);

    [Fact]
    public void Nao_respondeu_numa_sexta_volta_na_terca_e_nao_no_domingo()
    {
        var (g, imp) = AcompanhamentoNaTela.Gravar(DesfechoContato.NaoRespondeu, Hoje, null);
        Assert.Null(imp);
        Assert.Equal(EtapaAcompanhamento.SemResposta, g!.Etapa);
        Assert.Equal(new DateOnly(2026, 10, 20), g.ProximoContato);
        Assert.False(g.Encerrar);
    }

    [Fact]
    public void Pediu_outra_data_sem_data_e_recusado_e_data_no_passado_tambem()
    {
        Assert.NotNull(AcompanhamentoNaTela.Gravar(DesfechoContato.PediuOutraData, Hoje, null).Impedimento);
        Assert.NotNull(AcompanhamentoNaTela.Gravar(DesfechoContato.PediuOutraData, Hoje, Hoje.AddDays(-1)).Impedimento);
        var (g, _) = AcompanhamentoNaTela.Gravar(DesfechoContato.PediuOutraData, Hoje, new DateOnly(2026, 11, 3));
        Assert.Equal(EtapaAcompanhamento.RetornarNaData, g!.Etapa);
        Assert.Equal(new DateOnly(2026, 11, 3), g.ProximoContato);
    }

    [Fact]
    public void Quer_marcar_e_pronto_para_agendar_hoje_e_nao_quer_voltar_encerra()
    {
        var (marcar, _) = AcompanhamentoNaTela.Gravar(DesfechoContato.QuerMarcar, Hoje, null);
        Assert.Equal(EtapaAcompanhamento.ProntoParaAgendar, marcar!.Etapa);
        Assert.Equal(Hoje, marcar.ProximoContato);
        var (encerra, _) = AcompanhamentoNaTela.Gravar(DesfechoContato.NaoQuerVoltar, Hoje, null);
        Assert.True(encerra!.Encerrar);
        Assert.Null(encerra.ProximoContato);
    }

    [Fact]
    public void O_selo_conta_o_caminho_do_caso()
    {
        Assert.Equal(("Atrasado 2 dias", "perigo"), AcompanhamentoNaTela.Selo(L(atrasado: true, proximo: Hoje.AddDays(-2)), Hoje));
        Assert.Equal("Sem resposta · 2ª tentativa", AcompanhamentoNaTela.Selo(L(etapa: EtapaAcompanhamento.SemResposta, tentativas: 2), Hoje).Texto);
        Assert.Equal("Agendado 20/10 às 09:00", AcompanhamentoNaTela.Selo(L(pendente: false, agendado: new DateTime(2026, 10, 20, 9, 0, 0)), Hoje).Texto);
        Assert.Equal("Fez a 1ª sessão em 16/10", AcompanhamentoNaTela.Selo(L(pendente: false, voltou: Hoje, tipo: TipoAcompanhamento.NovoBsv), Hoje).Texto);
    }

    [Fact]
    public void Pediu_outra_data_num_caso_com_sessao_cancelada_mostra_o_passo_novo()
    {
        // D93: "Pediu outra data" para 29/12 depois de uma sessão cancelada.
        var caso = L(etapa: EtapaAcompanhamento.RetornarNaData, tentativas: 1, proximo: new DateOnly(2026, 12, 29),
            situacao: "Cancelou", cancelou: true);
        Assert.Equal(("Retornar em 29/12", "info"), AcompanhamentoNaTela.Selo(caso, Hoje));
        // Sem passo combinado, a sessão cancelada continua sendo o que a Situação diz.
        Assert.Equal(("Cancelou a sessão", "aviso"), AcompanhamentoNaTela.Selo(L(situacao: "Cancelou", cancelou: true), Hoje));
    }
}

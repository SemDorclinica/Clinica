using Clinica.Application.Formatacao;
using Clinica.Application.Modelos;
using Clinica.Application.Servicos;
using Clinica.Domain;
using Clinica.Domain.Entities;
using Clinica.Domain.Regras;
using Clinica.Infrastructure;
using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Clinica.Tests.Homologacao20261221;

/// <summary>
/// Homologação de 21/12/2026 (2ª rodada), Recepção: a Ajuda sem "dar baixa na guia", a parcela com o vencimento
/// 01/01/0001, os números do Início frente às pílulas da Agenda, o "Fechar sessão…" com o mesmo nome da janela e os
/// plurais de verdade.
/// </summary>
public sealed class RecepcaoSegundaRodadaTests
{
    private static readonly DateTime Agora = new(2026, 12, 21, 11, 0, 0);
    private static readonly DateOnly Dia = DateOnly.FromDateTime(Agora);

    // ---------- 9. Ajuda e suporte ----------

    [Fact]
    public void A_ajuda_fala_do_pagamento_do_convenio_em_Demonstrativos_e_nao_de_baixa_de_guia()
    {
        var gerente = AjudaDoSistema.Perguntas(PerfisAcesso.Padrao(PerfilAcesso.Gerente));
        var textos = string.Join("\n", gerente.Select(p => p.Pergunta + " " + p.Resposta));
        textos.Should().NotContain("dar baixa").And.NotContain("Controle de glosas").And.NotContain("Pendências");

        var pagamento = gerente.Single(p => p.Pergunta == AjudaDoSistema.PerguntaPagamentoDoConvenio);
        pagamento.Resposta.Should().Contain("Gestão › Convênios › Demonstrativos").And.Contain("“Registrar pagamento”");
        gerente.Single(p => p.Pergunta.Contains("glosa")).Resposta.Should().Contain("“Abaixo do previsto”").And.Contain("Diferença");

        // Quem não vê os Demonstrativos não lê sobre eles.
        AjudaDoSistema.Perguntas(PerfisAcesso.Padrao(PerfilAcesso.Recepcao))
            .Should().NotContain(p => p.Pergunta == AjudaDoSistema.PerguntaPagamentoDoConvenio);
    }

    // ---------- 10. Parcela com vencimento 01/01/0001 ----------

    [Fact]
    public void A_cobranca_sem_vencimento_valido_diz_sem_vencimento_e_nao_conta_como_vencida()
    {
        var hoje = Dia;
        var quebrada = new LancamentoFinanceiro { Status = StatusLancamento.Previsto, DataVencimento = default, Valor = 100m };
        PagamentosNaTela.Vencimento(quebrada).Should().Be("sem vencimento");
        PagamentosNaTela.VencimentoValido(quebrada).Should().BeNull();
        PagamentosNaTela.Vencido(quebrada, hoje).Should().BeFalse();
        PagamentosNaTela.Situacao(quebrada, hoje).Should().Be("A receber");

        var semData = new LancamentoFinanceiro { Status = StatusLancamento.Previsto, DataVencimento = null, Valor = 100m };
        PagamentosNaTela.Vencimento(semData).Should().Be("sem vencimento");

        var vencida = new LancamentoFinanceiro { Status = StatusLancamento.Previsto, DataVencimento = hoje.AddDays(-2), Valor = 100m };
        PagamentosNaTela.Vencimento(vencida).Should().Be("19/12/2026");
        PagamentosNaTela.Vencido(vencida, hoje).Should().BeTrue();
        PagamentosNaTela.Situacao(vencida, hoje).Should().Be("Vencido");
    }

    [Fact]
    public async Task Reagendar_com_o_campo_apagado_e_recusado()
    {
        using var conexao = new SqliteConnection("DataSource=:memory:");
        conexao.Open();
        using var db = new ClinicaDbContext(new DbContextOptionsBuilder<ClinicaDbContext>().UseSqlite(conexao).Options);
        db.Database.EnsureCreated();
        var contas = new ContasService(new ClinicaRepositorio(db));
        var hoje = DateOnly.FromDateTime(DateTime.Today);
        var conta = await contas.LancarContaAsync(TipoLancamento.Entrada, "Parcela fictícia 2/2", 100m, hoje.AddDays(10));

        var apagado = () => contas.ReagendarAsync(conta.Id, default);
        await apagado.Should().ThrowAsync<DataDigitadaInvalidaException>();

        await contas.ReagendarAsync(conta.Id, hoje.AddDays(20));
        db.ChangeTracker.Clear();
        (await db.Lancamentos.SingleAsync(l => l.Id == conta.Id)).DataVencimento.Should().Be(hoje.AddDays(20));
    }

    // ---------- 11. Início × Agenda do dia ----------

    private static int _id;

    private static Agendamento Ag(DateTime quando, StatusAgendamento status = StatusAgendamento.Agendado, DateTime? inicio = null)
    {
        var id = Interlocked.Increment(ref _id);
        var paciente = new Paciente { Id = 5000 + id, Nome = $"Paciente {id}" };
        return new Agendamento
        {
            Id = id, PacienteId = paciente.Id, Paciente = paciente, DataHora = quando, DuracaoMinutos = 30,
            ModalidadePrevista = ModalidadeAtendimento.AcupunturaSimples, Status = status, InicioAtendimentoEm = inicio,
            ProfissionalId = 1, Profissional = new Profissional { Id = 1, Nome = "Dra. Fictícia" }
        };
    }

    [Fact]
    public void A_contagem_da_agenda_diz_quantas_sessoes_de_dias_anteriores_entraram()
    {
        var ontem = Agora.AddDays(-1).Date.AddHours(15);
        var dados = new DadosDaAgendaDoDia(Dia,
            [Ag(Agora.Date.AddHours(9)), Ag(Agora.Date.AddHours(10), StatusAgendamento.Cancelado), Ag(ontem, inicio: ontem)],
            new Dictionary<int, IReadOnlyList<SituacaoTermo>>(),
            new Dictionary<int, RespostaDeConfirmacao>(), new Dictionary<int, (int Usadas, int Contratadas)>(), new HashSet<int>());
        var linhas = AgendaDoDiaNaTela.Montar(dados, Agora);

        linhas.Count(l => l.DeDiaAnterior).Should().Be(1);
        var recorte = AgendaDoDiaNaTela.Recortar(linhas, new FiltroAgendaDoDia());
        recorte.Resumo.Should().Be("3 de 3 horários no dia · inclui 1 sessão de dia anterior com a conclusão pendente");

        // Sem sessão de outro dia, a frase é a de sempre.
        var soHoje = AgendaDoDiaNaTela.Recortar(linhas.Where(l => !l.DeDiaAnterior).ToList(), new FiltroAgendaDoDia());
        soHoje.Resumo.Should().Be("2 de 2 horários no dia");
    }

    [Fact]
    public void Os_cartoes_do_inicio_dizem_o_que_contam()
    {
        InicioRecepcaoTela.DicaAgendados.Should().Contain("Cancelados e faltas ficam de fora").And.Contain("dias anteriores");
        InicioRecepcaoTela.DicaAAtender.Should().Contain("“Pendentes”");
        InicioRecepcaoTela.DicaEmAtendimento.Should().Contain("dias anteriores");
    }

    // ---------- 12. Fechar sessão ----------

    [Fact]
    public void O_item_do_menu_tem_o_nome_da_janela_que_abre()
    {
        var linha = AgendaDoDiaNaTela.Montar(new DadosDaAgendaDoDia(Dia, [Ag(Agora.Date.AddHours(9), StatusAgendamento.Realizado)],
            new Dictionary<int, IReadOnlyList<SituacaoTermo>>(),
            new Dictionary<int, RespostaDeConfirmacao>(), new Dictionary<int, (int Usadas, int Contratadas)>(), new HashSet<int>()), Agora).Single();
        var rotulo = AgendaDoDiaNaTela.Rotulo(AcaoDaLinhaAgenda.FecharSessao, linha);
        rotulo.Should().Be("Fechar sessão…").And.Be(FechamentoSessaoNaTela.TituloDoFechamento + "…");
        rotulo.Should().NotContain("insumo");
    }

    // ---------- 8. Plurais ----------

    [Fact]
    public void As_frases_da_recepcao_concordam_com_o_numero()
    {
        ConfirmacoesNaTela.ResultadoDaGeracao(1, 1).Should().Be("1 sessão para avisar. 1 já estava na rodada.");
        ConfirmacoesNaTela.ResultadoDaGeracao(0, 1).Should().Be("Nada novo — a sessão do dia já estava na rodada.");
        LancamentosNaTela.ResumoMarcacoes(1, 1).Should().Be("1 horário marcado");
        ConsultasNaTela.Resumo(1, 1, 1, filtroAtivo: false).Should().Be("1 de 1 paciente precisa renovar a consulta.");
        FiltroDaAgendaNaTela.Recortar([], new()).Resumo.Should().NotContain("(s)");
    }
}

using Clinica.Application.CentroDeComando;
using Clinica.Domain;
using Clinica.Domain.Entities;
using FluentAssertions;

namespace Clinica.Tests.CentroDeComando;

/// <summary>
/// Previsão pela agenda: os casos fictícios de aceitação de gerente-1312/previsao-agenda.md §5,
/// mais remarcação entre meses, pacote sem receita duplicada e reajuste que não muda o histórico.
/// Só dados fictícios, sem banco.
/// </summary>
public class PrevisaoPelaAgendaTests
{
    private static readonly DateOnly Hoje = new(2026, 11, 20);
    private static readonly PrevisaoPelaAgendaService Servico = new();

    private static readonly PagadorInformado UnimedPadrao = new(TipoPagador.Convenio, Convenio.UnimedPadrao, "UNI-P", "Unimed");
    private static readonly PagadorInformado UnimedInter = new(TipoPagador.Convenio, Convenio.UnimedIntercambio, "UNI-I", "Unimed");
    private static readonly PagadorInformado Amil = new(TipoPagador.Convenio, Convenio.Amil, "AMIL", "Amil");
    private static readonly PagadorInformado Petrobras = new(TipoPagador.Convenio, Convenio.Petrobras, "PETRO", "Petrobras");
    private static readonly PagadorInformado SulAmerica = new(TipoPagador.Convenio, Convenio.Personalizado, "SULAM", "SulAmérica");
    private static readonly PagadorInformado Particular = PagadorInformado.Particular;

    private static HorarioDaAgenda H(int id, string quando, StatusAgendamento status = StatusAgendamento.Agendado,
        ModalidadeAtendimento mod = ModalidadeAtendimento.AcupunturaSimples, PagadorInformado? pag = null, int paciente = 1,
        int? prof = 10, int? atendimento = null, int? substituto = null, bool? app = null, bool coleta = false,
        Especialidade? esp = null, string? casal = null, bool? titular = null, bool encaixe = false, int? remarcadoPara = null) =>
        new(id, paciente, DateTime.Parse(quando), status, mod, pag ?? Particular, esp, coleta, prof, atendimento, substituto,
            encaixe, casal, titular, app, remarcadoPara);

    private static SessaoDoAtendimento S(int id, string dia, ModalidadeAtendimento mod = ModalidadeAtendimento.AcupunturaSimples,
        PagadorInformado? pag = null, int paciente = 1, bool realizada = true, bool estornada = false, int? prof = 10) =>
        new(id, paciente, DateOnly.Parse(dia), mod, pag ?? Particular, realizada ? DateTime.Parse(dia).AddHours(10) : null,
            estornada ? DateTime.Parse(dia).AddHours(12) : null, ProfissionalId: prof);

    private static PrecoParticularVigente PP(int id, decimal valor, string de, ModalidadeAtendimento? mod = null, int? prof = null, string? ate = null) =>
        new(id, valor, DateOnly.Parse(de), ate is null ? null : DateOnly.Parse(ate), mod, null, prof);

    private static PrecoConvenioVigente PC(int id, string plano, TipoCodigo tipo, decimal valor, string de = "2026-01-01", Especialidade? esp = null) =>
        new(id, plano, tipo, valor, DateOnly.Parse(de), null, esp);

    private static LeituraDaAgenda L(IEnumerable<HorarioDaAgenda>? h = null, IEnumerable<SessaoDoAtendimento>? s = null,
        IEnumerable<PrecoParticularVigente>? pp = null, IEnumerable<PrecoConvenioVigente>? pc = null,
        IEnumerable<EntradaFinanceira>? e = null, IEnumerable<PacoteDoPaciente>? pac = null, IEnumerable<ConsumoDePacote>? cons = null,
        IEnumerable<RegraDoPlanoPersonalizado>? planos = null) =>
        new((h ?? []).ToList(), (s ?? []).ToList(), (pp ?? []).ToList(), (pc ?? []).ToList(),
            e?.ToList(), pac?.ToList(), cons?.ToList(), planos?.ToList());

    // Tabela particular de acupuntura: R$ 180 até dezembro, reajuste para R$ 210 em janeiro.
    private static readonly PrecoParticularVigente[] TabelaComReajuste =
    [
        PP(1, 180m, "2026-01-01", ModalidadeAtendimento.AcupunturaSimples, ate: "2026-12-31"),
        PP(2, 210m, "2027-01-01", ModalidadeAtendimento.AcupunturaSimples),
        PP(3, 230m, "2026-01-01", ModalidadeAtendimento.BsvComAcupuntura),
    ];

    // ─────────────── §5: agendou, remarcou, realizou ───────────────

    [Fact]
    public void Horario_de_dezembro_criado_em_novembro_com_atendimento_antecipado_sem_presenca_e_projetado()
    {
        var leitura = L(h: [H(1, "2026-12-10 09:00", atendimento: 500)], s: [S(500, "2026-12-10", realizada: false)], pp: TabelaComReajuste);

        var dez = Servico.Calcular(leitura, 2026, 12, Hoje);

        dez.Projetado.ValorFirme.Should().Be(180m);
        dez.Projetado.Sessoes.Should().Be(1);
        dez.Produzidas.Should().BeEmpty("AtendimentoId sem RealizadoEm não prova presença");
    }

    [Fact]
    public void Remarcacao_entre_meses_move_o_mesmo_horario_sem_duplicar_e_pelo_preco_do_dia_novo()
    {
        var antes = L(h: [H(1, "2026-12-10 09:00")], pp: TabelaComReajuste);
        var depois = L(h: [H(1, "2027-01-12 09:00")], pp: TabelaComReajuste); // mesmo Id, nova data

        Servico.Calcular(antes, 2026, 12, Hoje).Projetado.ValorFirme.Should().Be(180m);
        Servico.Calcular(antes, 2027, 1, Hoje).Projetado.Sessoes.Should().Be(0);

        var dez = Servico.Calcular(depois, 2026, 12, Hoje);
        var jan = Servico.Calcular(depois, 2027, 1, Hoje);
        dez.Projetado.Sessoes.Should().Be(0, "dezembro perde os R$ 180");
        dez.Projetado.ValorFirme.Should().Be(0m);
        jan.Projetado.Sessoes.Should().Be(1, "janeiro recebe uma vez");
        jan.Projetado.ValorFirme.Should().Be(210m, "pela tabela vigente no dia novo");
    }

    [Fact]
    public void Presenca_substitui_a_projecao_pelo_servico_realizado_sem_somar_os_dois()
    {
        var leitura = L(
            h: [H(1, "2027-01-12 09:00", StatusAgendamento.Realizado, atendimento: 600)],
            s: [S(600, "2027-01-12", ModalidadeAtendimento.BsvComAcupuntura)],
            pp: TabelaComReajuste);

        var jan = Servico.Calcular(leitura, 2027, 1, new DateOnly(2027, 1, 13));

        jan.Projetado.Sessoes.Should().Be(0, "sai a projeção de R$ 210");
        jan.Produzido.ValorFirme.Should().Be(230m);
        jan.Produzidas.Single().Saldo!.Saldo.Should().Be(230m, "sem guia nem entrada");
        jan.PotencialBrutoFirme.Should().Be(230m, "saldo é leitura do produzido, não terceira parcela");
    }

    [Fact]
    public void Falta_e_cancelamento_saem_e_so_o_reaberto_volta_na_nova_data()
    {
        var antes = L(h: [H(1, "2026-12-03 09:00", StatusAgendamento.Faltou), H(2, "2026-12-04 09:00", StatusAgendamento.Cancelado)], pp: TabelaComReajuste);
        Servico.Calcular(antes, 2026, 12, Hoje).Projetado.Sessoes.Should().Be(0);

        var reaberto = L(h: [H(1, "2026-12-03 09:00", StatusAgendamento.Faltou), H(2, "2026-12-18 09:00")], pp: TabelaComReajuste);
        var dez = Servico.Calcular(reaberto, 2026, 12, Hoje);
        dez.Projetadas.Should().ContainSingle().Which.AgendamentoId.Should().Be(2);
        dez.Projetadas.Single().Data.Should().Be(new DateOnly(2026, 12, 18));
    }

    [Fact]
    public void Dois_horarios_do_mesmo_atendimento_contam_uma_producao_e_outro_atendimento_do_dia_conta_a_parte()
    {
        var leitura = L(
            h: [H(1, "2026-11-10 09:00", StatusAgendamento.Realizado, atendimento: 700),
                H(2, "2026-11-10 08:00", StatusAgendamento.Substituido, substituto: 700),
                H(3, "2026-11-10 15:00", StatusAgendamento.Realizado, atendimento: 701)],
            s: [S(700, "2026-11-10"), S(701, "2026-11-10")],
            pp: TabelaComReajuste);

        var nov = Servico.Calcular(leitura, 2026, 11, Hoje);

        nov.Produzidas.Select(l => l.AtendimentoId).Should().BeEquivalentTo(new[] { 700, 701 });
        nov.Produzido.ValorFirme.Should().Be(360m);
    }

    [Fact]
    public void Remarcacao_que_cria_outro_horario_conta_so_a_ocorrencia_ativa()
    {
        var leitura = L(h: [H(1, "2026-12-10 09:00", StatusAgendamento.Cancelado, remarcadoPara: 2), H(2, "2027-01-05 09:00")], pp: TabelaComReajuste);

        Servico.Calcular(leitura, 2026, 12, Hoje).Projetado.Sessoes.Should().Be(0);
        Servico.Calcular(leitura, 2027, 1, Hoje).Projetado.ValorFirme.Should().Be(210m);
    }

    [Fact]
    public void Horario_de_dia_passado_ainda_agendado_fica_sem_desfecho()
    {
        var leitura = L(h: [H(1, "2026-11-05 09:00"), H(2, "2026-11-25 09:00")], pp: TabelaComReajuste);

        var nov = Servico.Calcular(leitura, 2026, 11, Hoje);

        nov.SemDesfecho.Should().ContainSingle().Which.AgendamentoId.Should().Be(1);
        nov.Projetadas.Should().ContainSingle().Which.AgendamentoId.Should().Be(2);
        nov.Produzidas.Should().BeEmpty();
    }

    [Fact]
    public void Fim_do_mes_e_aberto_a_meia_noite_do_mes_seguinte_fica_de_fora()
    {
        var leitura = L(h: [H(1, "2026-12-31 23:30"), H(2, "2027-01-01 00:00")], pp: TabelaComReajuste);

        Servico.Calcular(leitura, 2026, 12, Hoje).Projetadas.Select(l => l.AgendamentoId).Should().Equal(1);
    }

    // ─────────────── Preço do dia, pendências e confiança ───────────────

    [Fact]
    public void Consulta_com_coleta_sem_tarifa_da_subtotal_identificado_e_uma_pendencia_sem_total()
    {
        var leitura = L(h: [H(1, "2026-12-01 10:00", mod: ModalidadeAtendimento.Consulta, pag: UnimedPadrao, coleta: true, esp: Especialidade.Ginecologia)],
            pc: [PC(1, "UNI-P", TipoCodigo.Consulta, 140m)]);

        var v = Servico.Calcular(leitura, 2026, 12, Hoje).Projetadas.Single().Valor;

        v.SubtotalIdentificado.Should().Be(140m);
        v.ComponentesPendentes.Should().Be(1);
        v.Confianca.Should().Be(Confianca.Parcial);
        v.Total.Should().BeNull("parcial nunca é apresentado como total");
    }

    [Theory]
    [InlineData(true, 110, Confianca.Completa)]
    [InlineData(false, 80, Confianca.Completa)]
    [InlineData(null, 80, Confianca.Parcial)]
    public void Unimed_padrao_acupuntura_com_eletro_depende_do_aplicativo(bool? app, int subtotal, Confianca confianca)
    {
        var leitura = L(h: [H(1, "2026-12-01 10:00", mod: ModalidadeAtendimento.AcupunturaComEletro, pag: UnimedPadrao, app: app)],
            pc: [PC(1, "UNI-P", TipoCodigo.Acupuntura, 80m), PC(2, "UNI-P", TipoCodigo.Eletroacupuntura, 30m)]);

        var v = Servico.Calcular(leitura, 2026, 12, Hoje).Projetadas.Single().Valor;

        v.SubtotalIdentificado.Should().Be(subtotal);
        v.Confianca.Should().Be(confianca);
        if (app is null) v.Pendencias.Should().Contain(ValorizacaoDaSessao.PendenciaAplicativo);
    }

    [Fact]
    public void Unimed_intercambio_considera_acupuntura_e_eletro_e_amil_so_acupuntura()
    {
        var leitura = L(
            h: [H(1, "2026-12-01 10:00", mod: ModalidadeAtendimento.AcupunturaComEletro, pag: UnimedInter),
                H(2, "2026-12-01 11:00", mod: ModalidadeAtendimento.AcupunturaComEletro, pag: Amil, paciente: 2)],
            pc: [PC(1, "UNI-I", TipoCodigo.Acupuntura, 80m), PC(2, "UNI-I", TipoCodigo.Eletroacupuntura, 30m),
                 PC(3, "AMIL", TipoCodigo.Acupuntura, 70m), PC(4, "AMIL", TipoCodigo.Eletroacupuntura, 25m)]);

        var linhas = Servico.Calcular(leitura, 2026, 12, Hoje).Projetadas.ToDictionary(l => l.AgendamentoId!.Value);

        linhas[1].Valor.Total.Should().Be(110m);
        linhas[2].Valor.Total.Should().Be(70m);
    }

    [Fact]
    public void Petrobras_bsv_identificado_e_rotacao_da_acupuntura_em_revisao()
    {
        var leitura = L(h: [H(1, "2026-12-01 10:00", mod: ModalidadeAtendimento.BsvComAcupuntura, pag: Petrobras)],
            pc: [PC(1, "PETRO", TipoCodigo.Bsv, 90m), PC(2, "PETRO", TipoCodigo.ConsultaEspecialidade, 100m)]);

        var v = Servico.Calcular(leitura, 2026, 12, Hoje).Projetadas.Single().Valor;

        v.SubtotalIdentificado.Should().Be(90m);
        v.ComponentesPendentes.Should().Be(1);
        v.Pendencias.Should().Contain(ValorizacaoDaSessao.PendenciaRotacaoPetrobras, "não inventa especialidade");
        v.Total.Should().BeNull();
    }

    [Fact]
    public void Sem_preco_e_pendencia_de_valorizacao_nunca_zero()
    {
        var leitura = L(h: [H(1, "2026-12-01 10:00", pag: Amil)]);

        var dez = Servico.Calcular(leitura, 2026, 12, Hoje);
        var v = dez.Projetadas.Single().Valor;

        v.Confianca.Should().Be(Confianca.Pendente);
        v.Total.Should().BeNull();
        v.Pendencias.Should().Contain(ValorizacaoDaSessao.PendenciaSemPreco);
        dez.Projetado.SessoesPendentes.Should().Be(1);
        dez.Projetado.Incompleto.Should().BeTrue();
    }

    [Fact]
    public void Pagador_a_definir_fica_em_revisao_e_nao_vira_particular()
    {
        var leitura = L(h: [H(1, "2026-12-01 10:00", pag: PagadorInformado.ADefinir)], pp: TabelaComReajuste);

        var v = Servico.Calcular(leitura, 2026, 12, Hoje).Projetadas.Single().Valor;

        v.Total.Should().BeNull();
        v.Pendencias.Should().Contain(ValorizacaoDaSessao.PendenciaPagadorADefinir);
    }

    [Fact]
    public void Plano_personalizado_sem_configuracao_fica_pendente_e_com_configuracao_e_valorizado()
    {
        var horario = H(1, "2026-12-01 10:00", mod: ModalidadeAtendimento.BsvComAcupuntura, pag: SulAmerica);
        var tabela = new[] { PC(1, "SULAM", TipoCodigo.Bsv, 95m), PC(2, "SULAM", TipoCodigo.Acupuntura, 75m) };

        Servico.Calcular(L(h: [horario], pc: tabela), 2026, 12, Hoje).Projetadas.Single().Valor.Pendencias
            .Should().Contain(ValorizacaoDaSessao.PendenciaPlanoSemConfiguracao);

        var configurado = L(h: [horario], pc: tabela, planos: [new RegraDoPlanoPersonalizado("SULAM", BsvComAcupuntura: ComposicaoBsvComAcupuntura.SoBsv)]);
        Servico.Calcular(configurado, 2026, 12, Hoje).Projetadas.Single().Valor.Total.Should().Be(95m);
    }

    [Fact]
    public void Especialidade_correspondente_vence_a_generica_na_tabela_do_convenio()
    {
        var leitura = L(h: [H(1, "2026-12-01 10:00", mod: ModalidadeAtendimento.Consulta, pag: Amil, esp: Especialidade.Psiquiatria)],
            pc: [PC(1, "AMIL", TipoCodigo.Consulta, 100m, de: "2026-06-01"), PC(2, "AMIL", TipoCodigo.Consulta, 150m, de: "2026-01-01", esp: Especialidade.Psiquiatria)]);

        Servico.Calcular(leitura, 2026, 12, Hoje).Projetadas.Single().Valor.Total.Should().Be(150m);
    }

    [Fact]
    public void Tabela_do_profissional_vence_e_sem_profissional_com_tarifa_diferenciada_fica_em_revisao()
    {
        var tabela = new[] { PP(1, 180m, "2026-01-01", ModalidadeAtendimento.AcupunturaSimples), PP(2, 250m, "2026-01-01", prof: 10) };

        var comProf = L(h: [H(1, "2026-12-01 10:00", prof: 10)], pp: tabela);
        Servico.Calcular(comProf, 2026, 12, Hoje).Projetadas.Single().Valor.Total.Should().Be(250m, "a tabela do profissional pesa mais que os outros filtros juntos");

        var semProf = L(h: [H(1, "2026-12-01 10:00", prof: null)], pp: tabela);
        var dez = Servico.Calcular(semProf, 2026, 12, Hoje);
        dez.Projetadas.Single().Valor.Pendencias.Should().Contain(ValorizacaoDaSessao.PendenciaProfissionalTarifaDiferenciada);
        dez.ProjetadoPorProfissional.Single().Chave.Should().Be(PrevisaoPelaAgendaService.SemProfissional);
    }

    [Fact]
    public void Reajuste_nao_muda_o_historico()
    {
        var producaoDeNovembro = new[] { S(800, "2026-11-10") };
        var semReajuste = L(s: producaoDeNovembro, pp: [PP(1, 180m, "2026-01-01", ModalidadeAtendimento.AcupunturaSimples)]);
        var comReajuste = L(s: producaoDeNovembro, pp: TabelaComReajuste.Append(PP(9, 300m, "2026-11-15", ModalidadeAtendimento.AcupunturaSimples)));

        Servico.Calcular(semReajuste, 2026, 11, Hoje).Produzido.ValorFirme.Should().Be(180m);
        Servico.Calcular(comReajuste, 2026, 11, Hoje).Produzido.ValorFirme.Should().Be(180m, "a sessão de 10/11 é anterior ao reajuste de 15/11");
    }

    [Fact]
    public void Tabela_inativa_nao_vale()
    {
        var leitura = L(h: [H(1, "2026-12-01 10:00")], pp: [new PrecoParticularVigente(1, 180m, new DateOnly(2026, 1, 1), Ativo: false)]);

        Servico.Calcular(leitura, 2026, 12, Hoje).Projetadas.Single().Valor.Confianca.Should().Be(Confianca.Pendente);
    }

    // ─────────────── Casal e pacote ───────────────

    [Fact]
    public void Casal_particular_divide_com_o_centavo_impar_na_titular()
    {
        var tabela = new[] { PP(1, 301.01m, "2026-01-01") };
        var leitura = L(h: [H(1, "2026-12-01 10:00", casal: "C1", titular: true, paciente: 1),
                            H(2, "2026-12-01 10:00", casal: "C1", titular: false, paciente: 2)], pp: tabela);

        var linhas = Servico.Calcular(leitura, 2026, 12, Hoje).Projetadas.ToDictionary(l => l.AgendamentoId!.Value);

        linhas[1].Valor.Total.Should().Be(150.51m);
        linhas[2].Valor.Total.Should().Be(150.50m);
    }

    [Fact]
    public void Casal_com_titular_pelo_plano_so_o_parceiro_tem_metade_particular()
    {
        var leitura = L(h: [H(1, "2026-12-01 10:00", casal: "C1", titular: true, paciente: 1, pag: Amil),
                            H(2, "2026-12-01 10:00", casal: "C1", titular: false, paciente: 2)],
            pp: [PP(1, 301.01m, "2026-01-01")], pc: [PC(1, "AMIL", TipoCodigo.Acupuntura, 70m)]);

        var linhas = Servico.Calcular(leitura, 2026, 12, Hoje).Projetadas.ToDictionary(l => l.AgendamentoId!.Value);

        linhas[2].Valor.Total.Should().Be(150.50m);
        linhas[1].Valor.Total.Should().Be(70m, "o plano não é reduzido à metade");
    }

    [Fact]
    public void Casal_com_falta_de_um_dos_lados_vai_para_revisao()
    {
        var leitura = L(h: [H(1, "2026-12-01 10:00", casal: "C1", titular: true, paciente: 1),
                            H(2, "2026-12-01 10:00", StatusAgendamento.Faltou, casal: "C1", titular: false, paciente: 2)], pp: [PP(1, 300m, "2026-01-01")]);

        var dez = Servico.Calcular(leitura, 2026, 12, Hoje);

        dez.Projetadas.Should().BeEmpty();
        dez.EmRevisao.Should().ContainSingle().Which.AgendamentoId.Should().Be(1);
    }

    [Fact]
    public void Pacote_com_um_credito_e_dois_horarios_primeiro_cancelado_cobre_so_o_segundo()
    {
        var leitura = L(
            h: [H(1, "2026-12-02 10:00", StatusAgendamento.Cancelado), H(2, "2026-12-09 10:00"), H(3, "2026-12-16 10:00")],
            pp: TabelaComReajuste,
            pac: [new PacoteDoPaciente(50, 1, new DateOnly(2026, 11, 1), new DateOnly(2027, 2, 1), SaldoAtual: 1)]);

        var dez = Servico.Calcular(leitura, 2026, 12, Hoje);
        var linhas = dez.Projetadas.ToDictionary(l => l.AgendamentoId!.Value);

        linhas[2].Valor.CobertoPorPacote.Should().BeTrue();
        linhas[3].Valor.CobertoPorPacote.Should().BeFalse("o único crédito foi para o horário de 09/12");
        dez.Projetado.CobertasPorPacote.Should().Be(1);
        dez.Projetado.ValorFirme.Should().Be(180m, "a sessão coberta não é cobrada de novo");
    }

    [Fact]
    public void Pacote_escolhe_o_primeiro_vencimento_e_horarios_anteriores_ao_mes_disputam_o_saldo()
    {
        var leitura = L(
            h: [H(1, "2026-11-25 10:00"), H(2, "2026-12-09 10:00")],
            pp: TabelaComReajuste,
            pac: [new PacoteDoPaciente(60, 1, new DateOnly(2026, 10, 1), new DateOnly(2027, 6, 1), 1),
                  new PacoteDoPaciente(61, 1, new DateOnly(2026, 11, 1), new DateOnly(2026, 12, 31), 1)]);

        Servico.Calcular(leitura, 2026, 11, Hoje).Projetadas.Single().Valor.PacoteId.Should().Be(61, "vence primeiro");
        Servico.Calcular(leitura, 2026, 12, Hoje).Projetadas.Single().Valor.PacoteId.Should().Be(60, "o 61 foi para novembro");
    }

    [Fact]
    public void Consumo_confirmado_de_pacote_nao_cria_saldo_a_receber_nem_receita_duplicada()
    {
        var leitura = L(
            h: [H(1, "2026-11-10 10:00", StatusAgendamento.Realizado, atendimento: 900)],
            s: [S(900, "2026-11-10")],
            pp: TabelaComReajuste,
            pac: [new PacoteDoPaciente(70, 1, new DateOnly(2026, 10, 1), null, 4)],
            cons: [new ConsumoDePacote(900, 70)]);

        var nov = Servico.Calcular(leitura, 2026, 11, Hoje);
        var linha = nov.Produzidas.Single();

        linha.Valor.PacoteId.Should().Be(70);
        linha.Saldo.Should().BeNull();
        nov.Produzido.ValorFirme.Should().Be(0m, "o valor é da venda do pacote, não da sessão");
        nov.Produzido.CobertasPorPacote.Should().Be(1);
        nov.SaldoConhecido.Should().Be(0m);
    }

    [Fact]
    public void Sessao_particular_com_pacote_elegivel_sem_consumo_vai_para_revisao_e_nao_e_cobrada()
    {
        var leitura = L(
            s: [S(980, "2026-11-10"), S(981, "2026-11-10", paciente: 2)],
            pp: TabelaComReajuste,
            pac: [new PacoteDoPaciente(80, 1, new DateOnly(2026, 10, 1), null, 2)]);

        var nov = Servico.Calcular(leitura, 2026, 11, Hoje);

        nov.EmRevisao.Should().ContainSingle(l => l.AtendimentoId == 980);
        nov.Produzidas.Select(l => l.AtendimentoId).Should().Equal(981);
        nov.Produzido.ValorFirme.Should().Be(180m);
    }

    // ─────────────── Recebido e saldo ───────────────

    [Fact]
    public void Adiantamento_com_dois_vinculos_conta_uma_vez_e_a_previsao_documenta_o_saldo()
    {
        var leitura = L(
            h: [H(1, "2026-11-10 10:00", StatusAgendamento.Realizado, atendimento: 910)],
            s: [S(910, "2026-11-10", ModalidadeAtendimento.BsvApenas)],
            pp: [PP(1, 200m, "2026-01-01", ModalidadeAtendimento.BsvApenas)],
            e: [new EntradaFinanceira(1, 60m, SituacaoEntrada.Realizada, AtendimentoId: 910, AgendamentoId: 1),
                new EntradaFinanceira(2, 140m, SituacaoEntrada.Prevista, AtendimentoId: 910)]);

        var linha = Servico.Calcular(leitura, 2026, 11, Hoje).Produzidas.Single();

        linha.Valor.Total.Should().Be(200m, "recebido não reduz a produção");
        linha.Saldo!.Recebido.Should().Be(60m);
        linha.Saldo.SaldoDocumentado.Should().Be(140m);
        linha.Saldo.SaldoEstimado.Should().Be(0m);
        linha.Saldo.Saldo.Should().Be(140m);
    }

    [Fact]
    public void Entrada_automatica_sem_forma_destaca_a_diferenca_sem_cobrar_de_novo()
    {
        var leitura = L(
            s: [S(920, "2026-11-10", ModalidadeAtendimento.BsvApenas)],
            pp: [PP(1, 200m, "2026-01-01", ModalidadeAtendimento.BsvApenas)],
            e: [new EntradaFinanceira(1, 180m, SituacaoEntrada.Realizada, AtendimentoId: 920, SemFormaDePagamento: true)]);

        var linha = Servico.Calcular(leitura, 2026, 11, Hoje).Produzidas.Single();

        linha.Valor.Total.Should().Be(200m);
        linha.Saldo!.DiferencaEntradaAutomatica.Should().Be(20m);
        linha.Saldo.Saldo.Should().Be(0m, "sem cobrança residual automática");
    }

    [Fact]
    public void Recebimento_acima_do_bruto_vira_excesso_e_saldo_nao_fica_negativo()
    {
        var leitura = L(s: [S(930, "2026-11-10")], pp: TabelaComReajuste,
            e: [new EntradaFinanceira(1, 200m, SituacaoEntrada.Realizada, AtendimentoId: 930), new EntradaFinanceira(2, 50m, SituacaoEntrada.Cancelada, AtendimentoId: 930)]);

        var saldo = Servico.Calcular(leitura, 2026, 11, Hoje).Produzidas.Single().Saldo!;

        saldo.Saldo.Should().Be(0m);
        saldo.Excesso.Should().Be(20m);
    }

    [Fact]
    public void Convenio_tem_recebimento_nao_verificado_sem_afirmar_divida()
    {
        var leitura = L(s: [S(940, "2026-11-10", pag: Amil)], pc: [PC(1, "AMIL", TipoCodigo.Acupuntura, 70m)]);

        var linha = Servico.Calcular(leitura, 2026, 11, Hoje).Produzidas.Single();

        linha.Valor.Total.Should().Be(70m);
        linha.Saldo!.RecebimentoNaoVerificado.Should().BeTrue();
        linha.Saldo.Saldo.Should().BeNull();
    }

    [Fact]
    public void Financeiro_indisponivel_mantem_o_bruto_e_deixa_o_saldo_desconhecido()
    {
        var leitura = L(s: [S(950, "2026-11-10")], pp: TabelaComReajuste) with { FinanceiroIndisponivel = true };

        var nov = Servico.Calcular(leitura, 2026, 11, Hoje);

        nov.Produzido.ValorFirme.Should().Be(180m);
        nov.Produzidas.Single().Saldo!.Saldo.Should().BeNull();
        nov.SaldosDesconhecidos.Should().Be(1);
    }

    [Fact]
    public void Estorno_com_adiantamento_sai_da_producao_e_vai_para_revisao()
    {
        var leitura = L(
            h: [H(1, "2026-11-10 10:00", StatusAgendamento.Realizado, atendimento: 960), H(2, "2026-11-11 10:00", StatusAgendamento.Realizado)],
            s: [S(960, "2026-11-10", estornada: true)],
            pp: TabelaComReajuste,
            e: [new EntradaFinanceira(1, 60m, SituacaoEntrada.Realizada, AgendamentoId: 1)]);

        var nov = Servico.Calcular(leitura, 2026, 11, Hoje);

        nov.Produzidas.Should().BeEmpty();
        nov.EmRevisao.Should().Contain(l => l.AtendimentoId == 960);
        nov.EmRevisao.Should().Contain(l => l.AgendamentoId == 2 && l.Motivo == "Realizado sem sessão comprovada");
        nov.PotencialBrutoFirme.Should().Be(0m);
    }

    [Fact]
    public void Horario_agendado_com_sessao_viva_nao_projeta_de_novo()
    {
        var leitura = L(h: [H(1, "2026-11-25 10:00", atendimento: 970)], s: [S(970, "2026-11-25")], pp: TabelaComReajuste);

        var nov = Servico.Calcular(leitura, 2026, 11, Hoje);

        nov.Projetadas.Should().BeEmpty();
        nov.Produzido.ValorFirme.Should().Be(180m);
        nov.EmRevisao.Should().ContainSingle(l => l.AgendamentoId == 1);
    }

    // ─────────────── Agrupamentos ───────────────

    [Fact]
    public void Agrupa_por_convenio_profissional_e_procedimento()
    {
        var leitura = L(
            h: [H(1, "2026-12-01 10:00", pag: UnimedPadrao, prof: 10), H(2, "2026-12-01 11:00", pag: UnimedInter, prof: 10, paciente: 2),
                H(3, "2026-12-01 12:00", pag: SulAmerica, prof: 11, paciente: 3), H(4, "2026-12-01 13:00", pag: Petrobras, mod: ModalidadeAtendimento.BsvApenas, prof: 11, paciente: 4),
                H(5, "2026-12-01 14:00", pag: Amil, prof: 12, paciente: 5), H(6, "2026-12-01 15:00", prof: 12, paciente: 6),
                H(7, "2026-12-02 10:00", mod: ModalidadeAtendimento.Consulta, esp: Especialidade.Psiquiatria, prof: 12, paciente: 7)],
            pp: [PP(1, 180m, "2026-01-01"), PP(2, 300m, "2026-01-01", ModalidadeAtendimento.Consulta)],
            pc: [PC(1, "UNI-P", TipoCodigo.Acupuntura, 80m), PC(2, "UNI-I", TipoCodigo.Acupuntura, 85m), PC(3, "SULAM", TipoCodigo.Acupuntura, 75m),
                 PC(4, "PETRO", TipoCodigo.Bsv, 90m), PC(5, "AMIL", TipoCodigo.Acupuntura, 70m)],
            planos: [new RegraDoPlanoPersonalizado("SULAM")]);

        var dez = Servico.Calcular(leitura, 2026, 12, Hoje);

        dez.ProjetadoPorConvenio.ToDictionary(a => a.Chave, a => a.ValorFirme).Should().BeEquivalentTo(new Dictionary<string, decimal>
        {
            ["Amil"] = 70m, ["Particular"] = 480m, ["Petrobras"] = 90m, ["SulAmérica"] = 75m, ["Unimed"] = 165m,
        });
        dez.ProjetadoPorProfissional.ToDictionary(a => a.Chave, a => a.ValorFirme).Should().BeEquivalentTo(new Dictionary<string, decimal>
        {
            ["10"] = 165m, ["11"] = 165m, ["12"] = 550m,
        });
        dez.ProjetadoPorProcedimento.Select(a => a.Chave).Should().BeEquivalentTo(new[] { "Acupuntura", "BSV", "Consulta · Psiquiatria" });
        dez.Projetado.ValorFirme.Should().Be(880m);
    }
}

using System.Net;
using System.Text;
using System.Xml.Linq;
using Clinica.Application.Modelos;
using Clinica.Application.Servicos;
using Clinica.Domain;
using Clinica.Domain.Entities;
using Clinica.Domain.Regras;
using Clinica.Infrastructure;
using Clinica.Tiss.Conector;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Clinica.Tests;

/// <summary>
/// A GUIA DA SULAMÉRICA (dez/2026, segunda rodada): o modelo por tipo de atendimento (D2), o token como regra do
/// catálogo nos dois modelos (D5), a guia de consulta com <c>codValidacao</c> e o número da operadora (D3), o
/// protocolo "ainda não processado" que agenda nova consulta e nunca reenvia (D6), a carteira só com dígitos (D7)
/// e o prazo de 90 dias como aviso. O que a Petrobras e a Amil mandam hoje não muda — e há teste para isso.
/// Rede de mentira; carteira, token, senha e códigos fictícios.
/// </summary>
public sealed class TissSulAmericaGuiaTests : IDisposable
{
    private const string P = TissBancoDeTeste.Petrobras, Op = TissBancoDeTeste.Operador;
    private static readonly XNamespace Ans = TissWsDeTeste.Ans;
    private static readonly DateOnly Ontem = DateOnly.FromDateTime(DateTime.Today.AddDays(-1));

    private readonly TissBancoDeTeste _b = new();

    public void Dispose() => _b.Dispose();

    // ==================== D2 · o modelo por tipo de atendimento ====================

    [Fact]
    public void Na_SulAmerica_a_consulta_vai_na_guia_de_consulta_e_os_procedimentos_na_SP_SADT()
    {
        var s = OperadorasTiss.SulAmerica;
        s.ModeloPara(TipoCodigo.Consulta).Should().Be(ModeloDaGuiaTiss.Consulta);
        s.ModeloPara(TipoCodigo.ConsultaEspecialidade).Should().Be(ModeloDaGuiaTiss.Consulta);
        foreach (var tipo in new[] { TipoCodigo.Acupuntura, TipoCodigo.Eletroacupuntura, TipoCodigo.Bsv, TipoCodigo.Preventivo })
            s.ModeloPara(tipo).Should().Be(ModeloDaGuiaTiss.SpSadt, tipo.ToString());
    }

    [Fact]
    public void Petrobras_e_Amil_continuam_com_um_modelo_so_para_todo_tipo()
    {
        foreach (var tipo in Enum.GetValues<TipoCodigo>())
        {
            OperadorasTiss.SaudePetrobras.ModeloPara(tipo).Should().Be(ModeloDaGuiaTiss.Consulta, "a Petrobras manda até o BSV na guia de consulta");
            OperadorasTiss.Amil.ModeloPara(tipo).Should().Be(ModeloDaGuiaTiss.SpSadt);
        }
    }

    [Fact]
    public async Task Um_lote_nao_mistura_modelos_e_o_envio_em_lotes_os_separa_sozinho()
    {
        var ids = await _b.GuiasAsync(3);
        var sp = await _b.Db.Codigos.Include(c => c.GuiaAns).SingleAsync(c => c.Id == ids[1]);
        sp.GuiaAns!.ModeloGuia = GuiaAnsNaBaixa.ModeloGuiaSpSadt;
        await _b.Db.SaveChangesAsync();

        var umLote = await _b.Fila(new ClinicaRepositorio(_b.NovoContexto())).ConferirEnvioAsync(P, ids);
        umLote.PorGuia.Should().ContainKey(ids[1]).WhoseValue.Should().Contain("um tipo de guia só").And.Contain("SP/SADT");
        umLote.PorGuia.Should().NotContainKeys(ids[0], ids[2]);

        var emLotes = await _b.Fila(new ClinicaRepositorio(_b.NovoContexto())).ConferirEnvioEmLotesAsync(P, ids);
        emLotes.PodeEnviar.Should().BeTrue();
        var pedidos = await _b.Fila(new ClinicaRepositorio(_b.NovoContexto())).EnfileirarEnvioEmLotesAsync(P, ids, Op);
        pedidos.Select(t => t.Guias.Select(g => g.CodigoId!.Value).ToList())
            .Should().BeEquivalentTo([new List<int> { ids[0], ids[2] }, new List<int> { ids[1] }], o => o.WithStrictOrdering());
    }

    [Fact]
    public async Task O_envio_em_lotes_de_um_modelo_so_continua_igual()
    {
        var ids = await _b.GuiasAsync(2);
        var pedidos = await _b.Fila().EnfileirarEnvioEmLotesAsync(P, ids, Op);
        pedidos.Should().ContainSingle().Which.Guias.Select(g => g.CodigoId).Should().Equal(ids.Select(i => (int?)i));
    }

    // ==================== D5 · o token, regra do catálogo ====================

    [Fact]
    public void O_token_e_regra_do_catalogo_Amil_e_SulAmerica_pedem_e_a_Petrobras_nao()
    {
        OperadorasTiss.Amil.RegraDoToken.Should().Be(TokenDoBeneficiarioTiss.Amil);
        OperadorasTiss.Amil.RegraDoToken.Should().BeEquivalentTo(new { Exigido = true, Digitos = 6, AceitaAusencia = true });
        OperadorasTiss.SulAmerica.RegraDoToken.Should().BeEquivalentTo(new { Exigido = true, Digitos = (int?)null, AceitaAusencia = false });
        OperadorasTiss.SaudePetrobras.RegraDoToken.Exigido.Should().BeFalse();
    }

    [Fact]
    public void Na_consulta_da_SulAmerica_sem_token_a_guia_nao_grava_e_nao_ha_motivo_de_ausencia()
    {
        var semNada = ConsultaSulAmerica() with { FormaConfirmacao = null, CodigoValidacao = null };
        // Sem escolha de forma na tela (a SulAmérica não aceita ausência): o erro fica no campo do token.
        GuiaAnsNaBaixa.Validar(semNada).Should().ContainKey(nameof(DadosGuiaConsultaAns.CodigoValidacao))
            .WhoseValue.Should().Be("Informe o token. Sem ele a guia não sai.");

        var semToken = ConsultaSulAmerica() with { FormaConfirmacao = GuiaAnsNaBaixa.ConfirmacaoToken, CodigoValidacao = " " };
        GuiaAnsNaBaixa.Validar(semToken).Should().ContainKey(nameof(DadosGuiaConsultaAns.CodigoValidacao));

        var ausencia = ConsultaSulAmerica() with { FormaConfirmacao = GuiaAnsNaBaixa.ConfirmacaoNenhuma, AusenciaCodigoValidacao = "03", AnexosNoPortal = true };
        GuiaAnsNaBaixa.Validar(ausencia)[nameof(DadosGuiaConsultaAns.FormaConfirmacao)].Should().Contain("exige o token");

        GuiaAnsNaBaixa.Validar(ConsultaSulAmerica() with { CodigoValidacao = "12345678901" })
            .Should().ContainKey(nameof(DadosGuiaConsultaAns.CodigoValidacao), "codValidacao tem até 10 caracteres");
        GuiaAnsNaBaixa.Validar(ConsultaSulAmerica()).Should().BeEmpty();
    }

    [Fact]
    public void Na_acupuntura_da_SulAmerica_em_SP_SADT_o_token_tambem_e_exigido()
    {
        GuiaAnsNaBaixa.Validar(AcupunturaSulAmerica()).Should().BeEmpty();
        GuiaAnsNaBaixa.Validar(AcupunturaSulAmerica() with { FormaConfirmacao = GuiaAnsNaBaixa.ConfirmacaoNenhuma, AusenciaCodigoValidacao = "07", AnexosNoPortal = true })
            .Should().ContainKey(nameof(DadosGuiaConsultaAns.FormaConfirmacao));
    }

    [Fact]
    public void A_regra_da_Amil_e_da_SP_SADT_antiga_nao_muda_e_a_consulta_da_Petrobras_nao_pede_token()
    {
        // A SP/SADT sem regra do catálogo (gravada antes) segue a de antes, com as frases de antes.
        var sp = AcupunturaSulAmerica() with { Token = null, FormaConfirmacao = null, CodigoValidacao = null };
        GuiaAnsNaBaixa.Validar(sp)[nameof(DadosGuiaConsultaAns.FormaConfirmacao)]
            .Should().Be("Informe o token que o paciente mostrou no app Amil Clientes, ou que ele não confirmou. Sem confirmação a guia é bloqueada (glosa 3096).");
        GuiaAnsNaBaixa.Validar(sp with { FormaConfirmacao = GuiaAnsNaBaixa.ConfirmacaoToken, CodigoValidacao = "12345" })[nameof(DadosGuiaConsultaAns.CodigoValidacao)]
            .Should().Be("O token tem 6 dígitos. Token inválido bloqueia a guia (glosa 1406).");
        GuiaAnsNaBaixa.Validar(GuiaAnsNaBaixa.ComRegrasDa(sp, OperadorasTiss.Amil) with { FormaConfirmacao = GuiaAnsNaBaixa.ConfirmacaoNenhuma, AusenciaCodigoValidacao = "07", AnexosNoPortal = true })
            .Should().BeEmpty("a Amil aceita o motivo com os anexos no portal");

        var petrobras = GuiaAnsNaBaixa.ComRegrasDa(_b.DadosDaGuia() with { DataAtendimento = Ontem }, OperadorasTiss.SaudePetrobras);
        GuiaAnsNaBaixa.Validar(petrobras).Should().BeEmpty();
        var codigo = new CodigoFaturamento { Id = 7 };
        GuiaAnsNaBaixa.Aplicar(codigo, petrobras with { CodigoValidacao = "999999", FormaConfirmacao = GuiaAnsNaBaixa.ConfirmacaoToken }, Op, DateTime.Now);
        codigo.GuiaAns!.CodigoValidacao.Should().BeNull("a Petrobras não pede token: a guia dela sai como sempre saiu");
        codigo.GuiaAns.FormaConfirmacao.Should().BeNull();
    }

    [Fact]
    public async Task Guia_sem_o_token_que_a_operadora_exige_nao_entra_no_lote_e_a_conferencia_diz_o_que_falta()
    {
        // A Amil exige a confirmação: uma guia gravada sem token nem motivo não entra.
        var (_, guia) = await _b.GuiaAsync(convenio: Convenio.Amil);
        var conferencia = await _b.Fila(new ClinicaRepositorio(_b.NovoContexto())).ConferirEnvioAsync("Amil", [guia.Id]);
        conferencia.PorGuia[guia.Id].Should().Contain("Falta o token do paciente").And.Contain("Amil");

        // SulAmérica: com o token, passa; com só o motivo, não (ela não aceita a ausência).
        var ans = new GuiaTissConsulta { RegistroAns = "000043" };
        GuiaAnsNaBaixa.FaltaConfirmacao(OperadorasTiss.SulAmerica, ans).Should().Contain("SulAmérica").And.NotContain("motivo");
        ans.AusenciaCodigoValidacao = "03";
        GuiaAnsNaBaixa.FaltaConfirmacao(OperadorasTiss.SulAmerica, ans).Should().NotBeNull();
        ans.CodigoValidacao = "123456";
        GuiaAnsNaBaixa.FaltaConfirmacao(OperadorasTiss.SulAmerica, ans).Should().BeNull();
        GuiaAnsNaBaixa.FaltaConfirmacao(OperadorasTiss.SaudePetrobras, new GuiaTissConsulta()).Should().BeNull();
    }

    [Fact]
    public void O_formulario_leva_a_regra_do_token_e_a_carteira_so_com_digitos_de_ida_e_volta()
    {
        var edicao = GuiaAnsEmEdicao.De(ConsultaSulAmerica());
        edicao.PedeToken.Should().BeTrue();
        edicao.NumeroCarteira = "0001 2345.6789-0123 4567";
        edicao.ParaDados().NumeroCarteira.Should().Be("00012345678901234567");
        edicao.ParaDados().Token.Should().Be(TokenDoBeneficiarioTiss.SulAmerica);
        GuiaAnsEmEdicao.De(GuiaAnsNaBaixa.ComRegrasDa(_b.DadosDaGuia(), OperadorasTiss.SaudePetrobras)).PedeToken.Should().BeFalse();
    }

    // ==================== D3 · a guia de consulta com o token ====================

    [Fact]
    public void A_consulta_da_SulAmerica_leva_codValidacao_e_o_numero_da_operadora_valida_no_XSD_4_03()
    {
        var codigo = new CodigoFaturamento { Id = 31, Tipo = TipoCodigo.Consulta, NumeroGuiaReal = "7700000123" };
        GuiaAnsNaBaixa.Aplicar(codigo, ConsultaSulAmerica() with { CodigoValidacao = "A1B2C3" }, Op, DateTime.Now);

        var guia = TissExportService.GuiaConferida(codigo, "C31", numeroDaOperadoraNaConsulta: true);

        guia.Name.Should().Be(Ans + "guiaConsulta");
        guia.Elements().Select(e => e.Name.LocalName).Take(4).Should().Equal("cabecalhoConsulta", "numeroGuiaOperadora", "codValidacao", "dadosBeneficiario");
        guia.Element(Ans + "codValidacao")!.Value.Should().Be("A1B2C3");
        guia.Element(Ans + "numeroGuiaOperadora")!.Value.Should().Be("7700000123");
        guia.Element(Ans + "ausenciaCodValidacao").Should().BeNull("o sistema não inventa o motivo de ausência");
        guia.Descendants(Ans + "numeroCarteira").Single().Value.Should().Be("00012345678901234567");
        TissWsDeTeste.ValidarNoXsd(Lote(guia), OperadorasTiss.Versao403).Should().BeEmpty();
        OperadorasTiss.SulAmerica.NumeroDaOperadoraNaConsulta.Should().BeTrue();
    }

    [Fact]
    public void A_consulta_da_Petrobras_sai_como_sempre_saiu()
    {
        var codigo = new CodigoFaturamento { Id = 32, Tipo = TipoCodigo.Consulta, NumeroGuiaReal = "PORTAL-1" };
        GuiaAnsNaBaixa.Aplicar(codigo, GuiaAnsNaBaixa.ComRegrasDa(_b.DadosDaGuia() with { DataAtendimento = Ontem }, OperadorasTiss.SaudePetrobras), Op, DateTime.Now);

        var guia = TissExportService.GuiaConferida(codigo, "C32", OperadorasTiss.SaudePetrobras.NumeroDaOperadoraNaConsulta);

        guia.Elements().Select(e => e.Name.LocalName).Take(2).Should().Equal("cabecalhoConsulta", "dadosBeneficiario");
        TissWsDeTeste.ValidarNoXsd(Lote(guia, versao: OperadorasTiss.Versao403, registro: "422631"), OperadorasTiss.Versao403).Should().BeEmpty();
    }

    [Fact]
    public void A_acupuntura_da_SulAmerica_sai_em_SP_SADT_com_senha_validade_e_token_valida_no_XSD_4_03()
    {
        var codigo = new CodigoFaturamento { Id = 33, Tipo = TipoCodigo.Acupuntura };
        GuiaAnsNaBaixa.Aplicar(codigo, AcupunturaSulAmerica(), Op, DateTime.Now);

        var guia = TissExportService.GuiaConferida(codigo, "C33", numeroDaOperadoraNaConsulta: true);

        guia.Name.Should().Be(Ans + "guiaSP-SADT");
        guia.Descendants(Ans + "senha").Single().Value.Should().Be("1234567890");
        guia.Descendants(Ans + "codValidacao").Single().Value.Should().Be("654321");
        guia.Descendants(Ans + "tipoAtendimento").Single().Value.Should().Be("03");
        guia.Descendants(Ans + "equipeSadt").Should().BeEmpty("a SulAmérica não pede a equipe");
        guia.Descendants(Ans + "tipoConsulta").Should().BeEmpty();
        TissWsDeTeste.ValidarNoXsd(Lote(guia), OperadorasTiss.Versao403).Should().BeEmpty();
    }

    // ==================== D6 · o protocolo ainda não processado ====================

    [Fact]
    public void O_status_10_tem_descricao()
        => TissStatusProtocoloWs.DescreverSituacao("10").Should().Be("Bloqueio judicial do prestador");

    [Fact]
    public void As_novas_consultas_do_protocolo_sao_1h_6h_24h_e_depois_diarias_ate_5_dias_uteis()
    {
        var envio = new DateTime(2026, 12, 7, 10, 0, 0); // segunda-feira
        FilaTiss.ProximaConsultaDoProtocolo(envio, envio.AddMinutes(5)).Should().Be(envio.AddHours(1));
        FilaTiss.ProximaConsultaDoProtocolo(envio, envio.AddHours(1)).Should().Be(envio.AddHours(6));
        FilaTiss.ProximaConsultaDoProtocolo(envio, envio.AddHours(6)).Should().Be(envio.AddHours(24));
        FilaTiss.ProximaConsultaDoProtocolo(envio, envio.AddHours(24)).Should().Be(envio.AddDays(2));
        FilaTiss.ProximaConsultaDoProtocolo(envio, envio.AddDays(3).AddHours(1)).Should().Be(envio.AddDays(4));
        FilaTiss.ProximaConsultaDoProtocolo(envio, envio.AddDays(4).AddHours(1)).Should().Be(envio.AddDays(5), "segunda + 5 dias úteis = a segunda seguinte");
        FilaTiss.ProximaConsultaDoProtocolo(envio, envio.AddDays(5).AddHours(1)).Should().Be(envio.AddDays(6));
        FilaTiss.ProximaConsultaDoProtocolo(envio, envio.AddDays(7)).Should().BeNull("a próxima diária passaria dos 5 dias úteis");
        FilaTiss.ProximaConsultaDoProtocolo(envio, envio.AddDays(8)).Should().BeNull("passaram os 5 dias úteis: conferir no portal");
    }

    [Fact]
    public async Task O_5002_logo_apos_o_envio_agenda_nova_consulta_e_nunca_reenvia_o_lote()
    {
        var (envio, status) = await EnvioProtocoladoComStatusAsync();
        var rede = new Rede();
        rede.Responder(HttpStatusCode.OK, NaoAchou());

        (await Conector(rede).ProcessarProximaAsync()).Should().BeTrue();

        rede.Idas.Should().ContainSingle().Which.Endereco.Should().Be(OperadorasTiss.SaudePetrobras.Endereco(TipoTransacaoTiss.StatusProtocolo));
        var depois = await GravadaAsync(status.Id);
        depois.Estado.Should().Be(EstadoTransacaoTiss.Pendente);
        depois.ProximaTentativaEm.Should().Be(_b.Agora.AddHours(1));
        depois.Resultado.Should().Contain("ainda não processou o protocolo 987654").And.Contain("não é reenviado");
        depois.Tentativas.Should().Be(0, "a espera não gasta tentativa");
        var lote = await GravadaAsync(envio.Id);
        lote.Estado.Should().Be(EstadoTransacaoTiss.Concluida);
        (await _b.NovoContexto().TransacoesTiss.CountAsync(t => t.Tipo == TipoTransacaoTiss.EnvioGuia)).Should().Be(1, "nenhum lote novo");

        // Passados os 5 dias úteis, a consulta falha com a frase do portal — e o lote continua não reenviado.
        _b.Agora = _b.Agora.AddDays(9);
        rede.Responder(HttpStatusCode.OK, NaoAchou());
        await Conector(rede).ProcessarProximaAsync();
        var fim = await GravadaAsync(status.Id);
        fim.Estado.Should().Be(EstadoTransacaoTiss.Falhou);
        fim.Erro.Should().Contain("5002").And.Contain("confira no portal").And.Contain("NÃO é reenviado");
        (await _b.NovoContexto().TransacoesTiss.CountAsync(t => t.Tipo == TipoTransacaoTiss.EnvioGuia)).Should().Be(1);
    }

    [Fact]
    public async Task O_5002_de_um_protocolo_avulso_continua_sendo_nao_localizado()
    {
        await ProntoAsync();
        var status = await _b.Fila().EnfileirarStatusProtocoloAsync(P, "555", null, Op);
        var rede = new Rede();
        rede.Responder(HttpStatusCode.OK, NaoAchou());

        await Conector(rede).ProcessarProximaAsync();

        var depois = await GravadaAsync(status.Id);
        depois.Estado.Should().Be(EstadoTransacaoTiss.Falhou);
        depois.Erro.Should().Contain("5002");
    }

    // ==================== D6 · pago, a receber e glosa parcial por guia ====================

    private static GuiaNoProtocoloTiss GuiaComValores(decimal liberado, decimal glosa = 0m, params string[] glosas) => new()
    {
        NumeroGuiaPrestador = "C1", ValorProcessado = liberado + glosa, ValorLiberado = liberado, ValorGlosa = glosa,
        Glosas = glosas.Select(c => (c, (string?)null)).ToList()
    };

    [Theory]
    [InlineData("1", DesfechoFinanceiroDaGuia.EmAnalise)]
    [InlineData("2", DesfechoFinanceiroDaGuia.EmAnalise)]
    [InlineData("8", DesfechoFinanceiroDaGuia.EmAnalise)]
    [InlineData("5", DesfechoFinanceiroDaGuia.EmAnalise)]
    [InlineData("3", DesfechoFinanceiroDaGuia.AReceber)]
    [InlineData("6", DesfechoFinanceiroDaGuia.Pago)]
    [InlineData("4", DesfechoFinanceiroDaGuia.GlosaTotal)]
    [InlineData("9", DesfechoFinanceiroDaGuia.Cancelada)]
    [InlineData("10", DesfechoFinanceiroDaGuia.Retida)]
    public void Guia_sem_glosa_tem_o_desfecho_da_situacao_do_lote(string status, DesfechoFinanceiroDaGuia esperado)
        => DesfechoDaGuiaNoProtocolo.Ler(status, GuiaComValores(91.41m))!.Desfecho.Should().Be(esperado);

    [Fact]
    public void Glosa_parcial_e_total_saem_do_liberado_e_o_status_5_e_provisorio()
    {
        var parcial = DesfechoDaGuiaNoProtocolo.Ler("6", GuiaComValores(50m, 41.41m, "1801"))!;
        parcial.Desfecho.Should().Be(DesfechoFinanceiroDaGuia.GlosaParcial);
        parcial.Frase.Should().Be("Glosa parcial, liberado R$ 50,00, glosado R$ 41,41: 1801");
        DesfechoDaGuiaNoProtocolo.Situacao(parcial).Should().Be(SituacaoGuiaTiss.Glosada);

        DesfechoDaGuiaNoProtocolo.Ler("3", GuiaComValores(0m, 91.41m, "1705"))!.Desfecho.Should().Be(DesfechoFinanceiroDaGuia.GlosaTotal);
        // Valor glosado sem motivo também é glosa.
        DesfechoDaGuiaNoProtocolo.Ler("3", GuiaComValores(80m, 11.41m))!.Desfecho.Should().Be(DesfechoFinanceiroDaGuia.GlosaParcial);

        var provisoria = DesfechoDaGuiaNoProtocolo.Ler("5", GuiaComValores(50m, 41.41m, "1801"))!;
        provisoria.Should().BeEquivalentTo(new { Desfecho = DesfechoFinanceiroDaGuia.GlosaParcial, Provisorio = true });
        provisoria.Frase.Should().Contain("provisório");
        DesfechoDaGuiaNoProtocolo.Ler("5", GuiaComValores(91.41m))!.Provisorio.Should().BeFalse("sem glosa é só \"em análise\"");
    }

    [Fact]
    public void Pago_e_a_receber_seguem_para_a_baixa_e_cancelada_e_retida_nao()
    {
        var pago = DesfechoDaGuiaNoProtocolo.Ler("6", GuiaComValores(91.41m))!;
        pago.Frase.Should().Be("Pago R$ 91,41");
        DesfechoDaGuiaNoProtocolo.Situacao(pago).Should().Be(SituacaoGuiaTiss.Recebida);
        DesfechoDaGuiaNoProtocolo.Ler("3", GuiaComValores(91.41m))!.Frase.Should().Be("A receber, liberado R$ 91,41");
        DesfechoDaGuiaNoProtocolo.Situacao(DesfechoDaGuiaNoProtocolo.Ler("9", GuiaComValores(91.41m))!).Should().Be(SituacaoGuiaTiss.Cancelada);
        DesfechoDaGuiaNoProtocolo.Situacao(DesfechoDaGuiaNoProtocolo.Ler("10", GuiaComValores(91.41m))!).Should().Be(SituacaoGuiaTiss.Pendente,
            "bloqueio judicial: nada é baixado nem glosado");
    }

    [Fact]
    public void Sem_status_ou_com_codigo_fora_do_padrao_a_leitura_e_a_de_antes()
    {
        DesfechoDaGuiaNoProtocolo.Ler(null, GuiaComValores(91.41m)).Should().BeNull();
        DesfechoDaGuiaNoProtocolo.Ler("77", GuiaComValores(91.41m)).Should().BeNull();
        DesfechoDaGuiaNoProtocolo.Ler("2", GuiaComValores(50m, 41.41m, "1801")).Should().BeNull("em análise com glosa continua glosada, como hoje");

        // O recibo do envio não tem status: recebida ou glosada, sem frase de dinheiro.
        ResultadosPorGuia.De([GuiaComValores(91.41m)]).Single().Should().Be(new ResultadoDaGuiaTiss("C1", null, SituacaoGuiaTiss.Recebida));
        ResultadosPorGuia.De([GuiaComValores(91.41m)], "6").Single().Should().Be(new ResultadoDaGuiaTiss("C1", null, SituacaoGuiaTiss.Recebida, "Pago R$ 91,41"));
        ResultadosPorGuia.De([GuiaComValores(91.41m)], "2").Single().Should().Be(new ResultadoDaGuiaTiss("C1", null, SituacaoGuiaTiss.Recebida, "Em análise"));
    }

    [Fact]
    public void O_selo_da_guia_diz_o_desfecho()
    {
        var envio = new TransacaoTiss { Id = 5, Estado = EstadoTransacaoTiss.Concluida, Protocolo = "987" };
        SeloDeEnvioTiss.Do(new TransacaoTissGuia { Transacao = envio, Situacao = SituacaoGuiaTiss.Recebida, Motivo = "Pago R$ 91,41" }).Texto
            .Should().Be("Recebida pela operadora, protocolo 987: Pago R$ 91,41");
        SeloDeEnvioTiss.Do(new TransacaoTissGuia { Transacao = envio, Situacao = SituacaoGuiaTiss.Recebida }).Texto
            .Should().Be("Recebida pela operadora, protocolo 987", "sem desfecho, a frase de antes");
    }

    // ==================== D7 e o prazo ====================

    [Fact]
    public void A_carteira_vai_so_com_os_digitos_na_SulAmerica_e_como_estava_nas_outras()
    {
        OperadorasTiss.SulAmerica.CarteiraNaGuia(" 0001 2345.6789-0123 4567 ").Should().Be("00012345678901234567");
        OperadorasTiss.SaudePetrobras.CarteiraNaGuia(" 0001 2345 ").Should().Be("0001 2345");
        GuiaAnsNaBaixa.ComRegrasDa(ConsultaSulAmerica() with { NumeroCarteira = "0001.2345" }, OperadorasTiss.SulAmerica).NumeroCarteira.Should().Be("00012345");
    }

    [Fact]
    public void A_cobranca_da_SulAmerica_e_de_90_dias_e_so_avisa()
    {
        OperadorasTiss.SulAmerica.PrazoDeCobrancaDias.Should().Be(90);
        OperadorasTiss.SulAmerica.PrazoDeCobrancaBloqueia.Should().BeFalse();
        var hoje = new DateOnly(2026, 12, 7);
        PrazosTiss.BloqueadaPeloPrazo(OperadorasTiss.SulAmerica, hoje.AddDays(-120), hoje).Should().BeFalse();
        PrazosTiss.AvisoDaGuia(OperadorasTiss.SulAmerica, hoje.AddDays(-120), hoje.ToDateTime(new TimeOnly(10, 0))).Should().NotBeNull();
    }

    // ==================== a tela (opção A, dez/2026): o token no formulário de baixa ====================

    [Fact]
    public void Na_tela_a_consulta_da_SulAmerica_pede_so_o_token_com_os_textos_da_regra()
    {
        var tela = GuiaAnsEmEdicao.De(ConsultaSulAmerica() with { FormaConfirmacao = null, CodigoValidacao = null });
        tela.PedeToken.Should().BeTrue();
        tela.EscolheAFormaDeConfirmar.Should().BeFalse("a SulAmérica não aceita o motivo de ausência: sem \"Não confirmou\"");
        tela.FormaEscolhida.Should().Be(GuiaAnsNaBaixa.ConfirmacaoToken);
        tela.RotuloDoToken.Should().Be("Token do paciente");
        tela.DicaDoToken.Should().Be("Código enviado pela SulAmérica ao paciente.");
        tela.TamanhoMaximoDoToken.Should().Be(10, "codValidacao é st_texto10 e a SulAmérica não disse os dígitos");
        tela.TokenSoDeDigitos.Should().BeFalse();
        tela.Erros().Should().ContainKey(nameof(DadosGuiaConsultaAns.CodigoValidacao)).And.NotContainKey(nameof(DadosGuiaConsultaAns.FormaConfirmacao));

        // Mesmo com um "não confirmou" gravado por outra porta, a tela só tem o token.
        GuiaAnsEmEdicao.De(ConsultaSulAmerica() with { FormaConfirmacao = GuiaAnsNaBaixa.ConfirmacaoNenhuma }).FormaEscolhida
            .Should().Be(GuiaAnsNaBaixa.ConfirmacaoToken);

        tela.CodigoValidacao = "AB12345";
        tela.Erros().Should().BeEmpty();
        tela.ParaDados().FormaConfirmacao.Should().Be(GuiaAnsNaBaixa.ConfirmacaoToken);
    }

    [Fact]
    public void Na_tela_a_Amil_continua_com_as_duas_formas_e_os_textos_de_antes_e_a_Petrobras_sem_token()
    {
        var amil = GuiaAnsEmEdicao.De(GuiaAnsNaBaixa.ComRegrasDa(AcupunturaSulAmerica() with { FormaConfirmacao = null, CodigoValidacao = null }, OperadorasTiss.Amil));
        amil.EscolheAFormaDeConfirmar.Should().BeTrue();
        amil.FormasDeConfirmacao.Should().BeEquivalentTo(GuiaAnsNaBaixa.FormasDeConfirmacao, o => o.WithStrictOrdering());
        amil.RotuloDoToken.Should().Be("Token");
        amil.DicaDoToken.Should().Be("Os 6 dígitos que o paciente mostra no app Amil Clientes.");
        amil.TamanhoMaximoDoToken.Should().Be(6);
        amil.TokenSoDeDigitos.Should().BeTrue();
        amil.FormaEscolhida.Should().BeNull("a Amil escolhe entre token e \"não confirmou\"");

        // A SP/SADT gravada sem regra do catálogo segue a da Amil, como antes.
        GuiaAnsEmEdicao.De(AcupunturaSulAmerica() with { Token = null }).EscolheAFormaDeConfirmar.Should().BeTrue();

        var petrobras = GuiaAnsEmEdicao.De(GuiaAnsNaBaixa.ComRegrasDa(_b.DadosDaGuia() with { DataAtendimento = Ontem }, OperadorasTiss.SaudePetrobras));
        petrobras.PedeToken.Should().BeFalse();
        petrobras.EscolheAFormaDeConfirmar.Should().BeFalse();
        petrobras.ParaDados().FormaConfirmacao.Should().BeNull("a Petrobras não pede token");
    }

    [Fact]
    public void A_previa_liga_a_SulAmerica_pelo_registro_ANS_sem_ligar_a_familia_Personalizado()
    {
        var previa = new EnvioTissLigadoNaPrevia(new HashSet<Convenio> { Convenio.Amil }, new HashSet<string> { OperadorasTiss.SulAmerica.RegistroAns });
        previa.LigadaNaPrevia(OperadorasTiss.SulAmerica).Should().BeTrue();
        previa.LigadaNaPrevia(OperadorasTiss.SaudePetrobras).Should().BeFalse();
        previa.LigadaNaPrevia(null).Should().BeFalse("convênio personalizado sem operadora no catálogo continua sem a guia ANS");
        previa.Familias.Should().NotContain(Convenio.Personalizado);
        new EnvioTissLigadoNaPrevia(new HashSet<Convenio> { Convenio.Amil }).LigadaNaPrevia(OperadorasTiss.SulAmerica).Should().BeFalse();
    }

    // ==================== peças ====================

    /// <summary>Uma consulta da SulAmérica conferida, com as regras do catálogo e o token (tudo fictício).</summary>
    private DadosGuiaConsultaAns ConsultaSulAmerica() => GuiaAnsNaBaixa.ComRegrasDa(_b.DadosDaGuia() with
    {
        RegistroAns = "006246", NumeroCarteira = "0001 2345 6789 0123 4567", CodigoPrestadorNaOperadora = "999999999999",
        DataAtendimento = Ontem, ValorProcedimento = 120.00m,
        FormaConfirmacao = GuiaAnsNaBaixa.ConfirmacaoToken, CodigoValidacao = "123456"
    }, OperadorasTiss.SulAmerica);

    /// <summary>Uma acupuntura da SulAmérica na SP/SADT, como o portal a aceitou (tudo fictício).</summary>
    private DadosGuiaConsultaAns AcupunturaSulAmerica() => ConsultaSulAmerica() with
    {
        Modelo = ModeloDaGuiaTiss.SpSadt, TipoConsulta = string.Empty, CodigoProcedimento = "31601014", ValorProcedimento = 91.41m,
        Senha = "1234567890", DataAutorizacao = Ontem, ValidadeSenha = Ontem.AddDays(30),
        TipoAtendimento = "03", CaraterAtendimento = "1", DescricaoProcedimento = "Sessão de acupuntura",
        NomeContratado = "Clínica de Teste Ltda", CodigoValidacao = "654321"
    };

    private static XElement Lote(XElement guia, string versao = OperadorasTiss.Versao403, string registro = "000043")
        => TissLoteGuiasWs.MontarPedido(new PedidoLoteGuiasTiss
        {
            Remetente = TissWsDeTeste.Remetente() with { RegistroAnsOperadora = registro, VersaoTiss = versao },
            Sequencial = TissWsDeTeste.Sequencial, Momento = TissWsDeTeste.Momento, NumeroLote = "42", Guias = [guia]
        });

    private static string NaoAchou() => TissWsDeTeste.Resposta("situacaoProtocoloWS", "SITUACAO_PROTOCOLO",
        "<ans:situacaoProtocolo><ans:mensagemErro><ans:codigoGlosa>5002</ans:codigoGlosa><ans:descricaoGlosa>Nenhum resultado encontrado</ans:descricaoGlosa></ans:mensagemErro></ans:situacaoProtocolo>");

    private async Task ProntoAsync()
    {
        await _b.PrestadorAsync();
        await _b.Credenciais().SalvarAsync(P, "LOGINTESTE", "senha-ficticia-de-teste", Op);
    }

    private async Task<(TransacaoTiss Envio, TransacaoTiss Status)> EnvioProtocoladoComStatusAsync()
    {
        await ProntoAsync();
        var ids = await _b.GuiasAsync(1);
        var fila = _b.Fila();
        var envio = await fila.EnfileirarEnvioAsync(P, ids, Op);
        await fila.ReservarProximaAsync("conector-1");
        await fila.MarcarEnvioIniciadoAsync(envio.Id, "<lote/>");
        await fila.ConcluirAsync(envio.Id, new ConclusaoTransacaoTiss { Resultado = "Lote recebido.", Protocolo = "987654" });
        var status = await fila.EnfileirarStatusDoEnvioAsync(envio.Id, Op);
        return (envio, status);
    }

    private Task<TransacaoTiss> GravadaAsync(int id) => _b.NovoContexto().TransacoesTiss.AsNoTracking().SingleAsync(t => t.Id == id);

    private ExecutorDeTransacoesTiss Conector(Rede rede)
    {
        var repo = new ClinicaRepositorio(_b.NovoContexto());
        var credenciais = _b.Credenciais(repo);
        var parametros = new ParametrosService(repo, _b.Protecao);
        IProcessadorTransacaoTiss[] processadores =
        [
            new ProcessadorDeEnvioDeGuia(repo, parametros, credenciais, () => _b.Agora),
            new ProcessadorDeStatusDeProtocolo(repo, parametros, credenciais, () => _b.Agora)
        ];
        return new ExecutorDeTransacoesTiss(_b.Fila(repo), credenciais, processadores, new TissWebserviceCliente(new HttpClient(rede)),
            new OpcoesDoConector { EnvioHabilitado = false, Consumidor = "conector-de-teste" }, NullLogger<ExecutorDeTransacoesTiss>.Instance);
    }

    private sealed class Rede : HttpMessageHandler
    {
        public sealed record Ida(Uri Endereco, byte[] Bytes);
        private readonly Queue<HttpResponseMessage> _respostas = new();
        public List<Ida> Idas { get; } = [];

        public void Responder(HttpStatusCode status, string corpo)
            => _respostas.Enqueue(new HttpResponseMessage(status) { Content = new ByteArrayContent(Encoding.Latin1.GetBytes(corpo)) });

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Idas.Add(new Ida(request.RequestUri!, await request.Content!.ReadAsByteArrayAsync(ct)));
            return _respostas.Count > 0 ? _respostas.Dequeue() : throw new InvalidOperationException("O teste não combinou resposta para esta ida.");
        }
    }
}

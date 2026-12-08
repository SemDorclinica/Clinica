using System.Net;
using System.Text;
using System.Xml.Linq;
using Clinica.Application.Abstracoes;
using Clinica.Application.Servicos;
using Clinica.Domain;
using Clinica.Domain.Entities;
using Clinica.Infrastructure;
using Clinica.Tiss.Conector;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Clinica.Tests;

/// <summary>
/// A SULAMÉRICA NO CONECTOR (dez/2026): a linha do catálogo com o ENVIO DESLIGADO, a identificação pelo
/// registro ANS do cadastro (ela é um convênio PERSONALIZADO, sem família própria), o código do prestador
/// CADASTRADO no servidor, as mensagens no namespace <c>…/schemas/40300</c> do WSDL dela e a leitura da
/// situação do protocolo (erro 5002, guias com valores e glosas, <c>soap:Fault</c>). A rede é DE MENTIRA:
/// nada sai da máquina, nem para a homologação. Login, senha, carteira e código são fictícios.
/// </summary>
public sealed class TissSulAmericaTests : IDisposable
{
    private const string SulAmerica = "SULAMERICA-TESTE";
    private const string Login = "login.ficticio";
    private const string Senha = "senha-ficticia-de-teste";
    private const string CodigoFicticio = "999999999999";
    private const string Op = "operador.servidor";
    private const string Ns40300 = "http://www.ans.gov.br/padroes/tiss/schemas/40300";
    private static readonly XNamespace Ans = TissWsDeTeste.Ans;
    private static readonly XNamespace AnsSul = Ns40300;
    private static readonly Uri HomologacaoLote = new("https://faturamento-tiss-develop.executivoslab.com.br/tissws/tissLoteGuiasV4_03_00");
    private static readonly Uri HomologacaoStatus = new("https://faturamento-tiss-develop.executivoslab.com.br/tissws/tissSolicitacaoStatusProtocoloV4_03_00");

    private readonly TissBancoDeTeste _b = new();
    private readonly Rede _rede = new();

    public void Dispose() => _b.Dispose();

    private async Task CadastroAsync(string registroAns = "000043")
    {
        _b.Db.Convenios.Add(new ConvenioCadastro { Codigo = SulAmerica, Nome = "SulAmérica (teste)", Familia = Convenio.Personalizado, RegistroAnsOperadora = registroAns });
        await _b.Db.SaveChangesAsync();
    }

    private async Task ProntoAsync(bool homologacao = true, bool comCodigo = true)
    {
        await CadastroAsync();
        await _b.PrestadorAsync();
        await _b.Credenciais().SalvarAsync(SulAmerica, Login, Senha, TissBancoDeTeste.Operador);
        if (comCodigo) await _b.Credenciais().DefinirCodigoDoPrestadorAsync(SulAmerica, CodigoFicticio, Op);
        if (homologacao) await _b.Credenciais().DefinirAmbienteAsync(SulAmerica, true, Op);
    }

    // ==================== o catálogo ====================

    [Fact]
    public void A_linha_da_SulAmerica_tem_envio_desligado_codigo_cadastrado_e_os_servicos_4_03()
    {
        var s = OperadorasTiss.SulAmerica;
        s.Nome.Should().Be("SulAmérica");
        s.RegistroAns.Should().Be("000043");
        s.CodigoDoPrestador.Should().Be(CodigoDoPrestadorTiss.Cadastrado, "o código é o da SulAmérica, não o CNPJ nem o login");
        s.EnvioDeGuiaNasTelas.Should().BeFalse();
        s.Endereco(TipoTransacaoTiss.EnvioGuia)!.ToString().Should().Be("https://faturamento-tiss.paas.sulamerica.com.br/tissws/tissLoteGuiasV4_03_00");
        s.Endereco(TipoTransacaoTiss.StatusProtocolo)!.ToString().Should().Be("https://faturamento-tiss.paas.sulamerica.com.br/tissws/tissSolicitacaoStatusProtocoloV4_03_00");
        s.Endereco(TipoTransacaoTiss.Elegibilidade).Should().BeNull("a SulAmérica não publicou elegibilidade para o prestador");
        s.VersaoTiss(TipoTransacaoTiss.EnvioGuia).Should().Be(OperadorasTiss.Versao403);
        s.VersaoTiss(TipoTransacaoTiss.StatusProtocolo).Should().Be(OperadorasTiss.Versao403);
        s.TemHomologacao.Should().BeTrue();
        s.EnderecoDeHomologacao(TipoTransacaoTiss.EnvioGuia).Should().Be(HomologacaoLote);
        s.EnderecoDeHomologacao(TipoTransacaoTiss.StatusProtocolo).Should().Be(HomologacaoStatus);
        s.EnderecoDeHomologacao(TipoTransacaoTiss.Elegibilidade).Should().BeNull();
        s.ModeloDaGuia.Should().Be(ModeloDaGuiaTiss.Consulta);
        s.NamespaceDasMensagens.Should().Be(Ns40300);
        OperadorasTiss.Todas.Should().Contain(s);
    }

    [Fact]
    public void A_SulAmerica_e_achada_pelo_registro_ANS_do_cadastro_personalizado_e_nunca_pela_familia()
    {
        OperadorasTiss.Da(Convenio.Personalizado).Should().BeNull("o particular e os outros personalizados não são SulAmérica");
        OperadorasTiss.DoCadastro(Convenio.Personalizado, "000043").Should().Be(OperadorasTiss.SulAmerica);
        OperadorasTiss.DoCadastro(Convenio.Personalizado, " 006246 ").Should().Be(OperadorasTiss.SulAmerica, "o outro registro que ela aceita");
        OperadorasTiss.DoCadastro(Convenio.Personalizado, "999981").Should().BeNull();
        OperadorasTiss.DoCadastro(Convenio.Personalizado, null).Should().BeNull();
        OperadorasTiss.DoCadastro(Convenio.Amil, "000043").Should().Be(OperadorasTiss.Amil, "a família embutida decide antes do registro");
    }

    // ==================== o servidor: endereço, ambiente e código ====================

    [Fact]
    public async Task O_cadastro_personalizado_com_000043_resolve_producao_e_homologacao_por_servico()
    {
        await CadastroAsync();
        var credenciais = _b.Credenciais(new ClinicaRepositorio(_b.NovoContexto()));
        (await credenciais.OperadoraAsync(SulAmerica)).Should().Be(OperadorasTiss.SulAmerica);
        (await credenciais.EnderecoAsync(SulAmerica, TipoTransacaoTiss.EnvioGuia)).Should().Be(OperadorasTiss.SulAmerica.Endereco(TipoTransacaoTiss.EnvioGuia));

        await credenciais.DefinirAmbienteAsync(SulAmerica, true, Op);
        credenciais = _b.Credenciais(new ClinicaRepositorio(_b.NovoContexto()));
        (await credenciais.EnderecoAsync(SulAmerica, TipoTransacaoTiss.EnvioGuia)).Should().Be(HomologacaoLote);
        (await credenciais.EnderecoAsync(SulAmerica, TipoTransacaoTiss.StatusProtocolo)).Should().Be(HomologacaoStatus);
        (await credenciais.EnderecoAsync(SulAmerica, TipoTransacaoTiss.Elegibilidade)).Should().BeNull("em homologação, serviço sem endereço de teste não cai em produção");

        // O envio nas telas continua desligado: nada do que o servidor faz o liga.
        OperadorasTiss.DoCadastro(Convenio.Personalizado, "000043")!.EnvioDeGuiaNasTelas.Should().BeFalse();
    }

    [Fact]
    public async Task Sem_codigo_cadastrado_o_teste_para_antes_de_chamar_e_diz_o_comando()
    {
        await ProntoAsync(comCodigo: false);
        var (saida, erro) = (new StringWriter(), new StringWriter());

        (await Executar(saida, erro, "testar-protocolo", SulAmerica, "--protocolo", "777001", "--operador", Op)).Should().Be(1);

        erro.ToString().Should().Contain("não está cadastrado").And.Contain($"comando.sh codigo {SulAmerica}");
        _rede.Idas.Should().BeEmpty();
    }

    [Fact]
    public async Task Em_producao_os_testes_da_SulAmerica_recusam_sem_chamar()
    {
        await ProntoAsync(homologacao: false);
        var (saida, erro) = (new StringWriter(), new StringWriter());

        (await Executar(saida, erro, "testar-protocolo", SulAmerica, "--protocolo", "777001", "--operador", Op)).Should().Be(1);
        (await Executar(saida, erro, "testar-lote", SulAmerica, "--exemplo", "--carteira", TissBancoDeTeste.CarteiraFicticia, "--operador", Op)).Should().Be(1);

        erro.ToString().Should().Contain("PRODUÇÃO");
        _rede.Idas.Should().BeEmpty();
    }

    // ==================== os testes de homologação ====================

    [Fact]
    public async Task O_protocolo_de_teste_vai_a_homologacao_no_namespace_40300_e_le_o_5002()
    {
        await ProntoAsync();
        _rede.Responder(HttpStatusCode.OK, NaSulAmerica(TissWsDeTeste.Resposta("situacaoProtocoloWS", "SITUACAO_PROTOCOLO",
            "<ans:situacaoProtocolo><ans:mensagemErro><ans:codigoGlosa>5002</ans:codigoGlosa><ans:descricaoGlosa>Nenhum resultado encontrado</ans:descricaoGlosa></ans:mensagemErro></ans:situacaoProtocolo>")));
        var (saida, erro) = (new StringWriter(), new StringWriter());

        await Executar(saida, erro, "testar-protocolo", SulAmerica, "--protocolo", "777001", "--operador", Op);

        var ida = _rede.Idas.Single();
        ida.Endereco.Should().Be(HomologacaoStatus);
        ida.SoapAction.Should().Be("\"\"");
        var texto = Encoding.Latin1.GetString(ida.Bytes);
        texto.Should().StartWith("<?xml version=\"1.0\" encoding=\"ISO-8859-1\"?>");
        var enviada = XDocument.Parse(texto);
        enviada.Descendants(Ans + "solicitacaoStatusProtocoloWS").Should().BeEmpty("a SulAmérica recebe no namespace do WSDL dela");
        var pedido = enviada.Descendants(AnsSul + "solicitacaoStatusProtocoloWS").Single();
        pedido.Descendants(AnsSul + "Padrao").Single().Value.Should().Be("4.03.00");
        pedido.Descendants(AnsSul + "registroANS").First().Value.Should().Be("000043");
        pedido.Descendants(AnsSul + "codigoPrestadorNaOperadora").First().Value.Should().Be(CodigoFicticio);
        TissWsDeTeste.ValidarNoXsd(AoPadrao(pedido), OperadorasTiss.Versao403).Should().BeEmpty();
        (saida.ToString() + erro.ToString()).Should().Contain("5002").And.Contain("Nenhum resultado encontrado")
            .And.NotContain(Senha).And.NotContain(TissElegibilidadeWs.SenhaEmMd5(Senha));
        (await _b.NovoContexto().TransacoesTiss.CountAsync()).Should().Be(0);
    }

    [Fact]
    public async Task O_lote_de_exemplo_vai_a_homologacao_em_guia_de_consulta_valido_no_XSD_e_nao_grava_nada()
    {
        await ProntoAsync();
        _rede.Responder(HttpStatusCode.InternalServerError, SoapFault("Falha ao tentar autenticar usuario"));
        var (saida, erro) = (new StringWriter(), new StringWriter());

        // Sem --token, a SulAmérica (que exige o token e não aceita o motivo de ausência) nem é chamada.
        (await Executar(saida, erro, "testar-lote", SulAmerica, "--exemplo", "--carteira", TissBancoDeTeste.CarteiraFicticia, "--operador", Op))
            .Should().Be(1);
        _rede.Idas.Should().BeEmpty();
        erro.ToString().Should().Contain("--token");

        (await Executar(saida, erro, "testar-lote", SulAmerica, "--exemplo", "--carteira", "0001 2345.6789", "--token", "123456", "--operador", Op))
            .Should().Be(1);

        var ida = _rede.Idas.Single();
        ida.Endereco.Should().Be(HomologacaoLote);
        ida.ContentType.Should().Contain("ISO-8859-1");
        var lote = XDocument.Parse(Encoding.Latin1.GetString(ida.Bytes)).Descendants(AnsSul + "loteGuiasWS").Single();
        lote.Descendants(AnsSul + "guiaConsulta").Should().ContainSingle("a consulta da SulAmérica vai na guia de consulta");
        lote.Descendants(AnsSul + "codValidacao").Single().Value.Should().Be("123456");
        lote.Descendants(AnsSul + "ausenciaCodValidacao").Should().BeEmpty();
        lote.Descendants(AnsSul + "numeroCarteira").Single().Value.Should().Be("000123456789", "só os dígitos");
        lote.Descendants(AnsSul + "Padrao").Single().Value.Should().Be("4.03.00");
        lote.Descendants(AnsSul + "registroANS").Select(r => r.Value).Should().AllBe("000043");
        TissWsDeTeste.ValidarNoXsd(AoPadrao(lote), OperadorasTiss.Versao403).Should().BeEmpty();
        erro.ToString().Should().Contain("Falha ao tentar autenticar usuario").And.NotContain(Senha);
        (await _b.NovoContexto().TransacoesTiss.CountAsync()).Should().Be(0);
        (await _b.NovoContexto().Codigos.CountAsync()).Should().Be(0, "a guia de exemplo fica em memória");
    }

    [Fact]
    public async Task O_lote_de_exemplo_de_acupuntura_vai_em_SP_SADT_com_senha_validade_e_token()
    {
        await ProntoAsync();
        _rede.Responder(HttpStatusCode.InternalServerError, SoapFault("Falha ao tentar autenticar usuario"));
        var (saida, erro) = (new StringWriter(), new StringWriter());

        await Executar(saida, erro, "testar-lote", SulAmerica, "--exemplo", "--tipo", "acupuntura", "--carteira", TissBancoDeTeste.CarteiraFicticia,
            "--senha", "1234567890", "--token", "654321", "--valor", "91,41", "--operador", Op);

        var lote = XDocument.Parse(Encoding.Latin1.GetString(_rede.Idas.Single().Bytes)).Descendants(AnsSul + "loteGuiasWS").Single();
        var guia = lote.Descendants(AnsSul + "guiaSP-SADT").Single();
        guia.Descendants(AnsSul + "codigoProcedimento").Single().Value.Should().Be("31601014");
        guia.Descendants(AnsSul + "tipoAtendimento").Single().Value.Should().Be("03");
        guia.Descendants(AnsSul + "codValidacao").Single().Value.Should().Be("654321");
        guia.Descendants(AnsSul + "dataValidadeSenha").Single().Value.Should().Be(DateOnly.FromDateTime(_b.Agora).AddDays(30).ToString("yyyy-MM-dd"));
        TissWsDeTeste.ValidarNoXsd(AoPadrao(lote), OperadorasTiss.Versao403).Should().BeEmpty();
        (await _b.NovoContexto().TransacoesTiss.CountAsync()).Should().Be(0);
    }

    // ==================== a leitura da resposta ====================

    [Fact]
    public void A_situacao_no_namespace_40300_le_valores_e_glosas_por_guia()
    {
        var resposta = NaSulAmerica(TissWsDeTeste.Resposta("situacaoProtocoloWS", "SITUACAO_PROTOCOLO", """
            <ans:situacaoProtocolo><ans:situacaoDoProtocolo>
              <ans:identificacaoOperadora>000043</ans:identificacaoOperadora>
              <ans:dadosPrestador><ans:codigoPrestadorNaOperadora>999999999999</ans:codigoPrestadorNaOperadora></ans:dadosPrestador>
              <ans:lote><ans:detalheLote>
                <ans:statusProtocolo>6</ans:statusProtocolo>
                <ans:numeroProtocolo>555001</ans:numeroProtocolo>
                <ans:numeroLote>12</ans:numeroLote>
                <ans:dataEnvioLote>2026-11-10</ans:dataEnvioLote>
                <ans:valorTotalLote><ans:valorProcessado>278.00</ans:valorProcessado><ans:valorGlosa>139.00</ans:valorGlosa><ans:valorLiberado>139.00</ans:valorLiberado></ans:valorTotalLote>
                <ans:guiasTISS>
                  <ans:guiasMedicas><ans:guias>
                    <ans:numeroGuiaPrestador>C9001</ans:numeroGuiaPrestador>
                    <ans:numeroGuiaOperadora>SA-1</ans:numeroGuiaOperadora>
                    <ans:dadosBeneficiario><ans:numeroCarteira>000123456789</ans:numeroCarteira><ans:atendimentoRN>N</ans:atendimentoRN></ans:dadosBeneficiario>
                    <ans:vlInformadoGuia><ans:valorProcessado>139.00</ans:valorProcessado><ans:valorGlosa>0.00</ans:valorGlosa><ans:valorLiberado>139.00</ans:valorLiberado></ans:vlInformadoGuia>
                  </ans:guias></ans:guiasMedicas>
                  <ans:guiasMedicas><ans:guias>
                    <ans:numeroGuiaPrestador>C9002</ans:numeroGuiaPrestador>
                    <ans:dadosBeneficiario><ans:numeroCarteira>000123456789</ans:numeroCarteira><ans:atendimentoRN>N</ans:atendimentoRN></ans:dadosBeneficiario>
                    <ans:vlInformadoGuia><ans:valorProcessado>139.00</ans:valorProcessado><ans:valorGlosa>139.00</ans:valorGlosa><ans:valorLiberado>0.00</ans:valorLiberado></ans:vlInformadoGuia>
                    <ans:glosaGuia><ans:motivoGlosa><ans:codigoGlosa>1001</ans:codigoGlosa><ans:descricaoGlosa>NUMERO DA CARTEIRA INVALIDO</ans:descricaoGlosa></ans:motivoGlosa></ans:glosaGuia>
                  </ans:guias></ans:guiasMedicas>
                </ans:guiasTISS>
              </ans:detalheLote></ans:lote>
            </ans:situacaoDoProtocolo></ans:situacaoProtocolo>
            """));
        resposta.Should().Contain("ns2:").And.Contain(Ns40300).And.NotContain("ans:");

        var lida = TissStatusProtocoloWs.LerResposta(resposta);

        lida.Localizado.Should().BeTrue();
        lida.Situacao.Should().Be("6");
        lida.Protocolo.Should().Be("555001");
        lida.ValorGlosa.Should().Be(139.00m);
        lida.Guias.Should().HaveCount(2);
        var paga = lida.Guias[0];
        paga.NumeroGuiaPrestador.Should().Be("C9001");
        paga.NumeroGuiaOperadora.Should().Be("SA-1");
        paga.ValorLiberado.Should().Be(139.00m);
        paga.Glosada.Should().BeFalse();
        var glosada = lida.Guias[1];
        glosada.ValorGlosa.Should().Be(139.00m);
        glosada.ValorLiberado.Should().Be(0.00m);
        glosada.Glosas.Should().Equal(("1001", "NUMERO DA CARTEIRA INVALIDO"));
        lida.Resumo.Should().Contain("2 guia(s)").And.Contain("1 com glosa");
    }

    [Fact]
    public void O_5002_da_SulAmerica_e_nao_localizado_e_o_soap_Fault_vira_falha_legivel_com_o_HTTP()
    {
        var naoAchou = TissStatusProtocoloWs.LerResposta(NaSulAmerica(TissWsDeTeste.Resposta("situacaoProtocoloWS", "SITUACAO_PROTOCOLO",
            "<ans:situacaoProtocolo><ans:mensagemErro><ans:codigoGlosa>5002</ans:codigoGlosa><ans:descricaoGlosa>Nenhum resultado encontrado</ans:descricaoGlosa></ans:mensagemErro></ans:situacaoProtocolo>")));
        naoAchou.Localizado.Should().BeFalse();
        naoAchou.Motivos.Should().Equal(("5002", "Nenhum resultado encontrado"));

        var falha = TissStatusProtocoloWs.LerResposta(new RespostaBrutaTissWs(SoapFault("Falha ao tentar autenticar usuario"), 500, null));
        falha.Localizado.Should().BeNull();
        falha.Falha.Should().Contain("Falha ao tentar autenticar usuario").And.Contain("HTTP 500");
        falha.Resumo.Should().StartWith("Não se sabe a situação do protocolo");
    }

    [Fact]
    public void O_namespace_da_operadora_so_troca_o_nome_das_tags_e_o_hash_continua_o_mesmo()
    {
        var envelope = TissStatusProtocoloWs.MontarEnvelope(new PedidoStatusProtocoloTiss
        {
            Remetente = TissWsDeTeste.Remetente() with { RegistroAnsOperadora = "000043", VersaoTiss = OperadorasTiss.Versao403 },
            Sequencial = TissWsDeTeste.Sequencial, Momento = TissWsDeTeste.Momento, NumeroProtocolo = "777001"
        });

        TissMensagemWs.NoNamespace(envelope, null).Should().Be(envelope);
        TissMensagemWs.NoNamespace(envelope, Ans.NamespaceName).Should().Be(envelope);
        var naSul = TissMensagemWs.NoNamespace(envelope, Ns40300);

        var original = XDocument.Parse(envelope).Descendants(Ans + "hash").Single().Value;
        var doc = XDocument.Parse(naSul);
        doc.Descendants(AnsSul + "hash").Single().Value.Should().Be(original);
        doc.Descendants().Where(e => e.Name.Namespace == Ans).Should().BeEmpty();
        doc.Root!.Name.Should().Be(TissWsDeTeste.Soap + "Envelope", "o envelope SOAP não muda");
        TissWsDeTeste.ValidarNoXsd(AoPadrao(doc.Descendants(AnsSul + "solicitacaoStatusProtocoloWS").Single()), OperadorasTiss.Versao403).Should().BeEmpty();
    }

    // ==================== peças ====================

    /// <summary>A resposta como a SulAmérica a escreve: prefixo <c>ns2</c>, namespace <c>…/40300</c>, padrão 4.03.00.</summary>
    private static string NaSulAmerica(string resposta) => resposta
        .Replace("xmlns:ans=\"http://www.ans.gov.br/padroes/tiss/schemas\"", $"xmlns:ns2=\"{Ns40300}\"")
        .Replace("<ans:", "<ns2:").Replace("</ans:", "</ns2:")
        .Replace(">4.01.00<", ">4.03.00<");

    private static string SoapFault(string texto) => $"""
        <soap:Envelope xmlns:soap="http://schemas.xmlsoap.org/soap/envelope/">
          <soap:Body><soap:Fault><faultcode>soap:Server</faultcode><faultstring>{texto}</faultstring></soap:Fault></soap:Body>
        </soap:Envelope>
        """;

    /// <summary>De volta ao namespace do padrão, só para conferir no XSD oficial (que é o do padrão).</summary>
    private static XElement AoPadrao(XElement mensagem)
    {
        var copia = new XElement(mensagem);
        foreach (var e in copia.DescendantsAndSelf().Where(e => e.Name.Namespace == AnsSul))
            e.Name = Ans + e.Name.LocalName;
        foreach (var a in copia.DescendantsAndSelf().Attributes().Where(a => a.IsNamespaceDeclaration && a.Value == Ns40300).ToList())
            a.Remove();
        return copia;
    }

    private Task<int> Executar(TextWriter saida, TextWriter erro, params string[] args)
        => ComandosDoConector.ExecutarAsync(args, Servicos(), saida, erro);

    private IServiceProvider Servicos()
    {
        var repo = new ClinicaRepositorio(_b.NovoContexto());
        return new ServiceCollection()
            .AddSingleton<IClinicaRepositorio>(repo)
            .AddSingleton(_b.Credenciais(repo)).AddSingleton(_b.Fila(repo))
            .AddSingleton(new ParametrosService(repo, _b.Protecao))
            .AddSingleton(new TissWebserviceCliente(new HttpClient(_rede)))
            .AddSingleton(new RelogioDoConector(() => _b.Agora))
            .BuildServiceProvider();
    }

    /// <summary>A "operadora": responde o combinado, na ordem, e anota cada ida (bytes e cabeçalhos).</summary>
    private sealed class Rede : HttpMessageHandler
    {
        public sealed record Ida(Uri Endereco, byte[] Bytes, string? ContentType, string? SoapAction);
        private readonly Queue<HttpResponseMessage> _respostas = new();
        public List<Ida> Idas { get; } = [];

        public void Responder(HttpStatusCode status, string corpo)
            => _respostas.Enqueue(new HttpResponseMessage(status) { Content = new ByteArrayContent(Encoding.Latin1.GetBytes(corpo)) });

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Idas.Add(new Ida(request.RequestUri!, await request.Content!.ReadAsByteArrayAsync(ct), request.Content.Headers.ContentType?.ToString(),
                request.Headers.TryGetValues("SOAPAction", out var a) ? a.Single() : null));
            return _respostas.Count > 0 ? _respostas.Dequeue() : throw new InvalidOperationException("O teste não combinou resposta para esta ida.");
        }
    }
}

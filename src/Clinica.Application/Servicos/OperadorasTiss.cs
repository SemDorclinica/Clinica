using Clinica.Domain;
using Clinica.Domain.Entities;

namespace Clinica.Application.Servicos;

/// <summary>
/// O que vai em <c>codigoPrestadorNaOperadora</c> (cabeçalho e <c>dadosPrestador</c> das mensagens
/// do web service TISS). O XSD 4.01.00 aceita ali qualquer texto de 1 a 14 caracteres
/// (<c>st_texto14</c>); quem decide o que é o "código do prestador" é a operadora.
/// </summary>
public enum CodigoDoPrestadorTiss
{
    /// <summary>O CNPJ da clínica, só dígitos (Saúde Petrobras: decisão da direção, nov/2026).</summary>
    CnpjDaClinica,

    /// <summary>O login do web service (Amil: o login do portal é o código do credenciado).</summary>
    LoginDoWebService,

    /// <summary>Um código digitado no cadastro, na instalação (comando <c>codigo</c> do conector).</summary>
    Cadastrado
}

/// <summary>
/// A codificação em que a mensagem SOAP vai pela rede: a declaração <c>&lt;?xml … encoding=…?&gt;</c>,
/// os bytes do corpo e o <c>Content-Type</c> concordam sempre (<see cref="TissWebserviceCliente.Codificar"/>).
/// O HASH do epílogo não muda com ela: é calculado sobre o TEXTO das tags, em ISO-8859-1, como
/// manda o Componente de Comunicação do padrão (<see cref="TissElegibilidadeWs.CalcularHash"/>).
/// </summary>
public enum CodificacaoTissWs
{
    /// <summary>ISO-8859-1, a codificação do padrão TISS (Saúde Petrobras).</summary>
    Iso88591,

    /// <summary>
    /// UTF-8 (Amil, nov/2026): o APIM da Amil serve um WSDL SOAP 1.1 de WCF e respondeu HTTP 415 à
    /// mensagem em <c>text/xml; charset=ISO-8859-1</c> — o basicHttpBinding só aceita UTF-8.
    /// </summary>
    Utf8
}

/// <summary>Em que guia do padrão a operadora recebe a consulta e a sessão conferidas na baixa.</summary>
public enum ModeloDaGuiaTiss
{
    /// <summary>Guia de consulta (<c>guiaConsulta</c>): Saúde Petrobras, inclusive o BSV.</summary>
    Consulta,

    /// <summary>
    /// Guia SP/SADT (<c>guiaSP-SADT</c>), com senha de autorização e token: Amil. O Manual do
    /// Credenciado (jul/2026) manda cobrar a consulta "exclusivamente em guias de SP/SADT", e o
    /// faturamento do portal só tem SP/SADT, honorário individual e resumo de internação.
    /// </summary>
    SpSadt
}

/// <summary>
/// A janela em que a operadora aceita o envio do faturamento: do <paramref name="PrimeiroDiaUtil"/>º
/// ao <paramref name="UltimoDiaUtil"/>º dia útil do mês, das <paramref name="Abre"/> às
/// <paramref name="Fecha"/>. Dia útil aqui é segunda a sexta, sem os feriados nacionais (<c>FeriadosNacionais</c>).
/// </summary>
public sealed record JanelaDeEnvioTiss(int PrimeiroDiaUtil, int UltimoDiaUtil, TimeOnly Abre, TimeOnly Fecha);

/// <summary>
/// Os dias do MÊS (corridos) em que a operadora recebe lotes, segundo o manual dela — só AVISO: ao
/// contrário da <see cref="JanelaDeEnvioTiss"/>, a fila não segura o lote. Ex.: Saúde Petrobras, 1 a 20.
/// </summary>
public sealed record DiasDeEnvioNoMesTiss(int PrimeiroDia, int UltimoDia);

/// <summary>
/// A CONFIRMAÇÃO do atendimento pelo beneficiário (dez/2026, D5): o token que o paciente recebe da
/// operadora e que a guia leva em <c>codValidacao</c>. Era regra fixa da guia SP/SADT da Amil; virou
/// dado do catálogo, por operadora, e vale nos DOIS modelos de guia.
/// </summary>
/// <param name="Exigido">A operadora pede a confirmação: sem ela a guia não entra no lote.</param>
/// <param name="Digitos">Quantos dígitos o token tem (nulo = a operadora não disse: só o limite do padrão, 10 caracteres).</param>
/// <param name="AceitaAusencia">
/// A operadora aceita a guia SEM token, com o motivo do padrão em <c>ausenciaCodValidacao</c> (e os anexos no
/// portal). Falso = sem token, a guia não sai — o sistema não inventa o motivo.
/// </param>
/// <param name="OndeOPacienteVe">Onde o paciente vê o token, para a frase da tela ("no app Amil Clientes").</param>
/// <param name="GlosaSemConfirmacao">A glosa que a operadora dá à guia sem confirmação, quando se sabe.</param>
public sealed record TokenDoBeneficiarioTiss(bool Exigido, int? Digitos, bool AceitaAusencia, string OndeOPacienteVe,
    string? GlosaSemConfirmacao = null)
{
    /// <summary>A operadora não pede token: a guia não leva <c>codValidacao</c> nem é recusada por isso.</summary>
    public static readonly TokenDoBeneficiarioTiss NaoPede = new(false, null, false, string.Empty);

    /// <summary>
    /// Amil (nov/2026): o token de 6 dígitos do app Amil Clientes; sem ele, o motivo e os anexos no portal
    /// (3096: bloqueio sem confirmação; 991: sem anexos). É também a regra da guia SP/SADT gravada sem
    /// regra do catálogo (as conferidas antes de dez/2026), para nada mudar nelas.
    /// </summary>
    public static readonly TokenDoBeneficiarioTiss Amil = new(true, 6, true, "no app Amil Clientes", "3096");

    /// <summary>
    /// SulAmérica (dez/2026): a secretaria confirmou ao dono que a baixa no portal é feita com o token do
    /// paciente. Dígitos, canal e validade ainda não se sabem; sem token a guia NÃO sai (o motivo de
    /// ausência que ela aceita, se aceitar, está em aberto — não é inventado).
    /// </summary>
    public static readonly TokenDoBeneficiarioTiss SulAmerica = new(true, null, false, "enviado pela SulAmérica");
}

/// <summary>Uma operadora com web service TISS que o sistema conhece sem ninguém digitar nada.</summary>
/// <param name="Familia">A família do convênio no catálogo (o convênio cadastrado aponta para ela).</param>
/// <param name="Nome">Como a operadora aparece nas frases.</param>
/// <param name="RegistroAns">O registro ANS da operadora (dado público), o destino das mensagens.</param>
/// <param name="CodigoDoPrestador">O que vai em <c>codigoPrestadorNaOperadora</c> quando o convênio não cadastrou outra regra.</param>
/// <param name="EnvioDeGuiaNasTelas">
/// As telas oferecem o envio de guias (selos, aba de envio, chave no formulário) E a baixa pede a
/// conferência da guia ANS (<see cref="GuiaAnsNaBaixa.Exige(CodigoFaturamento)"/>)? As duas coisas
/// andam juntas: sem a conferência não há guia pronta para enviar, e conferir sem poder enviar seria
/// trabalho a mais na baixa sem nada sair.
/// </param>
/// <param name="Enderecos">Os endereços de produção, um por tipo de transação. O cadastrado no convênio vence.</param>
/// <param name="Codificacao">Em que codificação a mensagem vai pela rede (ver <see cref="CodificacaoTissWs"/>).</param>
/// <param name="ModeloDaGuia">A guia em que a consulta conferida vai à operadora (ver <see cref="ModeloDaGuiaTiss"/>).</param>
/// <param name="PrazoDeCobrancaDias">Dias, a partir do atendimento, em que a operadora ainda aceita a guia (nulo = o sistema não sabe).</param>
/// <param name="JanelaDeEnvio">Quando a operadora aceita o envio do faturamento (nulo = a qualquer hora).</param>
/// <param name="Versoes">
/// A versão do padrão TISS em que cada transação é escrita (nov/2026). O que não está aqui sai em
/// <see cref="OperadorasTiss.VersaoPadrao"/> (4.01.00). A Amil só publica o lote em 4.03.00.
/// </param>
/// <param name="EnderecoDemonstrativo">
/// O demonstrativo de retorno: só o endereço, porque o sistema ainda não tem a transação dele.
/// </param>
/// <param name="EnderecoHomologacao">
/// O ponto ÚNICO de homologação da operadora (nulo = ela não tem): com o convênio em homologação
/// (<c>comando.sh ambiente</c>), TODOS os serviços vão para ele.
/// </param>
/// <param name="EnderecosHomologacao">
/// A homologação com UM endereço POR SERVIÇO (SulAmérica: os mesmos nomes da produção noutro host).
/// Vence o <paramref name="EnderecoHomologacao"/>; o serviço que não está aqui não tem homologação.
/// </param>
/// <param name="RegistrosAnsQueIdentificam">
/// A operadora que a clínica cadastrou como convênio PERSONALIZADO (SulAmérica, dez/2026): não há
/// família própria no enum — e não haverá, porque valor novo em <see cref="Convenio"/> derruba o app
/// antigo que lê a ficha. Ela é reconhecida pelo REGISTRO ANS do cadastro do convênio, que é o dado
/// público da operadora. Nulo = a operadora é reconhecida pela família (Petrobras, Amil).
/// </param>
/// <param name="NamespaceDasMensagens">
/// O namespace em que a operadora recebe e devolve as mensagens (nulo = o do padrão,
/// <c>http://www.ans.gov.br/padroes/tiss/schemas</c>). A SulAmérica publica os XSD 4.03.00 em
/// <c>…/schemas/40300</c> (o WSDL dela importa esse namespace). A mensagem é montada e validada no do
/// padrão e só troca de namespace na saída (<see cref="TissMensagemWs.NoNamespace"/>); a resposta volta
/// ao do padrão ao ser aberta (<see cref="TissMensagemWs.Abrir"/>). O hash não muda: é sobre o texto.
/// </param>
/// <param name="EquipeComProfissional">
/// A guia SP/SADT leva a EQUIPE (<c>equipeSadt</c>) com o profissional que executou, identificado pelo
/// código dele na operadora ou pelo CPF (Amil: 1203/992 bloqueiam sem ele). A conferência exige um dos dois.
/// </param>
/// <param name="PrazoDeCobrancaBloqueia">
/// Passado o <see cref="PrazoDeCobrancaDias"/>, a operadora BLOQUEIA a guia (Amil: 1701/405): ela não
/// entra no lote. Falso = só aviso.
/// </param>
/// <param name="RecusaDuplicidade">
/// A operadora bloqueia a mesma cobrança duas vezes (Amil: 1807/882): mesmo beneficiário, procedimento
/// e data numa guia já enviada, ou no mesmo lote, não entra.
/// </param>
/// <param name="ModeloDosProcedimentos">
/// O modelo da guia dos PROCEDIMENTOS (acupuntura, eletro, BSV, preventivo) quando é outro que o da consulta
/// (dez/2026, D2). Nulo = tudo no <paramref name="ModeloDaGuia"/> (Petrobras: guia de consulta; Amil: SP/SADT).
/// SulAmérica: consulta na guia de consulta, acupuntura na SP/SADT. Ver <see cref="OperadoraTiss.ModeloPara"/>.
/// </param>
/// <param name="Token">A confirmação do beneficiário pedida pela operadora (nulo = não pede). Ver <see cref="TokenDoBeneficiarioTiss"/>.</param>
/// <param name="CarteiraSoDigitos">
/// A carteira vai à guia só com os dígitos (dez/2026, D7): a ficha guarda "0 123 4567.890…", e o limite do padrão
/// é 20 caracteres. Muda só a guia, nunca o cadastro do paciente.
/// </param>
/// <param name="NumeroDaOperadoraNaConsulta">
/// A guia de CONSULTA leva o número da guia na operadora (<c>numeroGuiaOperadora</c>), quando o sistema o tem.
/// Falso mantém a guia de consulta como sempre saiu (Petrobras).
/// </param>
/// <param name="ValidadeDaSenhaDias">
/// A senha da SP/SADT vale estes dias a partir da execução (SulAmérica: 30, das 51 guias do portal): a
/// proposta da baixa sem autorização pelo sistema põe a data da autorização na do atendimento e a validade
/// somando estes dias — a pessoa confere. Nulo = a pessoa digita.
/// </param>
/// <param name="EntregaConfirmadaNoPortal">
/// A operadora só considera o faturamento ENTREGUE depois da confirmação no portal dela: "enviado"
/// pelo web service não é "entregue", e a tela diz isso depois do envio.
/// </param>
public sealed record OperadoraTiss(
    Convenio Familia, string Nome, string RegistroAns, CodigoDoPrestadorTiss CodigoDoPrestador,
    bool EnvioDeGuiaNasTelas, IReadOnlyDictionary<TipoTransacaoTiss, Uri> Enderecos,
    CodificacaoTissWs Codificacao = CodificacaoTissWs.Iso88591,
    ModeloDaGuiaTiss ModeloDaGuia = ModeloDaGuiaTiss.Consulta,
    int? PrazoDeCobrancaDias = null,
    JanelaDeEnvioTiss? JanelaDeEnvio = null,
    IReadOnlyDictionary<TipoTransacaoTiss, string>? Versoes = null,
    Uri? EnderecoDemonstrativo = null,
    Uri? EnderecoHomologacao = null,
    bool EntregaConfirmadaNoPortal = false,
    bool EquipeComProfissional = false,
    bool PrazoDeCobrancaBloqueia = false,
    bool RecusaDuplicidade = false,
    DiasDeEnvioNoMesTiss? DiasDeEnvioNoMes = null,
    bool ArquivoNaVersaoDoWebService = false,
    IReadOnlyDictionary<TipoTransacaoTiss, Uri>? EnderecosHomologacao = null,
    IReadOnlyList<string>? RegistrosAnsQueIdentificam = null,
    string? NamespaceDasMensagens = null,
    ModeloDaGuiaTiss? ModeloDosProcedimentos = null,
    TokenDoBeneficiarioTiss? Token = null,
    bool CarteiraSoDigitos = false,
    bool NumeroDaOperadoraNaConsulta = false,
    int? ValidadeDaSenhaDias = null)
{
    /// <summary>
    /// O modelo da guia deste tipo de atendimento: consulta e consulta de especialidade no
    /// <see cref="ModeloDaGuia"/>; o resto no <see cref="ModeloDosProcedimentos"/>, quando há.
    /// </summary>
    public ModeloDaGuiaTiss ModeloPara(TipoCodigo tipo)
        => TipoCodigo.Consulta == tipo || TipoCodigo.ConsultaEspecialidade == tipo
            ? ModeloDaGuia
            : ModeloDosProcedimentos ?? ModeloDaGuia;

    /// <summary>A regra do token, nunca nula: a do catálogo ou "não pede".</summary>
    public TokenDoBeneficiarioTiss RegraDoToken => Token ?? TokenDoBeneficiarioTiss.NaoPede;

    /// <summary>A carteira como vai à guia: só os dígitos, quando a operadora pede; senão sem os espaços das pontas.</summary>
    public string CarteiraNaGuia(string? carteira)
        => CarteiraSoDigitos
            ? new string((carteira ?? string.Empty).Where(char.IsAsciiDigit).ToArray())
            : (carteira ?? string.Empty).Trim();

    public Uri? Endereco(TipoTransacaoTiss tipo) => Enderecos.TryGetValue(tipo, out var uri) ? uri : null;

    /// <summary>A operadora tem homologação (ponto único ou um endereço por serviço)?</summary>
    public bool TemHomologacao => EnderecoHomologacao is not null || EnderecosHomologacao is { Count: > 0 };

    /// <summary>
    /// O endereço de homologação deste serviço: o próprio, quando a operadora tem um por serviço;
    /// senão o ponto único. Nulo = este serviço não tem homologação.
    /// </summary>
    public Uri? EnderecoDeHomologacao(TipoTransacaoTiss tipo)
        => EnderecosHomologacao is { Count: > 0 } porServico
            ? porServico.TryGetValue(tipo, out var uri) ? uri : null
            : EnderecoHomologacao;

    /// <summary>Onde fica a homologação, para as frases do servidor (o ponto único ou o host dos serviços).</summary>
    public string? HomologacaoParaExibir
        => EnderecoHomologacao?.ToString()
           ?? EnderecosHomologacao?.Values.Select(u => u.GetLeftPart(UriPartial.Authority) + "/…").FirstOrDefault();

    /// <summary>A operadora é reconhecida pelo registro ANS do cadastro, e não pela família?</summary>
    public bool PeloRegistroAns => RegistrosAnsQueIdentificam is { Count: > 0 };

    /// <summary>Este registro ANS (do cadastro do convênio ou da guia conferida) é desta operadora?</summary>
    public bool Reconhece(string? registroAns)
    {
        var r = registroAns?.Trim();
        return !string.IsNullOrEmpty(r)
               && (r == RegistroAns || RegistrosAnsQueIdentificam?.Contains(r) == true);
    }

    /// <summary>A versão do padrão em que esta transação é escrita para esta operadora.</summary>
    public string VersaoTiss(TipoTransacaoTiss tipo)
        => Versoes is not null && Versoes.TryGetValue(tipo, out var v) ? v : OperadorasTiss.VersaoPadrao;
}

/// <summary>
/// O catálogo das operadoras com web service TISS (nov/2026). É DADO: a operadora nova entra aqui
/// como uma linha, e nenhum outro arquivo decide "esta família tem web service". Quem pergunta:
/// o endereço padrão (<see cref="CredenciaisTissService.EnderecoAsync"/>), as telas
/// (<see cref="EnvioTissNaTela"/>) e o conector (registro ANS e código do prestador).
///
/// O que o convênio cadastra na instalação sempre vence o que está aqui: endereço
/// (<c>endereco</c>), registro ANS (cadastro do convênio) e código do prestador (<c>codigo</c>).
/// </summary>
public static class OperadorasTiss
{
    /// <summary>
    /// Saúde Petrobras (conectividade CRC) em TISS 4.03.00 (nov/2026). Fonte: o canal oficial da
    /// operadora no Telegram (post 499, 06/07/2026): "A partir de 01/08/2026, não aceitaremos o envio da
    /// versão 4.01.00 … os lotes … serão rejeitados integralmente com a justificativa: Mensagem eletrônica
    /// fora do padrão." Os manuais do portal ainda falam de 4.01.00 e estão DESATUALIZADOS. O web service
    /// 4.03.00 não está documentado: a base é <c>tiss40300/ws/40300/&lt;serviço&gt;</c> (o WSDL abre com
    /// ".wsdl"); o <c>soap:address</c> do WSDL (<c>http://…:80/tiss/ws/40300/…</c>) dá 404 por HTTPS e
    /// NÃO é usado. Continua ISO-8859-1: é o que o próprio demonstrativo 4.03.00 dela declara. Sem
    /// homologação: toda chamada é em produção. Lotes do dia 1 ao 20 do mês (manual; aviso).
    /// </summary>
    public static readonly OperadoraTiss SaudePetrobras = new(
        Convenio.Petrobras, "Saúde Petrobras", "422631", CodigoDoPrestadorTiss.CnpjDaClinica, EnvioDeGuiaNasTelas: true,
        Enderecos(
            "https://webservices.crc.com.br/tiss40300/ws/40300/",
            (TipoTransacaoTiss.Elegibilidade, "tissVerificaElegibilidade"),
            (TipoTransacaoTiss.EnvioGuia, "tissLoteGuias"),
            (TipoTransacaoTiss.StatusProtocolo, "tissSolicitacaoStatusProtocolo"),
            (TipoTransacaoTiss.CancelamentoGuia, "tissCancelaGuia")),
        Versoes: new Dictionary<TipoTransacaoTiss, string>
        {
            [TipoTransacaoTiss.Elegibilidade] = Versao403,
            [TipoTransacaoTiss.EnvioGuia] = Versao403,
            [TipoTransacaoTiss.StatusProtocolo] = Versao403,
            [TipoTransacaoTiss.CancelamentoGuia] = Versao403
        },
        EnderecoDemonstrativo: new Uri("https://webservices.crc.com.br/tiss40300/ws/40300/tissSolicitacaoDemonstrativoRetorno"),
        DiasDeEnvioNoMes: new DiasDeEnvioNoMesTiss(1, 20),
        // O arquivo de lote que sobe no portal também em 4.03.00: a recusa da 4.01.00 vale para os dois.
        ArquivoNaVersaoDoWebService: true);

    /// <summary>A versão do padrão que o sistema escreve quando a operadora não pede outra.</summary>
    public const string VersaoPadrao = "4.01.00";

    /// <summary>A 4.03.00 (ANS, vigente desde 01/12/2025): a que a Amil exige no lote de guias.</summary>
    public const string Versao403 = "4.03.00";

    /// <summary>As versões que o sistema sabe escrever (os XSD que estão nos testes).</summary>
    public static readonly IReadOnlyList<string> VersoesConhecidas = [VersaoPadrao, Versao403];

    /// <summary>
    /// Amil, da tabela "Endereços web service Amil 4.01.00" do Portal do Credenciado (APIM, o
    /// endereço novo; nov/2026). O manual fala de um "link único" pedido ao Núcleo TISS: quando a
    /// clínica o tiver, ele é cadastrado por cima destes (comando <c>endereco … todos</c>).
    ///
    /// O ENVIO DE GUIAS está pronto e DESLIGADO (nov/2026): a guia vai em SP/SADT, com senha e token
    /// (<see cref="GuiaAnsNaBaixa"/>), pelo mesmo lote da Petrobras. <see cref="OperadoraTiss.EnvioDeGuiaNasTelas"/>
    /// falso mantém a Amil fora das telas de envio E da conferência na baixa — ligar é trocar para
    /// verdadeiro quando o Núcleo TISS responder (docs/tiss-conector.md, "Amil: o que falta saber"),
    /// e depois ligar o envio do convênio no servidor (<c>comando.sh envio Amil ligar</c>).
    /// Prazos do Manual de Faturamento Eletrônico e do portal: cobrança em até 90 dias do
    /// atendimento; envio do 1º ao 5º dia útil, das 7h às 19h.
    ///
    /// VERSÃO (nov/2026, resposta do Núcleo TISS): a Amil pede TISS 4.03.00. O lote só existe em
    /// <c>api-tiss-lote-guias/v4.03.00</c> (em /v4.01.00 o WSDL dá 404), e o status do protocolo e o
    /// demonstrativo vão junto. A elegibilidade continua em 4.01.00: funcionou em produção assim. O
    /// cancelamento, o pedido de autorização e a situação dele vão em 4.03.00 (endereços que a Amil mandou).
    /// </summary>
    public static readonly OperadoraTiss Amil = new(
        Convenio.Amil, "Amil", "326305", CodigoDoPrestadorTiss.LoginDoWebService, EnvioDeGuiaNasTelas: false,
        Enderecos(
            "https://api.servicos.grupoamil.com.br/",
            (TipoTransacaoTiss.Elegibilidade, "api-tiss-verifica-elegibilidade/v4.01.00"),
            (TipoTransacaoTiss.EnvioGuia, "api-tiss-lote-guias/v4.03.00"),
            (TipoTransacaoTiss.StatusProtocolo, "api-tiss-solicitacao-status-protocolo/v4.03.00"),
            (TipoTransacaoTiss.CancelamentoGuia, "api-tiss-cancela-guia/v4.03.00"),
            // A autorização (nov/2026): o pedido e a situação dele, endereços 4.03.00 que a Amil mandou.
            (TipoTransacaoTiss.Autorizacao, "api-tiss-solicitacao-procedimento/v4.03.00"),
            (TipoTransacaoTiss.StatusAutorizacao, "api-tiss-solicitacao-status-autorizacao/v4.03.00"),
            // O cancelamento da senha de um horário desmarcado vai ao MESMO serviço de cancelamento de guia.
            (TipoTransacaoTiss.CancelaAutorizacao, "api-tiss-cancela-guia/v4.03.00")),
        // O APIM respondeu HTTP 415 à primeira elegibilidade real em ISO-8859-1 (nov/2026).
        Codificacao: CodificacaoTissWs.Utf8,
        ModeloDaGuia: ModeloDaGuiaTiss.SpSadt,
        PrazoDeCobrancaDias: 90,
        JanelaDeEnvio: new JanelaDeEnvioTiss(1, 5, new TimeOnly(7, 0), new TimeOnly(19, 0)),
        Versoes: new Dictionary<TipoTransacaoTiss, string>
        {
            [TipoTransacaoTiss.EnvioGuia] = Versao403,
            [TipoTransacaoTiss.StatusProtocolo] = Versao403,
            [TipoTransacaoTiss.CancelamentoGuia] = Versao403,
            [TipoTransacaoTiss.Autorizacao] = Versao403,
            [TipoTransacaoTiss.StatusAutorizacao] = Versao403,
            [TipoTransacaoTiss.CancelaAutorizacao] = Versao403
        },
        EnderecoDemonstrativo: new Uri("https://api.servicos.grupoamil.com.br/api-tiss-solicitacao-demonstrativo-retorno/v4.03.00"),
        // Resposta do Núcleo TISS (nov/2026): um endereço só para todos os serviços (o ?wsdl dá 404,
        // então o serviço é decidido pelo corpo da mensagem). Aceita carteira válida de produção.
        EnderecoHomologacao: new Uri("https://api-dev.servicos.grupoamil.com.br/api-tiss-servico-test"),
        // "A confirmação de entrega do faturamento e do recurso continua no portal."
        EntregaConfirmadaNoPortal: true,
        // Mapeamento campo a campo contra os manuais e a lista de glosas (Shared/Convenios/amil/08).
        EquipeComProfissional: true,
        PrazoDeCobrancaBloqueia: true,
        RecusaDuplicidade: true,
        Token: TokenDoBeneficiarioTiss.Amil);

    /// <summary>
    /// SulAmérica (dez/2026), pelo manual "Documentação Técnica TISS - Faturamento 4.03.00" que a
    /// operadora mandou com as credenciais (Shared/Convenios/pesquisa-webservice/SULAMERICA-WEBSERVICE.md).
    /// SOAP, TISS 4.03.00, ISO-8859-1, senha em MD5, <c>soapAction</c> vazio. Só DOIS serviços: o lote
    /// (1 a 100 guias) e a situação do protocolo, que devolve o processado, o glosado e o liberado por
    /// guia, com o motivo. Não há elegibilidade, autorização, cancelamento nem demonstrativo.
    ///
    /// <list type="bullet">
    /// <item>A SulAmérica entrou na clínica como convênio PERSONALIZADO: é reconhecida pelo registro ANS
    /// do cadastro (<see cref="OperadoraTiss.RegistrosAnsQueIdentificam"/>). 000043 é o registro com que
    /// ela se identifica na resposta (consulta de leitura em produção, 07/12/2026); 006246 é o da Sul
    /// América Companhia de Seguro Saúde, que ela aceitou no destino da mesma consulta.</item>
    /// <item>O código do prestador é o CÓDIGO DO CREDENCIADO que a operadora deu (12 dígitos): nem o
    /// CNPJ nem o login. Ele é da instalação e não fica no repositório: <c>comando.sh codigo</c>.</item>
    /// <item>As mensagens vão no namespace <c>…/schemas/40300</c> do WSDL dela.</item>
    /// <item>O ENVIO está DESLIGADO (<see cref="OperadoraTiss.EnvioDeGuiaNasTelas"/> falso): nenhuma tela
    /// oferece o envio, a baixa não pede a conferência ANS, e o servidor segue sem a chave do convênio.</item>
    /// <item>A guia (Guia TISS, SULAMERICA-GUIA.md, das 87 guias que o portal aceitou): consulta na guia de
    /// consulta (tabela 22, 10101012, sem senha); acupuntura na SP/SADT (22, 31601014, senha de 10 dígitos,
    /// autorização na data da execução e validade de 30 dias, atendimento 03, eletivo, sem equipe).</item>
    /// <item>O TOKEN do paciente é exigido nos dois modelos (o dono, 07/12/2026: a baixa no portal é com
    /// token); sem ele, a guia não sai. A carteira vai só com os dígitos. Cobrança em até 90 dias do
    /// atendimento: AVISO, até a regra dela ser conhecida. Cancelamento só pela Central.</item>
    /// </list>
    /// </summary>
    public static readonly OperadoraTiss SulAmerica = new(
        Convenio.Personalizado, "SulAmérica", "000043", CodigoDoPrestadorTiss.Cadastrado, EnvioDeGuiaNasTelas: false,
        Enderecos(
            "https://faturamento-tiss.paas.sulamerica.com.br/tissws/",
            (TipoTransacaoTiss.EnvioGuia, "tissLoteGuiasV4_03_00"),
            (TipoTransacaoTiss.StatusProtocolo, "tissSolicitacaoStatusProtocoloV4_03_00")),
        Versoes: new Dictionary<TipoTransacaoTiss, string>
        {
            [TipoTransacaoTiss.EnvioGuia] = Versao403,
            [TipoTransacaoTiss.StatusProtocolo] = Versao403
        },
        // A homologação tem os mesmos nomes de serviço noutro host. O usuário de PRODUÇÃO não
        // autentica nela (07/12/2026): a credencial de homologação foi pedida à operadora.
        EnderecosHomologacao: Enderecos(
            "https://faturamento-tiss-develop.executivoslab.com.br/tissws/",
            (TipoTransacaoTiss.EnvioGuia, "tissLoteGuiasV4_03_00"),
            (TipoTransacaoTiss.StatusProtocolo, "tissSolicitacaoStatusProtocoloV4_03_00")),
        RegistrosAnsQueIdentificam: ["000043", "006246"],
        NamespaceDasMensagens: "http://www.ans.gov.br/padroes/tiss/schemas/40300",
        PrazoDeCobrancaDias: 90,
        ModeloDosProcedimentos: ModeloDaGuiaTiss.SpSadt,
        Token: TokenDoBeneficiarioTiss.SulAmerica,
        CarteiraSoDigitos: true,
        NumeroDaOperadoraNaConsulta: true,
        ValidadeDaSenhaDias: 30);

    /// <summary>Todas as operadoras com web service conhecidas.</summary>
    public static IReadOnlyList<OperadoraTiss> Todas { get; } = [SaudePetrobras, Amil, SulAmerica];

    /// <summary>
    /// A operadora da família, ou nulo quando o sistema não conhece web service dela. A operadora de
    /// convênio PERSONALIZADO não sai daqui: a família dela é a de todos os personalizados, e só o
    /// registro ANS do cadastro a distingue (<see cref="DoRegistroAns"/>).
    /// </summary>
    public static OperadoraTiss? Da(Convenio familia) => Todas.FirstOrDefault(o => o.Familia == familia && !o.PeloRegistroAns);

    /// <summary>A operadora de convênio personalizado com este registro ANS, ou nulo.</summary>
    public static OperadoraTiss? DoRegistroAns(string? registroAns)
        => Todas.FirstOrDefault(o => o.PeloRegistroAns && o.Reconhece(registroAns));

    /// <summary>
    /// A operadora pelo CADASTRO do convênio: a da família; para o personalizado, a do registro ANS
    /// do cadastro. É a regra única — o conector (banco) e as telas (catálogo em memória) chamam esta.
    /// </summary>
    public static OperadoraTiss? DoCadastro(Convenio familia, string? registroAns)
        => Da(familia) ?? (familia == Convenio.Personalizado ? DoRegistroAns(registroAns) : null);

    /// <summary>O endereço de produção que o sistema conhece para a família e o tipo (nulo = nenhum).</summary>
    public static Uri? EnderecoPadrao(Convenio familia, TipoTransacaoTiss tipo) => Da(familia)?.Endereco(tipo);

    /// <summary>A operadora do convênio (código do cadastro ou família), ou nulo fora do catálogo.</summary>
    public static OperadoraTiss? DoConvenio(string? convenioCodigo, Convenio familia)
    {
        var codigo = convenioCodigo ?? familia.ToString();
        return DoCadastro(Clinica.Domain.Regras.CatalogoConvenios.Familia(codigo), Clinica.Domain.Regras.CatalogoConvenios.RegistroAns(codigo));
    }

    /// <summary>A operadora do convênio pelo código (o catálogo em memória dá a família e o registro ANS).</summary>
    public static OperadoraTiss? DoConvenio(string convenioCodigo)
        => DoConvenio(convenioCodigo.Trim(), Clinica.Domain.Regras.CatalogoConvenios.Familia(convenioCodigo.Trim()));

    /// <summary>A codificação da mensagem para a operadora (fora do catálogo: a do padrão, ISO-8859-1).</summary>
    public static CodificacaoTissWs CodificacaoDe(OperadoraTiss? operadora) => operadora?.Codificacao ?? CodificacaoTissWs.Iso88591;

    /// <summary>A família tem o pedido de autorização pelo web service?</summary>
    public static bool TemAutorizacao(Convenio familia) => EnderecoPadrao(familia, TipoTransacaoTiss.Autorizacao) is not null;

    /// <summary>A família tem algum web service (a credencial faz sentido)?</summary>
    public static bool TemWebService(Convenio familia) => Da(familia) is not null;

    /// <summary>A família tem a verificação de elegibilidade?</summary>
    public static bool TemElegibilidade(Convenio familia) => EnderecoPadrao(familia, TipoTransacaoTiss.Elegibilidade) is not null;

    /// <summary>As telas oferecem o envio de guias desta família (ver <see cref="OperadoraTiss.EnvioDeGuiaNasTelas"/>)?</summary>
    public static bool TemEnvioDeGuia(Convenio familia)
        => Da(familia) is { EnvioDeGuiaNasTelas: true } o && o.Endereco(TipoTransacaoTiss.EnvioGuia) is not null;

    private static IReadOnlyDictionary<TipoTransacaoTiss, Uri> Enderecos(string baseHttps, params (TipoTransacaoTiss Tipo, string Caminho)[] servicos)
        => servicos.ToDictionary(s => s.Tipo, s => new Uri(baseHttps + s.Caminho));
}

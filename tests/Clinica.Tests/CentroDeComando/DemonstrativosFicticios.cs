using System.Text;

namespace Clinica.Tests.CentroDeComando;

/// <summary>
/// Demonstrativos FICTÍCIOS montados a partir do XSD TISS 4.01.00 (nenhum arquivo real de
/// operadora, nenhum paciente real). O teste <c>Fixtures_PassamNoXsd</c> garante que seguem o
/// padrão publicado — se o leitor lê estes, lê a estrutura que a ANS manda as operadoras usarem.
/// </summary>
internal static class DemonstrativosFicticios
{
    public const string RegistroAmil = "326305";
    public const string RegistroSulAmerica = "006246";

    private static string Envelope(string tipo, string registro, string corpo) => $"""
        <?xml version="1.0" encoding="UTF-8"?>
        <ans:mensagemTISS xmlns:ans="http://www.ans.gov.br/padroes/tiss/schemas">
          <ans:cabecalho>
            <ans:identificacaoTransacao>
              <ans:tipoTransacao>{tipo}</ans:tipoTransacao>
              <ans:sequencialTransacao>900001</ans:sequencialTransacao>
              <ans:dataRegistroTransacao>2026-11-20</ans:dataRegistroTransacao>
              <ans:horaRegistroTransacao>10:30:00</ans:horaRegistroTransacao>
            </ans:identificacaoTransacao>
            <ans:origem><ans:registroANS>{registro}</ans:registroANS></ans:origem>
            <ans:destino><ans:identificacaoPrestador><ans:codigoPrestadorNaOperadora>999000111</ans:codigoPrestadorNaOperadora></ans:identificacaoPrestador></ans:destino>
            <ans:Padrao>4.01.00</ans:Padrao>
          </ans:cabecalho>
          <ans:operadoraParaPrestador>
            <ans:demonstrativosRetorno>
        {corpo}
            </ans:demonstrativosRetorno>
          </ans:operadoraParaPrestador>
          <ans:epilogo><ans:hash>00000000000000000000000000000000</ans:hash></ans:epilogo>
        </ans:mensagemTISS>
        """;

    private static string Cabecalho(string registro, string numero) => $"""
              <ans:cabecalhoDemonstrativo>
                <ans:registroANS>{registro}</ans:registroANS>
                <ans:numeroDemonstrativo>{numero}</ans:numeroDemonstrativo>
                <ans:nomeOperadora>OPERADORA FICTICIA</ans:nomeOperadora>
                <ans:numeroCNPJ>00000000000191</ans:numeroCNPJ>
                <ans:dataEmissao>2026-11-20</ans:dataEmissao>
              </ans:cabecalhoDemonstrativo>
        """;

    private static string GuiaAnalise(string guia, string carteira, string data, string informado, string liberado, string? glosa, string? codigoGlosa) => $"""
                    <ans:relacaoGuias>
                      <ans:numeroGuiaPrestador>{guia}</ans:numeroGuiaPrestador>
                      <ans:numeroCarteira>{carteira}</ans:numeroCarteira>
                      <ans:dataInicioFat>{data}</ans:dataInicioFat>
                      {(codigoGlosa is null ? string.Empty : $"<ans:motivoGlosaGuia><ans:codigoGlosa>{codigoGlosa}</ans:codigoGlosa><ans:descricaoGlosa>GLOSA FICTICIA</ans:descricaoGlosa></ans:motivoGlosaGuia>")}
                      <ans:situacaoGuia>4</ans:situacaoGuia>
                      <ans:valorInformadoGuia>{informado}</ans:valorInformadoGuia>
                      <ans:valorProcessadoGuia>{informado}</ans:valorProcessadoGuia>
                      <ans:valorLiberadoGuia>{liberado}</ans:valorLiberadoGuia>
                      {(glosa is null ? string.Empty : $"<ans:valorGlosaGuia>{glosa}</ans:valorGlosaGuia>")}
                    </ans:relacaoGuias>
        """;

    /// <summary>
    /// Análise de conta da Amil: guia G-1001 paga cheia, G-1002 glosada (1705), uma guia sem
    /// número que bata (só carteira + data) e um protocolo com glosa do PROTOCOLO inteiro.
    /// </summary>
    public static string AnaliseAmil(string registro = RegistroAmil) => Envelope("DEMONSTRATIVO_ANALISE_CONTA", registro, $"""
              <ans:demonstrativoAnaliseConta>
        {Cabecalho(registro, "DA-FICT-0001")}
                <ans:dadosPrestador>
                  <ans:dadosContratado><ans:codigoPrestadorNaOperadora>999000111</ans:codigoPrestadorNaOperadora></ans:dadosContratado>
                  <ans:CNES>9999999</ans:CNES>
                </ans:dadosPrestador>
                <ans:dadosConta>
                  <ans:dadosProtocolo>
                    <ans:numeroLotePrestador>9201</ans:numeroLotePrestador>
                    <ans:numeroProtocolo>PROT-A-1</ans:numeroProtocolo>
                    <ans:dataProtocolo>2026-11-05</ans:dataProtocolo>
                    <ans:situacaoProtocolo>4</ans:situacaoProtocolo>
        {GuiaAnalise("G-1001", "00000000000000001", "2026-10-03", "100.00", "100.00", null, null)}
        {GuiaAnalise("G-1002", "00000000000000002", "2026-10-04", "100.00", "0.00", "100.00", "1705")}
        {GuiaAnalise("OP-777", "00000000000000003", "2026-10-05", "100.00", "100.00", null, null)}
                    <ans:valorInformadoProtocolo>300.00</ans:valorInformadoProtocolo>
                    <ans:valorProcessadoProtocolo>300.00</ans:valorProcessadoProtocolo>
                    <ans:valorLiberadoProtocolo>200.00</ans:valorLiberadoProtocolo>
                    <ans:valorGlosaProtocolo>100.00</ans:valorGlosaProtocolo>
                  </ans:dadosProtocolo>
                  <ans:dadosProtocolo>
                    <ans:numeroLotePrestador>9202</ans:numeroLotePrestador>
                    <ans:numeroProtocolo>PROT-A-2</ans:numeroProtocolo>
                    <ans:dataProtocolo>2026-11-06</ans:dataProtocolo>
                    <ans:GlosaProtocolo><ans:codigoGlosa>1001</ans:codigoGlosa></ans:GlosaProtocolo>
                    <ans:situacaoProtocolo>5</ans:situacaoProtocolo>
        {GuiaAnalise("G-1003", "00000000000000004", "2026-10-06", "100.00", "100.00", null, null)}
                    <ans:valorInformadoProtocolo>100.00</ans:valorInformadoProtocolo>
                    <ans:valorProcessadoProtocolo>100.00</ans:valorProcessadoProtocolo>
                    <ans:valorLiberadoProtocolo>100.00</ans:valorLiberadoProtocolo>
                  </ans:dadosProtocolo>
                </ans:dadosConta>
                <ans:valorInformadoGeral>400.00</ans:valorInformadoGeral>
                <ans:valorProcessadoGeral>400.00</ans:valorProcessadoGeral>
                <ans:valorLiberadoGeral>300.00</ans:valorLiberadoGeral>
                <ans:valorGlosaGeral>100.00</ans:valorGlosaGeral>
              </ans:demonstrativoAnaliseConta>
        """);

    /// <summary>Pagamento da SulAmérica: G-2001 liberada com data, G-2002 a menor, e um débito que não é de guia.</summary>
    public static string PagamentoSulAmerica(string registro = RegistroSulAmerica) => Envelope("DEMONSTRATIVO_PAGAMENTO", registro, $"""
              <ans:demonstrativoPagamento>
        {Cabecalho(registro, "DP-FICT-0001")}
                <ans:dadosContratado>
                  <ans:dadosPrestador><ans:codigoPrestadorNaOperadora>999000111</ans:codigoPrestadorNaOperadora></ans:dadosPrestador>
                  <ans:CNES>9999999</ans:CNES>
                </ans:dadosContratado>
                <ans:pagamentos>
                  <ans:pagamentosPorData>
                    <ans:dadosPagamento>
                      <ans:dataPagamento>2026-12-20</ans:dataPagamento>
                      <ans:formaPagamento>1</ans:formaPagamento>
                    </ans:dadosPagamento>
                    <ans:dadosResumo>
                      <ans:relacaoProtocolos>
                        <ans:dataProtocolo>2026-11-05</ans:dataProtocolo>
                        <ans:numeroProtocolo>PROT-S-1</ans:numeroProtocolo>
                        <ans:numeroLote>9301</ans:numeroLote>
                        <ans:valorInformado>240.00</ans:valorInformado>
                        <ans:valorProcessado>240.00</ans:valorProcessado>
                        <ans:valorLiberado>200.00</ans:valorLiberado>
                        <ans:valorGlosa>0.00</ans:valorGlosa>
                        <ans:guiasDoLote>
                          <ans:numeroGuiaPrestador>G-2001</ans:numeroGuiaPrestador>
                          <ans:tipoPagamento>1</ans:tipoPagamento>
                          <ans:valorProcessadoGuia>120.00</ans:valorProcessadoGuia>
                          <ans:valorLiberadoGuia>120.00</ans:valorLiberadoGuia>
                        </ans:guiasDoLote>
                        <ans:guiasDoLote>
                          <ans:numeroGuiaPrestador>G-2002</ans:numeroGuiaPrestador>
                          <ans:tipoPagamento>1</ans:tipoPagamento>
                          <ans:valorProcessadoGuia>120.00</ans:valorProcessadoGuia>
                          <ans:valorLiberadoGuia>80.00</ans:valorLiberadoGuia>
                        </ans:guiasDoLote>
                      </ans:relacaoProtocolos>
                    </ans:dadosResumo>
                    <ans:totaisBrutosPorData>
                      <ans:totalInformadoPorData>240.00</ans:totalInformadoPorData>
                      <ans:totalProcessadoPorData>240.00</ans:totalProcessadoPorData>
                      <ans:totaLiberadoPorData>200.00</ans:totaLiberadoPorData>
                      <ans:totalGlosaPorData>0.00</ans:totalGlosaPorData>
                    </ans:totaisBrutosPorData>
                    <ans:debitosCreditosPorData>
                      <ans:debitosCreditos>
                        <ans:indicador>1</ans:indicador>
                        <ans:tipoDebitoCredito>01</ans:tipoDebitoCredito>
                        <ans:descricaoDbCr>TAXA FICTICIA</ans:descricaoDbCr>
                        <ans:valorDbCr>5.00</ans:valorDbCr>
                      </ans:debitosCreditos>
                    </ans:debitosCreditosPorData>
                    <ans:totaisLiquidosPorData>
                      <ans:totalDebitosPorData>5.00</ans:totalDebitosPorData>
                      <ans:totalCreditosPorData>0.00</ans:totalCreditosPorData>
                      <ans:liquidoPorData>195.00</ans:liquidoPorData>
                    </ans:totaisLiquidosPorData>
                  </ans:pagamentosPorData>
                </ans:pagamentos>
                <ans:totaisDemonstrativo>
                  <ans:totaisBrutosDemonstrativo>
                    <ans:valorInformadoBruto>240.00</ans:valorInformadoBruto>
                    <ans:valorProcessadoBruto>240.00</ans:valorProcessadoBruto>
                    <ans:valorLiberadoBruto>200.00</ans:valorLiberadoBruto>
                    <ans:valorGlosaBruto>0.00</ans:valorGlosaBruto>
                  </ans:totaisBrutosDemonstrativo>
                  <ans:totaisLiquidosDemonstrativo>
                    <ans:totalDebitosDemonstrativo>5.00</ans:totalDebitosDemonstrativo>
                    <ans:totalCreditosdemonstrativo>0.00</ans:totalCreditosdemonstrativo>
                    <ans:valorLiberadoDemonstrativo>195.00</ans:valorLiberadoDemonstrativo>
                  </ans:totaisLiquidosDemonstrativo>
                </ans:totaisDemonstrativo>
              </ans:demonstrativoPagamento>
        """);

    /// <summary>Planilha no formato que imaginamos para o APS da Petrobras (layout NÃO confirmado; dados fictícios).</summary>
    public const string PlanilhaPetrobras = """
        Guia;Carteira;Data Atendimento;Valor Informado;Valor Pago;Valor Glosa;Código Glosa;Data Pagamento
        P-3001;111222333;03/10/2026;150,00;150,00;;;15/12/2026
        P-3002;111222334;04/10/2026;150,00;0,00;150,00;1705;
        ;;;;;;;
        TOTAL;;;300,00;150,00;150,00;;
        """;

    public static byte[] Bytes(string texto) => Encoding.UTF8.GetBytes(texto);
}

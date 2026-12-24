using System.Text.RegularExpressions;
using FluentAssertions;
using Xunit;

namespace Clinica.Tests.Homologacao20261224;

/// <summary>
/// D291 (homologação 24/12/2026, menu clássico a 1280): a bolinha do chat cobria a ponta do botão que fica na borda direita da
/// linha (Receber e Recibo em Pagamentos, a seta de Demonstrativos na Previsão). A reserva do D9 passou a valer para a página
/// com <c>acao-na-borda</c>, e não para toda página: a classe vai só onde ela não quebra a linha nem faz a tabela rolar de lado.
/// O leiaute em si se mede na prévia (não há navegador nos testes).
/// </summary>
public class BolinhaLivreDoBotaoDaLinhaTests
{
    private static string Raiz()
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d is not null && !File.Exists(Path.Combine(d.FullName, "Clinica.sln"))) d = d.Parent;
        return Path.Combine(d!.FullName, "src/Clinica.Ui.Blazor");
    }

    private static string RaizDaTela(string arquivo) =>
        Regex.Match(File.ReadAllText(Path.Combine(Raiz(), arquivo)), "<div class=\"pagina[^\\n]*").Value;

    [Theory]
    [InlineData("Componentes/ListaDePacientesDoPosto.razor")]
    [InlineData("Telas/Caixa.razor")]
    [InlineData("Telas/Consultorio/Enfermagem.razor")]
    [InlineData("Telas/Consultorio/Medicamentos.razor")]
    [InlineData("Telas/Consultorio/MeuDia.razor")]
    [InlineData("Telas/Consultorio/PedidosDeExame.razor")]
    [InlineData("Telas/Consultorio/ProntuariosDoPosto.razor")]
    [InlineData("Telas/Consultorio/SessoesSemEvolucao.razor")]
    [InlineData("Telas/Contas.razor")]
    [InlineData("Telas/ContasHoje.razor")]
    [InlineData("Telas/Estoque.razor")]
    [InlineData("Telas/ExtratoDoBanco.razor")]
    [InlineData("Telas/Faturamento/ConsultaDeGuias.razor")]
    [InlineData("Telas/Faturamento/GlosasERecursos.razor")]
    [InlineData("Telas/Faturamento/GuiasFaturadas.razor")]
    [InlineData("Telas/Faturamento/LotesTiss.razor")]
    [InlineData("Telas/Faturamento/NaoConformidadesFaturamento.razor")]
    [InlineData("Telas/Gestao/AcessosDaClinica.razor")]
    [InlineData("Telas/Gestao/AuditoriaDoAtendimento.razor")]
    [InlineData("Telas/Gestao/CircuitoDaMesa.razor")]
    [InlineData("Telas/Gestao/FaltasEPendencias.razor")]
    [InlineData("Telas/Gestao/IndicadoresEMetas.razor")]
    [InlineData("Telas/Gestao/PrecosPorConvenio.razor")]
    [InlineData("Telas/Gestao/PrevisaoPorConvenioEFaixa.razor")]
    [InlineData("Telas/Gestao/SaudeDosPacientes.razor")]
    [InlineData("Telas/Gestao/TendenciasDeAtendimento.razor")]
    [InlineData("Telas/Particular/PrecosDoParticular.razor")]
    [InlineData("Telas/PlanoDeContas.razor")]
    [InlineData("Telas/QuemMeDeve.razor")]
    [InlineData("Telas/Recebiveis.razor")]
    [InlineData("Telas/Recepcao/AgendaDoDia.razor")]
    [InlineData("Telas/Recepcao/ConsultasDeConvenio.razor")]
    [InlineData("Telas/Recepcao/DocumentosDaRecepcao.razor")]
    [InlineData("Telas/Recepcao/PacientesDoBalcao.razor")]
    [InlineData("Telas/Recepcao/PagamentosDoBalcao.razor")]
    [InlineData("Telas/Recepcao/PedidosDaEnfermagem.razor")]
    [InlineData("Telas/Recepcao/ProfissionaisESalas.razor")]
    [InlineData("Telas/TaxasEImpostos.razor")]
    public void A_tela_com_botao_na_ponta_da_linha_reserva_a_coluna_da_bolinha(string arquivo)
        => RaizDaTela(arquivo).Should().MatchRegex(" acao-na-borda[ \"]");

    // Medidas na prévia: com a reserva, a linha destas telas quebra ou a tabela rola de lado. Nelas, rolar a página já livra o botão.
    [Theory]
    [InlineData("Telas/Gestao/ConfiguracoesDaClinica.razor")]
    [InlineData("Telas/Gestao/ConveniosAReceber.razor")]
    [InlineData("Telas/Gestao/RepasseDoMes.razor")]
    [InlineData("Telas/Particular/PacotesDaClinica.razor")]
    [InlineData("Telas/ComissaoRecuperacao.razor")]
    [InlineData("Telas/Recepcao/ConfirmacoesDeAgenda.razor")]
    [InlineData("Telas/Gestao/MetasDaClinica.razor")]
    [InlineData("Telas/Gestao/PrecosEPrazos.razor")]
    [InlineData("Telas/Gestao/ValoresDoRepasse.razor")]
    [InlineData("Telas/Faturamento/PendenciasFaturamento.razor")]
    [InlineData("Telas/Consultorio/SessoesDeEnfermagem.razor")]
    [InlineData("Telas/Faturamento/ConfiguracoesFaturamento.razor")]
    [InlineData("Telas/FechamentoDeCaixa.razor")]
    [InlineData("Telas/Gestao/CampanhasDaClinica.razor")]
    [InlineData("Telas/Gestao/Demonstrativos.razor")]
    [InlineData("Telas/Gestao/ProfissionaisDaClinica.razor")]
    public void A_tela_que_a_reserva_apertaria_fica_como_esta(string arquivo)
        => RaizDaTela(arquivo).Should().StartWith("<div class=\"pagina").And.NotContain("acao-na-borda");

    // A lista embutida em outra tela (Sessões sem evolução dentro de Faltas e pendências) não reserva a coluna duas vezes.
    [Fact]
    public void A_pagina_embutida_nao_reserva_a_coluna()
        => File.ReadAllText(Path.Combine(Raiz(), "Ativos/css/telas/chat-equipe.css")).Should().Contain(".pagina.acao-na-borda:not(.embutida){padding-right:");
}

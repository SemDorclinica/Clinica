using System.Text.RegularExpressions;
using FluentAssertions;
using Xunit;

namespace Clinica.Tests.Homologacao20261219;

/// <summary>
/// D15 (homologação do PR 108, #219): campo ligado como <c>value="@x" @oninput="…"</c> perde letras quando a resposta do
/// servidor chega atrasada (o long polling do D14): "TESTE 108" virou "TT8" na busca do Estoque e "23:35" virou "02:05"
/// no Outro horário do Marcar. Com <c>@bind:get</c>/<c>@bind:set</c> e <c>@bind:event="oninput"</c>, o Blazor marca o
/// atributo que o evento atualiza e confere o campo com o que chegou do navegador; o desenho atrasado não apaga nada.
/// Os campos vistos na homologação (e a duração, ao lado da hora no Marcar) mudaram; os outros ficam contados aqui e o número só pode descer.
/// </summary>
public sealed class CampoLigadoPeloBindTests
{
    private static readonly Regex ValorComOnInput = new(@"<(input|textarea)\b[^>]*value=""@[^>]*@oninput=|<(input|textarea)\b[^>]*@oninput=[^>]*value=""@",
        RegexOptions.Compiled);

    [Theory]
    [InlineData("src/Clinica.Ui.Blazor/Telas/Estoque.razor", "@bind:get=\"_busca\" @bind:set=\"BuscaMudou\" @bind:event=\"oninput\"")]
    [InlineData("src/Clinica.Ui.Blazor/Componentes/AtendimentoDoBalcao.razor", "@bind:get=\"_hora\" @bind:set=\"TrocarHora\" @bind:event=\"oninput\"")]
    public void Os_campos_que_perdiam_letras_na_homologacao_sao_ligados_pelo_bind(string arquivo, string ligacao)
    {
        var texto = File.ReadAllText(Path.Combine(Raiz(), arquivo));
        texto.Should().Contain(ligacao);
        ValorComOnInput.IsMatch(texto).Should().BeFalse($"{arquivo} não deve ter campo com value + @oninput");
    }

    /// <summary>
    /// D15 por área: os arquivos já trocados não voltam a ter campo com value + @oninput. O número ao lado é o que ficou
    /// de propósito no arquivo (o datetime-local do WhatsApp: o @bind desse tipo pede DateTime, e o campo é texto).
    /// </summary>
    [Theory]
    // Recepção, agenda e WhatsApp
    [InlineData("src/Clinica.Ui.Blazor/Telas/Recepcao/AgendaDoDia.razor", 0)]
    [InlineData("src/Clinica.Ui.Blazor/Telas/Recepcao/ConsultasDeConvenio.razor", 0)]
    [InlineData("src/Clinica.Ui.Blazor/Telas/Recepcao/ConversasDoWhatsApp.razor", 1)]
    [InlineData("src/Clinica.Ui.Blazor/Telas/Recepcao/GradeDaAgenda.razor", 0)]
    [InlineData("src/Clinica.Ui.Blazor/Telas/Recepcao/LancamentosDoBalcao.razor", 0)]
    [InlineData("src/Clinica.Ui.Blazor/Telas/Recepcao/ProfissionaisESalas.razor", 0)]
    [InlineData("src/Clinica.Ui.Blazor/Formularios/Recepcao/AgendamentoForm.razor", 0)]
    [InlineData("src/Clinica.Ui.Blazor/Formularios/Recepcao/ElegibilidadeDaAgendaForm.razor", 0)]
    [InlineData("src/Clinica.Ui.Blazor/Formularios/Recepcao/ProfissionalForm.razor", 0)]
    [InlineData("src/Clinica.Ui.Blazor/Formularios/WhatsApp/NovaConversaForm.razor", 0)]
    // Consultório, prontuário, enfermagem e infusão
    [InlineData("src/Clinica.Ui.Blazor/Telas/SalaDeInfusao.razor", 0)]
    [InlineData("src/Clinica.Ui.Blazor/Telas/Consultorio/Medicamentos.razor", 0)]
    [InlineData("src/Clinica.Ui.Blazor/Telas/Consultorio/ProntuariosDoPosto.razor", 0)]
    [InlineData("src/Clinica.Ui.Blazor/Telas/Consultorio/SessoesSemEvolucao.razor", 0)]
    [InlineData("src/Clinica.Ui.Blazor/Componentes/FiltroDaAgendaDoPosto.razor", 0)]
    [InlineData("src/Clinica.Ui.Blazor/Componentes/SecoesDoPaciente/FichaAnamnese.razor", 0)]
    [InlineData("src/Clinica.Ui.Blazor/Componentes/SecoesDoPaciente/SecaoHistorico.razor", 0)]
    [InlineData("src/Clinica.Ui.Blazor/Componentes/SecoesDoPaciente/Enfermagem/CatalogoDeEnfermagemForm.razor", 0)]
    [InlineData("src/Clinica.Ui.Blazor/Formularios/MateriaisAtendimentoForm.razor", 0)]
    [InlineData("src/Clinica.Ui.Blazor/Formularios/Atendimento/BuscaCidForm.razor", 0)]
    [InlineData("src/Clinica.Ui.Blazor/Formularios/Infusao/BuscaDeMedicamento.razor", 0)]
    [InlineData("src/Clinica.Ui.Blazor/Formularios/Infusao/FolhaDeExecucaoForm.razor", 0)]
    [InlineData("src/Clinica.Ui.Blazor/Formularios/Infusao/InfusaoExternaForm.razor", 0)]
    [InlineData("src/Clinica.Ui.Blazor/Formularios/Infusao/PrescricaoDeInfusaoForm.razor", 0)]
    [InlineData("src/Clinica.Ui.Blazor/Formularios/Documentos/CompradorDoReceituarioForm.razor", 0)]
    // Financeiro, particular, gestão, relacionamento e moldura (chat da equipe e configuração do banco)
    [InlineData("src/Clinica.Ui.Blazor/Telas/QuemMeDeve.razor", 0)]
    [InlineData("src/Clinica.Ui.Blazor/Telas/Relacionamento/Fila360.razor", 0)]
    [InlineData("src/Clinica.Ui.Blazor/Telas/Gestao/DocumentosEmitidos.razor", 0)]
    [InlineData("src/Clinica.Ui.Blazor/Telas/Particular/PacotesDaClinica.razor", 0)]
    [InlineData("src/Clinica.Ui.Blazor/Componentes/EscolhaDaMaquininha.razor", 0)]
    [InlineData("src/Clinica.Ui.Blazor/Formularios/ModelosTermoForm.razor", 0)]
    [InlineData("src/Clinica.Ui.Blazor/Formularios/Relacionamento/ConfigurarAcompanhamentoForm.razor", 0)]
    [InlineData("src/Clinica.Ui.Blazor/Formularios/Relacionamento/GerarRecallForm.razor", 0)]
    [InlineData("src/Clinica.Ui.Blazor/Formularios/Faturamento/WebServiceDoConvenioForm.razor", 0)]
    [InlineData("src/Clinica.Ui.Blazor/Moldura/ChatDaEquipe.razor", 0)]
    [InlineData("src/Clinica.Ui.Blazor/Moldura/ConfiguracaoDoBanco.razor", 0)]
    public void D15_a_area_ja_trocada_nao_volta_a_value_e_oninput(string arquivo, int restantes)
    {
        var texto = File.ReadAllText(Path.Combine(Raiz(), arquivo));
        ValorComOnInput.Matches(texto).Count.Should().Be(restantes, $"{arquivo} já foi trocado para @bind (D15)");
    }

    [Fact]
    public void Campo_novo_nao_entra_com_value_e_oninput()
    {
        var src = Path.Combine(Raiz(), "src");
        var achados = Directory.EnumerateFiles(src, "*.razor", SearchOption.AllDirectories)
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}"))
            .Sum(f => ValorComOnInput.Matches(File.ReadAllText(f)).Count);
        // Eram 75 em 19/12/2026 (a busca do Estoque, a hora e a duração do Marcar já saíram). Ao trocar outro, baixe o teto.
        // Recepção, agenda e WhatsApp: 72 → 57. Consultório, prontuário, enfermagem e infusão: 57 → 30. Financeiro,
        // gestão, relacionamento e moldura: 30 → 16. Os 16 que ficam: DocumentoForm (10) e DocumentosDaRecepcao (2),
        // mexidos por outra frente na mesma rodada; EscolherCertificadoForm (1) e AssinaturaDoPacienteForm (2), da
        // assinatura (congelada); e o datetime-local do WhatsApp (1).
        achados.Should().BeLessThanOrEqualTo(16);
    }

    private static string Raiz()
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d is not null && !File.Exists(Path.Combine(d.FullName, "Clinica.sln"))) d = d.Parent;
        return d?.FullName ?? throw new InvalidOperationException("Raiz do repositório não encontrada.");
    }
}

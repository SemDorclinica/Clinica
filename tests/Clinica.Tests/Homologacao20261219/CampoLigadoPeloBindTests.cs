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

    [Fact]
    public void Campo_novo_nao_entra_com_value_e_oninput()
    {
        var src = Path.Combine(Raiz(), "src");
        var achados = Directory.EnumerateFiles(src, "*.razor", SearchOption.AllDirectories)
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}"))
            .Sum(f => ValorComOnInput.Matches(File.ReadAllText(f)).Count);
        // Eram 75 em 19/12/2026 (a busca do Estoque, a hora e a duração do Marcar já saíram). Ao trocar outro, baixe o teto.
        achados.Should().BeLessThanOrEqualTo(72);
    }

    private static string Raiz()
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d is not null && !File.Exists(Path.Combine(d.FullName, "Clinica.sln"))) d = d.Parent;
        return d?.FullName ?? throw new InvalidOperationException("Raiz do repositório não encontrada.");
    }
}

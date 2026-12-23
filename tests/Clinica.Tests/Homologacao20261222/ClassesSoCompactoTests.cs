using System.Text.RegularExpressions;
using FluentAssertions;
using Xunit;

namespace Clinica.Tests.Homologacao20261222;

/// <summary>
/// Agenda do dia (22/12/2026): em tela larga o profissional aparecia duas vezes. O <c>.rd-so-compacto{display:none}</c>
/// tinha uma classe só e perdia para o <c>.secundario{display:block}</c> global. A regra que esconde vale para toda classe
/// "so-compacto", "so-largo" e "so-estreito": ou leva mais de uma classe no seletor, ou usa !important.
/// </summary>
public class ClassesSoCompactoTests
{
    internal static string Raiz()
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d is not null && !File.Exists(Path.Combine(d.FullName, "Clinica.sln"))) d = d.Parent;
        return d!.FullName;
    }

    internal static string Css(string arquivo)
        => Regex.Replace(File.ReadAllText(Path.Combine(Raiz(), "src/Clinica.Ui.Blazor/Ativos/css", arquivo)), @"/\*.*?\*/", "", RegexOptions.Singleline);

    [Fact]
    public void Quem_esconde_por_largura_nao_perde_para_a_classe_global()
    {
        var pasta = Path.Combine(Raiz(), "src/Clinica.Ui.Blazor/Ativos/css");
        var regras = Directory.GetFiles(pasta, "*.css", SearchOption.AllDirectories)
            .SelectMany(f => Regex.Matches(Css(Path.GetRelativePath(pasta, f)), @"(?<s>[^{}]*so-(compacto|largo|estreito)[^{}]*)\{(?<c>[^{}]*display:[^{}]*)\}")
                .SelectMany(m => m.Groups["s"].Value.Split(',').Select(s => (Arquivo: Path.GetFileName(f), Seletor: s.Trim(), Corpo: m.Groups["c"].Value))))
            .ToList();
        regras.Should().NotBeEmpty();
        regras.Where(r => !r.Corpo.Contains("!important") && r.Seletor.Count(c => c == '.') < 2)
            .Should().BeEmpty("uma classe só perde para .secundario{display:block} e o texto aparece em dobro");
    }

    [Fact]
    public void O_profissional_sob_o_nome_some_na_tela_larga_e_volta_na_estreita()
    {
        var css = Css("telas/rec-dia.css");
        css.Should().Contain(".rd-paciente-texto .rd-so-compacto{display:none}");
        Regex.IsMatch(css, @"@container \(max-width:1072px\)\{\s*\.rd-tabela \.rd-col-prof\{display:none\}\s*\.rd-paciente-texto \.rd-so-compacto\{display:block\}")
            .Should().BeTrue("na largura em que a coluna some, a linha sob o nome aparece");
    }
}

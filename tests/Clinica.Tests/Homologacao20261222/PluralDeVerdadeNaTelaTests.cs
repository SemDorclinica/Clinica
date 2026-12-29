using System.Text.RegularExpressions;
using Clinica.Application.Formatacao;
using Clinica.Application.Servicos;
using Clinica.Domain;
using FluentAssertions;
using Xunit;

namespace Clinica.Tests.Homologacao20261222;

/// <summary>
/// D204 e D230: nenhum texto que a pessoa lê sai com "(s)", "(ns)" ou "(ões)", nem com o número um no plural
/// ("1 marcados"). A frase se escreve com <see cref="Plural"/>, e a varredura reprova o "(s)" novo na hora do teste.
/// </summary>
public class PluralDeVerdadeNaTelaTests
{
    // "guia(s)", "item(ns)", "sessão(ões)", "ficou(aram)". Nome de método não casa: ele tem maiúscula no meio
    // (EstaAtivo(s)) ou vem depois de ponto (lista.contem(s)).
    private static readonly Regex Preguicoso =
        new(@"(?<![\p{L}\d_.])\p{Ll}[\p{Ll}-]*\((s|es|ões|ns|m|ram|am|em)\)|\((S|ES|ÕES|NS)\)", RegexOptions.CultureInvariant);

    [Fact]
    public void Nenhum_texto_do_sistema_escreve_o_plural_entre_parenteses()
    {
        var src = Path.Combine(ClassesSoCompactoTests.Raiz(), "src");
        var achados = new List<string>();
        var lidos = 0;
        foreach (var f in Directory.GetFiles(src, "*.*", SearchOption.AllDirectories)
                     .Where(f => Regex.IsMatch(f, @"\.(cs|razor|xaml|js)$") && !Regex.IsMatch(f, @"[\\/](obj|bin|Migrations)[\\/]")))
        {
            lidos++;
            var linhas = SemComentarios(File.ReadAllText(f)).Split('\n');
            for (var i = 0; i < linhas.Length; i++)
                if (Preguicoso.IsMatch(linhas[i])) achados.Add($"{Path.GetFileName(f)}:{i + 1}: {linhas[i].Trim()}");
        }
        lidos.Should().BeGreaterThan(500, "a varredura precisa ter achado o código");
        achados.Should().BeEmpty("a frase se escreve com Plural.Contar(n, \"guia\", \"guias\")");
    }

    [Theory]
    [InlineData("$\"{n} guia(s) baixada(s)\"", true)]
    [InlineData("\"3 item(ns)\"", true)]
    [InlineData("\"2 sessão(ões)\"", true)]
    [InlineData("\"PERMISSÃO(ÕES)\"", true)]
    [InlineData("EstaAtivo(s)", false)]
    [InlineData("lista.contem(s)", false)]
    [InlineData("Plural.Contar(n, \"guia\", \"guias\")", false)]
    public void A_varredura_pega_o_texto_e_deixa_o_codigo(string linha, bool acusa)
        => Preguicoso.IsMatch(linha).Should().Be(acusa);

    // As linhas continuam no lugar, para o número da linha acusada servir.
    private static string SemComentarios(string texto)
    {
        texto = Regex.Replace(texto, @"@\*.*?\*@|/\*.*?\*/|<!--.*?-->", m => new string('\n', m.Value.Count(c => c == '\n')), RegexOptions.Singleline);
        return Regex.Replace(texto, @"(?<!:)//.*", "");
    }

    [Theory]
    [InlineData(0, "0 marcados")]
    [InlineData(1, "1 marcado")]
    [InlineData(2, "2 marcados")]
    [InlineData(1250, "1.250 marcados")]
    public void O_numero_concorda_com_a_palavra(int n, string esperado)
        => Plural.Contar(n, "marcado", "marcados").Should().Be(esperado);

    [Theory]
    [InlineData(0.0, "pontos")]
    [InlineData(0.5, "ponto")]
    [InlineData(1.0, "ponto")]
    [InlineData(1.5, "ponto")]
    [InlineData(1.94, "ponto")]   // escrito "1,9"
    [InlineData(1.96, "pontos")]  // escrito "2"
    [InlineData(-1.5, "ponto")]
    [InlineData(3.2, "pontos")]
    public void A_medida_com_virgula_so_vai_ao_plural_no_dois(double medida, string esperado)
        => Plural.Palavra(medida, "ponto", "pontos").Should().Be(esperado);

    [Theory]
    [InlineData(1, "Falta 1 dia para o prazo de cobrança")]
    [InlineData(13, "Faltam 13 dias para o prazo de cobrança")]
    public void O_prazo_de_cobranca_concorda_com_os_dias(int faltam, string comeco)
    {
        var hoje = new DateOnly(2026, 11, 10);
        var prazo = OperadorasTiss.Amil.PrazoDeCobrancaDias!.Value;
        PrazosTiss.PrazoDeCobranca(OperadorasTiss.Amil, hoje.AddDays(faltam - prazo), hoje).Should().StartWith(comeco);
    }

    [Theory]
    [InlineData(1, "falta cerca de 1 ano.")]
    [InlineData(5, "faltam cerca de 5 anos.")]
    public void A_guarda_do_prontuario_concorda_com_os_anos(int anos, string fim)
    {
        var ultimo = new DateOnly(2010, 3, 10);
        GuardaProntuario.Descrever(ultimo, GuardaProntuario.VenceEm(ultimo).AddDays(-(anos * 365 + 30))).Should().EndWith(fim);
    }

    /// <summary>D230: Ocupação por especialidade mostrava "1 marcados no período" e "1 marcados" na dica do dia.</summary>
    [Fact]
    public void A_ocupacao_por_especialidade_escreve_um_marcado()
    {
        var tela = File.ReadAllText(Path.Combine(ClassesSoCompactoTests.Raiz(), "src/Clinica.Ui.Blazor/Telas/Recepcao/OcupacaoPorEspecialidade.razor"));
        tela.Should().Contain("Plural.Contar(mp.MarcadosNoPeriodo, \"marcado\", \"marcados\")")
            .And.Contain("Plural.Contar(c.Marcados, \"marcado\", \"marcados\")")
            .And.NotMatchRegex(@"\{[\w.]+\} (marcados|livres)");
    }
}

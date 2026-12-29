using System.Text.RegularExpressions;
using Clinica.Application.Modelos;
using Clinica.Application.Servicos;
using FluentAssertions;
using Xunit;

namespace Clinica.Tests.Homologacao20261222;

/// <summary>
/// Os textos que a pessoa lê não mandam para tela que saiu do menu (22/12/2026): "Conciliação do Financeiro (aba
/// Particulares)", "Taxas de cartão", "no Finalizar da sessão". A varredura olha o que sobra tirando os comentários.
/// </summary>
public class TextosDaNovaGestaoTests
{
    private static readonly string[] Proibidos =
    [
        "Conciliação do Financeiro", "aba Particulares", "Conciliação ›", "na Conciliação", "a Conciliação", "Financeiro (Taxas", "Financeiro → Taxas",
        "no Finalizar", "o Finalizar propõe", "“Quem me deve”", "em Quem me deve", "Fila 360", "pelo módulo Financeiro"
    ];

    [Fact]
    public void Nenhum_texto_de_tela_manda_para_uma_tela_que_saiu()
    {
        var raiz = ClassesSoCompactoTests.Raiz();
        var achados = new List<string>();
        foreach (var pasta in new[] { "Clinica.Ui.Blazor", "Clinica.Application", "Clinica.Domain", "Clinica.Gestao.Web" })
            foreach (var f in Directory.GetFiles(Path.Combine(raiz, "src", pasta), "*.*", SearchOption.AllDirectories)
                         .Where(f => (f.EndsWith(".cs") || f.EndsWith(".razor")) && !Regex.IsMatch(f, @"[\\/](obj|bin)[\\/]")))
            {
                var texto = Regex.Replace(File.ReadAllText(f), @"@\*.*?\*@", "", RegexOptions.Singleline);
                texto = Regex.Replace(texto, @"(?<!:)//.*", "");
                achados.AddRange(Proibidos.Where(texto.Contains).Select(p => $"{Path.GetFileName(f)}: {p}"));
            }
        achados.Should().BeEmpty();
    }

    [Fact]
    public void O_caminho_das_maquininhas_e_o_que_existe_nas_Configuracoes()
    {
        var secao = IndiceDasConfiguracoes.Secoes.Single(s => s.Chave == IndiceDasConfiguracoes.Maquininhas);
        MaquininhasNaTela.OndeCadastrar.Should().EndWith("Configurações › " + secao.Titulo);
        MaquininhasNaTela.SemCatalogo.Should().Contain(MaquininhasNaTela.OndeCadastrar);
    }
}

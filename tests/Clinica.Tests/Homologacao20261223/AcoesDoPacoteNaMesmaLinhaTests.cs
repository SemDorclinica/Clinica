using Clinica.Tests.Homologacao20261222;
using FluentAssertions;
using Xunit;

namespace Clinica.Tests.Homologacao20261223;

/// <summary>
/// D261 (homologação do PR 112): em Sessões do pacote, "Devolver" quebrava ao meio na coluna de ações a 1024 e 768.
/// A coluna fica inteira na linha; a tabela é que rola quando falta espaço.
/// </summary>
public class AcoesDoPacoteNaMesmaLinhaTests
{
    [Fact]
    public void A_coluna_de_acoes_das_sessoes_do_pacote_nao_quebra()
        => File.ReadAllText(Path.Combine(ClassesSoCompactoTests.Raiz(), "src/Clinica.Ui.Blazor/Formularios/Particular/ConsumosPacoteForm.razor"))
            .Should().Contain("<td class=\"direita nao-quebra\">");
}

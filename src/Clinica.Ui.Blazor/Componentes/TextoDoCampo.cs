namespace Clinica.Ui.Blazor.Componentes;

/// <summary>
/// O texto de um campo que a tela de cima também guarda (<c>Texto</c> + <c>TextoChanged</c>). O campo escreve AQUI primeiro e
/// só depois avisa a tela.
///
/// D238 (homologação do PR 112, 23/12/2026): ligado direto ao parâmetro (<c>@bind:get="Texto"</c>), o campo se redesenha uma
/// vez ANTES de a tela devolver o texto novo, porque entre os dois há a moldura (Modal, Campo) que repassa o conteúdo. Nesse
/// desenho o parâmetro ainda é o de antes: o servidor manda escrever "12" e logo "123" num campo que no navegador já está em
/// "1234", e o dígito some. Com o texto guardado aqui não há o que reescrever.
///
/// Uso: <c>@bind:get="_texto.Valor"</c>, <see cref="Receber"/> no <c>OnParametersSet</c> e <see cref="Digitar"/> no
/// <c>@bind:set</c>, antes de avisar a tela. Quem é dono do próprio texto (<c>@bind="_valor"</c>) não precisa disto.
/// </summary>
public sealed class TextoDoCampo
{
    private string? _daTela;
    private string? _avisado;
    private bool _esperaResposta;

    /// <summary>O que o campo mostra.</summary>
    public string? Valor { get; private set; }

    /// <summary>
    /// O parâmetro chegou. Só troca o campo quando foi a TELA que mudou o texto (limpou depois de adicionar, abriu outro
    /// registro); o texto de antes e a resposta ao que acabou de ser digitado não mexem nele.
    /// </summary>
    public void Receber(string? daTela)
    {
        if (daTela == _daTela) return;
        _daTela = daTela;
        var resposta = _esperaResposta && daTela == _avisado;
        _esperaResposta = false;
        if (!resposta) Valor = daTela;
    }

    /// <summary>A pessoa digitou <paramref name="texto"/>, e é isso que a tela vai receber.</summary>
    public void Digitar(string? texto) => Digitar(texto, texto);

    /// <summary>
    /// A pessoa digitou <paramref name="texto"/> e a tela recebe <paramref name="avisado"/> (sem o espaço da ponta, por
    /// exemplo): o campo fica com o que a pessoa escreveu.
    /// </summary>
    public void Digitar(string? texto, string? avisado)
    {
        Valor = texto;
        _avisado = avisado;
        _esperaResposta = true;
    }
}

namespace Clinica.Application.Tablet;

/// <summary>
/// Identifica mensagens de validação que podem ser devolvidas pelo portal.
/// Falhas internas continuam como InvalidOperationException, mas sem mensagem pública.
/// O tipo permanece o mesmo para os demais clientes e testes da suíte.
/// </summary>
public static class ErroFormularioTablet
{
    private const string Marcador = "Clinica.Tablet.MensagemPublica";

    public static InvalidOperationException Criar(string mensagem)
    {
        var erro = new InvalidOperationException(mensagem);
        erro.Data[Marcador] = true;
        return erro;
    }

    public static bool EhPublico(InvalidOperationException erro)
        => erro.Data[Marcador] is true
           // A recusa de data já nasce com a frase para a tela, dizendo o campo (homologação
           // 11/12/2026, R1-A8: medida/anexo/infusão com 2099 caíam no genérico).
           || erro is Clinica.Domain.Regras.DataDigitadaInvalidaException;
}

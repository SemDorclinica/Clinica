namespace Clinica.Application.Servicos;

/// <summary>
/// Onde este servidor roda (D177, homologação do PR 108, 19/12/2026). A faixa "Homologação · pacientes fictícios"
/// da moldura vem do ENDEREÇO (o host começa com "homologacao."), sem configuração; o servidor usa a MESMA regra
/// sobre o endereço público que ele atende (<c>Gestao:Origem</c>), para que a trava não dependa da tela: na
/// homologação, nada vai ao paciente pelo CRM.
///
/// Sem registro (o aplicativo, os testes) o serviço que o pede trata como produção — é o que ele sempre foi.
/// </summary>
public sealed record AmbienteDoServidor(bool Homologacao)
{
    /// <summary>A frase da recusa e da janela do envio na homologação.</summary>
    public const string NadaEnviado = "Homologação: nada é enviado ao paciente.";

    /// <summary>A regra da faixa: o endereço da homologação começa com "homologacao.".</summary>
    public static bool EhHomologacao(string? host)
        => host?.StartsWith("homologacao.", StringComparison.OrdinalIgnoreCase) == true;
}

using Clinica.Domain;

namespace PreviaBlazor.Sementes;

/// <summary>
/// O número de guia FICTÍCIO das sementes, na forma que a baixa aceita para o convênio
/// (dez/2026: a Amil passou a conferir a senha CO/TR + 13 números). Um lugar só, para a
/// próxima regra de formato não quebrar cada semente por um caminho diferente.
/// </summary>
public static class NumeroDaPrevia
{
    public static string Para(Convenio convenio, TipoCodigo tipo, int n) => convenio switch
    {
        Convenio.Amil => (tipo is TipoCodigo.Consulta or TipoCodigo.ConsultaEspecialidade ? "CO" : "TR") + n.ToString("D13"),
        _ => n.ToString()
    };
}

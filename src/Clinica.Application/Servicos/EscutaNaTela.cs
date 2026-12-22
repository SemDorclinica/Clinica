using System.Globalization;
using Clinica.Domain;
using Clinica.Domain.Entities;

namespace Clinica.Application.Servicos;

/// <summary>
/// Como a ESCUTA PÓS-SESSÃO já registrada se escreve na exportação do prontuário e no documento do titular.
/// O registro novo saiu com a Fila 360 (dez/2026, docs/fila-360.md); o que foi gravado é prontuário e fica.
/// </summary>
public static class EscutaNaTela
{
    private static readonly CultureInfo PtBr = CultureInfo.GetCultureInfo("pt-BR");

    public static string Rotulo(ComoEstaPaciente c) => c switch
    {
        ComoEstaPaciente.Melhor => "Melhorou",
        ComoEstaPaciente.Igual => "Está igual",
        ComoEstaPaciente.Pior => "Piorou",
        _ => "Não respondeu"
    };

    public static string Rotulo(MotivoDaEscuta m) => m switch
    {
        MotivoDaEscuta.VoltouPelaRetencao => "Voltou pela retenção",
        _ => "1ª sessão do tratamento"
    };

    /// <summary>"Melhorou · 18/11 · pela retenção" — a linha de uma escuta no documento do titular.</summary>
    public static string Linha(EscutaPosSessao e)
        => $"{Rotulo(e.Como)} · sessão de {e.SessaoEm.ToString("dd/MM/yyyy", PtBr)} ({RotulosEnum.De(e.Modalidade)}) · {Rotulo(e.Motivo).ToLowerInvariant()}"
           + (string.IsNullOrWhiteSpace(e.Relato) ? string.Empty : $" · \"{e.Relato.Trim()}\"")
           + $" · registrada por {e.RegistradoPor} em {e.RegistradoEm.ToString("dd/MM/yyyy HH:mm", PtBr)}"
           + (e.Cancelada ? $" (CANCELADA: {e.MotivoCancelamento})" : string.Empty);
}

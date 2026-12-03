using Clinica.Domain;

namespace Clinica.Application.Modelos;

/// <summary>
/// Outra guia que já foi baixada com o MESMO número (dez/2026). É o que a baixa mostra antes de
/// gravar uma senha repetida — a conferência das GRDs achou a mesma senha da Amil em dois
/// atendimentos do mesmo paciente com quatro semanas de distância.
/// </summary>
public sealed record UsoDoNumeroDaGuia(int CodigoId, string Numero, string Paciente, DateOnly DataAtendimento, TipoCodigo Tipo,
    int PacienteId = 0, int AtendimentoId = 0);

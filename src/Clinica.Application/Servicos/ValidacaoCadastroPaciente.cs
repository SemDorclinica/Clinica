using Clinica.Domain;
using Clinica.Domain.Entities;

namespace Clinica.Application.Servicos;

/// <summary>Regras do formulário de cadastro, compartilhadas por todos os módulos.</summary>
public static class ValidacaoCadastroPaciente
{
    public static string? ErroCpf(string? documento)
        => string.IsNullOrWhiteSpace(documento)
            ? "Informe o CPF do paciente."
            : !Cpf.Valido(documento)
                ? "CPF inválido. Confira os 11 números do documento."
                : null;

    public static string? ErroEndereco(string? endereco)
        => !string.IsNullOrWhiteSpace(endereco) && endereco.Trim().Length > 300
                ? "O endereço deve ter até 300 caracteres."
                : null;

    /// <summary>
    /// Telefone que não é telefone (R1-A3/R2-A5, homologação 11/12/2026: "abc" e "abcdefg" eram
    /// gravados). É por ele que chegam lembrete e confirmação. Vale com ou sem DDD (8 a 11 números)
    /// e com código do país ou de discagem (até 13); letras recusam. Em branco é permitido.
    /// </summary>
    public static string? ErroTelefone(string? telefone)
    {
        if (string.IsNullOrWhiteSpace(telefone)) return null;
        var t = telefone.Trim();
        var digitos = Telefone.Normalizar(t).Length;
        return t.Any(char.IsLetter) || digitos is < 8 or > 13
            ? "Telefone inválido. Digite o DDD e o número, por exemplo (22) 99999-0000 (ou deixe em branco)."
            : null;
    }

    public static void Exigir(Paciente paciente)
    {
        if (string.IsNullOrWhiteSpace(paciente.Nome))
            throw new ArgumentException("Informe o nome do paciente.");
        if (ErroCpf(paciente.Documento) is { } cpf)
            throw new ArgumentException(cpf);
        if (ErroEndereco(paciente.Endereco) is { } endereco)
            throw new ArgumentException(endereco);
    }
}

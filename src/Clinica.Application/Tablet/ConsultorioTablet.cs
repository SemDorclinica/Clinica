namespace Clinica.Application.Tablet;

/// <summary>
/// Os pedidos das telas do Consultório que o portal do profissional ganhou em dez/2026 (issue #196):
/// a escala aplicada pelo portal e o medicamento cadastrado por ele. As leituras (semana, números,
/// exames, prontuários, curva da dor) não têm corpo — só a pergunta na rota.
/// </summary>
public sealed record AvaliacaoTablet(Guid Idempotencia, string InstrumentoCodigo,
    Dictionary<string, int> Respostas, DateOnly Data, string? Observacoes);

/// <summary>O que volta da aplicação: o escore e o alerta de item (o PHQ-9 item 9) para a tela dizer na hora.</summary>
public sealed record ResultadoAvaliacaoTablet(int Id, string Pontuacao, string? Faixa, string? Alerta);

/// <summary>Medicamento novo (<c>Codigo</c> vazio) ou correção de um já cadastrado.</summary>
public sealed record MedicamentoTablet(Guid Idempotencia, string? Codigo, string Nome, string? PrincipioAtivo,
    string? Apresentacao, string? Fabricante, bool Ativo = true);

public sealed record ResultadoMedicamentoTablet(string Nome);

using Clinica.Application.Abstracoes;
using Clinica.Application.Modelos;
using Clinica.Domain.Entities;

namespace Clinica.Application.Servicos;

/// <summary>
/// As leituras da aba Fornecedores (Gerente v2, #108). Só leitura, em FILA no mesmo repositório: as contas
/// de saída pagas no ano, as em aberto (qualquer vencimento), as entradas do estoque do ano e os nomes da
/// equipe (para tirar o repasse). A conta é de <see cref="FornecedoresDaClinica"/>.
/// </summary>
public sealed class FornecedoresService(IClinicaRepositorio repo)
{
    public async Task<QuadroDeFornecedores> QuadroAsync(int ano, DateOnly hoje, CancellationToken ct = default)
    {
        var inicio = new DateOnly(ano, 1, 1);
        var fim = new DateOnly(ano, 12, 31);
        // Só as saídas pagas no ano (dez/2026): ler o ano inteiro de lançamentos, com as entradas de cada
        // sessão e a ficha de cada paciente, era para usar só estas.
        var pagas = await repo.SaidasPagasNoPeriodoAsync(inicio, fim, ct);
        // Em aberto não tem ano: a conta de 2025 que ninguém pagou continua devida. Até dois anos à frente
        // cobre o parcelamento mais longo que a tela de Contas aceita.
        var abertas = (await repo.LancamentosComVencimentoAteAsync(hoje.AddYears(2), TipoLancamento.Saida, ct))
            .Where(l => l.Status == StatusLancamento.Previsto);
        var movimentos = await repo.MovimentosNoPeriodoAsync(inicio, fim, ct);
        var equipe = (await repo.ProfissionaisAsync(ct)).Select(p => p.Nome);
        return FornecedoresDaClinica.Montar(ano, pagas.Concat(abertas),
            movimentos, equipe, hoje);
    }
}

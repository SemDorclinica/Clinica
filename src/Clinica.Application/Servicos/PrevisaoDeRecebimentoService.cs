using Clinica.Application.Abstracoes;
using Clinica.Application.Modelos;
using Clinica.Domain;
using Clinica.Domain.Entities;

namespace Clinica.Application.Servicos;

/// <summary>
/// A previsão de recebimento do mês na Mesa da direção (dez/2026, #15 F1). Só leitura. Reúne as
/// guias atendidas no mês, o dinheiro que já entrou, o que está lançado a receber e a tabela de
/// preços, e entrega a conta pronta de <see cref="PrevisaoDeRecebimentoDoMes"/>. Não depende da
/// baixa da guia para ter número: guia sem baixa entra em "a apurar" pelo preço da tabela.
/// </summary>
public sealed class PrevisaoDeRecebimentoService(IClinicaRepositorio repo, PrecoConvenioService precos, ParametrosService parametros)
{
    public async Task<PrevisaoDeRecebimento> MesAsync(DateOnly hoje, decimal? meta, CancellationToken ct = default)
    {
        var inicio = new DateOnly(hoje.Year, hoje.Month, 1);
        var fim = inicio.AddMonths(1).AddDays(-1);

        // Leituras em FILA no mesmo DbContext (nunca Task.WhenAll sobre o mesmo repositório).
        var tabela = await precos.CatalogoAsync(somenteAtivos: true, ct);
        var codigos = (await repo.CodigosNoPeriodoAsync(inicio, fim, ct))
            .Where(c => c.Atendimento?.Paciente is not null
                        && c.Atendimento.EstornadoEm is null
                        && c.Status != StatusCodigo.NaoAplicavel)
            .ToList();

        var lancamentos = codigos.Count == 0
            ? []
            : await repo.LancamentosDeCodigosAsync(codigos.Select(c => c.Id).ToList(), ct);
        var porCodigo = lancamentos
            .Where(l => l.CodigoFaturamentoId is not null && l.Tipo == TipoLancamento.Entrada)
            .GroupBy(l => l.CodigoFaturamentoId!.Value)
            .ToDictionary(g => g.Key, g => g.ToList());

        var guias = codigos.Select(c =>
        {
            var doCodigo = porCodigo.GetValueOrDefault(c.Id) ?? [];
            var realizado = doCodigo.Where(l => l.Status == StatusLancamento.Realizado).Sum(l => l.Valor);
            var previstos = doCodigo.Where(l => l.Status == StatusLancamento.Previsto).ToList();
            var codigoConvenio = CodigoDoConvenio(c.Atendimento!.Paciente!);
            var preco = PrecoConvenioService.Escolher(tabela.Where(p => p.Ativo), codigoConvenio, c.Tipo, c.Atendimento.Data, c.Especialidade);
            return new GuiaNaPrevisao(
                c.Id, codigoConvenio, c.Baixado, realizado,
                previstos.Count == 0 ? null : previstos.Sum(l => l.Valor),
                previstos.Select(l => l.DataVencimento).Where(d => d is not null).DefaultIfEmpty(null).Min(),
                preco?.Valor,
                Eletro: c.Tipo == TipoCodigo.Eletroacupuntura);
        }).ToList();

        var agora = hoje.ToDateTime(TimeOnly.MinValue);
        var horarios = await repo.AgendamentosNoPeriodoParaLeituraAsync(agora, fim.ToDateTime(TimeOnly.MaxValue), ct);
        var agendados = horarios
            .Where(a => a.Status == StatusAgendamento.Agendado && !a.Particular && a.Paciente is not null)
            .Select(a => (Codigo: CodigoDoConvenio(a.Paciente!), Horario: a))
            .Where(x => !string.Equals(x.Codigo, ConvenioCadastro.CodigoParticular, StringComparison.OrdinalIgnoreCase)
                        && !string.Equals(x.Codigo, ConvenioCadastro.CodigoADefinir, StringComparison.OrdinalIgnoreCase))
            .Select(x => new AgendadoNaPrevisao(
                x.Codigo,
                PrecoConvenioService.Escolher(tabela.Where(p => p.Ativo), x.Codigo,
                    x.Horario.PrimeiroCodigo ?? TipoCodigo.Acupuntura, DateOnly.FromDateTime(x.Horario.DataHora))?.Valor))
            .ToList();

        // Pendência da Mesa: operadora com guia no mês e sem prazo de pagamento informado.
        var prazos = await parametros.PrazosDePagamentoAsync(ct);
        var semPrazo = guias.Select(g => g.ConvenioCodigo)
            .Where(c => !string.Equals(c, ConvenioCadastro.CodigoParticular, StringComparison.OrdinalIgnoreCase)
                        && !string.Equals(c, ConvenioCadastro.CodigoADefinir, StringComparison.OrdinalIgnoreCase)
                        && !prazos.ContainsKey(c))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Select(c => Clinica.Domain.Regras.CatalogoConvenios.NomeOuCodigo(c))
            .OrderBy(n => n, StringComparer.CurrentCultureIgnoreCase)
            .ToList();

        return PrevisaoDeRecebimentoDoMes.Montar(guias, agendados, meta) with { ConveniosSemPrazo = semPrazo };
    }

    private static string CodigoDoConvenio(Paciente p) => p.ConvenioCodigo ?? p.Convenio.ToString();
}

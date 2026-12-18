using Clinica.Application.Abstracoes;
using Clinica.Application.Modelos;
using Clinica.Domain;
using Clinica.Domain.Entities;
using Clinica.Domain.Regras;

namespace Clinica.Application.Servicos;

/// <summary>
/// As leituras e o registro da aba Demonstrativos (Gerente v2, Convênios, #108), pelo ATENDIMENTO: não
/// há baixa de guia nem lote no caminho. Leituras em FILA. O previsto de cada atendimento é o preço da
/// tabela do convênio (a mesma escolha da Previsão); a eletro só conta com o 2º código obtido, como lá.
/// O recebido é o pagamento do convênio registrado pelo mês (<see cref="PrevisaoDeRecebimentoService.PagamentosDoConvenioAsync"/>,
/// a fonte única) mais o que já tinha entrado ligado ao atendimento. A conta é de <see cref="DemonstrativosDoMes"/>.
/// </summary>
public sealed class DemonstrativosService(IClinicaRepositorio repo, PrecoConvenioService precos,
    PrevisaoDeRecebimentoService previsao, FinanceiroService financeiro)
{
    public async Task<IReadOnlyList<LinhaDoDemonstrativo>> MesAsync(DateOnly mes, CancellationToken ct = default)
    {
        var atendimentos = await AtendimentosDoMesAsync(mes, ct);
        var pagamentos = await previsao.PagamentosDoConvenioAsync(mes, ct);
        return DemonstrativosDoMes.Montar(atendimentos, pagamentos);
    }

    public async Task<IReadOnlyList<AtendimentoNoDemonstrativo>> AtendimentosDoMesAsync(DateOnly mes, CancellationToken ct = default)
    {
        var inicio = new DateOnly(mes.Year, mes.Month, 1);
        var fim = inicio.AddMonths(1).AddDays(-1);
        var tabela = (await precos.CatalogoAsync(somenteAtivos: true, ct)).Where(p => p.Ativo).ToList();
        var codigos = (await repo.CodigosNoPeriodoAsync(inicio, fim, ct))
            .Where(c => c.Atendimento?.Paciente is not null && c.Atendimento.EstornadoEm is null && c.Status != StatusCodigo.NaoAplicavel)
            .ToList();
        var lancamentos = codigos.Count == 0 ? [] : await repo.LancamentosDeCodigosAsync(codigos.Select(c => c.Id).ToList(), ct);
        var recebidoPorCodigo = lancamentos
            .Where(l => l.CodigoFaturamentoId is not null && l.Tipo == TipoLancamento.Entrada && l.Status == StatusLancamento.Realizado)
            .GroupBy(l => l.CodigoFaturamentoId!.Value)
            .ToDictionary(g => g.Key, g => g.Sum(l => l.Valor));

        var lista = new List<AtendimentoNoDemonstrativo>();
        foreach (var c in codigos)
        {
            var recebido = recebidoPorCodigo.GetValueOrDefault(c.Id);
            // A eletro é item próprio e só existe com o 2º código obtido (regra da Previsão, #15).
            if (c.Tipo == TipoCodigo.Eletroacupuntura && !c.Baixado && !c.CodigoObtido && recebido <= 0m) continue;
            var paciente = c.Atendimento!.Paciente!;
            var convenio = paciente.ConvenioCodigo ?? paciente.Convenio.ToString();
            if (string.Equals(convenio, ConvenioCadastro.CodigoParticular, StringComparison.OrdinalIgnoreCase)) continue;
            var preco = PrecoConvenioService.Escolher(tabela, convenio, c.Tipo, c.Atendimento.Data, c.Especialidade)?.Valor;
            lista.Add(new AtendimentoNoDemonstrativo(c.Id, convenio, paciente.Nome, c.Atendimento.Data,
                AtendimentoDoBalcaoNaTela.RotularTipo(c.Tipo), preco is > 0m ? preco : null, recebido));
        }
        return lista;
    }

    /// <summary>
    /// Registra o que o convênio pagou PELO MÊS de atendimento (o crédito na conta), sem guia: uma
    /// entrada realizada com o convênio, a competência no 1º dia do mês e a referência do pagamento.
    /// Recusa valor zerado, crédito no futuro e o particular.
    /// </summary>
    public Task<LancamentoFinanceiro> RegistrarPagamentoAsync(string convenioCodigo, DateOnly mes, DateOnly recebidoEm,
        decimal valor, string? referencia, string? operador, DateOnly hoje, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(convenioCodigo)
            || string.Equals(convenioCodigo, ConvenioCadastro.CodigoParticular, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Escolha o convênio que pagou.");
        if (valor <= 0m) throw new InvalidOperationException("Informe o valor que entrou na conta.");
        if (recebidoEm > hoje) throw new InvalidOperationException("A data do crédito está no futuro: registre quando o dinheiro entrar.");
        var competencia = new DateOnly(mes.Year, mes.Month, 1);
        var nome = CatalogoConvenios.NomeOuCodigo(convenioCodigo);
        var refe = string.IsNullOrWhiteSpace(referencia) ? null : referencia.Trim();
        return financeiro.LancarAsync(
            data: competencia,
            tipo: TipoLancamento.Entrada,
            descricao: $"{nome} — pagamento dos atendimentos de {competencia.ToString("MM/yyyy", System.Globalization.CultureInfo.InvariantCulture)}",
            valor: valor,
            status: StatusLancamento.Realizado,
            formaPagamento: FormaPagamento.Convenio,
            convenio: CatalogoConvenios.Familia(convenioCodigo),
            convenioCodigo: convenioCodigo,
            dataPagamento: recebidoEm,
            operador: operador,
            ct: ct,
            documentoReferencia: refe);
    }
}

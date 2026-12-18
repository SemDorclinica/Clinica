using Clinica.Application.Abstracoes;
using Clinica.Application.Modelos;
using Clinica.Domain;
using Clinica.Domain.Entities;

namespace Clinica.Application.Servicos;

/// <summary>
/// As leituras da aba Demonstrativos (Gerente v2, Convênios, #108). Só leitura, em FILA. As guias são as
/// do mês de ATENDIMENTO (o mesmo recorte da Previsão) que já têm baixa ou pagamento — guia sem número
/// ainda não está em demonstrativo nenhum. O recebido sai do MESMO lugar da Previsão: o lançamento de
/// entrada realizado ligado à guia. A conta é de <see cref="DemonstrativosDoMes"/>.
/// </summary>
public sealed class DemonstrativosService(IClinicaRepositorio repo, PrecoConvenioService precos)
{
    public async Task<IReadOnlyList<GuiaNoDemonstrativo>> GuiasDoMesAsync(DateOnly mes, CancellationToken ct = default)
    {
        var inicio = new DateOnly(mes.Year, mes.Month, 1);
        var fim = inicio.AddMonths(1).AddDays(-1);
        var tabela = (await precos.CatalogoAsync(somenteAtivos: true, ct)).Where(p => p.Ativo).ToList();
        var codigos = (await repo.CodigosNoPeriodoAsync(inicio, fim, ct))
            .Where(c => c.Atendimento?.Paciente is not null && c.Atendimento.EstornadoEm is null && c.Status != StatusCodigo.NaoAplicavel)
            .ToList();
        var lancamentos = codigos.Count == 0 ? [] : await repo.LancamentosDeCodigosAsync(codigos.Select(c => c.Id).ToList(), ct);
        var porCodigo = lancamentos
            .Where(l => l.CodigoFaturamentoId is not null && l.Tipo == TipoLancamento.Entrada && l.Status != StatusLancamento.Cancelado)
            .GroupBy(l => l.CodigoFaturamentoId!.Value)
            .ToDictionary(g => g.Key, g => g.ToList());

        // Os lotes do mês, um por vez (poucos por mês; nunca a lista de todos os lotes da clínica).
        var lotes = new Dictionary<int, LoteTiss>();
        foreach (var id in codigos.Where(c => c.LoteTissId is not null).Select(c => c.LoteTissId!.Value).Distinct())
            if (await repo.ObterLoteTissAsync(id, ct) is { } lote) lotes[id] = lote;

        var guias = new List<GuiaNoDemonstrativo>();
        foreach (var c in codigos)
        {
            var doCodigo = porCodigo.GetValueOrDefault(c.Id) ?? [];
            var recebido = doCodigo.Where(l => l.Status == StatusLancamento.Realizado).Sum(l => l.Valor);
            if (!c.Baixado && recebido <= 0m) continue;
            var paciente = c.Atendimento!.Paciente!;
            var convenio = paciente.ConvenioCodigo ?? paciente.Convenio.ToString();
            var preco = PrecoConvenioService.Escolher(tabela, convenio, c.Tipo, c.Atendimento.Data, c.Especialidade)?.Valor;
            var aLancar = doCodigo.Where(l => l.Status == StatusLancamento.Previsto).Sum(l => l.Valor);
            var previsto = preco is > 0m ? preco : aLancar > 0m ? aLancar + recebido : null;
            var lote = c.LoteTissId is { } lid ? lotes.GetValueOrDefault(lid) : null;
            var referencias = doCodigo.Where(l => l.Status == StatusLancamento.Realizado)
                .Select(l => l.DocumentoReferencia?.Trim()).OfType<string>().Where(r => r.Length > 0).Distinct().ToList();
            guias.Add(new GuiaNoDemonstrativo(
                c.Id, convenio, paciente.Nome, c.NumeroGuiaReal, c.Atendimento.Data, AtendimentoDoBalcaoNaTela.RotularTipo(c.Tipo),
                lote?.Id, lote?.Numero, lote?.DataEnvio, lote is { Status: not StatusLoteTiss.Gerado },
                previsto, recebido, referencias, c.GlosaEmAberto));
        }
        return guias;
    }
}

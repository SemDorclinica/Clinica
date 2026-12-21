using System.Globalization;
using System.Text.Json;
using Clinica.Application.Abstracoes;
using Clinica.Application.Modelos;
using Clinica.Domain;
using Clinica.Domain.Entities;
using Clinica.Domain.Regras;

namespace Clinica.Application.Servicos;

/// <summary>
/// Convênios › A receber (nova Gestão, 21/12/2026). Lê o mês e os onze anteriores de uma vez e guarda a DECISÃO sobre a
/// diferença (glosa ou perda). O pagamento continua entrando por <see cref="DemonstrativosService.RegistrarPagamentoAsync"/>,
/// e a leitura dos atendimentos é a dele: o número é o mesmo dos Demonstrativos, da Previsão e da Mesa.
///
/// A decisão não é lançamento de dinheiro: nada entrou nem saiu. Mora em Configuração, uma entrada por convênio e mês, com
/// evento próprio na Auditoria. Não muda o caixa, o resultado nem o repasse do profissional.
/// </summary>
public sealed class ConveniosAReceberService(IClinicaRepositorio repo, DemonstrativosService demonstrativos, ParametrosService parametros)
{
    public const string ChaveDasDiferencas = "DiferencasDosConveniosV1";
    public const string AcaoEncerrou = "DiferencaDoConvenioEncerrada";
    public const string AcaoReabriu = "DiferencaDoConvenioReaberta";
    public const int TamanhoDoMotivo = 200;

    public async Task<PainelDoAReceber> PainelAsync(DateOnly mes, DateOnly hoje, CancellationToken ct = default)
    {
        var doMes = ConveniosAReceberNaTela.Primeiro(mes);
        var inicio = doMes.AddMonths(1 - ConveniosAReceberNaTela.MesesLidos);
        var fim = doMes.AddMonths(1).AddDays(-1);
        // Leituras em FILA no mesmo DbContext.
        var atendimentos = await demonstrativos.AtendimentosDoPeriodoAsync(inicio, fim, ct);
        var pagamentos = (await repo.PagamentosDeConvenioPorCompetenciaAsync(inicio, fim, ct))
            .Where(PrevisaoDeRecebimentoService.EhPagamentoDoConvenio)
            .Select(l => new PagamentoDoConvenio(l.Id, l.ConvenioCodigo!, l.Data, l.DataPagamento, l.Valor, l.DocumentoReferencia, l.CriadoPor))
            .ToList();
        var prazos = await parametros.PrazosDePagamentoAsync(ct);
        var encerradas = await DiferencasAsync(ct);
        return ConveniosAReceberNaTela.Montar(doMes, hoje, atendimentos, pagamentos, prazos, encerradas);
    }

    /// <summary>Quem atendeu cada atendimento do mês, pelo horário mais recente ligado a ele (como na Previsão e no repasse).</summary>
    public async Task<IReadOnlyDictionary<int, string>> QuemAtendeuAsync(DateOnly mes, CancellationToken ct = default)
    {
        var inicio = ConveniosAReceberNaTela.Primeiro(mes);
        return (await repo.AgendamentosNoPeriodoParaLeituraAsync(
                inicio.ToDateTime(TimeOnly.MinValue), inicio.AddMonths(1).AddDays(-1).ToDateTime(TimeOnly.MaxValue), ct))
            .Select(h => (Id: h.AtendimentoId ?? h.AtendimentoSubstitutoId, Horario: h))
            .Where(x => x.Id is not null && x.Horario.Profissional is not null)
            .GroupBy(x => x.Id!.Value)
            .ToDictionary(g => g.Key, g => g.OrderByDescending(x => x.Horario.Id).First().Horario.Profissional!.Rotulo);
    }

    /// <summary>As decisões gravadas, por "convênio|ano-mês". JSON ilegível falha alto: engolir reabriria toda glosa calado.</summary>
    public async Task<IReadOnlyDictionary<string, DiferencaEncerrada>> DiferencasAsync(CancellationToken ct = default)
    {
        var json = await repo.ObterConfiguracaoAsync(ChaveDasDiferencas, ct);
        if (string.IsNullOrWhiteSpace(json)) return new Dictionary<string, DiferencaEncerrada>(StringComparer.OrdinalIgnoreCase);
        try
        {
            return new Dictionary<string, DiferencaEncerrada>(
                JsonSerializer.Deserialize<Dictionary<string, DiferencaEncerrada>>(json) ?? [], StringComparer.OrdinalIgnoreCase);
        }
        catch (JsonException ex)
        {
            throw new InvalidOperationException("As glosas marcadas não puderam ser lidas. Avise o suporte antes de marcar outra.", ex);
        }
    }

    /// <summary>
    /// Tira do a receber o que o convênio não vai pagar daquele mês. O valor é o que está em aberto AGORA, relido aqui: a tela
    /// pode estar velha. O que a decisão anterior já tinha baixado continua somado.
    /// </summary>
    public async Task<DiferencaEncerrada> EncerrarAsync(string convenio, DateOnly mes, DestinoDaDiferenca destino, string motivo,
        DateOnly hoje, string? operador, CancellationToken ct = default)
    {
        SessaoUsuario.Atual.Exigir(Permissao.EditarFinanceiro, "marcar a diferença do convênio");
        motivo = motivo?.Trim() ?? "";
        if (motivo.Length == 0) throw new InvalidOperationException("Escreva o motivo.");
        if (motivo.Length > TamanhoDoMotivo) throw new InvalidOperationException($"O motivo tem no máximo {TamanhoDoMotivo} letras.");
        var chave = ConveniosAReceberNaTela.ChaveDe(convenio, mes);
        var linha = (await PainelAsync(mes, hoje, ct)).DoMes.FirstOrDefault(l => string.Equals(l.Chave, chave, StringComparison.OrdinalIgnoreCase));
        if (linha is null || linha.Aberto <= 0m) throw new InvalidOperationException("Não há diferença em aberto neste mês. Atualize a tela.");
        if (!linha.PodeDecidir) throw new InvalidOperationException("O convênio ainda está no prazo e não pagou nada: não há diferença a decidir.");

        var decisao = new DiferencaEncerrada(destino, linha.Aberto + linha.Baixado, motivo, HoraDaClinica.Agora(), Quem(operador));
        var todas = Copia(await DiferencasAsync(ct));
        todas[chave] = decisao;
        await GravarAsync(todas, AcaoEncerrou,
            $"{decisao.Rotulo} de {Dinheiro(linha.Aberto)} · {linha.Convenio} · {Mes(mes)} · {motivo}", operador, ct);
        return decisao;
    }

    /// <summary>Desfaz a decisão: a diferença volta para o a receber.</summary>
    public async Task ReabrirAsync(string convenio, DateOnly mes, string? operador, CancellationToken ct = default)
    {
        SessaoUsuario.Atual.Exigir(Permissao.EditarFinanceiro, "reabrir a diferença do convênio");
        var todas = Copia(await DiferencasAsync(ct));
        if (!todas.Remove(ConveniosAReceberNaTela.ChaveDe(convenio, mes), out var antes))
            throw new InvalidOperationException("Esta diferença já está em aberto. Atualize a tela.");
        await GravarAsync(todas, AcaoReabriu,
            $"{antes.Rotulo} de {Dinheiro(antes.Valor)} desfeita · {CatalogoConvenios.NomeOuCodigo(convenio)} · {Mes(mes)}", operador, ct);
    }

    private async Task GravarAsync(Dictionary<string, DiferencaEncerrada> todas, string acao, string detalhe, string? operador, CancellationToken ct)
    {
        await repo.SalvarConfiguracaoAsync(ChaveDasDiferencas, JsonSerializer.Serialize(todas), ct);
        // A decisão e a linha da trilha no mesmo SaveChanges.
        await repo.RegistrarAuditoriaAsync(new EventoAuditoria { Operador = Quem(operador), Acao = acao, Detalhe = detalhe }, ct);
        await repo.SalvarAsync(ct);
    }

    private static Dictionary<string, DiferencaEncerrada> Copia(IReadOnlyDictionary<string, DiferencaEncerrada> d) => new(d, StringComparer.OrdinalIgnoreCase);
    private static string Quem(string? operador) => string.IsNullOrWhiteSpace(operador) ? "?" : operador;
    private static string Dinheiro(decimal v) => v.ToString("C2", CultureInfo.GetCultureInfo("pt-BR"));
    private static string Mes(DateOnly mes) => mes.ToString("MM/yyyy", CultureInfo.InvariantCulture);
}

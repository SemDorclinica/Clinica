using System.Globalization;
using Clinica.Application.Abstracoes;
using Clinica.Application.Modelos;
using Clinica.Domain;
using Clinica.Domain.Entities;

namespace Clinica.Application.Servicos;

/// <summary>Para onde o "Ver" de uma pendência leva.</summary>
public enum OndeResolver { CartaoAqui, Contas, Lancamentos }

/// <summary>Um item do "Antes de fechar": está certo, ou o que falta e onde resolver. Avisa, não trava.</summary>
public sealed record ItemDaConferencia(string Titulo, string Detalhe, bool Ok, OndeResolver Onde);

/// <summary>O mês na aba Conferir: os números de agora, a conferência e, se já foi fechado, o fechamento que vale.</summary>
public sealed record PreparoDoFechamento(NumerosDoMes Numeros, IReadOnlyList<ItemDaConferencia> Itens, FechamentoDoMes? Vigente, bool MesTerminou,
    IReadOnlyList<GlosaDoConvenioNoMes> Glosas)
{
    public bool PodeFechar => Vigente is null && MesTerminou;
    public int Pendencias => Itens.Count(i => !i.Ok);

    /// <summary>
    /// O mês fechado cujos números já não são os da fotografia: o atendimento lançado com data antiga gera a entrada dele
    /// mesmo assim (barrar o atendimento seria pior), e quem fechou precisa ver.
    /// </summary>
    public string? MudouDepois => Vigente is { } v && (v.Entrou != Numeros.Entrou || v.Saiu != Numeros.Saiu)
        ? $"Mudou depois de fechado: entrou {DinheiroDaClinica.Reais(v.Entrou)} no fechamento e {DinheiroDaClinica.Reais(Numeros.Entrou)} agora; "
          + $"saiu {DinheiroDaClinica.Reais(v.Saiu)} e {DinheiroDaClinica.Reais(Numeros.Saiu)} agora."
        : null;
}

/// <summary>
/// "Fechar o mês" (Contas a pagar/receber › Conferir, dez/2026): confere, fotografa os números e trava. No mês fechado,
/// nenhum pagamento ou recebimento com data nele é criado, trocado ou cancelado; para corrigir, reabre-se com motivo. O que
/// o mês ainda deve (contas a receber, convênio) continua podendo ser pago: o pagamento tem a data de quando acontece.
/// </summary>
public sealed class FechamentoDoMesService(IClinicaRepositorio repo, ResumoDoDinheiro resumo)
{
    private static readonly CultureInfo PtBr = CultureInfo.GetCultureInfo("pt-BR");

    private static string Quem(string? operador) => string.IsNullOrWhiteSpace(operador) ? "?" : operador;

    /// <summary>A trava, chamada por quem grava dinheiro realizado.</summary>
    public static async Task ExigirMesAbertoAsync(IClinicaRepositorio repo, DateOnly dia, CancellationToken ct = default)
    {
        if (await repo.FechamentoVigenteDoMesAsync(Primeiro(dia), ct) is not null)
            throw new InvalidOperationException(RecusaMesFechado(dia, SessaoUsuario.Atual.Pode(Permissao.EditarFinanceiro)));
    }

    /// <summary>Quem pode reabrir recebe o caminho; quem não pode, o que fazer no lugar.</summary>
    public static string RecusaMesFechado(DateOnly dia, bool podeReabrir)
    {
        var mes = DinheiroDaClinica.MesPorExtenso(Primeiro(dia));
        return podeReabrir
            ? $"{mes} já foi fechado. Use uma data de um mês aberto ou reabra o mês em Contas a pagar/receber › Conferir."
            : $"{mes} já foi fechado. Use uma data de um mês aberto ou peça à gestão para reabrir o mês.";
    }

    public async Task<PreparoDoFechamento> PrepararAsync(DateOnly mes, DateOnly hoje, CancellationToken ct = default)
    {
        var inicio = Primeiro(mes);
        var numeros = await resumo.DoMesAsync(inicio, hoje, ct);
        var vigente = await repo.FechamentoVigenteDoMesAsync(inicio, ct);
        return new PreparoDoFechamento(numeros, Conferencia(numeros), vigente, inicio.AddMonths(1) <= hoje,
            await repo.GlosasDoConvenioAsync(inicio, inicio, ct));
    }

    public Task<FechamentoDoMes> FecharAsync(DateOnly mes, DateOnly hoje, string? operador, CancellationToken ct = default)
        => repo.ExecutarGestaoAtomicaAsync(async () =>
        {
            var preparo = await PrepararAsync(mes, hoje, ct);
            var nome = DinheiroDaClinica.MesPorExtenso(preparo.Numeros.Mes);
            if (preparo.Vigente is not null) throw new InvalidOperationException($"{nome} já está fechado.");
            if (!preparo.MesTerminou) throw new InvalidOperationException($"{nome} ainda não terminou. Feche a partir do dia 1º do mês seguinte.");

            var n = preparo.Numeros;
            var pendencias = string.Join("; ", preparo.Itens.Where(i => !i.Ok).Select(i => $"{i.Titulo}: {i.Detalhe}"));
            var fechamento = new FechamentoDoMes
            {
                Mes = n.Mes, Entrou = n.Entrou, Saiu = n.Saiu, TaxasDoCartao = n.TaxasDoCartao, Glosas = n.Glosas, AReceber = n.AReceber,
                Pendencias = pendencias.Length == 0 ? null : pendencias, FechadoPor = operador
            };
            await repo.AdicionarFechamentoDoMesAsync(fechamento, ct);
            await repo.RegistrarAuditoriaAsync(new EventoAuditoria
            {
                Acao = "MesFechado",
                Detalhe = $"{nome}: entrou {DinheiroDaClinica.Reais(n.Entrou)}, saiu {DinheiroDaClinica.Reais(n.Saiu)}"
                          + (pendencias.Length == 0 ? "." : $". Fechado com pendências: {pendencias}."),
                Operador = Quem(operador)
            }, ct);
            await repo.SalvarAsync(ct);
            return fechamento;
        }, ct);

    public Task<FechamentoDoMes> ReabrirAsync(DateOnly mes, string motivo, string? operador, CancellationToken ct = default)
        => repo.ExecutarGestaoAtomicaAsync(async () =>
        {
            if (string.IsNullOrWhiteSpace(motivo)) throw new InvalidOperationException("Diga por que o mês está sendo reaberto.");
            if (motivo.Trim().Length > 500) throw new InvalidOperationException("O motivo tem no máximo 500 letras.");
            var nome = DinheiroDaClinica.MesPorExtenso(Primeiro(mes));
            var vigente = await repo.FechamentoVigenteDoMesAsync(Primeiro(mes), ct)
                ?? throw new InvalidOperationException($"{nome} não está fechado.");
            vigente.ReabertoEm = DateTime.Now;
            vigente.ReabertoPor = operador;
            vigente.MotivoReabertura = motivo.Trim();
            await repo.RegistrarAuditoriaAsync(new EventoAuditoria
            {
                Acao = "MesReaberto", Detalhe = $"{nome}. Motivo: {motivo.Trim()}", Operador = Quem(operador)
            }, ct);
            await repo.SalvarAsync(ct);
            return vigente;
        }, ct);

    /// <summary>Todos os fechamentos, do mais novo para o mais antigo, inclusive os reabertos.</summary>
    public Task<IReadOnlyList<FechamentoDoMes>> HistoricoAsync(CancellationToken ct = default) => repo.FechamentosDoMesAsync(ct);

    /// <summary>
    /// "Não vai pagar": aceita a diferença do convênio naquele mês. Não passa do que falta e exige motivo. Não mexe em
    /// atendimento, pagamento nem repasse.
    /// </summary>
    public Task<GlosaDoConvenioNoMes> MarcarGlosaAsync(string convenioCodigo, DateOnly mes, decimal valor, string motivo,
        string? operador, DateOnly hoje, CancellationToken ct = default)
        => repo.ExecutarGestaoAtomicaAsync(async () =>
        {
            SessaoUsuario.Atual.Exigir(Permissao.EditarFinanceiro, "marcar a glosa do convênio");
            if (string.IsNullOrWhiteSpace(motivo)) throw new InvalidOperationException("Diga o motivo da glosa.");
            if (motivo.Trim().Length > 300) throw new InvalidOperationException("O motivo da glosa tem no máximo 300 letras.");
            if (valor <= 0m) throw new InvalidOperationException("Informe o valor que o convênio não vai pagar.");
            valor = Math.Round(valor, 2, MidpointRounding.AwayFromZero);
            var aberto = await resumo.ConvenioEmAbertoAsync(convenioCodigo, mes, hoje, ct)
                ?? throw new InvalidOperationException("Este convênio não tem mais diferença em aberto neste mês. Atualize a tela.");
            if (valor > aberto.Falta)
                throw new InvalidOperationException($"A glosa não pode passar do que falta: {DinheiroDaClinica.Reais(aberto.Falta)}.");
            var glosa = new GlosaDoConvenioNoMes
            {
                ConvenioCodigo = aberto.Convenio!.Codigo, Mes = Primeiro(mes), Valor = valor, Motivo = motivo.Trim(), CriadaPor = operador
            };
            await repo.AdicionarGlosaDoConvenioAsync(glosa, ct);
            await repo.RegistrarAuditoriaAsync(new EventoAuditoria
            {
                Acao = "GlosaDoConvenioMarcada",
                Detalhe = $"{aberto.Quem}, {DinheiroDaClinica.MesPorExtenso(glosa.Mes)}: {DinheiroDaClinica.Reais(valor)}. Motivo: {glosa.Motivo}",
                Operador = Quem(operador)
            }, ct);
            await repo.SalvarAsync(ct);
            return glosa;
        }, ct);

    public Task DesfazerGlosaAsync(int id, string? operador, CancellationToken ct = default)
        => repo.ExecutarGestaoAtomicaAsync(async () =>
        {
            SessaoUsuario.Atual.Exigir(Permissao.EditarFinanceiro, "desfazer a glosa do convênio");
            var glosa = await repo.ObterGlosaDoConvenioAsync(id, ct) ?? throw new InvalidOperationException("Glosa não encontrada.");
            if (glosa.DesfeitaEm is not null) return glosa;
            glosa.DesfeitaEm = DateTime.Now;
            glosa.DesfeitaPor = operador;
            await repo.RegistrarAuditoriaAsync(new EventoAuditoria
            {
                Acao = "GlosaDoConvenioDesfeita",
                Detalhe = $"{Clinica.Domain.Regras.CatalogoConvenios.NomeOuCodigo(glosa.ConvenioCodigo)}, {DinheiroDaClinica.MesPorExtenso(glosa.Mes)}: "
                          + $"{DinheiroDaClinica.Reais(glosa.Valor)} voltou para o que falta receber.",
                Operador = Quem(operador)
            }, ct);
            await repo.SalvarAsync(ct);
            return glosa;
        }, ct);

    /// <summary>O "Antes de fechar", puro: quatro perguntas, sempre as mesmas, com o que falta em cada uma.</summary>
    public static IReadOnlyList<ItemDaConferencia> Conferencia(NumerosDoMes n)
    {
        string Quantos(int q, string um, string varios) => q == 1 ? $"1 {um}" : $"{q.ToString(PtBr)} {varios}";
        return
        [
            new("Cartão", n.DepositosSemConfirmar == 0 ? "Todos os depósitos foram confirmados"
                : $"{Quantos(n.DepositosSemConfirmar, "depósito", "depósitos")} sem confirmar, {DinheiroDaClinica.Reais(n.ValorDosDepositos)}",
                n.DepositosSemConfirmar == 0, OndeResolver.CartaoAqui),
            new("Convênios", n.ConveniosEmAberto == 0 ? "Nada em aberto dos atendimentos do mês"
                : $"{Quantos(n.ConveniosEmAberto, "convênio", "convênios")} em aberto, {DinheiroDaClinica.Reais(n.ValorDosConvenios)}",
                n.ConveniosEmAberto == 0, OndeResolver.Contas),
            new("Contas a pagar", n.ContasAPagarVencidas == 0 ? "Nenhuma conta vencida sem pagamento"
                : $"{Quantos(n.ContasAPagarVencidas, "conta vencida", "contas vencidas")} sem pagamento, {DinheiroDaClinica.Reais(n.ValorAPagar)}",
                n.ContasAPagarVencidas == 0, OndeResolver.Contas),
            new("Categorias", n.SemCategoria == 0 ? "Todos os lançamentos têm categoria"
                : $"{Quantos(n.SemCategoria, "lançamento", "lançamentos")} sem categoria",
                n.SemCategoria == 0, OndeResolver.Lancamentos)
        ];
    }

    private static DateOnly Primeiro(DateOnly d) => new(d.Year, d.Month, 1);
}

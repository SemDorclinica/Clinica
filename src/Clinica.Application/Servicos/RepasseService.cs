using Clinica.Application.Abstracoes;
using Clinica.Domain;
using Clinica.Domain.Entities;
using Clinica.Domain.Regras;

namespace Clinica.Application.Servicos;

/// <summary>O que um profissional produziu no período e quanto disso é repasse dele.</summary>
public sealed record RepasseCalculado(
    int ProfissionalId,
    string Profissional,
    int Atendimentos,
    decimal ReceitaVinculada,
    decimal Valor,
    string RegraDescricao,
    bool TemRegra,
    bool JaApurado)
{
    /// <summary>Sem regra cadastrada não há repasse a pagar — e a tela precisa dizer isso.</summary>
    public string Situacao => !TemRegra
        ? "Sem regra de repasse cadastrada"
        : JaApurado
            ? "Já apurado neste período"
            : "A apurar";
}

/// <summary>
/// Repasse por profissional — a metade que faltava da feature 09.
///
/// Duas coisas que não são óbvias:
///
/// 1. <b>Quem atendeu vem do AGENDAMENTO.</b> O atendimento não guarda profissional (e
///    não vai guardar: é entidade do faturamento congelado). O agendamento guarda os
///    dois — profissional e o atendimento que ele gerou —, e é por essa ponte que a
///    produção de cada um é apurada.
/// 2. <b>Convênio: a base é o ATENDIDO a preço de tabela</b> (#15 v2) — ver a apuração abaixo.
///    <b>Particular e o resto: a receita considerada é a que ENTROU.</b> Repasse sobre o que foi faturado e
///    não recebido faria a clínica pagar por dinheiro que não tem. Só entram lançamentos
///    de entrada não cancelados ligados àqueles atendimentos.
/// </summary>
public sealed class RepasseService
{
    private readonly IClinicaRepositorio _repo;

    public RepasseService(IClinicaRepositorio repo) => _repo = repo;

    // ==================== Regras ====================

    public Task<IReadOnlyList<RegraRepasse>> RegrasAsync(
        int? profissionalId = null, CancellationToken ct = default)
        => _repo.RegrasRepasseAsync(profissionalId, ct);

    public async Task<RegraRepasse> SalvarRegraAsync(
        RegraRepasse dados, string? operador = null, CancellationToken ct = default)
    {
        if (await _repo.ObterProfissionalAsync(dados.ProfissionalId, ct) is null)
            throw new InvalidOperationException("Profissional não encontrado.");

        if (dados.Base == BaseRepasse.PercentualDaReceita)
        {
            if (dados.Percentual is not { } percentual || percentual <= 0 || percentual > 100)
                throw new InvalidOperationException("O percentual do repasse vai de 0 a 100.");
        }
        else if (dados.ValorPorAtendimento is not { } valor || valor <= 0)
        {
            throw new InvalidOperationException("Informe o valor por atendimento.");
        }

        if (dados.VigenteDe is { } de && dados.VigenteAte is { } ate && ate < de)
            throw new InvalidOperationException("O fim da vigência é anterior ao início.");

        if (dados.TipoGuia is { } tipoGuia && !Enum.IsDefined(tipoGuia))
            throw new InvalidOperationException("Tipo de guia inválido.");

        // D82 (homologação do PR 108): o atalho "Cadastrar regra" gravava o TEXTO "_preConvenio" como
        // convênio, e a regra não alcançava sessão nenhuma. Regra que paga tem convênio do cadastro, com
        // o código como o cadastro o escreve. A desativada passa: é assim que a regra errada sai de cena.
        // O particular do repasse vale sempre: é o código de toda sessão particular (DoMesAsync), mesmo
        // onde o particular do cadastro foi criado à mão com outro código.
        var convenioCodigo = Limpar(dados.ConvenioCodigo);
        if (dados.Ativa && convenioCodigo is not null)
            convenioCodigo = (await new ConvenioCatalogoService(_repo).BuscarAsync(convenioCodigo, ct))?.Codigo
                ?? (string.Equals(convenioCodigo, RegraDoRepasse.CodigoParticular, StringComparison.OrdinalIgnoreCase)
                    ? RegraDoRepasse.CodigoParticular : null)
                ?? throw new InvalidOperationException(
                    $"O convênio \"{convenioCodigo}\" não está no cadastro de convênios. Escolha um convênio da lista ou \"Todos os convênios\".");

        // A31 (homologação 11/12/2026): a MESMA regra (médico, convênio, tipo, modalidade) com
        // outro valor e vigência sobreposta gravava sem aviso, e o fechamento escolhia uma das
        // duas. Mudar o valor a partir de uma data é o Reajuste, que encerra a anterior.
        if (dados.Ativa)
        {
            var igual = (await _repo.RegrasRepasseAsync(dados.ProfissionalId, ct)).FirstOrDefault(r =>
                r.Id != dados.Id && r.Ativa
                && string.Equals(Limpar(r.ConvenioCodigo), convenioCodigo, StringComparison.OrdinalIgnoreCase)
                && string.Equals(Limpar(r.ModalidadeCodigo), Limpar(dados.ModalidadeCodigo), StringComparison.OrdinalIgnoreCase)
                && r.TipoGuia == dados.TipoGuia
                && (r.VigenteDe ?? DateOnly.MinValue) <= (dados.VigenteAte ?? DateOnly.MaxValue)
                && (dados.VigenteDe ?? DateOnly.MinValue) <= (r.VigenteAte ?? DateOnly.MaxValue));
            if (igual is not null)
                throw new InvalidOperationException(
                    $"Já existe uma regra igual valendo nesse período ({igual.Descricao}). "
                    + "Para mudar o valor a partir de uma data, use \"Reajuste\" nessa regra: ele encerra a anterior na véspera.");
        }

        var destino = dados.Id == 0 ? null : await _repo.ObterRegraRepasseAsync(dados.Id, ct);
        // O que a regra dizia ANTES, para a trilha: "quem mudou a Amil de 65 para 70?".
        var antes = destino is null ? null : Retrato(destino);
        var estavaAtiva = destino?.Ativa;
        if (destino is null)
        {
            destino = new RegraRepasse { CriadoEm = DateTime.Now, CriadoPor = operador };
            await _repo.AdicionarRegraRepasseAsync(destino, ct);
        }

        destino.ProfissionalId = dados.ProfissionalId;
        destino.Base = dados.Base;
        destino.Percentual = dados.Base == BaseRepasse.PercentualDaReceita ? dados.Percentual : null;
        destino.ValorPorAtendimento =
            dados.Base == BaseRepasse.ValorPorAtendimento ? dados.ValorPorAtendimento : null;
        destino.ModalidadeCodigo = Limpar(dados.ModalidadeCodigo);
        destino.ConvenioCodigo = convenioCodigo;
        // Lugar 3 do CLAUDE.md: a cópia é campo a campo, e o que não estiver aqui é apagado
        // na primeira EDIÇÃO (a criação funciona, o que esconde o defeito).
        destino.TipoGuia = dados.TipoGuia;
        destino.VigenteDe = dados.VigenteDe;
        destino.VigenteAte = dados.VigenteAte;
        destino.Ativa = dados.Ativa;
        destino.Observacoes = Limpar(dados.Observacoes);

        // Mudança de valor de repasse é dinheiro: vai à trilha no MESMO SaveChanges.
        var depois = Retrato(destino);
        if (antes != depois)
            await _repo.RegistrarAuditoriaAsync(new EventoAuditoria
            {
                Operador = string.IsNullOrWhiteSpace(operador) ? "?" : operador.Trim(),
                Acao = antes is null ? "RegraRepasseCriada"
                    : estavaAtiva == true && !destino.Ativa ? "RegraRepasseDesativada"
                    : "RegraRepasseAlterada",
                Detalhe = Cortar(antes is null ? depois : $"{antes} → {depois}", 1000)
            }, ct);

        await _repo.SalvarAsync(ct);
        return destino;
    }

    /// <summary>
    /// Exclui uma regra que nunca pagou ninguém. Regra que já está num fechamento de repasse
    /// vivo é RECUSADA: ela é a procedência daquele valor — desative-a em vez de excluir.
    /// </summary>
    public Task ExcluirRegraAsync(int regraId, CancellationToken ct = default)
        => ExcluirRegraAsync(regraId, null, ct);

    /// <inheritdoc cref="ExcluirRegraAsync(int, CancellationToken)"/>
    public async Task ExcluirRegraAsync(int regraId, string? operador, CancellationToken ct = default)
    {
        var regra = await _repo.ObterRegraRepasseAsync(regraId, ct);
        if (regra is null) return;

        if (await _repo.RegraRepasseEmUsoAsync(regraId, ct))
            throw new InvalidOperationException(
                "Esta regra já foi usada num fechamento de repasse e não pode ser excluída — "
                + "desative-a (ou reajuste o valor a partir de uma data) para ela parar de valer.");

        await _repo.RegistrarAuditoriaAsync(new EventoAuditoria
        {
            Operador = string.IsNullOrWhiteSpace(operador) ? "?" : operador.Trim(),
            Acao = "RegraRepasseExcluida",
            Detalhe = Cortar(Retrato(regra), 1000)
        }, ct);
        await _repo.RemoverRegraRepasseAsync(regraId, ct);
        await _repo.SalvarAsync(ct);
    }

    /// <summary>
    /// REAJUSTA o valor (ou o percentual) de uma regra a partir de uma data, sem reescrever o
    /// passado (nov/2026, pedido do dono: o gerente configura os valores do repasse).
    ///
    /// Num ÚNICO SaveChanges: a regra antiga termina na véspera de <paramref name="aPartirDe"/>
    /// e nasce uma nova, idêntica nos filtros (profissional, convênio, tipo de guia, modalidade,
    /// base), com o valor novo e a vigência que a antiga tinha pela frente. Como a regra do
    /// repasse é a da DATA DO ATENDIMENTO, quem atendeu antes continua recebendo o valor
    /// antigo, mesmo que a guia seja paga depois — e o que já foi fechado nem é relido (o item
    /// guarda o valor congelado).
    /// </summary>
    public async Task<RegraRepasse> ReajustarRegraAsync(
        int regraId, decimal? novoValorPorAtendimento, decimal? novoPercentual,
        DateOnly aPartirDe, string? operador, CancellationToken ct = default)
    {
        var antiga = await _repo.ObterRegraRepasseAsync(regraId, ct);
        if (antiga is null || !antiga.Ativa)
            throw new InvalidOperationException("Regra de repasse não encontrada ou desativada.");

        if (antiga.VigenteDe is { } de && aPartirDe <= de)
            throw new InvalidOperationException(
                $"A regra já começa em {de:dd/MM/yyyy}. Para mudar o valor desde o início, edite a regra; "
                + "o reajuste vale a partir de uma data posterior.");

        if (antiga.VigenteAte is { } ate && aPartirDe > ate)
            throw new InvalidOperationException(
                $"A regra termina em {ate:dd/MM/yyyy}; a data do reajuste está fora da vigência dela.");

        decimal? valor = null, percentual = null;
        if (antiga.Base == BaseRepasse.ValorPorAtendimento)
        {
            if (novoValorPorAtendimento is not { } v || v <= 0 || decimal.Round(v, 2) != v)
                throw new InvalidOperationException("Informe o novo valor por atendimento, em reais e centavos.");
            valor = v;
        }
        else
        {
            if (novoPercentual is not { } p || p <= 0 || p > 100)
                throw new InvalidOperationException("O novo percentual do repasse vai de 0 a 100.");
            percentual = p;
        }

        var nova = new RegraRepasse
        {
            ProfissionalId = antiga.ProfissionalId,
            Base = antiga.Base,
            Percentual = percentual,
            ValorPorAtendimento = valor,
            ModalidadeCodigo = antiga.ModalidadeCodigo,
            ConvenioCodigo = antiga.ConvenioCodigo,
            TipoGuia = antiga.TipoGuia,
            VigenteDe = aPartirDe,
            VigenteAte = antiga.VigenteAte,
            Ativa = true,
            Observacoes = antiga.Observacoes,
            CriadoEm = DateTime.Now,
            CriadoPor = operador
        };
        var descricaoAntiga = antiga.Descricao;
        antiga.VigenteAte = aPartirDe.AddDays(-1);
        await _repo.AdicionarRegraRepasseAsync(nova, ct);

        await _repo.RegistrarAuditoriaAsync(new EventoAuditoria
        {
            Operador = string.IsNullOrWhiteSpace(operador) ? "?" : operador.Trim(),
            Acao = "RegraRepasseReajustada",
            Detalhe = Cortar($"{Filtros(antiga)}: {descricaoAntiga} → {nova.Descricao} "
                             + $"a partir de {aPartirDe:dd/MM/yyyy}", 1000)
        }, ct);

        await _repo.SalvarAsync(ct);
        return nova;
    }

    /// <summary>A regra em uma linha, para a trilha (pt-BR fixo, como a Descricao).</summary>
    private static string Retrato(RegraRepasse r)
        => $"{Filtros(r)}: {r.Descricao}, vigência "
           + $"{(r.VigenteDe is { } de ? de.ToString("dd/MM/yyyy", System.Globalization.CultureInfo.InvariantCulture) : "sempre")}"
           + $"{(r.VigenteAte is { } ate ? " a " + ate.ToString("dd/MM/yyyy", System.Globalization.CultureInfo.InvariantCulture) : string.Empty)}"
           + (r.Ativa ? ", ativa" : ", desativada");

    private static string Filtros(RegraRepasse r)
        => $"profissional {r.ProfissionalId}"
           + (r.ConvenioCodigo is { } c ? $" · convênio {c}" : string.Empty)
           + (r.TipoGuia is { } t ? $" · {RotulosEnum.De(t)}" : string.Empty)
           + (r.ModalidadeCodigo is { } m ? $" · modalidade {m}" : string.Empty);

    private static string? Cortar(string? texto, int maximo)
        => texto is null ? null : texto.Length <= maximo ? texto : texto[..maximo];

    // ==================== Apuração ====================

    /// <summary>
    /// Calcula, sem gravar nada, quanto cada profissional tem a receber no período.
    /// Profissional sem regra aparece na lista com valor zero e a situação dizendo o
    /// porquê — sumir com ele esconderia justamente o cadastro que falta fazer.
    /// </summary>
    public async Task<IReadOnlyList<RepasseCalculado>> CalcularAsync(
        DateOnly inicio, DateOnly fim, CancellationToken ct = default)
    {
        if (fim < inicio) throw new InvalidOperationException("O fim do período é anterior ao início.");

        var agendamentos = await _repo.AgendamentosComAtendimentoAsync(inicio, fim, ct);
        var atendimentoIds = agendamentos
            .Where(a => a.AtendimentoId is not null)
            .Select(a => a.AtendimentoId!.Value)
            .Distinct()
            .ToList();

        var lancamentos = await _repo.LancamentosDosAtendimentosAsync(atendimentoIds, ct);
        var receitaPorAtendimento = lancamentos
            // Só o que ENTROU (set/2026): a sessão particular que "fica a receber" é uma
            // entrada PREVISTA ligada ao atendimento, e repassar sobre ela pagaria o
            // profissional por dinheiro que o paciente ainda não trouxe.
            .Where(l => l.Tipo == TipoLancamento.Entrada && l.Status == StatusLancamento.Realizado
                        && l.AtendimentoId is not null)
            .GroupBy(l => l.AtendimentoId!.Value)
            .ToDictionary(g => g.Key, g => g.Sum(l => l.Valor));

        // O repasse de CONVÊNIO sai do ATENDIDO, não do recebido (#15, v2, 17/12/2026): o recebimento do convênio
        // chega semanas depois e nunca foi lançado por sessão, então a base pelo lançamento dava zero. Cada
        // sessão vira seus itens (um por código válido, ao preço de tabela do convênio na data do atendimento) e
        // a conta é a de RepasseDaSessaoComEletro: a eletro conta pelo atendimento (18/12/2026). Sessão sem item com
        // preço (particular, convênio sem tabela) segue pelo lançamento que ENTROU, como sempre.
        var emitidos = atendimentoIds.Count == 0
            ? []
            : (await _repo.CodigosNoPeriodoParaLeituraAsync(inicio, fim, ct))
                // Código "não aplicável" fica fora da base. A NÃO CONFORMIDADE conta: é problema da guia, o
                // atendimento aconteceu (18/12/2026) — a mesma base da Produção pela tabela.
                .Where(c => atendimentoIds.Contains(c.AtendimentoId) && c.Atendimento?.EstornadoEm is null
                            && c.Status != StatusCodigo.NaoAplicavel)
                .ToList();
        var tabela = emitidos.Count == 0
            ? []
            : (await _repo.PrecosConvenioAsync(true, ct)).Where(p => p.Ativo).ToList();
        var itensPorAtendimento = new Dictionary<int, List<ItemDaSessao>>();
        foreach (var c in emitidos)
        {
            var paciente = c.Atendimento?.Paciente;
            if (paciente is null) continue;
            var preco = PrecoConvenioService.Escolher(
                tabela, paciente.ConvenioCodigo ?? paciente.Convenio.ToString(), c.Tipo, c.Atendimento!.Data, c.Especialidade);
            if (preco is null || preco.Valor <= 0m) continue; // sem preço: "a apurar", fora da base
            if (!itensPorAtendimento.TryGetValue(c.AtendimentoId, out var itens))
                itensPorAtendimento[c.AtendimentoId] = itens = [];
            itens.Add(new ItemDaSessao(c.Tipo, preco.Valor));
        }

        var regras = await _repo.RegrasRepasseAsync(null, ct);
        var apurados = await _repo.RepassesApuradosAsync(null, ct);

        var resultado = new List<RepasseCalculado>();

        foreach (var grupo in agendamentos.GroupBy(a => a.ProfissionalId!.Value))
        {
            var profissional = grupo.First().Profissional;
            var regra = EscolherRegra(regras, grupo.Key, fim);

            var doProfissional = regra is null
                ? grupo.ToList()
                : grupo.Where(a => AtendeAoFiltro(regra, a)).ToList();

            // Sessões com itens de tabela (convênio) à parte das que seguem pelo lançamento (particular etc.).
            var comItens = doProfissional
                .Where(a => a.AtendimentoId is { } id && itensPorAtendimento.ContainsKey(id))
                .GroupBy(a => a.AtendimentoId!.Value)
                .Select(g => itensPorAtendimento[g.Key])
                .ToList();
            var porLancamento = doProfissional
                .Where(a => a.AtendimentoId is not null && !itensPorAtendimento.ContainsKey(a.AtendimentoId.Value))
                .Sum(a => receitaPorAtendimento.TryGetValue(a.AtendimentoId!.Value, out var v) ? v : 0m);
            var receita = porLancamento
                + comItens.Sum(itens => itens.Sum(i => i.Valor));

            var valor = regra is null
                ? 0m
                : regra.Base == BaseRepasse.PercentualDaReceita
                    ? Math.Round(porLancamento * (regra.Percentual ?? 0m) / 100m, 2)
                      + comItens.Sum(itens => RepasseDaSessaoComEletro.Calcular(regra.Base, regra.Percentual, null, itens))
                    // O CASAL (dez/2026, fatia 1; decisão do dono: o casal particular é 1 item de
                    // repasse): o valor fixo conta o casal UMA vez — sem isto, pagaria em dobro.
                    : Math.Round((regra.ValorPorAtendimento ?? 0m) * Modelos.CasalNaAgenda.Consultas(doProfissional), 2);

            resultado.Add(new RepasseCalculado(
                grupo.Key,
                profissional?.Rotulo ?? $"Profissional {grupo.Key}",
                doProfissional.Count,
                receita,
                valor,
                regra?.Descricao ?? "—",
                regra is not null,
                apurados.Any(r => !r.Cancelado && r.ProfissionalId == grupo.Key && r.Sobrepoe(inicio, fim))));
        }

        return resultado.OrderByDescending(r => r.Valor).ThenBy(r => r.Profissional).ToList();
    }

    /// <summary>
    /// Fecha o repasse do período: grava a apuração e cria a saída no caixa (prevista,
    /// porque o pagamento ainda vai acontecer).
    ///
    /// Recusa apurar duas vezes o mesmo período — pagar repasse em duplicidade é dinheiro
    /// que sai e não volta, e sem este registro nada impediria duas máquinas de gerar o
    /// mesmo mês.
    /// </summary>
    public async Task<RepasseApurado> ApurarAsync(
        int profissionalId, DateOnly inicio, DateOnly fim, int? categoriaId = null,
        string? operador = null, CancellationToken ct = default)
    {
        var calculados = await CalcularAsync(inicio, fim, ct);
        var calculo = calculados.FirstOrDefault(c => c.ProfissionalId == profissionalId)
            ?? throw new InvalidOperationException(
                "Este profissional não tem atendimento registrado no período.");

        if (!calculo.TemRegra)
            throw new InvalidOperationException(
                "Cadastre a regra de repasse deste profissional antes de apurar.");

        var jaApurados = await _repo.RepassesApuradosAsync(profissionalId, ct);
        if (jaApurados.FirstOrDefault(r => !r.Cancelado && r.Sobrepoe(inicio, fim)) is { } existente)
            throw new InvalidOperationException(
                $"Já existe repasse apurado para este profissional de "
                + $"{existente.Inicio:dd/MM/yyyy} a {existente.Fim:dd/MM/yyyy}. "
                + "Cancele-o antes de apurar de novo.");

        if (calculo.Valor <= 0)
            throw new InvalidOperationException(
                "O repasse calculado ficou em zero — não há o que pagar neste período.");

        // Nunca pagar duas vezes: sessão que um fechamento antigo por guia recebida (a tela saiu em 18/12/2026) já pagou.
        await RecusarSeJaFechadoPorGuiaAsync(profissionalId, inicio, fim, ct);

        // A apuração por PERÍODO não grava itens: ela cobre as sessões do período e os pagamentos até o
        // CriadoEm, como as apurações antigas (D94, passo 4).
        return await GravarApuracaoAsync(profissionalId, calculo.Profissional, inicio, fim, calculo.Atendimentos,
            calculo.ReceitaVinculada, calculo.Valor, calculo.RegraDescricao, categoriaId, operador, [], ct);
    }

    /// <summary>
    /// A apuração, os itens que ela paga (D94), a saída prevista no caixa e a auditoria, no MESMO SaveChanges.
    /// </summary>
    private async Task<RepasseApurado> GravarApuracaoAsync(
        int profissionalId, string profissional, DateOnly inicio, DateOnly fim, int atendimentos,
        decimal baseCalculo, decimal valor, string regraDescricao, int? categoriaId, string? operador,
        IReadOnlyList<Modelos.ItemDoRepasseDoMes> itens, CancellationToken ct)
    {

        var lancamento = new LancamentoFinanceiro
        {
            Data = fim,
            Tipo = TipoLancamento.Saida,
            Descricao = $"Repasse {profissional} — {inicio:dd/MM/yyyy} a {fim:dd/MM/yyyy}",
            Valor = valor,
            Status = StatusLancamento.Previsto,
            // A43: sem escolha, a categoria "REPASSE" do Plano de contas (quando cadastrada).
            CategoriaFinanceiraId = categoriaId
                ?? await _repo.CategoriaAtivaPorCodigoAsync(Domain.Regras.CategoriaPorOrigem.Repasse, TipoLancamento.Saida, ct),
            Observacoes = $"{atendimentos} atendimento(s) · {regraDescricao}",
            CriadoEm = DateTime.Now,
            CriadoPor = operador
        };
        await _repo.AdicionarLancamentoAsync(lancamento, ct);

        var apurado = new RepasseApurado
        {
            ProfissionalId = profissionalId,
            Inicio = inicio,
            Fim = fim,
            Atendimentos = atendimentos,
            BaseCalculo = baseCalculo,
            Valor = valor,
            RegraDescricao = regraDescricao,
            Lancamento = lancamento,
            CriadoEm = DateTime.Now,
            CriadoPor = operador
        };
        // D94: cada código e cada pagamento que a apuração paga vira uma linha com a chave. O índice único
        // entre as linhas vivas recusa, no banco, o mesmo dinheiro em duas apurações.
        foreach (var item in itens)
            foreach (var parte in item.PartesGravadas)
                apurado.Itens.Add(new ItemRepasseApurado
                {
                    AtendimentoId = item.AtendimentoId,
                    DataAtendimento = item.Data,
                    Chave = parte.Chave,
                    CodigoFaturamentoId = parte.CodigoFaturamentoId,
                    LancamentoFinanceiroId = parte.LancamentoFinanceiroId,
                    Base = parte.Base,
                    Valor = parte.Valor
                });
        await _repo.AdicionarRepasseApuradoAsync(apurado, ct);

        await _repo.RegistrarAuditoriaAsync(new EventoAuditoria
        {
            Operador = string.IsNullOrWhiteSpace(operador) ? "?" : operador,
            Acao = "RepasseApurado",
            Detalhe = $"{profissional} — {valor:C} "
                      + $"({inicio:dd/MM/yyyy} a {fim:dd/MM/yyyy})"
        }, ct);

        // Apuração e lançamento no MESMO SaveChanges: repasse gravado sem a saída no
        // caixa (ou o contrário) seria pior do que não ter apurado.
        await _repo.SalvarAsync(ct);
        return apurado;
    }

    /// <summary>A recusa de apurar sessões que o fechamento por guia recebida já pagou.</summary>
    public const string MensagemJaFechadoPorGuia =
        "Parte das sessões deste mês já entrou num fechamento de repasse por guia recebida. "
        + "Cancele aquele fechamento antes de apurar o mês pelo atendimento — senão o profissional recebe duas vezes.";

    /// <summary>
    /// O repasse do MÊS pelo ATENDIMENTO (Gerente v2, 18/12/2026: "repasse por atendimento, nada de guia").
    /// Cada sessão REALIZADA do mês (o horário diz quem atendeu) vira itens: um por código de convênio,
    /// ao preço da tabela na data (eletro incluída, sem esperar o 2º código), ou um item particular pelo
    /// que ENTROU. A regra é escolhida item a item — convênio, tipo e modalidade, vigente no dia —, a
    /// mesma escolha do fechamento por guia, porque as regras da clínica são por convênio. Leituras em fila.
    ///
    /// D94, passos 2 a 4 (dez/2026): o que já está num item vivo de OUTRA apuração não entra de novo (a base
    /// é o recebido que ainda não foi pago), e o pagamento que chegou depois da apuração do mês da sessão
    /// entra no primeiro mês aberto a partir do mês do pagamento, com a nota "Paga depois da apuração de …".
    /// A conta de quem já pagou o quê mora em <see cref="CoberturaDoRepasse"/>.
    /// </summary>
    public async Task<IReadOnlyList<Modelos.LinhaDoRepasseDoMes>> DoMesAsync(DateOnly mes, CancellationToken ct = default)
    {
        var (inicio, fim) = MesInteiro(mes);
        // D38: as MESMAS sessões da DRE, da Mesa, dos Indicadores e da Margem (ProducaoPeloAtendimento), com quem
        // atendeu pelo horário (o substituído conta o profissional dele). Sem profissional, a sessão entra numa
        // linha de pendência, "Sem profissional no horário", como a main fazia, em vez de sumir.
        var porAtendimento = (await ProducaoPeloAtendimento.SessoesAsync(_repo, inicio, fim, ct: ct))
            .Select(s => ComoHorario(s.Atendimento, s.Horario))
            .ToList();
        var ids = porAtendimento.Select(a => a.AtendimentoId!.Value).ToHashSet();

        var codigos = (ids.Count == 0 ? [] : (await _repo.CodigosNoPeriodoParaLeituraAsync(inicio, fim, ct))
            // A mesma base da Produção pela tabela: fora só o "não aplicável"; a não conformidade é da guia e conta.
            .Where(c => ids.Contains(c.AtendimentoId) && c.Atendimento?.EstornadoEm is null
                        && c.Status != StatusCodigo.NaoAplicavel)
            .ToList())
            .ToLookup(c => c.AtendimentoId);
        var tabela = ids.Count == 0 ? [] : (await _repo.PrecosConvenioAsync(true, ct)).Where(p => p.Ativo).ToList();
        var pagamentos = ids.Count == 0 ? EntradasVazias
            : (await _repo.LancamentosDosAtendimentosAsync(ids.ToList(), ct)).Where(EntrouNoCaixa).ToLookup(l => l.AtendimentoId!.Value);
        // A sessão sem recebimento que debitou pacote não está aguardando pagamento (D94).
        var semRecebimento = ids.Where(id => pagamentos[id].Sum(l => l.Valor) <= 0m).ToList();
        var dePacote = (semRecebimento.Count == 0 ? [] : await _repo.AtendimentosComPacoteAsync(semRecebimento, ct)).ToHashSet();
        var regras = await _repo.RegrasRepasseAsync(null, ct);
        var marco = await RecebidosDesdeAsync(ct);
        var cobertura = new CoberturaDoRepasse((await _repo.RepassesApuradosAsync(null, ct)).Where(r => !r.Cancelado).ToList());

        var itensPorProfissional = new Dictionary<int, List<Modelos.ItemDoRepasseDoMes>>();
        var nomes = new Dictionary<int, string>();
        var parceiros = new Dictionary<int, int>();
        List<Modelos.ItemDoRepasseDoMes> ItensDe(Agendamento ag)
        {
            var profissionalId = ag.ProfissionalId!.Value;
            nomes[profissionalId] = profissionalId == SemProfissional ? Modelos.ContaDoRepasseDoMes.NomeSemProfissional
                : ag.Profissional?.Rotulo ?? $"Profissional {profissionalId}";
            if (!itensPorProfissional.TryGetValue(profissionalId, out var itens))
                itensPorProfissional[profissionalId] = itens = [];
            return itens;
        }

        foreach (var ag in porAtendimento)
        {
            var profissionalId = ag.ProfissionalId!.Value;
            var itens = ItensDe(ag);
            var apuracao = cobertura.DoMes(profissionalId, inicio, fim);
            var atendimentoId = ag.AtendimentoId!.Value;
            var paciente = ag.Paciente;
            var dia = DateOnly.FromDateTime(ag.DataHora);
            var modalidade = ag.ModalidadeCodigo ?? ag.ModalidadePrevista.ToString();
            var doAtendimento = codigos[atendimentoId].OrderBy(c => c.Ordem).ThenBy(c => c.Id).ToList();

            if (doAtendimento.Count > 0)
            {
                // Convênio: um item por código, ao preço da tabela; fixo uma vez por sessão e regra.
                var fixosPagos = new HashSet<int>();
                foreach (var c in doAtendimento)
                {
                    var chave = ItemRepasseApurado.ChaveDoCodigo(c.Id);
                    // Passo 2: o código que outra apuração viva já pagou não entra de novo.
                    if (cobertura.PagaEmOutra(chave, apuracao) is not null) continue;
                    var pac = c.Atendimento!.Paciente;
                    var convenio = pac?.ConvenioCodigo ?? pac?.Convenio.ToString() ?? string.Empty;
                    var data = c.Atendimento.Data;
                    var preco = PrecoConvenioService.Escolher(tabela, convenio, c.Tipo, data, c.Especialidade)?.Valor ?? 0m;
                    var regra = RegraDoRepasse.EscolherRegra(regras, profissionalId, data, [convenio], c.Tipo, modalidade);
                    var valor = regra is null ? 0m
                        : Modelos.ContaDoRepasseDoMes.Valor(regra, preco, regra.Base == BaseRepasse.ValorPorAtendimento && !fixosPagos.Add(regra.Id));
                    itens.Add(new Modelos.ItemDoRepasseDoMes(atendimentoId, data, pac?.Nome ?? paciente?.Nome ?? "—",
                        CatalogoConvenios.NomeOuCodigo(convenio), Modelos.AtendimentoDoBalcaoNaTela.RotularTipo(c.Tipo),
                        preco, valor, regra?.Descricao, convenio, c.Tipo, regra?.Base,
                        Partes: regra is null ? null : [new Modelos.ParteDoItemDoRepasse(chave, c.Id, null, preco, valor)]));
                }
                continue;
            }

            // Particular: o parceiro do casal não é item (o casal particular é UM item); a linha conta quantos (D38).
            if (Modelos.CasalNaAgenda.EhParceiro(ag))
            {
                parceiros[profissionalId] = parceiros.GetValueOrDefault(profissionalId) + 1;
                continue;
            }
            var regraP = RegraDaSessaoParticular(regras, ag, profissionalId, dia, modalidade);

            // Passos 2 e 3: cada pagamento entra uma vez só. O que outra apuração viva já pagou fica lá; com o
            // mês apurado, o que a apuração não pagou chegou depois dela e vai para o primeiro mês aberto.
            var aqui = new List<LancamentoFinanceiro>();
            RepasseApurado? pagaEmOutra = null;
            DateOnly? entraEm = null;
            foreach (var l in pagamentos[atendimentoId])
            {
                var chave = ItemRepasseApurado.ChaveDoPagamento(l.Id);
                if (cobertura.PagaEmOutra(chave, apuracao) is { } outra) { pagaEmOutra ??= outra; continue; }
                if (apuracao is null || CoberturaDoRepasse.Cobre(apuracao, chave, PagoEm(l))) aqui.Add(l);
                else entraEm ??= cobertura.MesDeEntrada(profissionalId, dia, PagoEm(l));
            }
            var motivo = aqui.Count > 0 ? null
                : pagaEmOutra is not null ? Modelos.ContaDoRepasseDoMes.PagaNoRepasseDe(pagaEmOutra.Inicio)
                : entraEm is { } m ? Modelos.ContaDoRepasseDoMes.EntraNoRepasseDe(m)
                : null;
            if (ItemParticular(atendimentoId, dia, paciente?.Nome ?? "—",
                    CatalogoModalidades.Nome(ag.ModalidadeCodigo, ag.ModalidadePrevista), regraP,
                    aqui, SessaoParticular.Eh(paciente, ag.Particular), dePacote.Contains(atendimentoId),
                    cobertura.FixoJaPago(profissionalId, atendimentoId, dia, pagamentos[atendimentoId], apuracao), motivo,
                    cobertura.PagaEmOutra(ItemRepasseApurado.ChaveDaSessao(atendimentoId), apuracao)) is { } item)
                itens.Add(item);
        }

        // Passo 3: os pagamentos de sessões de meses JÁ APURADOS que chegaram depois da apuração e entram neste mês.
        if (cobertura.InicioMaisAntigoAntesDe(inicio) is { } desde)
        {
            var anteriores = UmHorarioPorAtendimento(await _repo.AgendamentosComAtendimentoAsync(desde, inicio.AddDays(-1), ct))
                .Where(a => SessaoParticular.Eh(a.Paciente, a.Particular) && !Modelos.CasalNaAgenda.EhParceiro(a)
                            && cobertura.DaSessao(a.ProfissionalId!.Value, DateOnly.FromDateTime(a.DataHora)) is not null)
                .ToList();
            var pagosAntes = anteriores.Count == 0 ? EntradasVazias
                : (await _repo.LancamentosDosAtendimentosAsync(anteriores.Select(a => a.AtendimentoId!.Value).ToList(), ct))
                    .Where(EntrouNoCaixa).ToLookup(l => l.AtendimentoId!.Value);
            foreach (var ag in anteriores)
            {
                var profissionalId = ag.ProfissionalId!.Value;
                var atendimentoId = ag.AtendimentoId!.Value;
                var dia = DateOnly.FromDateTime(ag.DataHora);
                // O pagamento atrasado de sessão de antes do marco não entra em mês nenhum (D51).
                if (marco is { } m && dia < m) continue;
                var daSessao = cobertura.DaSessao(profissionalId, dia)!;
                var apuracao = cobertura.DoMes(profissionalId, inicio, fim);
                var pagos = new List<LancamentoFinanceiro>();
                foreach (var l in pagosAntes[atendimentoId])
                {
                    var chave = ItemRepasseApurado.ChaveDoPagamento(l.Id);
                    // Mês apurado: mostra o que a apuração dele pagou. Mês aberto: o que ninguém pagou e entra aqui.
                    if (apuracao is not null)
                    {
                        if (CoberturaDoRepasse.TemItem(apuracao, chave)) pagos.Add(l);
                    }
                    else if (cobertura.PagaEmOutra(chave, null) is null && !CoberturaDoRepasse.Cobre(daSessao, chave, PagoEm(l))
                             && cobertura.MesDeEntrada(profissionalId, dia, PagoEm(l)) == inicio)
                        pagos.Add(l);
                }
                if (pagos.Count == 0) continue;

                var modalidade = ag.ModalidadeCodigo ?? ag.ModalidadePrevista.ToString();
                var regra = RegraDaSessaoParticular(regras, ag, profissionalId, dia, modalidade);
                var recebido = pagos.Sum(l => l.Valor);
                var fixoJaPago = cobertura.FixoJaPago(profissionalId, atendimentoId, dia, pagosAntes[atendimentoId], apuracao);
                var valor = regra is null ? 0m : Modelos.ContaDoRepasseDoMes.Valor(regra, recebido, fixoJaPago);
                ItensDe(ag).Add(new Modelos.ItemDoRepasseDoMes(atendimentoId, dia, ag.Paciente?.Nome ?? "—",
                    RegraDoRepasse.NomeParticular, CatalogoModalidades.Nome(ag.ModalidadeCodigo, ag.ModalidadePrevista),
                    recebido, valor, regra?.Descricao, RegraDoRepasse.CodigoParticular, null, regra?.Base,
                    Partes: regra is null ? null : PartesDosPagamentos(regra, pagos, valor),
                    Nota: Modelos.ContaDoRepasseDoMes.PagaDepoisDaApuracao(dia), DeOutroMes: true));
            }
        }

        return itensPorProfissional
            .Where(kv => kv.Value.Count > 0 || parceiros.ContainsKey(kv.Key))
            .Select(kv => new Modelos.LinhaDoRepasseDoMes(kv.Key, nomes[kv.Key],
                kv.Value.Select(i => ForaSeAntesDoMarco(i, marco))
                    .OrderBy(i => i.Data).ThenBy(i => i.Paciente, StringComparer.CurrentCultureIgnoreCase).ToList(),
                kv.Key == SemProfissional ? null : cobertura.DoMes(kv.Key, inicio, fim), parceiros.GetValueOrDefault(kv.Key), marco))
            // A pendência "Sem profissional no horário" vai para o fim: é cadastro que falta, não repasse.
            .OrderBy(l => l.SemProfissional)
            .ThenByDescending(l => l.Valor).ThenBy(l => l.Profissional, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
    }

    /// <summary>
    /// Configuração (aaaa-MM-dd): o marco da virada (D51, como a main lia em FechamentoRepasseService). Sessão
    /// ANTERIOR a esta data não entra no repasse do mês: o que foi recebido antes já foi repassado fora do sistema.
    /// Sem a configuração, não há piso.
    /// </summary>
    public const string ChaveRecebidosDesde = "Repasse.GuiaRecebida.RecebidosDesde";

    /// <summary>O marco da virada (<see cref="ChaveRecebidosDesde"/>); nulo quando não configurado ou ilegível.</summary>
    public async Task<DateOnly?> RecebidosDesdeAsync(CancellationToken ct = default)
        => DateOnly.TryParseExact(await _repo.ObterConfiguracaoAsync(ChaveRecebidosDesde, ct), "yyyy-MM-dd",
            System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var d)
            ? d
            : null;

    /// <summary>
    /// A sessão de antes do marco da virada, pela data da SESSÃO (D51): fica na lista, com o motivo e R$ 0,00,
    /// e sem nada para gravar — nem ela, nem pagamento dela que chegue depois.
    /// </summary>
    private static Modelos.ItemDoRepasseDoMes ForaSeAntesDoMarco(Modelos.ItemDoRepasseDoMes item, DateOnly? marco)
        => marco is { } m && item.Data < m
            ? item with { Valor = 0m, Motivo = Modelos.ContaDoRepasseDoMes.MotivoAntesDoMarco(m), Nota = null, Partes = null, AntesDoMarco = true }
            : item;

    /// <summary>O "profissional" da linha de pendência das sessões sem profissional no horário (D38).</summary>
    public const int SemProfissional = 0;

    /// <summary>
    /// A sessão realizada como o resto do Repasse do mês a lê: um horário com o atendimento, o profissional de quem
    /// atendeu (ou <see cref="SemProfissional"/>), o paciente e o dia do ATENDIMENTO. É uma cópia: o horário lido
    /// não é alterado.
    /// </summary>
    private static Agendamento ComoHorario(Atendimento a, Agendamento? h) => new()
    {
        Id = h?.Id ?? 0,
        AtendimentoId = a.Id,
        ProfissionalId = h?.ProfissionalId ?? SemProfissional,
        Profissional = h?.Profissional,
        PacienteId = a.PacienteId,
        Paciente = a.Paciente,
        DataHora = a.Data.ToDateTime(h is null ? TimeOnly.MinValue : TimeOnly.FromDateTime(h.DataHora)),
        Status = StatusAgendamento.Realizado,
        ModalidadeCodigo = h?.ModalidadeCodigo,
        ModalidadePrevista = h?.ModalidadePrevista ?? a.Modalidade,
        Particular = a.Particular || h?.Particular == true,
        CasalId = h?.CasalId,
        CasalTitular = h?.CasalTitular
    };

    private static readonly ILookup<int, LancamentoFinanceiro> EntradasVazias =
        Array.Empty<LancamentoFinanceiro>().ToLookup(l => l.AtendimentoId ?? 0);

    /// <summary>Só o que ENTROU no caixa ligado à sessão: a entrada prevista é dinheiro que o paciente ainda não trouxe.</summary>
    private static bool EntrouNoCaixa(LancamentoFinanceiro l)
        => l.Tipo == TipoLancamento.Entrada && l.Status == StatusLancamento.Realizado && l.AtendimentoId is not null;

    /// <summary>Quando o dinheiro entrou: o dia do pagamento, ou a competência quando ele não foi preenchido.</summary>
    private static DateOnly PagoEm(LancamentoFinanceiro l) => l.DataPagamento ?? l.Data;

    /// <summary>O horário que vale por atendimento (o mais recente, quando há mais de um com o mesmo atendimento).</summary>
    private static List<Agendamento> UmHorarioPorAtendimento(IEnumerable<Agendamento> agendamentos)
        => agendamentos
            .Where(a => a.AtendimentoId is not null && a.ProfissionalId is not null)
            .GroupBy(a => a.AtendimentoId!.Value)
            .Select(g => g.OrderByDescending(a => a.Id).First())
            .ToList();

    /// <summary>A regra da sessão particular: a do particular e, na particular de ficha sem guia, a do convênio da ficha.</summary>
    private static RegraRepasse? RegraDaSessaoParticular(
        IReadOnlyList<RegraRepasse> regras, Agendamento ag, int profissionalId, DateOnly dia, string modalidade)
    {
        var ficha = ag.Paciente?.ConvenioCodigo ?? ag.Paciente?.Convenio.ToString() ?? RegraDoRepasse.CodigoParticular;
        string[] codigosDaRegra = CatalogoConvenios.GeraGuia(ficha)
            ? [RegraDoRepasse.CodigoParticular]
            : [RegraDoRepasse.CodigoParticular, ficha];
        return RegraDoRepasse.EscolherRegra(regras, profissionalId, dia, codigosDaRegra, null, modalidade);
    }

    /// <summary>
    /// As linhas gravadas de um item particular, uma por pagamento (chave <c>P:{lançamento}</c>), D94. No
    /// percentual, cada uma com a parte dela e a última com o resto, para a soma dar o valor do item; no
    /// fixo, o valor vai inteiro no primeiro pagamento.
    /// </summary>
    private static IReadOnlyList<Modelos.ParteDoItemDoRepasse> PartesDosPagamentos(
        RegraRepasse regra, IReadOnlyList<LancamentoFinanceiro> pagos, decimal valorDoItem)
    {
        var partes = new List<Modelos.ParteDoItemDoRepasse>();
        var restante = valorDoItem;
        for (var i = 0; i < pagos.Count; i++)
        {
            var l = pagos[i];
            var valor = i == pagos.Count - 1 ? restante
                : regra.Base == BaseRepasse.ValorPorAtendimento ? (i == 0 ? valorDoItem : 0m)
                : Modelos.ContaDoRepasseDoMes.Valor(regra, l.Valor, false);
            restante -= valor;
            partes.Add(new Modelos.ParteDoItemDoRepasse(ItemRepasseApurado.ChaveDoPagamento(l.Id), null, l.Id, l.Valor, valor));
        }
        return partes;
    }

    /// <summary>
    /// A regra do item particular do Repasse do mês, num lugar só, para poder trocar sem mexer no resto (D94).
    /// A sessão entra pelo que ENTROU dela e ainda não foi pago em outro repasse. A particular sem recebimento
    /// entra do mesmo jeito, para não sumir da lista: base e valor R$ 0,00, a regra que a alcançaria e o motivo —
    /// "Aguardando pagamento", o mês em que o pagamento entra (ou já entrou), ou "Sessão de pacote" quando ela
    /// debitou um pacote. Não é sem regra nem sem preço.
    ///
    /// A sessão de pacote (decisão do Lucas em 19/12/2026: "O valor será configurado pelo gerente dentro do
    /// sistema") entra pelo valor da regra de valor FIXO por sessão que o gerente configura em Regras de
    /// repasse. Na regra de percentual ela não tem base — o dinheiro mora no pacote — e fica R$ 0,00 com o
    /// motivo, e a linha diz que falta o valor por sessão. A sessão de convênio sem código que conte e sem
    /// recebimento continua fora, como sempre.
    /// </summary>
    private static Modelos.ItemDoRepasseDoMes? ItemParticular(int atendimentoId, DateOnly dia, string paciente,
        string tipo, RegraRepasse? regra, IReadOnlyList<LancamentoFinanceiro> pagos, bool particular, bool dePacote,
        bool fixoJaPago, string? motivoSemPagamento, RepasseApurado? pacotePagoEmOutra)
    {
        var recebido = pagos.Sum(l => l.Valor);
        if (recebido > 0m)
        {
            var valor = regra is null ? 0m : Modelos.ContaDoRepasseDoMes.Valor(regra, recebido, fixoJaPago);
            return new Modelos.ItemDoRepasseDoMes(atendimentoId, dia, paciente, RegraDoRepasse.NomeParticular, tipo,
                recebido, valor, regra?.Descricao, RegraDoRepasse.CodigoParticular, null, regra?.Base,
                Partes: regra is null ? null : PartesDosPagamentos(regra, pagos, valor));
        }
        if (!particular) return null;
        if (motivoSemPagamento is null && dePacote && pacotePagoEmOutra is null
            && regra is { Base: BaseRepasse.ValorPorAtendimento })
        {
            var valor = Modelos.ContaDoRepasseDoMes.Valor(regra, 0m, fixoJaPago);
            return new Modelos.ItemDoRepasseDoMes(atendimentoId, dia, paciente, RegraDoRepasse.NomeParticular, tipo,
                0m, valor, regra.Descricao, RegraDoRepasse.CodigoParticular, null, regra.Base,
                Partes: [new Modelos.ParteDoItemDoRepasse(ItemRepasseApurado.ChaveDaSessao(atendimentoId), null, null, 0m, valor)],
                Nota: Modelos.ContaDoRepasseDoMes.NotaSessaoDePacote);
        }
        var motivo = motivoSemPagamento
            ?? (pacotePagoEmOutra is not null ? Modelos.ContaDoRepasseDoMes.PagaNoRepasseDe(pacotePagoEmOutra.Inicio)
                : dePacote ? Modelos.ContaDoRepasseDoMes.MotivoSessaoDePacote
                : Modelos.ContaDoRepasseDoMes.MotivoAguardandoPagamento);
        return new Modelos.ItemDoRepasseDoMes(atendimentoId, dia, paciente, RegraDoRepasse.NomeParticular, tipo,
            0m, 0m, regra?.Descricao, RegraDoRepasse.CodigoParticular, null, Motivo: motivo);
    }

    /// <summary>
    /// Apura o repasse do MÊS de um profissional pelo atendimento: grava a apuração e a saída PREVISTA
    /// no caixa no mesmo SaveChanges. Recusa: mês já apurado, código de convênio sem preço na tabela numa
    /// regra de percentual (sairia R$ 0,00 e o mês fecharia assim, D98), valor zero e sessão que o
    /// fechamento por guia recebida já pagou.
    /// </summary>
    public async Task<RepasseApurado> ApurarDoMesAsync(
        int profissionalId, DateOnly mes, string? operador = null, CancellationToken ct = default)
    {
        var (inicio, fim) = MesInteiro(mes);
        if (profissionalId == SemProfissional)
            throw new InvalidOperationException(Modelos.ContaDoRepasseDoMes.MensagemSemProfissional);
        var linha = (await DoMesAsync(mes, ct)).FirstOrDefault(l => l.ProfissionalId == profissionalId)
            ?? throw new InvalidOperationException("Este profissional não tem sessão atendida neste mês.");
        if (linha.Apuracao is { } existente)
            throw new InvalidOperationException(
                $"Já existe repasse apurado para este profissional de {existente.Inicio:dd/MM/yyyy} a {existente.Fim:dd/MM/yyyy}. "
                + "Cancele-o antes de apurar de novo.");
        if (linha.Situacao == Modelos.SituacaoDoRepasseDoMes.SemRegra)
            throw new InvalidOperationException("Cadastre a regra de repasse deste profissional antes de apurar.");
        if (linha.SessoesSemPrecoNoPercentual > 0)
            throw new InvalidOperationException(Modelos.ContaDoRepasseDoMes.MensagemSemPrecoNoPercentual(linha.SessoesSemPrecoNoPercentual));
        if (linha.SessoesNoValor == 0 && linha.SessoesAntesDoMarco > 0 && linha.RecebidosDesde is { } marco)
            throw new InvalidOperationException(Modelos.ContaDoRepasseDoMes.AntesDoMarco(linha.SessoesAntesDoMarco, marco));
        if (linha.Calculado <= 0m)
            throw new InvalidOperationException("O repasse calculado ficou em zero — não há o que pagar neste mês.");
        await RecusarSeJaFechadoPorGuiaAsync(profissionalId, inicio, fim, ct);

        // A apuração grava as sessões que ela paga: a aguardando pagamento fica de fora (D94), e cada código e
        // pagamento pago vira um item, para o mesmo dinheiro não entrar em outro mês.
        return await GravarApuracaoAsync(profissionalId, linha.Profissional, inicio, fim, linha.SessoesNoValor,
            linha.Base, linha.Calculado, linha.RegraDescricao, null, operador,
            linha.Itens.Where(i => i.Motivo is null && i.Regra is not null).ToList(), ct);
    }

    private static (DateOnly Inicio, DateOnly Fim) MesInteiro(DateOnly mes)
    {
        var inicio = new DateOnly(mes.Year, mes.Month, 1);
        return (inicio, inicio.AddMonths(1).AddDays(-1));
    }

    /// <summary>Nunca pagar duas vezes: sessão do período que já entrou num fechamento por guia recebida vivo.</summary>
    private async Task RecusarSeJaFechadoPorGuiaAsync(int profissionalId, DateOnly inicio, DateOnly fim, CancellationToken ct)
    {
        var jaFechado = (await _repo.FechamentosRepasseAsync(null, profissionalId, ct))
            .Where(f => !f.Cancelado)
            .SelectMany(f => f.Itens)
            .Any(i => i.CanceladoEm is null && i.Natureza == NaturezaItemRepasse.Credito
                      && i.DataAtendimento >= inicio && i.DataAtendimento <= fim);
        if (jaFechado) throw new InvalidOperationException(MensagemJaFechadoPorGuia);
    }

    /// <summary>
    /// Cancela a apuração e, junto, a saída prevista no caixa — deixar o lançamento vivo
    /// faria a clínica pagar um repasse que ela mesma desfez.
    /// </summary>
    public async Task CancelarApuracaoAsync(
        int repasseId, string motivo, string? operador = null, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(motivo))
            throw new InvalidOperationException("Diga por que a apuração está sendo cancelada.");

        var apurado = await _repo.ObterRepasseApuradoAsync(repasseId, ct)
            ?? throw new InvalidOperationException("Apuração não encontrada.");

        if (apurado.Cancelado)
            throw new InvalidOperationException("Esta apuração já foi cancelada.");

        apurado.CanceladoEm = DateTime.Now;
        apurado.MotivoCancelamento = motivo.Trim();
        // D94: os itens voltam a valer para outra apuração (o estorno). A cópia do CanceladoEm é o que o
        // índice único filtrado enxerga.
        foreach (var item in apurado.Itens.Where(i => i.CanceladoEm is null))
            item.CanceladoEm = apurado.CanceladoEm;

        if (apurado.LancamentoFinanceiroId is { } lancamentoId
            && await _repo.ObterLancamentoAsync(lancamentoId, ct) is { } lancamento
            && lancamento.Status != StatusLancamento.Cancelado)
        {
            lancamento.Status = StatusLancamento.Cancelado;
            lancamento.Observacoes = string.IsNullOrWhiteSpace(lancamento.Observacoes)
                ? $"Cancelado: {motivo.Trim()}"
                : $"{lancamento.Observacoes} | Cancelado: {motivo.Trim()}";
        }

        await _repo.RegistrarAuditoriaAsync(new EventoAuditoria
        {
            Operador = string.IsNullOrWhiteSpace(operador) ? "?" : operador,
            Acao = "RepasseCancelado",
            Detalhe = $"{apurado.Valor:C} — {motivo.Trim()}"
        }, ct);

        await _repo.SalvarAsync(ct);
    }

    /// <summary>
    /// A regra que vale para o profissional no fim do período. Havendo mais de uma
    /// vigente, ganha a mais específica (com filtro) e depois a que começou por último.
    /// </summary>
    private static RegraRepasse? EscolherRegra(
        IReadOnlyList<RegraRepasse> regras, int profissionalId, DateOnly dia)
        => regras
            // A regra por TIPO só vale item a item (RegraDoRepasse, no Repasse do mês): aqui não
            // há item, e ela viraria "geral" sem querer.
            .Where(r => r.ProfissionalId == profissionalId && r.VigenteEm(dia) && r.TipoGuia == null)
            .OrderByDescending(r => r.ModalidadeCodigo is not null || r.ConvenioCodigo is not null)
            .ThenByDescending(r => r.VigenteDe ?? DateOnly.MinValue)
            .ThenByDescending(r => r.Id)
            .FirstOrDefault();

    private static bool AtendeAoFiltro(RegraRepasse regra, Agendamento agendamento)
        => (regra.ModalidadeCodigo is null
            || string.Equals(regra.ModalidadeCodigo, agendamento.ModalidadeCodigo,
                StringComparison.OrdinalIgnoreCase))
           && (regra.ConvenioCodigo is null
               || string.Equals(regra.ConvenioCodigo, agendamento.Paciente?.ConvenioCodigo,
                   StringComparison.OrdinalIgnoreCase));

    private static string? Limpar(string? valor)
        => string.IsNullOrWhiteSpace(valor) ? null : valor.Trim();
}

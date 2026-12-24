using Clinica.Application.Abstracoes;
using Clinica.Domain;
using Clinica.Domain.Entities;
using Clinica.Domain.Regras;

namespace Clinica.Application.Servicos;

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

    /// <summary>
    /// Dentro do <see cref="DefinirValoresAsync"/>: as regras e a trilha de cada célula ficam pendentes e o lote grava
    /// tudo num SaveChanges só, no fim.
    /// </summary>
    private bool _emLote;

    /// <summary>A hora de parede da clínica: o vencimento da conta do repasse apurado depende de "hoje".</summary>
    private readonly Func<DateTime> _agora;

    public RepasseService(IClinicaRepositorio repo) : this(repo, HoraDaClinica.Agora) { }

    /// <summary>Com o relógio dos testes (o vencimento da conta do repasse, <see cref="Modelos.ContaDoRepasseDoMes.VencimentoDaConta"/>).</summary>
    internal RepasseService(IClinicaRepositorio repo, Func<DateTime> agora)
    {
        _repo = repo;
        _agora = agora;
    }

    /// <summary>O SaveChanges de uma regra; no lote, fica para o SaveChanges único do fim.</summary>
    private Task GravarRegraAsync(CancellationToken ct) => _emLote ? Task.CompletedTask : _repo.SalvarAsync(ct);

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
            throw new InvalidOperationException("Tipo de procedimento inválido.");

        // A especialidade só existe na consulta (dez/2026): é ela que diferencia a consulta de psiquiatria da de geriatria.
        var especialidadeCodigo = Limpar(dados.EspecialidadeCodigo);
        if (especialidadeCodigo is not null && !RegraDoRepasse.EhConsulta(dados.TipoGuia))
            throw new InvalidOperationException("A especialidade só vale para a consulta.");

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
            bool Igual(RegraRepasse r) =>
                r.Id != dados.Id && r.Ativa
                && string.Equals(Limpar(r.ConvenioCodigo), convenioCodigo, StringComparison.OrdinalIgnoreCase)
                && string.Equals(Limpar(r.ModalidadeCodigo), Limpar(dados.ModalidadeCodigo), StringComparison.OrdinalIgnoreCase)
                && r.TipoGuia == dados.TipoGuia
                && string.Equals(Limpar(r.EspecialidadeCodigo), especialidadeCodigo, StringComparison.OrdinalIgnoreCase)
                && (r.VigenteDe ?? DateOnly.MinValue) <= (dados.VigenteAte ?? DateOnly.MaxValue)
                && (dados.VigenteDe ?? DateOnly.MinValue) <= (r.VigenteAte ?? DateOnly.MaxValue);
            RegraRepasse? igual = null;
            foreach (var r in (await _repo.RegrasRepasseAsync(dados.ProfissionalId, ct)).Where(Igual))
            {
                // No lote, a regra pode ter sido encerrada neste mesmo SaveChanges (a de percentual que dá lugar à de
                // valor): vale o estado dela ainda não gravado, que o rastreamento devolve.
                var viva = _emLote ? await _repo.ObterRegraRepasseAsync(r.Id, ct) ?? r : r;
                if (Igual(viva)) { igual = viva; break; }
            }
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
        destino.EspecialidadeCodigo = especialidadeCodigo;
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

        await GravarRegraAsync(ct);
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
    /// e nasce uma nova, idêntica nos filtros (profissional, convênio, tipo de guia, especialidade,
    /// modalidade, base), com o valor novo e a vigência que a antiga tinha pela frente. Como a regra do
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
            EspecialidadeCodigo = antiga.EspecialidadeCodigo,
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

        await GravarRegraAsync(ct);
        return nova;
    }

    // ==================== Valores por profissional (a grade da tela Repasse, dez/2026) ====================

    /// <summary>
    /// O VALOR POR ATENDIMENTO de um tipo (BSV, acupuntura, consulta…) para um profissional, a partir do
    /// <paramref name="mes"/> (dez/2026, pedido do dono: "Dr. Lucas 150,00 80,00 40,00 30,00"). Sem convênio é o
    /// valor PADRÃO, que vale para todos os convênios e para o particular; com convênio, a exceção daquele
    /// convênio, que vence o padrão (a regra mais específica, <see cref="RegraDoRepasse.EscolherRegra"/>).
    ///
    /// É a mesma <see cref="RegraRepasse"/> de sempre (valor por atendimento, tipo, convênio, sem modalidade),
    /// sem migração. Mudar o valor não reescreve o passado: a regra que já valia antes do mês se encerra no fim
    /// do mês anterior e a nova começa no dia 1º (<see cref="ReajustarRegraAsync"/>); a que começa no próprio mês
    /// (ou depois) é só corrigida. Mês já apurado para o profissional é recusado: o valor apurado não muda.
    ///
    /// A consulta de especialidade (dez/2026) leva a <paramref name="especialidadeCodigo"/> do catálogo: o valor vale
    /// para a consulta daquela especialidade (<see cref="RegraDoRepasse.EscolherRegra"/>). Sem ela, só se corrige a
    /// regra de consulta de especialidade gravada antes do seletor; regra nova sem especialidade é recusada.
    /// </summary>
    public Task<RegraRepasse> DefinirValorAsync(
        int profissionalId, TipoCodigo tipo, string? convenioCodigo, decimal valor, DateOnly mes,
        string? operador = null, string? especialidadeCodigo = null, CancellationToken ct = default)
        => DefinirCelulaAsync(profissionalId, tipo, convenioCodigo, BaseRepasse.ValorPorAtendimento, valor, mes, operador, especialidadeCodigo, ct);

    /// <summary>
    /// O PERCENTUAL DO PRODUZIDO de um tipo para um profissional, a partir do <paramref name="mes"/> (21/12/2026, nova
    /// Gestão: "R$ ou %" na mesma célula). As mesmas regras do <see cref="DefinirValorAsync"/>: vigência a partir do mês,
    /// o passado não muda, mês apurado é recusado.
    /// </summary>
    public Task<RegraRepasse> DefinirPercentualAsync(
        int profissionalId, TipoCodigo tipo, string? convenioCodigo, decimal percentual, DateOnly mes,
        string? operador = null, string? especialidadeCodigo = null, CancellationToken ct = default)
        => DefinirCelulaAsync(profissionalId, tipo, convenioCodigo, BaseRepasse.PercentualDaReceita, percentual, mes, operador, especialidadeCodigo, ct);

    /// <summary>A recusa do número que não serve para a base (reais e centavos, ou 0 a 100).</summary>
    private static void ConferirNumero(BaseRepasse baseDaRegra, decimal numero)
    {
        if (baseDaRegra == BaseRepasse.PercentualDaReceita)
        {
            if (numero <= 0m || numero > 100m || decimal.Round(numero, 2) != numero)
                throw new InvalidOperationException("O percentual do repasse vai de 0 a 100 (ex.: 35).");
        }
        else if (numero <= 0m || decimal.Round(numero, 2) != numero)
            throw new InvalidOperationException("Informe o valor por atendimento, em reais e centavos (ex.: 80,00).");
    }

    /// <summary>O número da regra, na base dela.</summary>
    private static decimal? NumeroDa(RegraRepasse r)
        => r.Base == BaseRepasse.PercentualDaReceita ? r.Percentual : r.ValorPorAtendimento;

    private async Task<RegraRepasse> DefinirCelulaAsync(
        int profissionalId, TipoCodigo tipo, string? convenioCodigo, BaseRepasse baseDaRegra, decimal numero, DateOnly mes,
        string? operador, string? especialidadeCodigo, CancellationToken ct)
    {
        if (!Enum.IsDefined(tipo))
            throw new InvalidOperationException("Tipo de atendimento inválido.");
        ConferirNumero(baseDaRegra, numero);
        decimal? valor = baseDaRegra == BaseRepasse.ValorPorAtendimento ? numero : null;
        decimal? percentual = baseDaRegra == BaseRepasse.PercentualDaReceita ? numero : null;
        var (inicio, _) = MesInteiro(mes);
        var especialidade = await EspecialidadeDoCatalogoAsync(tipo, especialidadeCodigo, ct);
        await RecusarSeMesApuradoAsync(profissionalId, inicio, ct);

        var convenio = Limpar(convenioCodigo);
        RegraRepasse Nova() => new()
        {
            ProfissionalId = profissionalId, Base = baseDaRegra, ValorPorAtendimento = valor, Percentual = percentual,
            TipoGuia = tipo, ConvenioCodigo = convenio, EspecialidadeCodigo = especialidade, VigenteDe = inicio, Ativa = true
        };
        var atual = await RegraDaCelulaAsync(profissionalId, tipo, convenio, especialidade, inicio, ct);
        if (atual is null && tipo == TipoCodigo.ConsultaEspecialidade && especialidade is null)
            throw new InvalidOperationException(Modelos.ValoresDoRepasseNaTela.MensagemSemEspecialidade);
        if (atual is null) return await SalvarRegraAsync(Nova(), operador, ct);

        if (atual.Base == baseDaRegra && NumeroDa(atual) == numero) return atual;

        // A regra começa no mês escolhido (ou depois): é a deste mês em diante, e corrigir não toca no passado.
        if (atual.VigenteDe is { } de && de >= inicio)
            return await SalvarRegraAsync(new RegraRepasse
            {
                Id = atual.Id, ProfissionalId = atual.ProfissionalId, Base = baseDaRegra,
                ValorPorAtendimento = valor, Percentual = percentual, TipoGuia = atual.TipoGuia, ConvenioCodigo = atual.ConvenioCodigo,
                EspecialidadeCodigo = atual.EspecialidadeCodigo,
                ModalidadeCodigo = atual.ModalidadeCodigo, VigenteDe = inicio, VigenteAte = atual.VigenteAte,
                Ativa = true, Observacoes = atual.Observacoes
            }, operador, ct);

        if (atual.Base == baseDaRegra)
            return await ReajustarRegraAsync(atual.Id, valor, percentual, inicio, operador, ct);

        // A regra do mesmo alcance era na outra base (percentual ↔ reais): encerra no fim do mês anterior e nasce a nova.
        await EncerrarAsync(atual, inicio, operador, ct);
        return await SalvarRegraAsync(Nova(), operador, ct);
    }

    /// <summary>
    /// GRAVA O FORMULÁRIO DO VALOR DE UMA VEZ (dez/2026, pedido do dono: "só dá para colocar 1 especialidade. Como
    /// faremos com as outras? E se as outras forem valores diferentes?"): a lista de células (tipo, especialidade da
    /// consulta, convênio) com o valor de cada uma, ou nulo para tirar o valor. Cada célula segue as regras do
    /// <see cref="DefinirValorAsync"/> e do <see cref="RemoverValorAsync"/> (vigência a partir do mês, reajuste que
    /// guarda o passado, a regra que encerra e não se apaga), e o lote inteiro vai num ÚNICO SaveChanges: ou grava
    /// tudo, ou nada.
    ///
    /// Tudo é conferido antes de mexer: o valor legível, a especialidade do catálogo, a célula repetida. A célula que
    /// já está como pedido fica de fora; sem nenhuma mudança, nada se grava (nem a recusa do mês apurado, que só vem
    /// quando há o que mudar). Devolve quantas células mudaram.
    /// </summary>
    public async Task<int> DefinirValoresAsync(
        int profissionalId, IReadOnlyList<Modelos.ValorDaCelulaNoLote> valores, DateOnly mes,
        string? operador = null, CancellationToken ct = default)
    {
        var (inicio, _) = MesInteiro(mes);
        // O catálogo e as regras são lidos UMA vez para conferir o lote inteiro (a lista tem todas as especialidades).
        var catalogo = await new EspecialidadeCatalogoService(_repo).ListarAsync(ct);
        var regras = await _repo.RegrasRepasseAsync(profissionalId, ct);
        var celulas = new List<(TipoCodigo Tipo, string? Especialidade, string? Convenio, decimal? Valor, decimal? Percentual)>();
        foreach (var v in valores)
        {
            if (!Enum.IsDefined(v.Tipo))
                throw new InvalidOperationException("Tipo de atendimento inválido.");
            if (v.Valor is not null && v.Percentual is not null)
                throw new InvalidOperationException("Escolha um só: o valor em reais ou o percentual.");
            if (v.Valor is { } x) ConferirNumero(BaseRepasse.ValorPorAtendimento, x);
            if (v.Percentual is { } p) ConferirNumero(BaseRepasse.PercentualDaReceita, p);
            var especialidade = EspecialidadeDoCatalogo(v.Tipo, v.EspecialidadeCodigo, catalogo);
            var convenio = Limpar(v.ConvenioCodigo);
            if (celulas.Any(c => c.Tipo == v.Tipo
                                 && string.Equals(c.Especialidade, especialidade, StringComparison.OrdinalIgnoreCase)
                                 && string.Equals(c.Convenio, convenio, StringComparison.OrdinalIgnoreCase)))
                throw new InvalidOperationException("O mesmo valor veio duas vezes no formulário. Feche e abra de novo.");
            celulas.Add((v.Tipo, especialidade, convenio, v.Valor, v.Percentual));
        }

        var mudam = new List<(TipoCodigo Tipo, string? Especialidade, string? Convenio, decimal? Valor, decimal? Percentual)>();
        foreach (var c in celulas)
        {
            var atual = RegraDaCelula(regras, c.Tipo, c.Convenio, c.Especialidade, inicio);
            var igual = c.Valor is { } valor
                ? atual is { Base: BaseRepasse.ValorPorAtendimento } a && a.ValorPorAtendimento == valor
                : c.Percentual is { } percentual
                    ? atual is { Base: BaseRepasse.PercentualDaReceita } p && p.Percentual == percentual
                    : atual is null;
            if (igual) continue;
            if (atual is null && c.Tipo == TipoCodigo.ConsultaEspecialidade && c.Especialidade is null)
                throw new InvalidOperationException(Modelos.ValoresDoRepasseNaTela.MensagemSemEspecialidade);
            mudam.Add(c);
        }
        if (mudam.Count == 0) return 0;
        await RecusarSeMesApuradoAsync(profissionalId, inicio, ct);

        _emLote = true;
        try
        {
            foreach (var c in mudam)
            {
                if (c.Valor is { } valor)
                    await DefinirValorAsync(profissionalId, c.Tipo, c.Convenio, valor, mes, operador, c.Especialidade, ct);
                else if (c.Percentual is { } percentual)
                    await DefinirPercentualAsync(profissionalId, c.Tipo, c.Convenio, percentual, mes, operador, c.Especialidade, ct);
                else
                    await RemoverValorAsync(profissionalId, c.Tipo, c.Convenio, mes, operador, c.Especialidade, ct);
            }
            await _repo.SalvarAsync(ct);
        }
        catch
        {
            // Nada pela metade: o que ficou pendente no contexto não vai a um SaveChanges seguinte.
            _repo.DescartarAlteracoesPendentes();
            throw;
        }
        finally { _emLote = false; }
        return mudam.Count;
    }

    /// <summary>
    /// A especialidade do valor, como o catálogo a escreve (caixa do cadastro). Só a consulta tem especialidade;
    /// código que o catálogo não conhece é recusado, como o convênio fora do cadastro.
    /// </summary>
    private async Task<string?> EspecialidadeDoCatalogoAsync(TipoCodigo tipo, string? especialidadeCodigo, CancellationToken ct)
        => Limpar(especialidadeCodigo) is null ? null
            : EspecialidadeDoCatalogo(tipo, especialidadeCodigo, await new EspecialidadeCatalogoService(_repo).ListarAsync(ct));

    private static string? EspecialidadeDoCatalogo(TipoCodigo tipo, string? especialidadeCodigo, IReadOnlyList<EspecialidadeCadastro> catalogo)
    {
        if (Limpar(especialidadeCodigo) is not { } codigo) return null;
        if (!RegraDoRepasse.EhConsulta(tipo))
            throw new InvalidOperationException("A especialidade só vale para a consulta.");
        return catalogo.FirstOrDefault(e => string.Equals(e.Codigo, codigo, StringComparison.OrdinalIgnoreCase))?.Codigo
               ?? throw new InvalidOperationException(
                   $"A especialidade \"{codigo}\" não está no cadastro de especialidades. Escolha uma da lista.");
    }

    /// <summary>
    /// Tira o valor de um tipo (padrão ou de um convênio) a partir do <paramref name="mes"/>: a regra encerra no fim
    /// do mês anterior; a que começava no próprio mês é desativada. O passado não muda.
    /// </summary>
    public async Task RemoverValorAsync(
        int profissionalId, TipoCodigo tipo, string? convenioCodigo, DateOnly mes,
        string? operador = null, string? especialidadeCodigo = null, CancellationToken ct = default)
    {
        var (inicio, _) = MesInteiro(mes);
        await RecusarSeMesApuradoAsync(profissionalId, inicio, ct);
        if (await RegraDaCelulaAsync(profissionalId, tipo, Limpar(convenioCodigo), Limpar(especialidadeCodigo), inicio, ct) is { } atual)
            await EncerrarAsync(atual, inicio, operador, ct);
    }

    /// <summary>
    /// Encerra, no fim do mês anterior ao <paramref name="mes"/>, as regras ANTIGAS do profissional — as que a grade
    /// não escreve: sem tipo ou por modalidade (<see cref="Modelos.ValoresDoRepasseNaTela.EscritaPelaGrade"/>).
    /// Daí em diante valem só os valores da grade. Devolve quantas foram encerradas.
    /// </summary>
    public async Task<int> EncerrarRegrasAntigasAsync(
        int profissionalId, DateOnly mes, string? operador = null, CancellationToken ct = default)
    {
        var (inicio, fim) = MesInteiro(mes);
        await RecusarSeMesApuradoAsync(profissionalId, inicio, ct);
        var antigas = (await _repo.RegrasRepasseAsync(profissionalId, ct))
            .Where(r => r.Ativa && !Modelos.ValoresDoRepasseNaTela.EscritaPelaGrade(r) && (r.VigenteAte ?? DateOnly.MaxValue) >= inicio)
            .ToList();
        foreach (var r in antigas) await EncerrarAsync(r, inicio, operador, ct);
        return antigas.Count;
    }

    /// <summary>
    /// A regra que a célula da grade escreve: ativa, valendo a partir do mês (ou começando depois), do tipo, do
    /// convênio (nulo = padrão), da especialidade (nula = sem especialidade) e sem modalidade. A que vale no 1º dia
    /// do mês vem antes da que começa depois.
    /// </summary>
    private async Task<RegraRepasse?> RegraDaCelulaAsync(
        int profissionalId, TipoCodigo tipo, string? convenio, string? especialidade, DateOnly inicio, CancellationToken ct)
        => RegraDaCelula(await _repo.RegrasRepasseAsync(profissionalId, ct), tipo, convenio, especialidade, inicio);

    private static RegraRepasse? RegraDaCelula(
        IEnumerable<RegraRepasse> regras, TipoCodigo tipo, string? convenio, string? especialidade, DateOnly inicio)
        => regras
            .Where(r => r.Ativa && r.TipoGuia == tipo && Limpar(r.ModalidadeCodigo) is null
                        && string.Equals(Limpar(r.ConvenioCodigo), convenio, StringComparison.OrdinalIgnoreCase)
                        && string.Equals(Limpar(r.EspecialidadeCodigo), especialidade, StringComparison.OrdinalIgnoreCase)
                        && (r.VigenteAte ?? DateOnly.MaxValue) >= inicio)
            .OrderBy(r => r.VigenteEm(inicio) ? 0 : 1)
            .ThenBy(r => r.VigenteDe ?? DateOnly.MinValue)
            .FirstOrDefault();

    /// <summary>A regra deixa de valer a partir de <paramref name="inicio"/>: encerra na véspera, ou é desativada se começava ali.</summary>
    private Task<RegraRepasse> EncerrarAsync(RegraRepasse r, DateOnly inicio, string? operador, CancellationToken ct)
    {
        var comecaAqui = r.VigenteDe is { } de && de >= inicio;
        return SalvarRegraAsync(new RegraRepasse
        {
            Id = r.Id, ProfissionalId = r.ProfissionalId, Base = r.Base, Percentual = r.Percentual,
            ValorPorAtendimento = r.ValorPorAtendimento, TipoGuia = r.TipoGuia, ConvenioCodigo = r.ConvenioCodigo,
            EspecialidadeCodigo = r.EspecialidadeCodigo, ModalidadeCodigo = r.ModalidadeCodigo, VigenteDe = r.VigenteDe,
            VigenteAte = comecaAqui ? r.VigenteAte : inicio.AddDays(-1),
            Ativa = !comecaAqui, Observacoes = r.Observacoes
        }, operador, ct);
    }

    /// <summary>O mês (ou um depois dele) já apurado para o profissional: mudar o valor ali reescreveria o que foi lançado.</summary>
    private async Task RecusarSeMesApuradoAsync(int profissionalId, DateOnly inicio, CancellationToken ct)
    {
        var apurado = (await _repo.RepassesApuradosAsync(profissionalId, ct))
            .Where(r => !r.Cancelado && r.ProfissionalId == profissionalId && r.Fim >= inicio)
            .OrderBy(r => r.Inicio)
            .FirstOrDefault();
        if (apurado is not null)
            throw new InvalidOperationException(
                $"O repasse de {Modelos.ContaDoRepasseDoMes.NomeDoMes(apurado.Inicio)} deste profissional já foi fechado. "
                + "Estorne o fechamento para mudar o valor desse mês, ou mude o valor a partir do mês seguinte.");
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
           + (r.EspecialidadeCodigo is { } e ? $" · especialidade {e}" : string.Empty)
           + (r.ModalidadeCodigo is { } m ? $" · modalidade {m}" : string.Empty);

    private static string? Cortar(string? texto, int maximo)
        => texto is null ? null : texto.Length <= maximo ? texto : texto[..maximo];

    // ==================== Apuração ====================

    /// <summary>
    /// A apuração, os itens que ela paga (D94), a saída prevista no caixa e a auditoria, no MESMO SaveChanges.
    /// </summary>
    private async Task<RepasseApurado> GravarApuracaoAsync(
        int profissionalId, string profissional, DateOnly inicio, DateOnly fim, int atendimentos,
        decimal baseCalculo, decimal valor, string regraDescricao, int? categoriaId, string? operador,
        IReadOnlyList<Modelos.ItemDoRepasseDoMes> itens, CancellationToken ct, DateOnly? vencimento = null)
    {

        var lancamento = new LancamentoFinanceiro
        {
            Data = fim,
            // D94 (homologação 20/12/2026): sem vencimento, o repasse apurado sumia do A pagar e caía em "sem
            // data" nos próximos 90 dias, embora o cartão diga "já lançado a pagar". Vencer no fim do mês apurado
            // fazia a conta nascer vencida (homologação 21/12/2026: "venceu faz 21 dias"): vence no dia 10 do mês
            // seguinte, ou hoje, se esse dia já passou.
            DataVencimento = vencimento ?? Modelos.ContaDoRepasseDoMes.VencimentoDaConta(fim, DateOnly.FromDateTime(_agora())),
            Tipo = TipoLancamento.Saida,
            Descricao = $"Repasse {profissional} — {inicio:dd/MM/yyyy} a {fim:dd/MM/yyyy}",
            Valor = valor,
            Status = StatusLancamento.Previsto,
            // A43: sem escolha, a categoria "REPASSE" do Plano de contas (quando cadastrada).
            CategoriaFinanceiraId = categoriaId
                ?? await _repo.CategoriaAtivaPorCodigoAsync(Domain.Regras.CategoriaPorOrigem.Repasse, TipoLancamento.Saida, ct),
            Observacoes = $"{Modelos.ContaDoRepasseDoMes.Atendimentos(atendimentos)} · {regraDescricao}",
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
        "Parte das sessões deste mês já foi paga num fechamento de repasse anterior. "
        + "Cancele aquele fechamento antes de apurar o mês pelo atendimento, senão o profissional recebe duas vezes.";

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
    ///
    /// D250 (23/12/2026): a sessão de pacote e a guia de um mês já apurado que não estão em apuração viva nenhuma
    /// (concluídas ou lançadas depois do fechamento) entram do mesmo jeito, uma vez só, no primeiro mês aberto a partir
    /// do mês da sessão, com a regra e o preço do dia dela. A linha do mês fechado diz para onde foram e não soma.
    ///
    /// D293 (24/12/2026): a lista do mês FECHADO é o que o fechamento gravou, com o valor gravado, e a soma dela é o valor
    /// fechado. Mudar a regra, o preço ou a sessão depois, ou reabrir o mês de uma sessão, não refaz a conta de um mês
    /// fechado (<see cref="ComOGravado"/>). A apuração antiga, sem itens, continua como estava. E, na PREVISÃO, a sessão de
    /// valor fixo paga em partes, em dois meses abertos, conta o fixo só no primeiro deles.
    /// </summary>
    public async Task<IReadOnlyList<Modelos.LinhaDoRepasseDoMes>> DoMesAsync(DateOnly mes, CancellationToken ct = default)
    {
        var (inicio, fim) = MesInteiro(mes);
        // D38: as MESMAS sessões da DRE, da Mesa, dos Indicadores e da Margem (ProducaoPeloAtendimento), com quem
        // atendeu pelo horário (o substituído conta o profissional dele). Sem profissional, a sessão entra numa
        // linha de pendência, "Sem profissional no horário", como a main fazia, em vez de sumir.
        // D207: e a de convênio sem guia que conte cujo dinheiro entrou no balcão (ContaNoRepasse), pelo recebido.
        var realizadas = await ProducaoPeloAtendimento.RealizadasAsync(_repo, inicio, fim, ct);
        var pagamentos = realizadas.Count == 0 ? EntradasVazias
            : (await _repo.LancamentosDosAtendimentosAsync(realizadas.Select(s => s.Atendimento.Id).ToList(), ct))
                .Where(EntrouNoCaixa).ToLookup(l => l.AtendimentoId!.Value);
        var porAtendimento = realizadas
            .Where(s => ProducaoPeloAtendimento.ContaNoRepasse(s.Atendimento, pagamentos[s.Atendimento.Id].Sum(l => l.Valor)))
            .Select(s => ComoHorario(s.Atendimento, s.Horario))
            .ToList();
        var ids = porAtendimento.Select(a => a.AtendimentoId!.Value).ToHashSet();

        var codigos = (ids.Count == 0 ? [] : (await _repo.CodigosNoPeriodoParaLeituraAsync(inicio, fim, ct))
            // A mesma base da Produção pela tabela: fora só o "não aplicável"; a não conformidade é da guia e conta.
            .Where(c => ids.Contains(c.AtendimentoId) && c.Atendimento?.EstornadoEm is null
                        && c.Status != StatusCodigo.NaoAplicavel)
            .ToList())
            .ToLookup(c => c.AtendimentoId);
        var tabela = ids.Count == 0 ? null : await TabelaAtivaAsync(ct);
        // A sessão sem recebimento que debitou pacote não está aguardando pagamento (D94).
        var semRecebimento = ids.Where(id => pagamentos[id].Sum(l => l.Valor) <= 0m).ToList();
        var dePacote = (semRecebimento.Count == 0 ? [] : await _repo.AtendimentosComPacoteAsync(semRecebimento, ct)).ToHashSet();
        var regras = await _repo.RegrasRepasseAsync(null, ct);
        var marco = await RecebidosDesdeAsync(ct);
        var cobertura = new CoberturaDoRepasse((await _repo.RepassesApuradosAsync(null, ct)).Where(r => !r.Cancelado).ToList());

        var itensPorProfissional = new Dictionary<int, List<Modelos.ItemDoRepasseDoMes>>();
        var nomes = new Dictionary<int, string>();
        var parceiros = new Dictionary<int, int>();
        List<Modelos.ItemDoRepasseDoMes> ItensDe(Agendamento ag) => ItensDoProfissional(ag.ProfissionalId!.Value, ag.Profissional);
        List<Modelos.ItemDoRepasseDoMes> ItensDoProfissional(int profissionalId, Profissional? profissional)
        {
            nomes[profissionalId] = profissionalId == SemProfissional ? Modelos.ContaDoRepasseDoMes.NomeSemProfissional
                : profissional?.Rotulo ?? $"Profissional {profissionalId}";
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
                foreach (var (chave, itemDoCodigo) in ItensDosCodigos(doAtendimento, paciente, profissionalId, modalidade, regras, tabela!, cobertura))
                    // Passo 2: o que uma apuração viva já pagou (este código, ou a sessão pelo recebimento ou pacote) não
                    // entra de novo; a sessão continua na lista, dizendo em qual repasse foi (D250: antes ela sumia).
                    itens.Add(cobertura.JaPaga(atendimentoId, chave, apuracao) is { } outra
                            ? EmOutroRepasse(itemDoCodigo, Modelos.ContaDoRepasseDoMes.PagaNoRepasseDe(outra.Inicio), OutroMes(outra, apuracao))
                        : FicouFora(cobertura, apuracao, chave, itemDoCodigo) ? ParaOPrimeiroMesAberto(cobertura, profissionalId, dia, itemDoCodigo)
                        : ComOGravado(itemDoCodigo, apuracao, chave));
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
            var emOutroRepasse = 0m;
            RepasseApurado? pagaEmOutra = null;
            DateOnly? entraEm = null;
            foreach (var l in pagamentos[atendimentoId])
            {
                var chave = ItemRepasseApurado.ChaveDoPagamento(l.Id);
                if (cobertura.PagaEmOutra(chave, apuracao) is { } outra) { pagaEmOutra ??= outra; emOutroRepasse += l.Valor; continue; }
                if (apuracao is null || CoberturaDoRepasse.Cobre(apuracao, chave, PagoEm(l))) aqui.Add(l);
                else { entraEm ??= cobertura.MesDeEntrada(profissionalId, dia, PagoEm(l)); emOutroRepasse += l.Valor; }
            }
            var motivo = aqui.Count > 0 ? null
                : pagaEmOutra is not null ? Modelos.ContaDoRepasseDoMes.PagaNoRepasseDe(pagaEmOutra.Inicio)
                : entraEm is { } m ? Modelos.ContaDoRepasseDoMes.EntraNoRepasseDe(m)
                : null;
            var chaveDaSessao = ItemRepasseApurado.ChaveDaSessao(atendimentoId);
            var pacotePago = cobertura.JaPaga(atendimentoId, chaveDaSessao, apuracao);
            if (ItemParticular(atendimentoId, dia, paciente?.Nome ?? "—",
                    TipoComEspecialidade(CatalogoModalidades.Nome(ag.ModalidadeCodigo, ag.ModalidadePrevista), regraP), regraP,
                    aqui, SessaoParticular.Eh(paciente, ag.Particular), dePacote.Contains(atendimentoId),
                    cobertura.FixoJaPago(profissionalId, atendimentoId, dia, pagamentos[atendimentoId], apuracao), motivo,
                    pacotePago) is { } calculado)
            {
                var item = ComOGravado(calculado, apuracao);
                // D290: a receita da sessão que entrou em outro repasse; o fixo conta uma vez, aqui ou lá.
                if (emOutroRepasse > 0m)
                    item = item with
                    {
                        BaseNoOutroRepasse = emOutroRepasse,
                        ValorNoOutroRepasse = regraP?.Valor(emOutroRepasse, item.Valor > 0m || pacotePago is not null) ?? 0m
                    };
                itens.Add(item.PartesGravadas.Any(p => p.Chave == chaveDaSessao) && FicouFora(cobertura, apuracao, chaveDaSessao, item)
                    ? ParaOPrimeiroMesAberto(cobertura, profissionalId, dia, item)
                    : item.Motivo is null || item.AguardandoPagamento ? item
                    : item with { NoRepasseDe = pagaEmOutra?.Inicio ?? entraEm ?? OutroMes(pacotePago, apuracao) });
            }
        }

        // Passo 3: os pagamentos de sessões de meses JÁ APURADOS que chegaram depois da apuração e entram neste mês.
        // D293: e, com este mês fechado, os que a apuração dele pagou, mesmo que o mês da sessão tenha sido reaberto depois.
        if (cobertura.SessoesAnterioresDesde(inicio, fim) is { } desde)
        {
            var deMesFechado = UmHorarioPorAtendimento(await _repo.AgendamentosComAtendimentoAsync(desde, inicio.AddDays(-1), ct))
                .Where(a => cobertura.DaSessao(a.ProfissionalId!.Value, DateOnly.FromDateTime(a.DataHora)) is not null
                            || cobertura.DoMes(a.ProfissionalId!.Value, inicio, fim)?.Itens.Any(i => i.CanceladoEm is null && i.AtendimentoId == a.AtendimentoId) == true)
                .ToList();
            var anteriores = deMesFechado.Where(a => !Modelos.CasalNaAgenda.EhParceiro(a)).ToList();
            var pagosAntes = anteriores.Count == 0 ? EntradasVazias
                : (await _repo.LancamentosDosAtendimentosAsync(anteriores.Select(a => a.AtendimentoId!.Value).ToList(), ct))
                    .Where(EntrouNoCaixa).ToLookup(l => l.AtendimentoId!.Value);
            // D207: a de convênio só entra aqui sem guia que conte; com guia, o repasse dela é pelo código, à tabela.
            var deConvenioPagas = anteriores.Where(a => !SessaoParticular.Eh(a.Paciente, a.Particular) && pagosAntes[a.AtendimentoId!.Value].Any())
                .Select(a => a.AtendimentoId!.Value).ToHashSet();
            var comGuia = deConvenioPagas.Count == 0 ? []
                : (await _repo.CodigosNoPeriodoParaLeituraAsync(desde, inicio.AddDays(-1), ct))
                    .Where(c => deConvenioPagas.Contains(c.AtendimentoId) && c.Status != StatusCodigo.NaoAplicavel)
                    .Select(c => c.AtendimentoId).ToHashSet();
            foreach (var ag in anteriores.Where(a => !comGuia.Contains(a.AtendimentoId!.Value)))
            {
                var profissionalId = ag.ProfissionalId!.Value;
                var atendimentoId = ag.AtendimentoId!.Value;
                var dia = DateOnly.FromDateTime(ag.DataHora);
                // O pagamento atrasado de sessão de antes do marco não entra em mês nenhum (D51).
                if (marco is { } m && dia < m) continue;
                // Nula só com este mês fechado e o da sessão reaberto (D293): aí quem responde é a apuração deste mês.
                var daSessao = cobertura.DaSessao(profissionalId, dia)!;
                var apuracao = cobertura.DoMes(profissionalId, inicio, fim);
                // O mês aberto em que o pagamento entra; nulo no que uma apuração já pagou.
                DateOnly? EntraEm(LancamentoFinanceiro l)
                    => cobertura.PagaEmOutra(ItemRepasseApurado.ChaveDoPagamento(l.Id), null) is null
                       && !CoberturaDoRepasse.Cobre(daSessao, ItemRepasseApurado.ChaveDoPagamento(l.Id), PagoEm(l))
                        ? cobertura.MesDeEntrada(profissionalId, dia, PagoEm(l)) : null;
                var pagos = new List<LancamentoFinanceiro>();
                foreach (var l in pagosAntes[atendimentoId])
                {
                    // Mês apurado: mostra o que a apuração dele pagou. Mês aberto: o que ninguém pagou e entra aqui.
                    if (apuracao is not null ? CoberturaDoRepasse.TemItem(apuracao, ItemRepasseApurado.ChaveDoPagamento(l.Id)) : EntraEm(l) == inicio)
                        pagos.Add(l);
                }
                if (pagos.Count == 0) continue;

                var modalidade = ag.ModalidadeCodigo ?? ag.ModalidadePrevista.ToString();
                var regra = RegraDaSessaoParticular(regras, ag, profissionalId, dia, modalidade);
                var recebido = pagos.Sum(l => l.Valor);
                // D293: com outro pagamento dela a entrar num mês aberto anterior, o fixo é daquele mês, e aqui já conta como pago.
                var fixoJaPago = cobertura.FixoJaPago(profissionalId, atendimentoId, dia, pagosAntes[atendimentoId], apuracao)
                    || (apuracao is null && pagosAntes[atendimentoId].Any(l => EntraEm(l) is { } entrada && entrada < inicio));
                // A sessão dupla de valor fixo paga também o segundo componente (21/12/2026, RegraDaSessao).
                var valor = regra?.Valor(recebido, fixoJaPago) ?? 0m;
                ItensDe(ag).Add(ComOGravado(new Modelos.ItemDoRepasseDoMes(atendimentoId, dia, ag.Paciente?.Nome ?? "—",
                    RegraDoRepasse.NomeParticular,
                    TipoComEspecialidade(CatalogoModalidades.Nome(ag.ModalidadeCodigo, ag.ModalidadePrevista), regra),
                    recebido, valor, regra?.Descricao, RegraDoRepasse.CodigoParticular, null, regra?.Base,
                    Partes: regra is null ? null : PartesDosPagamentos(regra, pagos, valor),
                    Nota: Modelos.ContaDoRepasseDoMes.PagaDepoisDaApuracao(dia), DeOutroMes: true,
                    ConvenioSemGuia: !SessaoParticular.Eh(ag.Paciente, ag.Particular)), apuracao));
            }

            // D250: a guia e a sessão de pacote que o fechamento do mês delas não alcançou. Mês aberto: as que nenhuma
            // apuração viva pagou, no primeiro mês aberto a partir do mês da sessão. Mês apurado: as que a apuração dele pagou.
            var ficaramFora = (await _repo.SessoesForaDoRepasseAsync(desde, inicio.AddDays(-1), ct)).ToHashSet();
            var candidatas = deMesFechado.Where(a =>
            {
                var (profissionalId, atendimentoId, dia) = (a.ProfissionalId!.Value, a.AtendimentoId!.Value, DateOnly.FromDateTime(a.DataHora));
                if (marco is { } m && dia < m) return false;
                return cobertura.DoMes(profissionalId, inicio, fim) is { } daqui
                    ? daqui.Itens.Any(i => i.CanceladoEm is null && i.AtendimentoId == atendimentoId)
                    : ficaramFora.Contains(atendimentoId) && cobertura.DaSessao(profissionalId, dia)!.Itens.Count > 0
                      && cobertura.MesDeEntrada(profissionalId, dia, dia) == inicio;
            }).ToList();
            if (candidatas.Count > 0)
            {
                var idsFora = candidatas.Select(a => a.AtendimentoId!.Value).ToHashSet();
                var guias = (await _repo.CodigosNoPeriodoParaLeituraAsync(MesInteiro(DateOnly.FromDateTime(candidatas.Min(a => a.DataHora))).Inicio, inicio.AddDays(-1), ct))
                    .Where(c => idsFora.Contains(c.AtendimentoId) && c.Atendimento?.EstornadoEm is null && c.Status != StatusCodigo.NaoAplicavel)
                    .ToLookup(c => c.AtendimentoId);
                if (guias.Count > 0) tabela ??= await TabelaAtivaAsync(ct);
                // A sessão de pacote não tem guia nem recebimento: o dinheiro mora no pacote.
                var semDinheiro = candidatas.Where(a => !guias.Contains(a.AtendimentoId!.Value) && !Modelos.CasalNaAgenda.EhParceiro(a)
                        && SessaoParticular.Eh(a.Paciente, a.Particular) && pagosAntes[a.AtendimentoId!.Value].Sum(l => l.Valor) <= 0m)
                    .Select(a => a.AtendimentoId!.Value).ToList();
                var pacotesAntes = (semDinheiro.Count == 0 ? [] : await _repo.AtendimentosComPacoteAsync(semDinheiro, ct)).ToHashSet();
                foreach (var ag in candidatas)
                {
                    var profissionalId = ag.ProfissionalId!.Value;
                    var atendimentoId = ag.AtendimentoId!.Value;
                    var dia = DateOnly.FromDateTime(ag.DataHora);
                    var modalidade = ag.ModalidadeCodigo ?? ag.ModalidadePrevista.ToString();
                    var apuracao = cobertura.DoMes(profissionalId, inicio, fim);
                    var daSessao = cobertura.DaSessao(profissionalId, dia)!;
                    bool Entra(string chave, Modelos.ItemDoRepasseDoMes item)
                        => apuracao is not null ? CoberturaDoRepasse.TemItem(apuracao, chave) : FicouFora(cobertura, daSessao, chave, item);

                    // A sessão que já entrou neste mês pelo recebimento atrasado (D94, acima) não entra de novo pela guia.
                    var jaEntrou = itensPorProfissional.GetValueOrDefault(profissionalId)?.Any(i => i.AtendimentoId == atendimentoId) == true;
                    if (!jaEntrou)
                        foreach (var (chave, item) in ItensDosCodigos(guias[atendimentoId], ag.Paciente, profissionalId, modalidade, regras, tabela ?? [], cobertura))
                            if (Entra(chave, item))
                                ItensDe(ag).Add(ComOGravado(item with { DeOutroMes = true, Nota = Modelos.ContaDoRepasseDoMes.FicouForaDoFechamentoDe(dia) }, apuracao, chave));

                    // Com o mês fechado, a linha do recebimento (passo 3) já traz tudo o que ele pagou da sessão (D293).
                    if (!pacotesAntes.Contains(atendimentoId) || (apuracao is not null && jaEntrou)) continue;
                    var regra = RegraDaSessaoParticular(regras, ag, profissionalId, dia, modalidade);
                    var chaveDaSessao = ItemRepasseApurado.ChaveDaSessao(atendimentoId);
                    if (ItemParticular(atendimentoId, dia, ag.Paciente?.Nome ?? "—",
                            TipoComEspecialidade(CatalogoModalidades.Nome(ag.ModalidadeCodigo, ag.ModalidadePrevista), regra), regra, [],
                            particular: true, dePacote: true, cobertura.FixoJaPago(profissionalId, atendimentoId, dia, pagosAntes[atendimentoId], apuracao),
                            motivoSemPagamento: null, pacotePagoEmOutra: null) is { Motivo: null } doPacote && Entra(chaveDaSessao, doPacote))
                        ItensDe(ag).Add(ComOGravado(doPacote with
                        {
                            DeOutroMes = true,
                            Nota = $"{doPacote.Nota} · {Modelos.ContaDoRepasseDoMes.FicouForaDoFechamentoDe(dia)}"
                        }, apuracao));
                }
            }
        }

        // D293: o que uma apuração deste mês pagou e nenhuma linha acima mostrou, porque a sessão mudou depois.
        var naLista = itensPorProfissional.Values.SelectMany(i => i).Where(i => i.DoFechamento)
            .SelectMany(i => i.PartesGravadas).Select(p => p.Chave).ToHashSet(StringComparer.Ordinal);
        var semLinha = cobertura.TodasDoMes(inicio, fim)
            .SelectMany(a => a.Itens.Where(i => i.CanceladoEm is null && !naLista.Contains(i.Chave)).Select(i => (Apuracao: a, Item: i)))
            .ToList();
        if (semLinha.Count > 0)
        {
            var sessoes = (await _repo.AtendimentosPorIdAsync(semLinha.Select(x => x.Item.AtendimentoId).Distinct().ToList(), ct))
                .ToDictionary(a => a.Id);
            foreach (var g in semLinha.GroupBy(x => (x.Apuracao.ProfissionalId, x.Item.AtendimentoId, x.Item.CodigoFaturamentoId)))
                ItensDoProfissional(g.Key.ProfissionalId, g.First().Apuracao.Profissional).Add(SoDoFechamento(
                    g.First().Apuracao, g.Select(x => x.Item).ToList(), sessoes.GetValueOrDefault(g.Key.AtendimentoId), inicio));
        }

        // A conta a pagar de cada apuração do mês (homologação 21/12/2026): a cancelada fora do Repasse (antes de Contas
        // recusar) deixava a linha "Apurado · já lançado a pagar" sem conta nenhuma no caixa.
        var profissionais = itensPorProfissional.Where(kv => kv.Value.Count > 0 || parceiros.ContainsKey(kv.Key)).Select(kv => kv.Key).ToList();
        var apuracoes = profissionais.Where(id => id != SemProfissional)
            .Select(id => (Id: id, Apuracao: cobertura.DoMes(id, inicio, fim)))
            .Where(a => a.Apuracao is not null)
            .ToDictionary(a => a.Id, a => a.Apuracao!);
        var idsDasContas = apuracoes.Values.Select(a => a.LancamentoFinanceiroId).OfType<int>().Distinct().ToList();
        var contas = idsDasContas.Count == 0 ? new Dictionary<int, LancamentoFinanceiro>()
            : (await _repo.LancamentosPorIdAsync(idsDasContas, ct)).ToDictionary(l => l.Id);

        return itensPorProfissional
            .Where(kv => kv.Value.Count > 0 || parceiros.ContainsKey(kv.Key))
            .Select(kv => new Modelos.LinhaDoRepasseDoMes(kv.Key, nomes[kv.Key],
                kv.Value.Select(i => ForaSeAntesDoMarco(i, marco))
                    .OrderBy(i => i.Data).ThenBy(i => i.Paciente, StringComparer.CurrentCultureIgnoreCase).ToList(),
                apuracoes.GetValueOrDefault(kv.Key), parceiros.GetValueOrDefault(kv.Key), marco,
                apuracoes.TryGetValue(kv.Key, out var ap) ? SituacaoDaConta(ap, contas) : null)
            {
                ContaVenceEm = ContaDe(ap, contas)?.DataVencimento,
                ContaPagaEm = ContaDe(ap, contas) is { Status: StatusLancamento.Realizado } paga ? paga.DataPagamento ?? paga.Data : null
            })
            // A pendência "Sem profissional no horário" vai para o fim: é cadastro que falta, não repasse.
            .OrderBy(l => l.SemProfissional)
            .ThenByDescending(l => l.Valor).ThenBy(l => l.Profissional, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
    }

    private async Task<List<PrecoConvenio>> TabelaAtivaAsync(CancellationToken ct)
        => (await _repo.PrecosConvenioAsync(true, ct)).Where(p => p.Ativo).ToList();

    /// <summary>
    /// Os itens de convênio de uma sessão: um por código, ao preço da tabela do dia dela, com a regra do dia. O valor
    /// fixo entra uma vez por sessão e regra; o que uma apuração viva já pagou conta (D250: a segunda guia da mesma
    /// regra, lançada depois do fechamento, não paga o fixo de novo).
    /// </summary>
    private static List<(string Chave, Modelos.ItemDoRepasseDoMes Item)> ItensDosCodigos(IEnumerable<CodigoFaturamento> codigos,
        Paciente? paciente, int profissionalId, string modalidade, IReadOnlyList<RegraRepasse> regras,
        IReadOnlyList<PrecoConvenio> tabela, CoberturaDoRepasse cobertura)
    {
        var lidos = codigos.OrderBy(c => c.Ordem).ThenBy(c => c.Id).Select(c =>
        {
            var pac = c.Atendimento!.Paciente;
            var convenio = pac?.ConvenioCodigo ?? pac?.Convenio.ToString() ?? string.Empty;
            var data = c.Atendimento.Data;
            var chave = ItemRepasseApurado.ChaveDoCodigo(c.Id);
            return (Codigo: c, Chave: chave, Nome: pac?.Nome ?? paciente?.Nome ?? "—", Convenio: convenio, Data: data,
                Preco: PrecoConvenioService.Escolher(tabela, convenio, c.Tipo, data, c.Especialidade)?.Valor ?? 0m,
                Regra: RegraDoRepasse.EscolherRegra(regras, profissionalId, data, [convenio], c.Tipo, modalidade, RegraDoRepasse.EspecialidadeDoCodigo(c)),
                Pago: cobertura.PagouComValor(c.AtendimentoId, chave));
        }).ToList();
        var fixosPagos = lidos.Where(x => x.Pago && x.Regra?.Base == BaseRepasse.ValorPorAtendimento).Select(x => x.Regra!.Id).ToHashSet();
        return lidos.Select(x =>
        {
            var valor = x.Regra is null ? 0m
                : Modelos.ContaDoRepasseDoMes.Valor(x.Regra, x.Preco, x.Regra.Base == BaseRepasse.ValorPorAtendimento && !x.Pago && !fixosPagos.Add(x.Regra.Id));
            return (x.Chave, new Modelos.ItemDoRepasseDoMes(x.Codigo.AtendimentoId, x.Data, x.Nome,
                CatalogoConvenios.NomeOuCodigo(x.Convenio),
                TipoComEspecialidade(Modelos.AtendimentoDoBalcaoNaTela.RotularTipo(x.Codigo.Tipo), x.Regra),
                x.Preco, valor, x.Regra?.Descricao, x.Convenio, x.Codigo.Tipo, x.Regra?.Base,
                Partes: x.Regra is null ? null : [new Modelos.ParteDoItemDoRepasse(x.Chave, x.Codigo.Id, null, x.Preco, valor)]));
        }).ToList();
    }

    /// <summary>
    /// A pergunta da D250, a mesma no mês fechado (para dizer para onde foi) e no mês em que entra (para pagar): o
    /// fechamento do mês da sessão tem itens e não tem este, nenhuma apuração viva pagou a chave nem a sessão de outra
    /// forma, e há o que pagar. O percentual sem preço na tabela também passa: quem recusa o R$ 0,00 é o Apurar (D98).
    /// </summary>
    private static bool FicouFora(CoberturaDoRepasse cobertura, RepasseApurado? fechamento, string chave, Modelos.ItemDoRepasseDoMes item)
        => fechamento is not null && item.Regra is not null
           && (item.Valor > 0m || item is { SemPreco: true, BaseDaRegra: BaseRepasse.PercentualDaReceita })
           && CoberturaDoRepasse.ForaDa(fechamento, chave) && cobertura.JaPaga(item.AtendimentoId, chave, null) is null;

    private static Modelos.ItemDoRepasseDoMes ParaOPrimeiroMesAberto(CoberturaDoRepasse cobertura, int profissionalId, DateOnly dia, Modelos.ItemDoRepasseDoMes item)
    {
        var mes = cobertura.MesDeEntrada(profissionalId, dia, dia);
        return EmOutroRepasse(item, Modelos.ContaDoRepasseDoMes.FicouForaEntraNoRepasseDe(mes), mes);
    }

    /// <summary>O item que fica na lista do mês da sessão com R$ 0,00, dizendo em que repasse está, e nada para gravar.</summary>
    private static Modelos.ItemDoRepasseDoMes EmOutroRepasse(Modelos.ItemDoRepasseDoMes item, string motivo, DateOnly? mes)
        => item with { Valor = 0m, Partes = null, Nota = null, Motivo = motivo, NoRepasseDe = mes, ValorNoOutroRepasse = item.Valor };

    /// <summary>
    /// A linha da sessão com o que o fechamento deste mês gravou dela (D293): a base, o valor e as partes são os gravados, e
    /// o motivo sai, porque ela foi paga aqui. O item que o fechamento não pagou, o mês aberto e a apuração antiga, sem
    /// itens, passam como vieram. Quando o valor de hoje já não é o que pagou, a lista mostra o do fechamento.
    /// A sessão que hoje não tem receita nem repasse (o recebimento foi cancelado depois) fica como está hoje, e o que o
    /// fechamento pagou por ela vem na linha à parte (<see cref="SoDoFechamento"/>): a DRE e a Margem não a contam.
    /// </summary>
    private static Modelos.ItemDoRepasseDoMes ComOGravado(Modelos.ItemDoRepasseDoMes item, RepasseApurado? apuracao, string? chaveDoCodigo = null)
    {
        var gravados = CoberturaDoRepasse.GravadosDe(apuracao, item.AtendimentoId, chaveDoCodigo);
        var (@base, valor) = (gravados.Sum(i => i.Base), gravados.Sum(i => i.Valor));
        if (gravados.Count == 0 || (item is { Base: 0m, Valor: 0m } && (@base, valor) != (0m, 0m))) return item;
        return item with
        {
            Base = @base,
            Valor = valor,
            Regra = item.Regra is not null && (valor == 0m || valor == item.Valor) ? item.Regra
                : Modelos.ContaDoRepasseDoMes.ValorDoFechamento(apuracao!.RegraDescricao),
            Motivo = null,
            Partes = PartesDe(gravados),
            BaseDeHoje = item.Base
        };
    }

    /// <summary>
    /// A linha do que o fechamento pagou e já não está assim no mês (D293): a sessão estornada, a que ganhou guia, perdeu o
    /// recebimento ou trocou de profissional ou de dia. Sem ela a lista somaria menos do que o valor fechado.
    /// </summary>
    private static Modelos.ItemDoRepasseDoMes SoDoFechamento(RepasseApurado apuracao, IReadOnlyList<ItemRepasseApurado> gravados,
        Atendimento? sessao, DateOnly inicioDoMes)
    {
        var codigo = gravados[0].CodigoFaturamentoId is { } id ? sessao?.Codigos.FirstOrDefault(c => c.Id == id) : null;
        var ficha = sessao?.Paciente?.ConvenioCodigo ?? sessao?.Paciente?.Convenio.ToString() ?? string.Empty;
        var deConvenio = gravados[0].CodigoFaturamentoId is not null;
        return new Modelos.ItemDoRepasseDoMes(gravados[0].AtendimentoId, gravados[0].DataAtendimento, sessao?.Paciente?.Nome ?? "—",
            deConvenio ? CatalogoConvenios.NomeOuCodigo(ficha) : RegraDoRepasse.NomeParticular,
            codigo is not null ? Modelos.AtendimentoDoBalcaoNaTela.RotularTipo(codigo.Tipo)
                : sessao is null ? "—" : Modelos.ContaDoRepasseDoMes.NomeDoAtendimento(CatalogoModalidades.Nome(sessao.ModalidadeCodigo, sessao.Modalidade)),
            gravados.Sum(i => i.Base), gravados.Sum(i => i.Valor), Modelos.ContaDoRepasseDoMes.ValorDoFechamento(apuracao.RegraDescricao),
            deConvenio ? ficha : RegraDoRepasse.CodigoParticular, codigo?.Tipo,
            Partes: PartesDe(gravados), Nota: Modelos.ContaDoRepasseDoMes.PagaNesteFechamento(sessao?.Estornado == true),
            DeOutroMes: gravados[0].DataAtendimento < inicioDoMes)
        { BaseDeHoje = 0m, SoNoFechamento = true };
    }

    private static List<Modelos.ParteDoItemDoRepasse> PartesDe(IEnumerable<ItemRepasseApurado> gravados)
        => gravados.Select(i => new Modelos.ParteDoItemDoRepasse(i.Chave, i.CodigoFaturamentoId, i.LancamentoFinanceiroId, i.Base, i.Valor)).ToList();

    /// <summary>O mês da apuração que pagou, quando não é a da própria linha: aí nada foi para outro repasse.</summary>
    private static DateOnly? OutroMes(RepasseApurado? pagou, RepasseApurado? daLinha)
        => pagou is null || pagou.Id == daLinha?.Id ? null : pagou.Inicio;

    private static LancamentoFinanceiro? ContaDe(RepasseApurado? apuracao, IReadOnlyDictionary<int, LancamentoFinanceiro> contas)
        => apuracao?.LancamentoFinanceiroId is { } id ? contas.GetValueOrDefault(id) : null;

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
    /// e sem nada para gravar — nem ela, nem pagamento dela que chegue depois. O que um fechamento já pagou fica (D293):
    /// pôr o marco depois não desfaz o valor gravado.
    /// </summary>
    private static Modelos.ItemDoRepasseDoMes ForaSeAntesDoMarco(Modelos.ItemDoRepasseDoMes item, DateOnly? marco)
        => marco is { } m && item.Data < m && !item.DoFechamento
            ? item with { Valor = 0m, Motivo = Modelos.ContaDoRepasseDoMes.MotivoAntesDoMarco(m), Nota = null, Partes = null, AntesDoMarco = true, NoRepasseDe = null, ValorNoOutroRepasse = 0m }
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
        // A especialidade da consulta (dez/2026): a do atendimento e, sem ela, a prevista no horário.
        EspecialidadeConsulta = a.EspecialidadeConsulta ?? h?.EspecialidadeConsulta,
        EspecialidadeConsultaCodigo = RegraDoRepasse.EspecialidadeDoAtendimento(a) ?? h?.EspecialidadeConsultaCodigo,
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

    /// <summary>
    /// A regra da sessão particular: a do particular e, na particular de ficha sem guia, a do convênio da ficha;
    /// sem elas, o valor do tipo da sessão (dez/2026, <see cref="RegraDoRepasse.EscolherRegraParticular"/>). Na
    /// sessão dupla de valor fixo vem junto a regra do segundo componente (decisão do Lucas em 21/12/2026,
    /// <see cref="RegraDoRepasse.EscolherRegraDaSessaoParticular"/>): acupuntura + eletro paga as duas, como no convênio.
    /// </summary>
    private static RegraDaSessao? RegraDaSessaoParticular(
        IReadOnlyList<RegraRepasse> regras, Agendamento ag, int profissionalId, DateOnly dia, string modalidade)
    {
        var ficha = ag.Paciente?.ConvenioCodigo ?? ag.Paciente?.Convenio.ToString() ?? RegraDoRepasse.CodigoParticular;
        string[] codigosDaRegra = CatalogoConvenios.GeraGuia(ficha)
            ? [RegraDoRepasse.CodigoParticular]
            : [RegraDoRepasse.CodigoParticular, ficha];
        var modalidadeBase = string.IsNullOrWhiteSpace(ag.ModalidadeCodigo)
            ? ag.ModalidadePrevista : CatalogoModalidades.Base(ag.ModalidadeCodigo);
        // A especialidade da consulta (dez/2026): a do atendimento e, sem ela, a prevista no horário.
        var especialidade = RegraDoRepasse.EspecialidadeDoAtendimento(ag.Atendimento)
                            ?? Limpar(ag.EspecialidadeConsultaCodigo) ?? ag.EspecialidadeConsulta?.ToString();
        return RegraDoRepasse.EscolherRegraDaSessaoParticular(regras, profissionalId, dia, codigosDaRegra, modalidadeBase,
            modalidade, especialidade);
    }

    /// <summary>
    /// "Consulta de especialidade · Psiquiatria": o tipo do item com a especialidade, quando o valor que pagou é o da
    /// especialidade (dez/2026). O demonstrativo agrupa por esse texto, e é assim que o valor diferente se explica.
    /// </summary>
    private static string TipoComEspecialidade(string tipo, RegraRepasse? regra)
        => TipoComEspecialidade(tipo, regra?.EspecialidadeCodigo);

    private static string TipoComEspecialidade(string tipo, RegraDaSessao? regra)
        => TipoComEspecialidade(tipo, regra?.EspecialidadeCodigo);

    // "Acupuntura (apenas)" é nome de catálogo: no repasse e no demonstrativo vai "Acupuntura" (21/12/2026).
    private static string TipoComEspecialidade(string tipo, string? especialidadeDaRegra)
    {
        var nome = Modelos.ContaDoRepasseDoMes.NomeDoAtendimento(tipo);
        return Limpar(especialidadeDaRegra) is { } e ? $"{nome} · {CatalogoEspecialidades.Nome(e)}" : nome;
    }

    /// <summary>A conta a pagar da apuração: em aberto, paga, cancelada fora do Repasse ou inexistente.</summary>
    internal static Modelos.ContaDaApuracao SituacaoDaConta(RepasseApurado apuracao, IReadOnlyDictionary<int, LancamentoFinanceiro> contas)
        => apuracao.LancamentoFinanceiroId is not { } id || !contas.TryGetValue(id, out var conta) ? Modelos.ContaDaApuracao.SemConta
            : conta.Status switch
            {
                StatusLancamento.Cancelado => Modelos.ContaDaApuracao.Cancelada,
                StatusLancamento.Realizado => Modelos.ContaDaApuracao.Paga,
                _ => Modelos.ContaDaApuracao.EmAberto
            };

    /// <summary>
    /// As linhas gravadas de um item particular, uma por pagamento (chave <c>P:{lançamento}</c>), D94. No
    /// percentual, cada uma com a parte dela e a última com o resto, para a soma dar o valor do item; no
    /// fixo, o valor vai inteiro no primeiro pagamento (na sessão dupla, a soma das duas regras, 21/12/2026).
    /// </summary>
    private static IReadOnlyList<Modelos.ParteDoItemDoRepasse> PartesDosPagamentos(
        RegraDaSessao regra, IReadOnlyList<LancamentoFinanceiro> pagos, decimal valorDoItem)
    {
        var partes = new List<Modelos.ParteDoItemDoRepasse>();
        var restante = valorDoItem;
        for (var i = 0; i < pagos.Count; i++)
        {
            var l = pagos[i];
            var valor = i == pagos.Count - 1 ? restante
                : regra.Base == BaseRepasse.ValorPorAtendimento ? (i == 0 ? valorDoItem : 0m)
                : regra.Valor(l.Valor, false);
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
    ///
    /// A sessão dupla de valor fixo (acupuntura + eletro, BSV + acupuntura) soma a regra do segundo componente,
    /// também na sessão de pacote (decisão do Lucas em 21/12/2026, <see cref="RegraDaSessao"/>).
    /// </summary>
    private static Modelos.ItemDoRepasseDoMes? ItemParticular(int atendimentoId, DateOnly dia, string paciente,
        string tipo, RegraDaSessao? regra, IReadOnlyList<LancamentoFinanceiro> pagos, bool particular, bool dePacote,
        bool fixoJaPago, string? motivoSemPagamento, RepasseApurado? pacotePagoEmOutra)
    {
        var recebido = pagos.Sum(l => l.Valor);
        if (recebido > 0m)
        {
            var valor = regra?.Valor(recebido, fixoJaPago) ?? 0m;
            return new Modelos.ItemDoRepasseDoMes(atendimentoId, dia, paciente, RegraDoRepasse.NomeParticular, tipo,
                recebido, valor, regra?.Descricao, RegraDoRepasse.CodigoParticular, null, regra?.Base,
                Partes: regra is null ? null : PartesDosPagamentos(regra, pagos, valor), ConvenioSemGuia: !particular);
        }
        // Convênio sem guia e sem recebimento fica fora; com o recebimento em outro repasse, a linha diz em qual (D207).
        if (!particular && motivoSemPagamento is null) return null;
        if (motivoSemPagamento is null && dePacote && pacotePagoEmOutra is null
            && regra is { Base: BaseRepasse.ValorPorAtendimento })
        {
            var valor = regra.Valor(0m, fixoJaPago);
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
            0m, 0m, regra?.Descricao, RegraDoRepasse.CodigoParticular, null, Motivo: motivo, ConvenioSemGuia: !particular);
    }

    /// <summary>
    /// Apura o repasse do MÊS de um profissional pelo atendimento: grava a apuração e a saída PREVISTA
    /// no caixa no mesmo SaveChanges. Recusa: mês já apurado, código de convênio sem preço na tabela numa
    /// regra de percentual (sairia R$ 0,00 e o mês fecharia assim, D98), valor zero e sessão que o
    /// fechamento por guia recebida já pagou. <paramref name="vencimento"/> (21/12/2026) é o dia em que a conta a pagar
    /// vence; sem ele, <see cref="Modelos.ContaDoRepasseDoMes.VencimentoDaConta"/>. Data que já passou é recusada: a conta
    /// nunca nasce vencida.
    /// </summary>
    public async Task<RepasseApurado> ApurarDoMesAsync(
        int profissionalId, DateOnly mes, string? operador = null, CancellationToken ct = default, DateOnly? vencimento = null)
    {
        if (vencimento is { } vence && vence < DateOnly.FromDateTime(_agora()))
            throw new InvalidOperationException(Modelos.ContaDoRepasseDoMes.MensagemVencimentoNoPassado);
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
            linha.Itens.Where(i => i.Motivo is null && i.Regra is not null).ToList(), ct, vencimento);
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

        // A conta já paga: cancelar aqui apagaria do caixa um dinheiro que saiu. Primeiro o pagamento se desfaz em Contas.
        var conta = apurado.LancamentoFinanceiroId is { } contaId ? await _repo.ObterLancamentoAsync(contaId, ct) : null;
        if (conta is { Status: StatusLancamento.Realizado })
            throw new InvalidOperationException(Modelos.ContaDoRepasseDoMes.MensagemEstornoJaPago);

        apurado.CanceladoEm = DateTime.Now;
        apurado.MotivoCancelamento = motivo.Trim();
        // D94: os itens voltam a valer para outra apuração (o estorno). A cópia do CanceladoEm é o que o
        // índice único filtrado enxerga.
        foreach (var item in apurado.Itens.Where(i => i.CanceladoEm is null))
            item.CanceladoEm = apurado.CanceladoEm;

        if (conta is { } lancamento && lancamento.Status != StatusLancamento.Cancelado)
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

    private static string? Limpar(string? valor)
        => string.IsNullOrWhiteSpace(valor) ? null : valor.Trim();
}

using Clinica.Domain;

namespace Clinica.Application.CentroDeComando;

/// <summary>
/// O preço de UMA sessão no dia do serviço, sem consultar guias (previsao-agenda.md §2).
/// Componentes do convênio derivados em memória conforme as regras locais
/// (<c>Clinica.Domain/Regras</c>: RegraUnimedPadrao, RegraUnimedIntercambio, RegraAmil,
/// RegraPetrobras, RegraConsultaAvulsa e RegraGenerica), sem criar, pesquisar nem exigir guia.
/// Preço ausente, vencido ou ambíguo é PENDÊNCIA, nunca zero.
/// </summary>
public static class ValorizacaoDaSessao
{
    public const string PendenciaSemPreco = "Pendência de valorização: sem preço vigente na tabela";
    public const string PendenciaRotacaoPetrobras = "Petrobras: rotação da acupuntura em revisão (depende do histórico do mês)";
    public const string PendenciaAplicativo = "Aplicativo desconhecido: adicional em revisão";
    public const string PendenciaPagadorADefinir = "Pagador a definir";
    public const string PendenciaPlanoSemCodigo = "Convênio sem código de plano";
    public const string PendenciaPlanoSemConfiguracao = "Plano personalizado sem configuração conferida";
    public const string PendenciaSemCobertura = "Plano sem cobertura para o serviço";
    public const string PendenciaProfissionalTarifaDiferenciada = "Profissional não identificado e há tarifa diferenciada";

    /// <summary>O que a sessão precisa para ser valorizada (vem do horário ou do atendimento).</summary>
    public sealed record Pedido(
        DateOnly Data,
        ModalidadeAtendimento Modalidade,
        PagadorInformado Pagador,
        Especialidade? Especialidade,
        bool ColetaPreventivo,
        int? ProfissionalId,
        bool? PossuiApp,
        bool? CasalTitular,
        bool EmCasal,
        string? ModalidadeCodigo = null,
        string? EspecialidadeCodigo = null);

    public static ValorDaSessao Valorizar(Pedido p, LeituraDaAgenda leitura)
    {
        return p.Pagador.Tipo switch
        {
            TipoPagador.Particular => new ValorDaSessao(new[] { Particular(p, leitura) }),
            TipoPagador.Convenio => new ValorDaSessao(Convenio(p, leitura)),
            _ => new ValorDaSessao(new[] { new ComponenteValorizado(Rotulo(p.Modalidade), null, null, PendenciaPagadorADefinir) }),
        };
    }

    // ─────────────── Particular: uma referência por sessão ───────────────

    private static ComponenteValorizado Particular(Pedido p, LeituraDaAgenda leitura)
    {
        var nome = Rotulo(p.Modalidade);
        var candidatos = leitura.PrecosParticular
            .Where(t => t.Ativo && Vigente(t.VigenteDe, t.VigenteAte, p.Data))
            .Where(t => PontosDaModalidade(t, p) >= 0 && PontosDaEspecialidade(t, p) >= 0)
            .ToList();

        // Sem profissional: só vale se o preço for uniforme entre as tarifas possíveis.
        if (p.ProfissionalId is null)
        {
            var semProf = candidatos.Where(t => t.ProfissionalId is null).ToList();
            var melhorSemProf = MelhorParticular(semProf, p);
            var valoresPossiveis = candidatos.Where(t => t.ProfissionalId is not null)
                .GroupBy(t => t.ProfissionalId)
                .Select(g => MelhorParticular(g.ToList(), p)!.Valor)
                .Concat(melhorSemProf is null ? Array.Empty<decimal>() : new[] { melhorSemProf.Valor })
                .Distinct().ToList();
            if (candidatos.Any(t => t.ProfissionalId is not null) && valoresPossiveis.Count > 1)
                return new ComponenteValorizado(nome, null, null, PendenciaProfissionalTarifaDiferenciada);
            var escolhido = melhorSemProf ?? MelhorParticular(candidatos, p);
            return escolhido is null
                ? new ComponenteValorizado(nome, null, null, PendenciaSemPreco)
                : new ComponenteValorizado(nome, null, MetadeDoCasal(escolhido.Valor, p), null);
        }

        var proprio = candidatos.Where(t => t.ProfissionalId is null || t.ProfissionalId == p.ProfissionalId).ToList();
        var melhor = MelhorParticular(proprio, p);
        return melhor is null
            ? new ComponenteValorizado(nome, null, null, PendenciaSemPreco)
            : new ComponenteValorizado(nome, null, MetadeDoCasal(melhor.Valor, p), null);
    }

    /// <summary>
    /// A tabela do profissional pesa mais que os outros filtros juntos; depois modalidade
    /// exata, especialidade; empate técnico: início mais recente e maior Id.
    /// </summary>
    private static PrecoParticularVigente? MelhorParticular(IReadOnlyList<PrecoParticularVigente> candidatos, Pedido p) =>
        candidatos
            .OrderByDescending(t => (t.ProfissionalId is not null ? 4 : 0) + PontosDaModalidade(t, p) + PontosDaEspecialidade(t, p))
            .ThenByDescending(t => t.VigenteDe)
            .ThenByDescending(t => t.Id)
            .FirstOrDefault();

    /// <summary>
    /// -1 = não serve. Linha com código (tabela da clínica): código exato 2, código da família 1,
    /// outro código não serve — uma variante sem preço próprio cai no preço da família, nunca no de
    /// outra variante. Linha só com o enum: igual 2, nulo ("todas") 0.
    /// </summary>
    private static int PontosDaModalidade(PrecoParticularVigente t, Pedido p)
    {
        if (t.ModalidadeCodigo is { } codigoDaLinha)
        {
            var familia = p.Modalidade.ToString();
            var codigo = string.IsNullOrWhiteSpace(p.ModalidadeCodigo) ? familia : p.ModalidadeCodigo!;
            if (string.Equals(codigoDaLinha, codigo, StringComparison.OrdinalIgnoreCase)) return 2;
            return string.Equals(codigoDaLinha, familia, StringComparison.OrdinalIgnoreCase) ? 1 : -1;
        }
        if (t.Modalidade is null) return 0;
        return t.Modalidade == p.Modalidade ? 2 : -1;
    }

    /// <summary>-1 = não serve. Especialidade declarada e igual vale 1; "qualquer" vale 0.</summary>
    private static int PontosDaEspecialidade(PrecoParticularVigente t, Pedido p)
    {
        if (!string.IsNullOrWhiteSpace(t.EspecialidadeCodigo))
        {
            var codigo = string.IsNullOrWhiteSpace(p.EspecialidadeCodigo) ? p.Especialidade?.ToString() : p.EspecialidadeCodigo;
            return string.Equals(t.EspecialidadeCodigo, codigo, StringComparison.OrdinalIgnoreCase) ? 1 : -1;
        }
        if (t.Especialidade is null) return 0;
        return t.Especialidade == p.Especialidade ? 1 : -1;
    }

    /// <summary>
    /// Casal de infertilidade: a titular paga metade do próprio preço com o centavo ímpar,
    /// o parceiro metade do próprio preço arredondada para baixo. Só o lado particular.
    /// </summary>
    private static decimal MetadeDoCasal(decimal valor, Pedido p)
    {
        if (!p.EmCasal || p.CasalTitular is null) return valor;
        var centavos = decimal.Round(valor * 100m, 0);
        var metade = p.CasalTitular.Value ? Math.Ceiling(centavos / 2m) : Math.Floor(centavos / 2m);
        return metade / 100m;
    }

    // ─────────────── Convênio: componentes da modalidade ───────────────

    private static IReadOnlyList<ComponenteValorizado> Convenio(Pedido p, LeituraDaAgenda leitura)
    {
        var plano = p.Pagador.CodigoPlano;
        var partes = Componentes(p, leitura);
        if (string.IsNullOrWhiteSpace(plano))
            return partes.Select(c => c.Valor is null && c.Pendencia is not null ? c : c with { Valor = null, Pendencia = PendenciaPlanoSemCodigo }).ToList();

        return partes.Select(c =>
        {
            if (c.Pendencia is not null || c.Tipo is null) return c;
            var preco = MelhorConvenio(leitura.PrecosConvenio, plano!, c.Tipo.Value, p.Especialidade, p.Data);
            return preco is null ? c with { Pendencia = PendenciaSemPreco } : c with { Valor = preco.Valor };
        }).ToList();
    }

    /// <summary>Especialidade correspondente vence a genérica; depois a vigência mais recente; depois o maior Id.</summary>
    private static PrecoConvenioVigente? MelhorConvenio(IReadOnlyList<PrecoConvenioVigente> tabela, string plano, TipoCodigo tipo, Especialidade? esp, DateOnly dia) =>
        tabela
            .Where(t => t.Ativo && t.Tipo == tipo && string.Equals(t.CodigoPlano, plano, StringComparison.OrdinalIgnoreCase))
            .Where(t => Vigente(t.VigenteDe, t.VigenteAte, dia))
            .Where(t => t.Especialidade is null || t.Especialidade == esp)
            .OrderByDescending(t => t.Especialidade is not null)
            .ThenByDescending(t => t.VigenteDe)
            .ThenByDescending(t => t.Id)
            .FirstOrDefault();

    private static ComponenteValorizado C(TipoCodigo tipo) => new(tipo.ToString(), tipo, null, null);
    private static ComponenteValorizado Pend(string nome, string motivo) => new(nome, null, null, motivo);

    /// <summary>A tabela da §2 de previsao-agenda.md, em memória.</summary>
    private static IReadOnlyList<ComponenteValorizado> Componentes(Pedido p, LeituraDaAgenda leitura)
    {
        var familia = p.Pagador.Familia;
        var app = p.PossuiApp;
        var lista = new List<ComponenteValorizado>();

        if (p.Modalidade == ModalidadeAtendimento.Consulta)
        {
            lista.Add(C(TipoCodigo.Consulta));
            if (p.ColetaPreventivo) lista.Add(C(TipoCodigo.Preventivo));
            return lista;
        }

        if (familia == Domain.Convenio.Personalizado)
            return Personalizado(p, leitura);

        switch (p.Modalidade)
        {
            case ModalidadeAtendimento.AcupunturaSimples:
                lista.Add(familia == Domain.Convenio.Petrobras ? Pend("Acupuntura (rotação)", PendenciaRotacaoPetrobras) : C(TipoCodigo.Acupuntura));
                break;

            case ModalidadeAtendimento.AcupunturaComEletro:
                if (familia == Domain.Convenio.Petrobras) { lista.Add(Pend("Acupuntura (rotação)", PendenciaRotacaoPetrobras)); break; }
                lista.Add(C(TipoCodigo.Acupuntura));
                if (familia == Domain.Convenio.UnimedIntercambio) lista.Add(C(TipoCodigo.Eletroacupuntura));
                else if (familia == Domain.Convenio.UnimedPadrao)
                {
                    if (app == true) lista.Add(C(TipoCodigo.Eletroacupuntura));
                    else if (app is null) lista.Add(Pend("Eletroacupuntura", PendenciaAplicativo));
                }
                break; // Amil: só acupuntura.

            case ModalidadeAtendimento.BsvComAcupuntura:
                lista.Add(C(TipoCodigo.Bsv));
                if (familia == Domain.Convenio.Petrobras) lista.Add(Pend("Acupuntura (rotação)", PendenciaRotacaoPetrobras));
                else if (familia == Domain.Convenio.UnimedPadrao)
                {
                    if (app == true) lista.Add(C(TipoCodigo.Acupuntura));
                    else if (app is null) lista.Add(Pend("Acupuntura", PendenciaAplicativo));
                }
                else lista.Add(C(TipoCodigo.Acupuntura)); // Amil e Unimed Intercâmbio.
                break;

            case ModalidadeAtendimento.BsvApenas:
                lista.Add(C(TipoCodigo.Bsv));
                break;
        }
        return lista;
    }

    private static IReadOnlyList<ComponenteValorizado> Personalizado(Pedido p, LeituraDaAgenda leitura)
    {
        var regra = leitura.PlanosPersonalizados?.FirstOrDefault(r =>
            string.Equals(r.CodigoPlano, p.Pagador.CodigoPlano, StringComparison.OrdinalIgnoreCase));
        var nome = Rotulo(p.Modalidade);
        if (regra is null) return new[] { Pend(nome, PendenciaPlanoSemConfiguracao) };

        var lista = new List<ComponenteValorizado>();
        void Acup() => lista.Add(regra.CobreAcupuntura ? C(TipoCodigo.Acupuntura) : Pend("Acupuntura", PendenciaSemCobertura));
        void Bsv() => lista.Add(regra.CobreBsv ? C(TipoCodigo.Bsv) : Pend("BSV", PendenciaSemCobertura));

        switch (p.Modalidade)
        {
            case ModalidadeAtendimento.AcupunturaSimples: Acup(); break;
            case ModalidadeAtendimento.AcupunturaComEletro:
                Acup();
                if (regra.EletroGeraSegundo)
                {
                    if (!regra.EletroDependeDeAplicativo || p.PossuiApp == true) lista.Add(C(TipoCodigo.Eletroacupuntura));
                    else if (p.PossuiApp is null) lista.Add(Pend("Eletroacupuntura", PendenciaAplicativo));
                }
                break;
            case ModalidadeAtendimento.BsvComAcupuntura:
                if (regra.BsvComAcupuntura != ComposicaoBsvComAcupuntura.SoAcupuntura) Bsv();
                if (regra.BsvComAcupuntura != ComposicaoBsvComAcupuntura.SoBsv)
                {
                    if (!regra.AcupunturaDoBsvDependeDeAplicativo || p.PossuiApp == true) Acup();
                    else if (p.PossuiApp is null) lista.Add(Pend("Acupuntura", PendenciaAplicativo));
                }
                break;
            case ModalidadeAtendimento.BsvApenas: Bsv(); break;
        }
        return lista;
    }

    private static bool Vigente(DateOnly de, DateOnly? ate, DateOnly dia) => de <= dia && (ate is null || dia <= ate);

    public static string Rotulo(ModalidadeAtendimento m) => m switch
    {
        ModalidadeAtendimento.AcupunturaSimples => "Acupuntura",
        ModalidadeAtendimento.AcupunturaComEletro => "Acupuntura com eletro",
        ModalidadeAtendimento.BsvComAcupuntura => "BSV com acupuntura",
        ModalidadeAtendimento.BsvApenas => "BSV",
        ModalidadeAtendimento.Consulta => "Consulta",
        _ => m.ToString(),
    };

    /// <summary>Rótulo do procedimento para o agrupamento (modalidade + especialidade da consulta).</summary>
    public static string Procedimento(ModalidadeAtendimento m, Especialidade? esp) =>
        m == ModalidadeAtendimento.Consulta && esp is not null ? $"Consulta · {esp}" : Rotulo(m);

    /// <summary>Grupo do pagador: Unimed, SulAmérica (personalizado), Petrobras, Amil, Particular.</summary>
    public static string GrupoDoPagador(PagadorInformado p) => p.Tipo switch
    {
        TipoPagador.Particular => "Particular",
        TipoPagador.ADefinir => "A definir",
        _ => p.Familia switch
        {
            Domain.Convenio.UnimedPadrao or Domain.Convenio.UnimedIntercambio => "Unimed",
            Domain.Convenio.Amil => "Amil",
            Domain.Convenio.Petrobras => "Petrobras",
            _ => string.IsNullOrWhiteSpace(p.NomePlano) ? "Convênio personalizado" : p.NomePlano!.Trim(),
        },
    };
}

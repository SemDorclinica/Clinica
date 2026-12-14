using Clinica.Application.Modelos;
using Clinica.Domain;
using Clinica.Domain.Entities;
using Clinica.Domain.Regras;

namespace Clinica.Application.CentroDeComando;

/// <summary>
/// O cálculo da visão executiva (gerente-1312/previsao-agenda.md). A BASE é a agenda e a sessão,
/// não a baixa da guia: o horário diz o serviço previsto, a tabela vigente no dia dá o preço, a
/// presença troca a previsão pelo serviço feito, e o que entrou reduz o saldo sem reduzir a
/// produção. Nada aqui depende de faturista, baixa, lote ou conciliação.
///
/// Puro sobre a <see cref="FotoDoMes"/> e os preços: não lê banco, não grava, e roda igual no
/// teste. Regras que a tela promete:
///   · Produzido = uma vez por Atendimento.Id realizado (RealizadoEm) e não estornado, pela
///     Atendimento.Data. Avulso sem horário conta.
///   · Projetado = produzido + horários AGENDADOS de hoje em diante sem sessão viva. Falta,
///     cancelamento e substituição saem; horário de dia passado ainda agendado é "sem desfecho"
///     (vai para Parado, nunca para o projetado).
///   · A receber = por sessão realizada, o bruto menos as entradas REALIZADAS ligadas a ela
///     (pela sessão, pelo horário ou pelo código), uma vez por lançamento, nunca abaixo de zero.
///   · Preço ausente é "não apurado", contado à parte — nunca zero, nunca média.
/// </summary>
public static class VisaoExecutivaCalculo
{
    public const string DestinoProducao = "producao";
    public const string DestinoAgenda = "agenda-recepcao";
    public const string DestinoConciliacao = "conciliacao";
    public const string DestinoContas = "contas";
    public const string DestinoPendencias = "faturamento-pendencias";
    public const string DestinoGlosas = "faturamento-glosas";
    public const string DestinoNaoConformidades = "faturamento-nc";
    public const string DestinoRepasses = "repasses";

    public static async Task<VisaoExecutiva> CalcularAsync(
        FotoDoMes foto, DateOnly hoje, IPrecosDoCentro precos, RegistroRegras regras, CancellationToken ct = default,
        bool incluirGuias = true)
    {
        var atendimentos = foto.Atendimentos.GroupBy(a => a.Id).ToDictionary(g => g.Key, g => g.First());
        bool Vivo(int? id) => id is { } i && atendimentos.TryGetValue(i, out var a) && a.RealizadoEm is not null && a.EstornadoEm is null;

        // Horários por sessão (vínculo direto primeiro, depois o substituto): dão o profissional e o
        // papel no casal. Vários horários para a mesma sessão não multiplicam a produção.
        var horariosDaSessao = new Dictionary<int, List<Agendamento>>();
        foreach (var ag in foto.Agendamentos.OrderBy(a => a.Id))
        {
            foreach (var id in new[] { ag.AtendimentoId, ag.AtendimentoSubstitutoId })
            {
                if (id is not { } i) continue;
                if (!horariosDaSessao.TryGetValue(i, out var l)) horariosDaSessao[i] = l = [];
                if (!l.Contains(ag)) l.Add(ag);
            }
        }

        Paciente? FichaDe(int id) => foto.Pacientes.TryGetValue(id, out var p) ? p : null;

        var produzidas = new List<LinhaDaOrigem>();
        var aReceber = new List<LinhaDaOrigem>();
        var parados = new List<LinhaDaOrigem>();
        var porPagador = new Dictionary<string, (decimal Prod, decimal Fut, int Ses, int Ag, int Na)>(StringComparer.OrdinalIgnoreCase);
        decimal produzido = 0, saldo = 0, parado = 0;
        int naoApuradoProd = 0, naoApuradoSaldo = 0, naoApuradoParado = 0, recebidoAMais = 0;

        void SomarPagador(string pagador, decimal prod, decimal fut, int ses, int ag, int na)
        {
            var atual = porPagador.GetValueOrDefault(pagador);
            porPagador[pagador] = (atual.Prod + prod, atual.Fut + fut, atual.Ses + ses, atual.Ag + ag, atual.Na + na);
        }

        // ===== PRODUZIDO e A RECEBER: uma vez por sessão realizada do mês =====
        var realizadas = atendimentos.Values
            .Where(a => a.RealizadoEm is not null && a.EstornadoEm is null && a.Data >= foto.Inicio && a.Data < foto.FimExclusivo)
            .OrderBy(a => a.Data).ThenBy(a => a.Id)
            .ToList();
        foreach (var at in realizadas)
        {
            var horarios = horariosDaSessao.GetValueOrDefault(at.Id) ?? [];
            var horario = horarios.FirstOrDefault(h => h.AtendimentoId == at.Id) ?? horarios.FirstOrDefault();
            var ficha = FichaDe(at.PacienteId);
            var v = await AvaliarAsync(ficha, at.Particular, at.Modalidade, at.ModalidadeCodigo, at.EspecialidadeConsulta,
                at.EspecialidadeConsultaCodigo, at.ColetaPreventivo, horario?.PrimeiroCodigo, at.Data, horario?.ProfissionalId,
                horario, at.Codigos, precos, regras, ct);
            produzido += v.Conhecido;
            naoApuradoProd += v.Pendentes;
            SomarPagador(v.Pagador, v.Conhecido, 0, 1, 0, v.Pendentes);
            var detalhe = $"Sessão nº {at.Id} · {NomeDaModalidade(at.ModalidadeCodigo, at.Modalidade)}";
            produzidas.Add(new LinhaDaOrigem(at.Data, "Sessão realizada", detalhe, v.Pagador, v.Completo ? v.Conhecido : null,
                v.Completo ? v.Nota : Incompleto(v), DestinoProducao));

            // Saldo por origem: entradas REALIZADAS ligadas, uma vez por lançamento.
            var idsHorarios = horarios.Select(h => h.Id).ToHashSet();
            var idsCodigos = at.Codigos.Select(c => c.Id).ToHashSet();
            var ligadas = foto.EntradasLigadas
                .Where(l => l.Tipo == TipoLancamento.Entrada && l.Status == StatusLancamento.Realizado)
                .Where(l => l.AtendimentoId == at.Id
                            || (l.AgendamentoId is { } ag && idsHorarios.Contains(ag))
                            || (l.CodigoFaturamentoId is { } cod && idsCodigos.Contains(cod)))
                .DistinctBy(l => l.Id)
                .ToList();
            var entrou = ligadas.Sum(l => l.Valor);
            var pacote = foto.Consumos.Any(c => !c.Cancelado
                                                && (c.AtendimentoId == at.Id || (c.AgendamentoId is { } ag2 && idsHorarios.Contains(ag2))));
            if (pacote) continue; // consumo confirmado não cria saldo a receber (a parcela é da venda)

            var resta = v.Conhecido - entrou;
            if (resta < 0) { recebidoAMais++; resta = 0; }
            if (!v.Completo) naoApuradoSaldo += v.Pendentes;
            // Particular com a entrada AUTOMÁTICA (realizada sem forma de pagamento): ela já cobre a
            // sessão no livro. A diferença para a tabela é revisão, nunca nova cobrança (previsao-agenda §3.6).
            var automatica = v.Particular && v.Completo && ligadas.Any(l => l.FormaPagamento is null);
            if (automatica && resta > 0)
            {
                aReceber.Add(new LinhaDaOrigem(at.Data, "Sessão particular", detalhe, v.Pagador, 0m,
                    $"entrada automática difere da tabela em {Dinheiro(resta)} — revisar, sem nova cobrança", DestinoConciliacao));
                continue;
            }
            if (resta == 0 && v.Completo) continue;
            saldo += resta;
            string? nota = v.Completo ? null : Incompleto(v);
            if (!v.Particular && ligadas.Count == 0)
                nota ??= "recebimento não verificado";
            aReceber.Add(new LinhaDaOrigem(at.Data, v.Particular ? "Sessão particular" : "Sessão de convênio", detalhe, v.Pagador,
                v.Completo ? resta : null, nota, DestinoConciliacao));

            // Guias do convênio paradas: a faturar com a data prevista vencida, glosa sem recurso, não conformidade.
            // Sem Ver faturamento, código e guia não aparecem (isolamento.md, §5).
            if (v.Particular || !incluirGuias) continue;
            foreach (var c in at.Codigos.Where(c => c.Status != StatusCodigo.NaoAplicavel).OrderBy(c => c.Ordem))
            {
                var (origem, destino) = c switch
                {
                    { Status: StatusCodigo.NaoConformidade } => ("Não conformidade", DestinoNaoConformidades),
                    { Glosa: StatusGlosa.Glosada } => ("Glosa sem recurso", DestinoGlosas),
                    { Status: StatusCodigo.Aberto } when c.DataPrevistaFaturamento < hoje => ("Guia a faturar atrasada", DestinoPendencias),
                    _ => ((string?)null, (string?)null),
                };
                if (origem is null) continue;
                var preco = ficha is null ? null
                    : await precos.ConvenioAsync(CodigoDoConvenio(ficha), c.Tipo, at.Data, c.Especialidade, ct);
                if (preco is { } p) parado += p; else naoApuradoParado++;
                parados.Add(new LinhaDaOrigem(c.DataPrevistaFaturamento, origem,
                    $"Guia da sessão nº {at.Id} · {NomeDoTipo(c.Tipo)}", v.Pagador, preco,
                    preco is null ? "sem preço na tabela do convênio" : null, destino!));
            }
        }

        // ===== PROJETADO (agenda ativa de hoje em diante) e SEM DESFECHO =====
        var futuras = new List<LinhaDaOrigem>();
        decimal futuro = 0;
        int naoApuradoFut = 0, semDesfecho = 0, faltas = 0, cancelados = 0, substituidos = 0, futurasN = 0;
        foreach (var ag in foto.Agendamentos
                     .Where(a => DateOnly.FromDateTime(a.DataHora) >= foto.Inicio && DateOnly.FromDateTime(a.DataHora) < foto.FimExclusivo)
                     .OrderBy(a => a.DataHora).ThenBy(a => a.Id))
        {
            var dia = DateOnly.FromDateTime(ag.DataHora);
            switch (ag.Status)
            {
                case StatusAgendamento.Faltou: faltas++; continue;
                case StatusAgendamento.Cancelado: cancelados++; continue;
                case StatusAgendamento.Substituido: substituidos++; continue;
                case StatusAgendamento.Realizado:
                    if (!Vivo(ag.AtendimentoId) && !Vivo(ag.AtendimentoSubstitutoId))
                    {
                        // Estado Realizado sem sessão comprovada: conferência, fora dos totais firmes.
                        naoApuradoParado++;
                        parados.Add(new LinhaDaOrigem(dia, "Realizado sem sessão", $"Horário nº {ag.Id} · {NomeDaModalidade(ag.ModalidadeCodigo, ag.ModalidadePrevista)}",
                            Pagador(FichaDe(ag.PacienteId), ag.Particular), null, "presença sem sessão lançada — conferir", DestinoAgenda));
                    }
                    continue;
                case StatusAgendamento.Agendado:
                    break;
                default:
                    continue;
            }
            if (Vivo(ag.AtendimentoId) || Vivo(ag.AtendimentoSubstitutoId)) continue; // a sessão viva já conta no produzido

            var ficha = FichaDe(ag.PacienteId);
            var v = await AvaliarAsync(ficha, ag.Particular, ag.ModalidadePrevista, ag.ModalidadeCodigo, ag.EspecialidadeConsulta,
                ag.EspecialidadeConsultaCodigo, ag.ColetaPreventivo, ag.PrimeiroCodigo, dia, ag.ProfissionalId, ag, null, precos, regras, ct);
            var detalhe = $"Horário nº {ag.Id} · {ag.DataHora:HH:mm} · {NomeDaModalidade(ag.ModalidadeCodigo, ag.ModalidadePrevista)}";
            if (dia < hoje)
            {
                semDesfecho++;
                parado += v.Conhecido;
                naoApuradoParado += v.Pendentes;
                parados.Add(new LinhaDaOrigem(dia, "Horário sem desfecho", detalhe, v.Pagador, v.Completo ? v.Conhecido : null,
                    v.Completo ? "ainda agendado em dia passado" : Incompleto(v), DestinoAgenda));
                continue;
            }
            futurasN++;
            futuro += v.Conhecido;
            naoApuradoFut += v.Pendentes;
            SomarPagador(v.Pagador, 0, v.Conhecido, 0, 1, v.Pendentes);
            futuras.Add(new LinhaDaOrigem(dia, "Horário agendado", detalhe, v.Pagador, v.Completo ? v.Conhecido : null,
                v.Completo ? v.Nota : Incompleto(v), DestinoAgenda));
        }

        // ===== RECEBIDO no período =====
        var recebidos = foto.RecebidosNoPeriodo
            .Where(l => l.Tipo == TipoLancamento.Entrada && l.Status == StatusLancamento.Realizado)
            .DistinctBy(l => l.Id)
            .Select(l => (l, Dia: l.DataPagamento ?? l.Data))
            .Where(x => x.Dia >= foto.Inicio && x.Dia < foto.FimExclusivo)
            .OrderBy(x => x.Dia).ThenBy(x => x.l.Id)
            .ToList();
        var linhasRecebido = recebidos.Select(x => new LinhaDaOrigem(x.Dia, OrigemDaEntrada(x.l),
            $"Entrada nº {x.l.Id}" + (x.l.FormaPagamento is { } f ? $" · {RotulosEnum.De(f)}" : " · sem forma de pagamento"),
            "—", x.l.Valor, null, DestinoContas)).ToList();

        // ===== REPASSE DEVIDO: fechamentos conferidos cuja saída ainda não foi paga =====
        var repasses = foto.RepassesEmAberto.Where(r => !r.Cancelado && !r.Pago)
            .OrderBy(r => r.Competencia).ThenBy(r => r.Id).ToList();
        var linhasRepasse = repasses.Select(r => new LinhaDaOrigem(r.Competencia, "Fechamento de repasse",
            $"Fechamento nº {r.Id} · competência {r.Competencia:MM/yyyy} · {r.Quantidade} item(ns)", "—", r.Valor,
            r.LancamentoFinanceiroId is null ? "sem saída lançada no caixa" : "saída prevista, ainda não paga", DestinoRepasses)).ToList();

        var indicadores = new Dictionary<IndicadorExecutivo, IndicadorApurado>
        {
            [IndicadorExecutivo.Produzido] = new(IndicadorExecutivo.Produzido, produzido, realizadas.Count, naoApuradoProd, produzidas),
            [IndicadorExecutivo.Projetado] = new(IndicadorExecutivo.Projetado, produzido + futuro, realizadas.Count + futurasN,
                naoApuradoProd + naoApuradoFut, futuras),
            [IndicadorExecutivo.AReceber] = new(IndicadorExecutivo.AReceber, saldo, aReceber.Count, naoApuradoSaldo, aReceber),
            [IndicadorExecutivo.Recebido] = new(IndicadorExecutivo.Recebido, recebidos.Sum(x => x.l.Valor), recebidos.Count, 0, linhasRecebido),
            [IndicadorExecutivo.Parado] = new(IndicadorExecutivo.Parado, parado, parados.Count, naoApuradoParado,
                parados.OrderBy(l => l.Data).ToList()),
            [IndicadorExecutivo.RepasseDevido] = new(IndicadorExecutivo.RepasseDevido, repasses.Sum(r => r.Valor), repasses.Count, 0, linhasRepasse),
        };
        var pagadores = porPagador
            .Select(kv => new ParteDoPagador(kv.Key, kv.Value.Prod, kv.Value.Fut, kv.Value.Ses, kv.Value.Ag, kv.Value.Na))
            .OrderByDescending(p => p.Projetado).ThenBy(p => p.Pagador, StringComparer.CurrentCulture)
            .ToList();
        var agenda = new ContagemDaAgenda(realizadas.Count, futurasN, semDesfecho, faltas, cancelados, substituidos);
        return new VisaoExecutiva(foto.Inicio, hoje, indicadores, pagadores, agenda, recebidoAMais);
    }

    /// <summary>O valor de uma sessão (feita ou prevista): o que tem preço, e quantas partes não têm.</summary>
    internal sealed record ValorAvaliado(decimal Conhecido, int Pendentes, string Pagador, bool Particular, string? Nota)
    {
        public bool Completo => Pendentes == 0;
    }

    internal static async Task<ValorAvaliado> AvaliarAsync(
        Paciente? ficha, bool marcadaParticular, ModalidadeAtendimento familia, string? modalidadeCodigo,
        Especialidade? especialidade, string? especialidadeCodigo, bool coleta, TipoCodigo? primeiroCodigo, DateOnly dia,
        int? profissionalId, Agendamento? horario, IReadOnlyList<CodigoFaturamento>? codigosReais,
        IPrecosDoCentro precos, RegistroRegras regras, CancellationToken ct)
    {
        var pagador = Pagador(ficha, marcadaParticular);
        if (ficha is null) return new(0, 1, pagador, false, "ficha do paciente não lida");

        if (SessaoParticular.Eh(ficha, marcadaParticular))
        {
            var preco = await precos.ParticularAsync(modalidadeCodigo, familia, especialidadeCodigo, dia, profissionalId, ct);
            if (preco is not { } p) return new(0, 1, pagador, true, "sem preço na tabela do particular");
            if (horario?.CasalId is not null)
                p = CasalNaAgenda.EhParceiro(horario) ? CasalNaAgenda.ParteDoParceiro(p) : CasalNaAgenda.ParteDaTitular(p);
            return new(p, 0, pagador, true, horario?.CasalId is not null ? "metade do casal" : null);
        }

        if (ficha.ConvenioADefinir) return new(0, 1, pagador, false, "convênio a definir na ficha");

        // Componentes: os da sessão (quando já existem), senão derivados EM MEMÓRIA pela regra do
        // convênio — sem criar, pesquisar nem exigir guia.
        List<(TipoCodigo Tipo, Especialidade? Esp, bool Rotacao)> componentes;
        if (codigosReais is { Count: > 0 })
        {
            componentes = codigosReais.Where(c => c.Status != StatusCodigo.NaoAplicavel)
                .Select(c => (c.Tipo, c.Especialidade, false)).ToList();
            if (componentes.Count == 0) return new(0, 0, pagador, false, "sem cobertura no plano");
        }
        else
        {
            try
            {
                var simulado = new Atendimento
                {
                    PacienteId = ficha.Id, Data = dia, Modalidade = familia, ModalidadeCodigo = modalidadeCodigo,
                    EspecialidadeConsulta = especialidade, EspecialidadeConsultaCodigo = especialidadeCodigo,
                    ColetaPreventivo = coleta,
                };
                var contexto = new ContextoFaturamento
                {
                    PrimeiroCodigoPreferido = primeiroCodigo,
                    Generica = ficha.Convenio == Convenio.Personalizado ? CatalogoConvenios.Config(ficha.ConvenioCodigo) : null,
                };
                var resultado = regras.Para(ficha.Convenio).Gerar(ficha, simulado, contexto);
                // Petrobras: a especialidade da acupuntura sai de uma ROTAÇÃO que depende do histórico
                // do mês — pela agenda não dá para garantir a vaga. Essa parte fica pendente.
                var rotacao = ficha.Convenio == Convenio.Petrobras && familia != ModalidadeAtendimento.Consulta;
                componentes = resultado.Codigos.Where(c => c.Status != StatusCodigo.NaoAplicavel)
                    .Select(c => (c.Tipo, c.Especialidade, rotacao && c.Tipo == TipoCodigo.ConsultaEspecialidade)).ToList();
                if (componentes.Count == 0) return new(0, 0, pagador, false, "sem cobertura no plano");
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                return new(0, 1, pagador, false, "regra do convênio não pôde ser aplicada");
            }
        }

        decimal conhecido = 0;
        int pendentes = 0;
        string? nota = null;
        var codigo = CodigoDoConvenio(ficha);
        foreach (var (tipo, esp, rot) in componentes)
        {
            if (rot) { pendentes++; nota = "parte em rotação de especialidade"; continue; }
            var preco = await precos.ConvenioAsync(codigo, tipo, dia, esp, ct);
            if (preco is { } p) conhecido += p;
            else { pendentes++; nota ??= "sem preço na tabela do convênio"; }
        }
        return new(conhecido, pendentes, pagador, false, nota);
    }

    public static string CodigoDoConvenio(Paciente ficha) => ficha.ConvenioCodigo ?? ficha.Convenio.ToString();

    public static string Pagador(Paciente? ficha, bool marcadaParticular)
        => ficha is null ? (marcadaParticular ? "Particular" : "Não identificado") : SessaoParticular.Pagador(ficha, marcadaParticular);

    private static string Incompleto(ValorAvaliado v)
        => v.Conhecido > 0
            ? $"{Dinheiro(v.Conhecido)} identificados, {v.Pendentes} parte(s) sem preço" + (v.Nota is null ? "" : $" ({v.Nota})")
            : v.Nota ?? "não apurado";

    private static string OrigemDaEntrada(LancamentoFinanceiro l)
        => l.CodigoFaturamentoId is not null ? "Recebimento de guia"
            : l.AtendimentoId is not null || l.AgendamentoId is not null ? "Recebimento de sessão"
            : "Outra entrada";

    public static string NomeDaModalidade(string? codigo, ModalidadeAtendimento familia)
        => CatalogoModalidades.Nome(codigo, familia);

    public static string NomeDoTipo(TipoCodigo tipo) => tipo switch
    {
        TipoCodigo.Consulta => "Consulta",
        TipoCodigo.Acupuntura => "Acupuntura",
        TipoCodigo.Eletroacupuntura => "Eletroacupuntura",
        TipoCodigo.Bsv => "BSV",
        TipoCodigo.ConsultaEspecialidade => "Consulta de especialidade",
        TipoCodigo.Preventivo => "Preventivo",
        _ => tipo.ToString(),
    };

    private static readonly System.Globalization.CultureInfo PtBr = System.Globalization.CultureInfo.GetCultureInfo("pt-BR");

    public static string Dinheiro(decimal v) => v.ToString("C", PtBr);
}

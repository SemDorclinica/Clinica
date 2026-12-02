using System.Text.RegularExpressions;
using Clinica.Domain;
using Clinica.Domain.Entities;

namespace Clinica.Application.Grd;

/// <summary>
/// Em que situação cada guia da GRD está no sistema. A ORDEM é a da tela: primeiro o que se resolve
/// com um clique, depois o que pede a pessoa, por último o que está certo.
/// </summary>
public enum GrupoGrd
{
    /// <summary>Código em aberto que casa: a baixa sai pelo botão, com a senha da GRD.</summary>
    ProntaParaBaixa,
    /// <summary>Já baixada com outro número (erro de digitação): corrige-se linha a linha, confirmando.</summary>
    BaixadaComOutraSenha,
    /// <summary>A mesma senha em duas guias (nesta GRD ou noutra já importada). Só lista.</summary>
    CobradaDuasVezes,
    /// <summary>O paciente tem dois atendimentos no dia que serviriam: qual é o certo é a pessoa quem diz. Só lista.</summary>
    AtendimentoDuplicado,
    /// <summary>O código está como não aplicável ou não conformidade. Só lista.</summary>
    NaoFaturavelNoSistema,
    /// <summary>O atendimento do dia foi estornado. Só lista.</summary>
    AtendimentoEstornado,
    /// <summary>O paciente do sistema é de outro convênio. Só lista.</summary>
    OutroConvenio,
    AgendaCancelada,
    AgendadoSemAtendimento,
    SemNadaNoDia,
    PacienteNaoCadastrado,
    AntesDoSistema,
    /// <summary>Já baixada com o número da GRD.</summary>
    Ok,
    /// <summary>O sentido inverso: código do convênio no período da GRD, sem baixa e fora dela.</summary>
    NaoCobrada
}

/// <summary>O que a conciliação precisa do sistema — lido pelo serviço, entregue pronto.</summary>
public sealed record PacienteParaGrd(int Id, string Nome, string? Carteirinha, string? ConvenioCodigo);
public sealed record CodigoParaGrd(int Id, TipoCodigo Tipo, StatusCodigo Status, string? NumeroGuiaReal);
public sealed record AtendimentoParaGrd(int Id, int PacienteId, DateOnly Data, bool Particular, bool Estornado, IReadOnlyList<CodigoParaGrd> Codigos);
public sealed record AgendaParaGrd(int PacienteId, DateOnly Data, StatusAgendamento Status);

public sealed record DadosDoSistemaParaGrd(
    IReadOnlyList<PacienteParaGrd> Pacientes,
    IReadOnlyList<AtendimentoParaGrd> Atendimentos,
    IReadOnlyList<AgendaParaGrd> Agenda,
    // Senha (normalizada) → onde mais ela apareceu, nas OUTRAS GRDs já importadas.
    IReadOnlyDictionary<string, string> SenhasEmOutrasGrds,
    // O primeiro atendimento lançado no sistema (antes disso não há o que casar).
    DateOnly? InicioDoSistema);

/// <summary>Uma linha da conferência.</summary>
public sealed record LinhaGrd(
    GrupoGrd Grupo,
    // A guia da GRD (nula nas linhas do sentido inverso).
    GuiaDaGrd? Guia,
    int? CodigoId,
    int? PacienteId,
    string Paciente,
    DateOnly Data,
    string Tipo,
    decimal? Valor,
    // O que o sistema mostra ("Código Acupuntura em aberto", "Baixada com 505…").
    string NoSistema,
    // O número que a baixa/correção grava (senha, ou o nº da guia quando não há senha).
    string? NumeroParaGravar,
    // O número que está gravado hoje (para a correção).
    string? NumeroAtual);

public sealed record ConferenciaGrd(IReadOnlyList<LinhaGrd> Linhas)
{
    public IEnumerable<LinhaGrd> Do(GrupoGrd g) => Linhas.Where(l => l.Grupo == g);
    public int Prontas => Linhas.Count(l => l.Grupo == GrupoGrd.ProntaParaBaixa);
    public decimal Valor(GrupoGrd g) => Do(g).Sum(l => l.Valor ?? 0m);
}

/// <summary>
/// A REGRA do "Conferir GRD" (dez/2026): casa cada guia da GRD com o código do sistema e diz em que
/// grupo ela está. Pura (sem banco), com teste. Nasceu do cruzamento que a direção fazia à mão (211
/// guias Amil e SulAmérica) e mantém as mesmas regras:
///
/// <list type="bullet">
/// <item>o PACIENTE casa pela carteirinha (só os dígitos; igual, ou uma termina com a outra) ou pelo
///   nome (mesmo primeiro e último nome e ao menos três palavras em comum);</item>
/// <item>o CÓDIGO é do mesmo dia e do mesmo tipo (consulta ↔ consulta; tratamento ↔ acupuntura,
///   eletro, BSV), de atendimento não particular, e cada código serve a uma guia só;</item>
/// <item>entre os candidatos, vence o que já tem o número da GRD, depois o que está em aberto.</item>
/// </list>
///
/// Nunca vira baixa sozinha: duas guias com a mesma senha, dois atendimentos no dia, código não
/// aplicável/não conformidade, estornado ou de outro convênio — esses só LISTAM.
/// </summary>
public static class ConciliacaoGrd
{
    public const int DiasAoRedor = 3;

    public static ConferenciaGrd Conferir(GrdImportada grd, DadosDoSistemaParaGrd s)
    {
        var linhas = new List<LinhaGrd>();
        var usados = new HashSet<int>();
        var senhasNaGrd = grd.Guias.Where(g => !string.IsNullOrWhiteSpace(g.Senha))
            .GroupBy(g => Numero(g.Senha)).ToDictionary(x => x.Key, x => x.Count());
        var porPaciente = s.Atendimentos.ToLookup(a => a.PacienteId);
        var pacientes = s.Pacientes.ToDictionary(p => p.Id);

        // Duas passadas: primeiro cada guia leva o código que JÁ tem o número dela (em qualquer ordem
        // de arquivo); só depois as outras disputam os códigos livres. Numa passada só, uma guia
        // sem número casado podia "roubar" o código já baixado com a senha de outra do mesmo dia.
        var ordem = grd.Guias.OrderBy(g => g.DataAtendimento).ThenBy(g => g.NumeroGuia, StringComparer.Ordinal).ToList();
        var reservado = new Dictionary<GuiaDaGrd, int>();
        foreach (var g in ordem)
        {
            var numeros = NumerosDa(g);
            var ids = s.Pacientes.Where(p => MesmoPaciente(g.Carteirinha, g.NomeBeneficiario, p)).Select(p => p.Id).ToHashSet();
            var exato = ids.SelectMany(id => porPaciente[id]).Where(a => a.Data == g.DataAtendimento && !a.Particular)
                // O número casado vence o tipo: a Amil já mandou senha CO… numa sessão de acupuntura.
                .SelectMany(a => a.Codigos).Where(c => !reservado.ContainsValue(c.Id)
                    && numeros.Contains(Numero(c.NumeroGuiaReal)))
                .OrderBy(c => c.Id).FirstOrDefault();
            if (exato is not null) reservado[g] = exato.Id;
        }

        foreach (var g in ordem)
        {
            var candidatos = s.Pacientes.Where(p => MesmoPaciente(g.Carteirinha, g.NomeBeneficiario, p)).ToList();
            // O do convênio da GRD na frente: homônimo de outro convênio não rouba a guia.
            candidatos = candidatos.OrderBy(p => !MesmoConvenio(p.ConvenioCodigo, grd.ConvenioCodigo)).ToList();
            var ids = candidatos.Select(p => p.Id).ToHashSet();
            var numerosDaGuia = NumerosDa(g);

            var doDia = ids.SelectMany(id => porPaciente[id]).Where(a => a.Data == g.DataAtendimento && !a.Particular).ToList();
            var meu = reservado.GetValueOrDefault(g);
            var codigos = doDia.SelectMany(a => a.Codigos.Where(c => (TipoServe(c.Tipo, g.Tipo) || c.Id == meu) && !usados.Contains(c.Id)
                    && (c.Id == meu || !reservado.ContainsValue(c.Id))).Select(c => (a, c)))
                .OrderBy(x => x.c.Id != meu)
                .ThenBy(x => !numerosDaGuia.Contains(Numero(x.c.NumeroGuiaReal)))
                .ThenBy(x => x.a.Estornado)
                .ThenBy(x => x.c.Status == StatusCodigo.Baixado)
                .ThenBy(x => x.c.Id)
                .ToList();

            var tipo = g.Tipo == TipoGuiaGrd.Consulta ? "Consulta" : "Tratamento";
            var nome = candidatos.FirstOrDefault()?.Nome ?? g.NomeBeneficiario;
            LinhaGrd Linha(GrupoGrd grupo, string noSistema, CodigoParaGrd? c = null, AtendimentoParaGrd? a = null) => new(
                grupo, g, c?.Id, a?.PacienteId ?? candidatos.FirstOrDefault()?.Id, a is not null ? pacientes[a.PacienteId].Nome : nome,
                g.DataAtendimento, tipo, g.Valor, noSistema, g.NumeroParaBaixa, c?.NumeroGuiaReal);

            string? duplicada = null;
            if (!string.IsNullOrWhiteSpace(g.Senha))
            {
                var chave = Numero(g.Senha);
                if (senhasNaGrd.GetValueOrDefault(chave) > 1) duplicada = "A mesma senha aparece em outra guia desta GRD";
                else if (s.SenhasEmOutrasGrds.TryGetValue(chave, out var onde)) duplicada = "A mesma senha já veio em " + onde;
            }

            if (codigos.Count == 0)
            {
                if (duplicada is not null) { linhas.Add(Linha(GrupoGrd.CobradaDuasVezes, duplicada)); continue; }
                if (s.InicioDoSistema is { } inicio && g.DataAtendimento < inicio)
                {
                    linhas.Add(Linha(GrupoGrd.AntesDoSistema, $"Atendimento anterior a {inicio:dd/MM/yyyy}, quando o sistema começou"));
                    continue;
                }
                if (candidatos.Count == 0)
                {
                    linhas.Add(Linha(GrupoGrd.PacienteNaoCadastrado, "Nenhum paciente com esse nome ou carteirinha"));
                    continue;
                }
                var agenda = s.Agenda.Where(x => ids.Contains(x.PacienteId) && x.Data == g.DataAtendimento).ToList();
                if (agenda.Count > 0 && agenda.All(x => x.Status == StatusAgendamento.Cancelado))
                    linhas.Add(Linha(GrupoGrd.AgendaCancelada, "A agenda do dia está cancelada"));
                else if (agenda.Count > 0)
                    linhas.Add(Linha(GrupoGrd.AgendadoSemAtendimento,
                        $"Agenda do dia: {string.Join(", ", agenda.Select(x => Situacao(x.Status)).Distinct())}; sem atendimento com guia de {tipo.ToLowerInvariant()}"));
                else
                {
                    var perto = ids.SelectMany(id => porPaciente[id])
                        .Where(a => !a.Particular && Math.Abs(a.Data.DayNumber - g.DataAtendimento.DayNumber) is > 0 and <= DiasAoRedor)
                        .Select(a => a.Data).Distinct().Order().ToList();
                    var texto = doDia.Count > 0 ? $"Há atendimento no dia, mas sem guia de {tipo.ToLowerInvariant()} livre" : "Sem agenda nem atendimento no dia";
                    if (perto.Count > 0) texto += "; há atendimento em " + string.Join(", ", perto.Select(d => d.ToString("dd/MM/yyyy")));
                    linhas.Add(Linha(GrupoGrd.SemNadaNoDia, texto));
                }
                continue;
            }

            var (at, cod) = codigos[0];
            usados.Add(cod.Id);
            var jaTemONumero = numerosDaGuia.Contains(Numero(cod.NumeroGuiaReal));
            var outrosAtendimentos = codigos.Where(x => !x.a.Estornado && x.c.Status is StatusCodigo.Aberto or StatusCodigo.Baixado)
                .Select(x => x.a.Id).Distinct().Count();

            if (duplicada is not null)
                linhas.Add(Linha(GrupoGrd.CobradaDuasVezes, duplicada, cod, at));
            else if (at.Estornado)
                linhas.Add(Linha(GrupoGrd.AtendimentoEstornado, "O atendimento do dia foi estornado", cod, at));
            else if (!jaTemONumero && outrosAtendimentos > 1)
                linhas.Add(Linha(GrupoGrd.AtendimentoDuplicado, $"{outrosAtendimentos} atendimentos no mesmo dia com guia de {tipo.ToLowerInvariant()}", cod, at));
            else if (cod.Status is StatusCodigo.NaoAplicavel or StatusCodigo.NaoConformidade)
                linhas.Add(Linha(GrupoGrd.NaoFaturavelNoSistema,
                    cod.Status == StatusCodigo.NaoAplicavel ? "Guia marcada como não aplicável" : "Guia marcada como não conformidade", cod, at));
            else if (cod.Status == StatusCodigo.Baixado && jaTemONumero)
                linhas.Add(Linha(GrupoGrd.Ok, $"Baixada com {cod.NumeroGuiaReal}", cod, at));
            else if (!MesmoConvenio(pacientes[at.PacienteId].ConvenioCodigo, grd.ConvenioCodigo))
                linhas.Add(Linha(GrupoGrd.OutroConvenio, "O paciente está cadastrado em outro convênio", cod, at));
            else if (cod.Status == StatusCodigo.Baixado && string.IsNullOrWhiteSpace(g.Senha))
                linhas.Add(Linha(GrupoGrd.Ok, $"Baixada com {cod.NumeroGuiaReal ?? "(sem número)"} (a GRD não traz senha)", cod, at));
            else if (cod.Status == StatusCodigo.Baixado)
                linhas.Add(Linha(GrupoGrd.BaixadaComOutraSenha, $"Baixada com {cod.NumeroGuiaReal ?? "(sem número)"}; a GRD traz {g.NumeroParaBaixa}", cod, at));
            else
                linhas.Add(Linha(GrupoGrd.ProntaParaBaixa, $"Guia de {Rotulo(cod.Tipo)} em aberto", cod, at));
        }

        linhas.AddRange(NaoCobradas(grd, s, usados));
        return new ConferenciaGrd(linhas);
    }

    /// <summary>
    /// O sentido inverso: códigos do convênio da GRD, do mesmo tipo de guia, no período que ela
    /// cobre, que estão SEM baixa e não casaram com guia nenhuma — o que ninguém cobrou.
    /// </summary>
    private static IEnumerable<LinhaGrd> NaoCobradas(GrdImportada grd, DadosDoSistemaParaGrd s, HashSet<int> usados)
    {
        if (grd.Guias.Count == 0) yield break;
        var de = grd.Guias.Min(g => g.DataAtendimento);
        if (s.InicioDoSistema is { } inicio && inicio > de) de = inicio;
        var ate = grd.Guias.Max(g => g.DataAtendimento);
        var tipos = grd.Guias.Select(g => g.Tipo).ToHashSet();
        var pacientes = s.Pacientes.Where(p => MesmoConvenio(p.ConvenioCodigo, grd.ConvenioCodigo)).ToDictionary(p => p.Id);
        foreach (var a in s.Atendimentos.Where(a => pacientes.ContainsKey(a.PacienteId) && !a.Particular && !a.Estornado && a.Data >= de && a.Data <= ate)
                     .OrderBy(a => a.Data))
            foreach (var c in a.Codigos.Where(c => c.Status == StatusCodigo.Aberto && !usados.Contains(c.Id)))
            {
                if (!tipos.Any(t => TipoServe(c.Tipo, t))) continue;
                var tipo = tipos.First(t => TipoServe(c.Tipo, t));
                yield return new LinhaGrd(GrupoGrd.NaoCobrada, null, c.Id, a.PacienteId, pacientes[a.PacienteId].Nome, a.Data,
                    tipo == TipoGuiaGrd.Consulta ? "Consulta" : "Tratamento", null, $"Guia de {Rotulo(c.Tipo)} em aberto, fora desta GRD", null, null);
            }
    }

    private static HashSet<string> NumerosDa(GuiaDaGrd g)
        => new[] { g.Senha, g.GuiaPrincipal, g.NumeroGuia }.Where(n => !string.IsNullOrWhiteSpace(n)).Select(Numero).ToHashSet();

    /// <summary>Só os dígitos, sem zeros à esquerda (carteirinha).</summary>
    public static string Digitos(string? x) => Regex.Replace(x ?? "", @"\D", "").TrimStart('0');

    /// <summary>Número de guia/senha para comparar: sem espaço, maiúsculo.</summary>
    public static string Numero(string? x) => Regex.Replace(x ?? "", @"\s", "").ToUpperInvariant();

    public static bool MesmoConvenio(string? a, string? b) => string.Equals(a?.Trim(), b?.Trim(), StringComparison.OrdinalIgnoreCase);

    public static bool MesmoPaciente(string? carteirinha, string? nome, PacienteParaGrd p)
    {
        var (a, b) = (Digitos(carteirinha), Digitos(p.Carteirinha));
        if (a.Length > 0 && b.Length > 0)
        {
            if (a == b) return true;
            // "Termina com": a GRD às vezes corta o prefixo da operadora. Curto demais casaria qualquer um.
            if (Math.Min(a.Length, b.Length) >= 6 && (a.EndsWith(b, StringComparison.Ordinal) || b.EndsWith(a, StringComparison.Ordinal))) return true;
        }
        var x = Palavras(nome);
        var y = Palavras(p.Nome);
        if (x.Length == 0 || y.Length == 0) return false;
        return x[0] == y[0] && x[^1] == y[^1] && x.Intersect(y).Count() >= Math.Min(3, Math.Min(x.Length, y.Length));
    }

    private static string[] Palavras(string? nome)
        => LeitoresDeGrd.Normalizar(nome).Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    public static bool TipoServe(TipoCodigo codigo, TipoGuiaGrd guia) => guia == TipoGuiaGrd.Consulta
        ? codigo is TipoCodigo.Consulta or TipoCodigo.ConsultaEspecialidade
        : codigo is TipoCodigo.Acupuntura or TipoCodigo.Eletroacupuntura or TipoCodigo.Bsv;

    private static string Rotulo(TipoCodigo t) => t switch
    {
        TipoCodigo.Consulta => "consulta",
        TipoCodigo.ConsultaEspecialidade => "consulta de especialidade",
        TipoCodigo.Acupuntura => "acupuntura",
        TipoCodigo.Eletroacupuntura => "eletroacupuntura",
        TipoCodigo.Bsv => "BSV",
        _ => t.ToString().ToLowerInvariant()
    };

    private static string Situacao(StatusAgendamento s) => s switch
    {
        StatusAgendamento.Agendado => "agendado",
        StatusAgendamento.Realizado => "realizado",
        StatusAgendamento.Cancelado => "cancelado",
        StatusAgendamento.Faltou => "faltou",
        _ => "lançado por fora"
    };
}

using System.Globalization;
using Clinica.Domain;
using Clinica.Domain.Entities;
using Clinica.Domain.Regras;

namespace Clinica.Application.Modelos;

// ============================================================================================
// OS VALORES DO REPASSE POR PROFISSIONAL — a grade da tela "Repasse" (dez/2026, pedido do dono):
// "Dr. Lucas 150,00 80,00 40,00 30,00 — BSV, Acupuntura, Consulta e Eletro", cada campo clicável.
//
// Uma linha por profissional, uma célula por tipo de atendimento, com o valor por atendimento que
// vale no mês. Por trás é a mesma RegraRepasse de sempre: valor por atendimento, tipo, convênio nulo
// (o PADRÃO, que vale para todos os convênios e para o particular) ou um convênio (a EXCEÇÃO daquele
// convênio, que vence o padrão), sem modalidade. Desde 21/12/2026 (nova Gestão) a célula aceita também o
// PERCENTUAL do produzido ("35%"). A regra antiga (sem tipo ou por modalidade) continua valendo no cálculo,
// não é convertida, e aparece na linha como "regra antiga".
//
// Razor não decide: o que cada célula mostra mora aqui, puro e com teste (ValoresDoRepasseTests).
// Dinheiro em pt-BR FIXO: a tela roda no Windows da clínica e na prévia em Linux.
// ============================================================================================

/// <summary>Uma exceção da célula: o convênio e o valor por atendimento dele.</summary>
public sealed record ExcecaoDoRepasse(string ConvenioCodigo, string Convenio, decimal Valor, RegraRepasse Regra)
{
    /// <summary>O percentual da exceção ("35%"); nulo quando ela é em reais.</summary>
    public decimal? Percentual => Regra.Base == BaseRepasse.PercentualDaReceita ? Regra.Percentual : null;

    /// <summary>"65,00" ou "35%".</summary>
    public string Texto => ValoresDoRepasseNaTela.Curto(Regra);
}

/// <summary>
/// Uma célula da grade: o valor padrão por atendimento do tipo no mês (nulo = sem valor), as exceções por
/// convênio e, sem valor padrão, o que a regra antiga paga por esse tipo ("40%", "R$ 50,00").
/// </summary>
public sealed record CelulaDoRepasse(
    TipoCodigo Tipo, decimal? Valor, RegraRepasse? Regra, IReadOnlyList<ExcecaoDoRepasse> Excecoes, string? RegraAntiga,
    bool FaltaNoMes, string? EspecialidadeCodigo = null, IReadOnlyList<ValorDaEspecialidade>? Especialidades = null)
{
    /// <summary>
    /// Na coluna Consulta, os valores próprios da consulta de especialidade (dez/2026), um por especialidade, em
    /// ordem de nome. A consulta da especialidade que não está aqui segue o valor padrão da célula.
    /// </summary>
    public IReadOnlyList<ValorDaEspecialidade> DasEspecialidades => Especialidades ?? [];

    /// <summary>"Psiquiatria 150,00 · Geriatria 120,00": a linha das especialidades debaixo do valor da consulta.</summary>
    public string? TextoDasEspecialidades => DasEspecialidades.Count == 0 ? null
        : string.Join(" · ", DasEspecialidades.Select(e => e.Texto));

    /// <summary>O percentual do produzido que a célula paga (21/12/2026); nulo quando o valor é em reais ou não há valor.</summary>
    public decimal? Percentual => Regra is { Base: BaseRepasse.PercentualDaReceita } r ? r.Percentual : null;

    /// <summary>"150,00", "35%", "40%" (regra antiga) ou "—".</summary>
    public string Texto => Valor is { } v ? ValoresDoRepasseNaTela.Numero(v)
        : Percentual is not null ? ValoresDoRepasseNaTela.Curto(Regra!) : RegraAntiga ?? "—";

    /// <summary>"Amil 65,00 · Petrobras 40%": as exceções escritas, para a célula mostrar sem abrir.</summary>
    public string? TextoDasExcecoes => Excecoes.Count == 0 ? null
        : string.Join(" · ", Excecoes.Select(e => $"{e.Convenio} {e.Texto}"));

    /// <summary>
    /// As exceções na grade (21/12/2026): até duas por extenso ("Amil 65,00 · Petrobras 80,00"), as outras contadas ("+2
    /// convênios"). A lista inteira mora na gaveta.
    /// </summary>
    public string? ExcecoesNaGrade => Excecoes.Count <= 2 ? TextoDasExcecoes
        : string.Join(" · ", Excecoes.Take(2).Select(e => $"{e.Convenio} {e.Texto}"))
          + $" · +{(Excecoes.Count - 2).ToString(CultureInfo.GetCultureInfo("pt-BR"))} {(Excecoes.Count == 3 ? "convênio" : "convênios")}";

    /// <summary>
    /// A nota da célula como a grade a desenha (D200): na coluna estreita ela quebra só entre um convênio e outro, com o valor
    /// junto do nome e o "+1 convênio" inteiro numa linha.
    /// </summary>
    public string? NotaDaGrade => ExcecoesNaGrade is not { } texto ? null
        : string.Join("\u00A0· ", texto.Split(" · ").Select(parte => parte.LastIndexOf(' ') is var i and > 0
            ? $"{parte[..i]}\u00A0{parte[(i + 1)..]}" : parte));

    /// <summary>Não há nada escrito na célula, nem falta nada nela no mês.</summary>
    public bool Vazia => Regra is null && Excecoes.Count == 0 && RegraAntiga is null && DasEspecialidades.Count == 0 && !FaltaNoMes;

    /// <summary>"+2 convênios": o selo das exceções.</summary>
    public string? Selo => Excecoes.Count switch
    {
        0 => null,
        1 => "+1 convênio",
        var n => $"+{n.ToString(CultureInfo.GetCultureInfo("pt-BR"))} convênios"
    };
}

/// <summary>
/// O valor da consulta de UMA especialidade (dez/2026, "quando é consulta por especialidade, não está tendo o
/// seletor"): o código do catálogo (nulo = a regra de consulta de especialidade gravada antes do seletor, que vale
/// para qualquer especialidade), o nome e a célula dela, com o valor padrão e as exceções por convênio.
/// </summary>
public sealed record ValorDaEspecialidade(string? Codigo, string Nome, CelulaDoRepasse Celula)
{
    /// <summary>"Psiquiatria 150,00", "Psiquiatria 150,00 +1 convênio" ou "Psiquiatria —" (só exceções).</summary>
    public string Texto => $"{Nome} {Celula.Texto}" + (Celula.Selo is { } s ? $" {s}" : "");
}

/// <summary>
/// Uma célula a gravar no lote do formulário do valor (<c>RepasseService.DefinirValoresAsync</c>, dez/2026): o tipo, a
/// especialidade da consulta (nula = sem especialidade), o convênio (nulo = o valor padrão) e o valor por atendimento;
/// valor nulo tira o valor da célula (a regra encerra, nada se apaga). Com <paramref name="Percentual"/> (21/12/2026) a
/// célula paga aquele percentual do produzido, e o valor em reais fica nulo.
/// </summary>
public sealed record ValorDaCelulaNoLote(
    TipoCodigo Tipo, string? EspecialidadeCodigo, string? ConvenioCodigo, decimal? Valor, decimal? Percentual = null);

/// <summary>Um profissional na grade: as células na ordem das colunas e as regras antigas que ainda valem.</summary>
public sealed record LinhaDeValoresDoRepasse(
    int ProfissionalId, string Profissional, IReadOnlyList<CelulaDoRepasse> Celulas, IReadOnlyList<RegraRepasse> RegrasAntigas,
    bool ParticularSemValor)
{
    public bool FaltaValor => ParticularSemValor || Celulas.Any(c => c.FaltaNoMes);

    /// <summary>Nenhum valor, nenhuma regra e nenhuma sessão esperando valor: a grade a recolhe (21/12/2026).</summary>
    public bool SemRepasse => !FaltaValor && RegrasAntigas.Count == 0 && Celulas.All(c => c.Vazia);
}

public static class ValoresDoRepasseNaTela
{
    private static readonly CultureInfo PtBr = CultureInfo.GetCultureInfo("pt-BR");

    /// <summary>As colunas fixas, na ordem do pedido do dono. Preventivo só entra quando há regra dele.</summary>
    public static readonly IReadOnlyList<TipoCodigo> ColunasFixas =
        [TipoCodigo.Bsv, TipoCodigo.Acupuntura, TipoCodigo.Consulta, TipoCodigo.Eletroacupuntura];

    /// <summary>Os tipos que a coluna Consulta escreve: a consulta e a consulta de especialidade (Petrobras).</summary>
    public static readonly IReadOnlyList<TipoCodigo> TiposDaConsulta = [TipoCodigo.Consulta, TipoCodigo.ConsultaEspecialidade];

    /// <summary>O nome da consulta de especialidade gravada antes do seletor, sem especialidade.</summary>
    public const string QualquerEspecialidade = "Qualquer especialidade";

    /// <summary>A recusa de salvar a consulta de especialidade sem dizer qual.</summary>
    public const string MensagemSemEspecialidade = "Escolha a especialidade da consulta.";

    /// <summary>
    /// A chave da consulta de especialidade gravada antes do seletor, sem especialidade (o link da grade e a linha do
    /// formulário): ela continua valendo e o formulário a mostra para poder corrigi-la ou tirá-la. Nenhum código do
    /// catálogo é "*".
    /// </summary>
    public const string CodigoQualquerEspecialidade = "*";

    /// <summary>
    /// As LINHAS da consulta de especialidade no formulário do valor (dez/2026, pedido do dono: "só dá para colocar 1
    /// especialidade. Como faremos com as outras? E se as outras forem valores diferentes?"): uma por especialidade, cada
    /// uma com a célula dela no mês (o valor padrão e as exceções por convênio). Entram as especialidades ATIVAS do
    /// catálogo da clínica (a consulta de especialidade da Petrobras é de psiquiatria, geriatria ou ginecologia, seja
    /// quem for o profissional da sessão; por isso o catálogo e não a especialidade do profissional), a desligada que
    /// ainda tem valor no mês ("(desativada)" no nome), o código solto com valor que o catálogo não lista e, por último,
    /// a regra gravada antes do seletor, sem especialidade (código nulo), que continua valendo.
    /// </summary>
    public static IReadOnlyList<ValorDaEspecialidade> EspecialidadesDoFormulario(
        IEnumerable<(string Codigo, string Nome, bool Ativo)> catalogo, IReadOnlyList<RegraRepasse> regrasDoMes)
    {
        var comValor = EspecialidadesDaConsulta(regrasDoMes);
        bool TemValor(string codigo) => comValor.Any(e => string.Equals(e.Codigo, codigo, StringComparison.OrdinalIgnoreCase));
        CelulaDoRepasse CelulaDe(string codigo) => Celula(regrasDoMes, TipoCodigo.ConsultaEspecialidade, especialidade: codigo);
        var lista = catalogo
            .Where(c => c.Ativo || TemValor(c.Codigo))
            .GroupBy(c => c.Codigo, StringComparer.OrdinalIgnoreCase).Select(g => g.First())
            .OrderBy(c => c.Nome, StringComparer.Create(PtBr, true))
            .Select(c => new ValorDaEspecialidade(c.Codigo, c.Ativo ? c.Nome : $"{c.Nome} (desativada)", CelulaDe(c.Codigo)))
            .ToList();
        // A especialidade com valor que o catálogo não lista (código solto) não some do formulário.
        foreach (var e in comValor.Where(e => e.Codigo is not null
                                              && !lista.Any(o => string.Equals(o.Codigo, e.Codigo, StringComparison.OrdinalIgnoreCase))))
            lista.Add(e);
        if (comValor.FirstOrDefault(e => e.Codigo is null) is { } antes)
            lista.Add(antes with { Nome = NomeDaQualquerEspecialidade });
        return lista;
    }

    /// <summary>O nome da linha da consulta de especialidade gravada antes do seletor, no formulário.</summary>
    public const string NomeDaQualquerEspecialidade = "Qualquer especialidade (valor de antes do seletor)";

    public static IReadOnlyList<TipoCodigo> Colunas(IEnumerable<RegraRepasse> regras)
        => regras.Any(r => r.Ativa && r.TipoGuia == TipoCodigo.Preventivo) ? [.. ColunasFixas, TipoCodigo.Preventivo] : ColunasFixas;

    /// <summary>O nome da coluna e do tipo ("BSV", "Consulta de especialidade").</summary>
    public static string Rotulo(TipoCodigo tipo) => RotulosEnum.De(tipo);

    /// <summary>
    /// A regra é das que a grade escreve? Valor por atendimento, com tipo e sem modalidade. As outras (sem tipo,
    /// por modalidade ou de percentual) são as "regras antigas": continuam valendo e a linha as mostra.
    /// </summary>
    public static bool EhDaGrade(RegraRepasse r)
        => r.Base == BaseRepasse.ValorPorAtendimento && r.TipoGuia is not null && string.IsNullOrWhiteSpace(r.ModalidadeCodigo);

    /// <summary>
    /// A regra é uma célula da grade, em reais OU em percentual (21/12/2026)? Tem tipo e não tem modalidade. A regra sem
    /// tipo ("35% da receita", para tudo) e a por modalidade são as "regras antigas": a grade as mostra e não as converte,
    /// porque convertê-las em uma regra por tipo mudaria a conta da sessão com dois códigos.
    /// </summary>
    public static bool EscritaPelaGrade(RegraRepasse r)
        => r.TipoGuia is not null && string.IsNullOrWhiteSpace(r.ModalidadeCodigo);

    /// <summary>A regra vale em algum dia do mês?</summary>
    public static bool ValeNoMes(RegraRepasse r, DateOnly mes)
    {
        var inicio = new DateOnly(mes.Year, mes.Month, 1);
        var fim = inicio.AddMonths(1).AddDays(-1);
        return r.Ativa && (r.VigenteDe ?? DateOnly.MinValue) <= fim && (r.VigenteAte ?? DateOnly.MaxValue) >= inicio;
    }

    /// <summary>
    /// A grade do mês: uma linha por profissional (os ativos e quem tem regra valendo no mês), na ordem do cadastro.
    /// <paramref name="doMes"/> marca as células com sessão do mês que nenhuma regra alcança (<see cref="SessoesSemRegraNaTela"/>).
    /// </summary>
    public static IReadOnlyList<LinhaDeValoresDoRepasse> Montar(
        IEnumerable<Profissional> profissionais, IReadOnlyList<RegraRepasse> regras, DateOnly mes,
        IEnumerable<LinhaDoRepasseDoMes>? doMes = null)
    {
        var colunas = Colunas(regras);
        var noMes = regras.Where(r => ValeNoMes(r, mes)).ToList();
        var faltam = SessoesSemRegraNaTela.Agrupar(doMes ?? [])
            .SelectMany(m => m.Convenios.Select(c => (m.ProfissionalId, c.Tipo)))
            .ToHashSet();
        return profissionais
            .Where(p => p.Ativo || noMes.Any(r => r.ProfissionalId == p.Id))
            .OrderBy(p => p.Ordem).ThenBy(p => p.Rotulo, StringComparer.Create(PtBr, true))
            .Select(p =>
            {
                var dele = noMes.Where(r => r.ProfissionalId == p.Id).ToList();
                return new LinhaDeValoresDoRepasse(p.Id, p.Rotulo,
                    colunas.Select(t => CelulaDaColuna(dele, t, faltam.Contains((p.Id, t))
                        || (t == TipoCodigo.Consulta && faltam.Contains((p.Id, TipoCodigo.ConsultaEspecialidade))))).ToList(),
                    dele.Where(r => !EscritaPelaGrade(r)).OrderBy(r => r.ConvenioCodigo is null ? 0 : 1).ThenBy(r => r.Id).ToList(),
                    faltam.Contains((p.Id, null)));
            })
            .ToList();
    }

    /// <summary>A célula da coluna: na Consulta, com os valores próprios da consulta de especialidade.</summary>
    private static CelulaDoRepasse CelulaDaColuna(IReadOnlyList<RegraRepasse> regrasDoMes, TipoCodigo tipo, bool faltaNoMes)
    {
        var celula = Celula(regrasDoMes, tipo, faltaNoMes);
        return tipo == TipoCodigo.Consulta ? celula with { Especialidades = EspecialidadesDaConsulta(regrasDoMes) } : celula;
    }

    /// <summary>
    /// A célula de um tipo, entre as regras do profissional que valem no mês. Com <paramref name="especialidade"/>, a
    /// da consulta daquela especialidade (dez/2026); sem ela, só as regras sem especialidade.
    /// </summary>
    public static CelulaDoRepasse Celula(
        IReadOnlyList<RegraRepasse> regrasDoMes, TipoCodigo tipo, bool faltaNoMes = false, string? especialidade = null)
    {
        var esp = string.IsNullOrWhiteSpace(especialidade) ? null : especialidade.Trim();
        var daGrade = regrasDoMes.Where(r => EscritaPelaGrade(r) && r.TipoGuia == tipo
                                             && string.Equals(Limpo(r.EspecialidadeCodigo), esp, StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(r => r.VigenteDe ?? DateOnly.MinValue).ThenByDescending(r => r.Id).ToList();
        var padrao = daGrade.FirstOrDefault(r => string.IsNullOrWhiteSpace(r.ConvenioCodigo));
        var excecoes = daGrade.Where(r => !string.IsNullOrWhiteSpace(r.ConvenioCodigo))
            .GroupBy(r => r.ConvenioCodigo!.Trim(), StringComparer.OrdinalIgnoreCase)
            .Select(g => g.First())
            .Select(r => new ExcecaoDoRepasse(r.ConvenioCodigo!.Trim(), NomeDoConvenio(r.ConvenioCodigo), r.ValorPorAtendimento ?? 0m, r))
            .OrderBy(e => e.Convenio, StringComparer.Create(PtBr, true))
            .ToList();
        // Sem valor padrão, o que a regra antiga geral (todos os convênios) paga por este tipo.
        var antiga = padrao is null && esp is null
            ? regrasDoMes.Where(r => !EscritaPelaGrade(r) && string.IsNullOrWhiteSpace(r.ConvenioCodigo)
                                     && string.IsNullOrWhiteSpace(r.ModalidadeCodigo) && (r.TipoGuia is null || r.TipoGuia == tipo))
                .OrderByDescending(r => r.TipoGuia is null ? 0 : 1).ThenByDescending(r => r.VigenteDe ?? DateOnly.MinValue)
                .FirstOrDefault()
            : null;
        return new CelulaDoRepasse(tipo, padrao is { Base: BaseRepasse.ValorPorAtendimento } ? padrao.ValorPorAtendimento : null, padrao, excecoes, antiga is null ? null : Curto(antiga),
            faltaNoMes && padrao is null && antiga is null, esp);
    }

    /// <summary>
    /// Os valores da consulta de especialidade do profissional no mês (dez/2026): uma entrada por especialidade com
    /// regra (padrão ou só exceções), em ordem de nome, e por último a gravada antes do seletor, sem especialidade.
    /// </summary>
    public static IReadOnlyList<ValorDaEspecialidade> EspecialidadesDaConsulta(IReadOnlyList<RegraRepasse> regrasDoMes)
    {
        var deEspecialidade = regrasDoMes.Where(r => EscritaPelaGrade(r) && r.TipoGuia == TipoCodigo.ConsultaEspecialidade).ToList();
        var lista = deEspecialidade
            .Select(r => Limpo(r.EspecialidadeCodigo))
            .OfType<string>()
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Select(c => new ValorDaEspecialidade(c, NomeDaEspecialidade(c), Celula(regrasDoMes, TipoCodigo.ConsultaEspecialidade, especialidade: c)))
            .OrderBy(e => e.Nome, StringComparer.Create(PtBr, true))
            .ToList();
        if (deEspecialidade.Any(r => Limpo(r.EspecialidadeCodigo) is null))
            lista.Add(new ValorDaEspecialidade(null, QualquerEspecialidade, Celula(regrasDoMes, TipoCodigo.ConsultaEspecialidade)));
        return lista;
    }

    /// <summary>"Psiquiatria", "Clínica da dor": o nome da especialidade pelo catálogo (o próprio código, sem ele).</summary>
    public static string NomeDaEspecialidade(string? codigo)
        => Limpo(codigo) is { } c ? CatalogoEspecialidades.Nome(c) : QualquerEspecialidade;

    private static string? Limpo(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

    /// <summary>"150,00": o número sem o "R$", como na conversa com o médico.</summary>
    public static string Numero(decimal valor) => valor.ToString("N2", PtBr);

    /// <summary>A regra antiga na célula, curta: "40%" ou "50,00".</summary>
    public static string Curto(RegraRepasse r) => r.Base == BaseRepasse.PercentualDaReceita
        ? string.Format(PtBr, "{0:0.##}%", r.Percentual ?? 0m)
        : Numero(r.ValorPorAtendimento ?? 0m);

    /// <summary>"40% da receita · todos os convênios": a regra antiga por extenso, na nota da linha.</summary>
    public static string DescricaoDaAntiga(RegraRepasse r)
        => r.Descricao + " · "
           + (string.IsNullOrWhiteSpace(r.ConvenioCodigo) ? "todos os convênios" : NomeDoConvenio(r.ConvenioCodigo))
           + (string.IsNullOrWhiteSpace(r.ModalidadeCodigo) ? "" : $" · {ContaDoRepasseDoMes.NomeDoAtendimento(CatalogoModalidades.Nome(r.ModalidadeCodigo))}");

    /// <summary>A célula que FALTA (tem sessão no mês e não tem valor), escrita: a borda tracejada sozinha não diz (D197).</summary>
    public const string TextoFaltaNoMes = "sem valor, falta no mês";

    /// <summary>"Bruno · Acupuntura: 80,00": o nome acessível do botão da célula.</summary>
    public static string NomeDoBotao(string profissional, CelulaDoRepasse c)
        => $"{profissional} · {Rotulo(c.Tipo)}: "
           + (c.Valor is { } v ? $"{Numero(v)} por atendimento"
               : c.Percentual is not null ? $"{Curto(c.Regra!)} do produzido"
               : c.RegraAntiga is { } a ? $"regra antiga, {a}" : c.FaltaNoMes ? TextoFaltaNoMes : "sem valor")
           + (c.Selo is { } s ? $", {s}" : "")
           + (c.DasEspecialidades.Count switch
           {
               0 => "",
               1 => ", 1 especialidade com valor próprio",
               var n => $", {n.ToString(PtBr)} especialidades com valor próprio"
           });

    /// <summary>"Bruno · Consulta de psiquiatria: 150,00 por atendimento": o nome do botão da especialidade na célula.</summary>
    public static string NomeDoBotao(string profissional, ValorDaEspecialidade e)
        => $"{profissional} · Consulta de especialidade, {e.Nome}: "
           + (e.Celula.Valor is { } v ? $"{Numero(v)} por atendimento"
               : e.Celula.Percentual is not null ? $"{Curto(e.Celula.Regra!)} do produzido" : "sem valor padrão")
           + (e.Celula.Selo is { } s ? $", {s}" : "");

    /// <summary>
    /// O mês da grade é só para consulta (dez/2026, homologação: voltar a novembro e clicar num valor mudava a regra
    /// "a partir de" novembro, e com ela o repasse de um mês que já passou)? É quando o mês da tela é ANTERIOR ao mês
    /// de hoje na clínica (<paramref name="hojeNaClinica"/>, a hora de parede de America/Sao_Paulo). O mês atual e os
    /// futuros continuam editáveis.
    /// </summary>
    public static bool SoConsulta(DateOnly mesDaTela, DateOnly hojeNaClinica)
        => new DateOnly(mesDaTela.Year, mesDaTela.Month, 1) < new DateOnly(hojeNaClinica.Year, hojeNaClinica.Month, 1);

    /// <summary>"Você está vendo novembro de 2026: os valores aparecem só para consulta. Para mudar, volte para o mês atual."</summary>
    public static string AvisoSoConsulta(DateOnly mesDaTela)
        => $"Você está vendo {mesDaTela.ToString("MMMM 'de' yyyy", PtBr)}: os valores aparecem só para consulta. "
           + "Para mudar, volte para o mês atual.";

    private static string NomeDoConvenio(string? codigo)
        => string.Equals(codigo?.Trim(), Servicos.RegraDoRepasse.CodigoParticular, StringComparison.OrdinalIgnoreCase)
            ? Servicos.RegraDoRepasse.NomeParticular
            : CatalogoConvenios.NomeOuCodigo(codigo!.Trim());
}

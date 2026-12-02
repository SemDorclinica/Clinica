using Clinica.Domain;

namespace Clinica.Application.Grd;

/// <summary>Uma seção da tela "Conferir GRD": um ou mais grupos da regra sob um título que a clínica reconhece.</summary>
public sealed record SecaoDaGrd(string Chave, string Titulo, string Descricao, string Tom, IReadOnlyList<GrupoGrd> Grupos, bool AbertaPorPadrao = true);

/// <summary>
/// O que a tela "Conferir GRD" AFIRMA (dez/2026): as seções, na ordem e com os nomes do pedido do dono
/// (OK, pronta para baixa, cobrada sem atendimento, cobrada 2 vezes, atendida e não cobrada, convênio da
/// ficha diferente), o selo de cada grupo e quais linhas podem ter ação. A tela só desenha.
/// </summary>
public static class ConferenciaGrdNaTela
{
    public static readonly IReadOnlyList<SecaoDaGrd> Secoes =
    [
        new("prontas", "Prontas para baixa", "O código em aberto casa com a guia: a baixa grava a senha da GRD.", "sucesso", [GrupoGrd.ProntaParaBaixa]),
        new("sem-atendimento", "Cobradas sem atendimento",
            "Cobrou sem sessão no sistema. Com prova, lance e dê baixa.",
            "perigo", [GrupoGrd.SemNadaNoDia, GrupoGrd.AgendadoSemAtendimento, GrupoGrd.AgendaCancelada, GrupoGrd.PacienteNaoCadastrado, GrupoGrd.AntesDoSistema]),
        new("duas-vezes", "Cobradas 2 vezes", "A mesma senha em duas guias. Nada é baixado: confira com a operadora.", "perigo", [GrupoGrd.CobradaDuasVezes]),
        new("outro-convenio", "Convênio da ficha diferente", "O paciente está noutro convênio no sistema. Confira a ficha antes de qualquer baixa.", "aviso", [GrupoGrd.OutroConvenio]),
        new("conferir", "Pedem conferência",
            "Senha diferente, dois atendimentos ou estorno: você decide.",
            "aviso", [GrupoGrd.BaixadaComOutraSenha, GrupoGrd.AtendimentoDuplicado, GrupoGrd.NaoFaturavelNoSistema, GrupoGrd.AtendimentoEstornado]),
        new("nao-cobradas", "Atendidas e não cobradas", "Guias do convênio no período, em aberto, que a GRD não trouxe.", "info", [GrupoGrd.NaoCobrada]),
        new("ok", "OK", "Baixadas com o número da GRD.", "neutro", [GrupoGrd.Ok], AbertaPorPadrao: false)
    ];

    public static SecaoDaGrd SecaoDe(GrupoGrd g) => Secoes.First(s => s.Grupos.Contains(g));

    public static string Selo(GrupoGrd g) => g switch
    {
        GrupoGrd.ProntaParaBaixa => "Pronta",
        GrupoGrd.BaixadaComOutraSenha => "Outra senha",
        GrupoGrd.CobradaDuasVezes => "Cobrada 2×",
        GrupoGrd.AtendimentoDuplicado => "2 atendimentos",
        GrupoGrd.NaoFaturavelNoSistema => "Não faturável",
        GrupoGrd.AtendimentoEstornado => "Estornado",
        GrupoGrd.OutroConvenio => "Outro convênio",
        GrupoGrd.AgendaCancelada => "Agenda cancelada",
        GrupoGrd.AgendadoSemAtendimento => "Agendado, sem atendimento",
        GrupoGrd.SemNadaNoDia => "Sem atendimento",
        GrupoGrd.PacienteNaoCadastrado => "Sem cadastro",
        GrupoGrd.AntesDoSistema => "Antes do sistema",
        GrupoGrd.Ok => "OK",
        GrupoGrd.NaoCobrada => "Não cobrada",
        _ => g.ToString()
    };

    /// <summary>A linha "cobrada sem atendimento" que pode ser LANÇADA: tem paciente identificado e não é cancelada/antiga.</summary>
    public static bool PodeLancar(LinhaGrd l)
        => l.Guia is not null && l.PacienteId is not null
           && l.Grupo is GrupoGrd.SemNadaNoDia or GrupoGrd.AgendadoSemAtendimento;

    /// <summary>A linha tem botão? A coluna "Ações" só aparece quando alguma linha da seção tem (sem resquício).</summary>
    public static bool TemAcao(LinhaGrd l) => PodeLancar(l) || PodeCorrigirSenha(l);

    public static bool PodeCorrigirSenha(LinhaGrd l) => l.Grupo == GrupoGrd.BaixadaComOutraSenha && l.Guia is not null && l.CodigoId is not null;

    /// <summary>A modalidade sugerida para lançar pela guia: consulta, ou acupuntura (a pessoa troca se foi outra).</summary>
    public static string ModalidadeSugerida(LinhaGrd l)
        => l.Guia?.Tipo == Domain.Entities.TipoGuiaGrd.Consulta ? nameof(ModalidadeAtendimento.Consulta) : nameof(ModalidadeAtendimento.AcupunturaSimples);

    /// <summary>"3 guias · R$ 153,00".</summary>
    /// <summary>
    /// "3 guias · R$ 450,00". Sem nenhum valor da GRD (o atendido e não cobrado, que a GRD não traz),
    /// diz "sem valor na GRD": preço que não existe não se mostra como zero (QA do Design, dez/2026).
    /// </summary>
    public static string Resumo(IReadOnlyCollection<LinhaGrd> linhas)
    {
        var guias = $"{linhas.Count} {(linhas.Count == 1 ? "guia" : "guias")}";
        var valores = linhas.Where(l => l.Valor is not null).Select(l => l.Valor!.Value).ToList();
        return valores.Count == 0
            ? $"{guias} · sem valor na GRD"
            : $"{guias} · {valores.Sum().ToString("C", System.Globalization.CultureInfo.GetCultureInfo("pt-BR"))}";
    }

    public static string ConfirmacaoDaCorrecao(LinhaGrd l)
        => $"A guia de {l.Paciente} ({l.Data:dd/MM/yyyy}) está baixada com {l.NumeroAtual ?? "(sem número)"}; a GRD traz {l.NumeroParaGravar}. "
           + "Corrigir o número no sistema? Fica na trilha quem corrigiu e de quê para quê.";
}

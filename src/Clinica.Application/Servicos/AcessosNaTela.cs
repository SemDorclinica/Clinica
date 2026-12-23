using System.Globalization;
using Clinica.Domain;
using Clinica.Domain.Entities;
using Clinica.Domain.Regras;
using Clinica.Application.Formatacao;

namespace Clinica.Application.Servicos;

/// <summary>Uma linha da lista de usuários (o que era a <c>LinhaUsuario</c> do WPF).</summary>
public sealed record LinhaDeAcesso(
    int Id,
    string Nome,
    string Login,
    string Perfil,
    /// <summary>"padrão do perfil" ou "2 liberada(s) · 1 tirada(s)" — o que foi decidido À MÃO.</summary>
    string Ajustes,
    bool TemAjuste,
    string Profissional,
    string Situacao,
    string UltimoAcesso,
    bool Ativo,
    bool DeveTrocarSenha,
    /// <summary>Excluir só vale enquanto a pessoa nunca entrou (a regra do <c>AcessoService.ExcluirAsync</c>).</summary>
    bool PodeExcluir,
    /// <summary>Lê ou escreve prontuário: a senha nova pede o mínimo maior (R5-D1).</summary>
    bool VeProntuario = false);

/// <summary>Os números do topo da tela: quem entra, quem não entra, quem foge do padrão e quem pode conceder.</summary>
public sealed record ResumoDeAcessos(int Ativos, int Inativos, int ComAjuste, int Gestores);

/// <summary>Uma caixinha do formulário: o bit, o rótulo e a CONSEQUÊNCIA em uma frase.</summary>
public sealed record PermissaoNaTela(Permissao Valor, string Rotulo, string Explicacao);

/// <summary>As caixinhas de um ASSUNTO, na ordem em que o assunto aparece no enum.</summary>
public sealed record GrupoDePermissoes(string Assunto, IReadOnlyList<PermissaoNaTela> Itens);

/// <summary>
/// Quanto de um ASSUNTO o padrão de um perfil alcança: <paramref name="Tem"/> das
/// <paramref name="Total"/> permissões, e quais (<paramref name="Detalhe"/>, para a dica).
/// </summary>
public sealed record AlcanceDoPerfil(string Assunto, int Tem, int Total, string Detalhe)
{
    public string Rotulo => Tem == 0 ? "—" : Tem == Total ? "Tudo" : $"{Tem} de {Total}";
}

/// <summary>Uma linha do mapa "o que cada perfil pode": o perfil e o alcance dele em cada assunto.</summary>
public sealed record PerfilNaTela(PerfilAcesso Perfil, string Nome, IReadOnlyList<AlcanceDoPerfil> Alcances);

/// <summary>Um profissional no seletor de vínculo. <c>Id</c> nulo é "— nenhum —".</summary>
public sealed record OpcaoDeVinculo(int? Id, string Nome, string? EspecialidadeCodigo);

/// <summary>
/// O que a tela de ACESSOS do Gerente AFIRMA (out/2026, etapa 6 — saiu do WPF para o Blazor).
/// Era o <c>AcessosViewModel</c> + <c>UsuarioEdicaoViewModel</c>: o rótulo do perfil, a
/// PROCEDÊNCIA de cada permissão (padrão do perfil, liberada à mão, tirada à mão), o resumo
/// das exceções e o DELTA que vira extras/negadas na gravação. Nada aqui lê o banco nem grava:
/// a tela grava pelo MESMO <see cref="AcessoService"/>, que audita no mesmo SaveChanges.
///
/// A tela mostra o que a pessoa PODE FAZER, não "extras e negadas": quem administra pensa em
/// "a Ana lança caixa?", não em delta contra o perfil. O delta é calculado aqui, na gravação —
/// assim corrigir o padrão de um perfil continua alcançando todo mundo.
/// </summary>
public static class AcessosNaTela
{
    private const string Travessao = "—";

    /// <summary>
    /// R5-A6 (homologação 11/12): o perfil que ATENDE no Consultório (médico, psicologia, enfermagem) sem
    /// profissional vinculado era salvo calado, e a pessoa só descobria no primeiro login ("precisa estar
    /// vinculado a um profissional ativo"). O aviso não impede salvar (o cadastro do profissional pode vir
    /// depois), mas diz o que falta e onde se faz. Nulo quando não há o que avisar.
    /// </summary>
    public static string? AvisoDeVinculo(PerfilAcesso perfil, int? profissionalId)
        => perfil is PerfilAcesso.Profissional or PerfilAcesso.Psicologia or PerfilAcesso.Enfermagem && profissionalId is not > 0
            ? $"Sem profissional vinculado, este usuário entra mas não abre o Consultório (agenda, prontuário{(perfil == PerfilAcesso.Enfermagem ? ", infusão" : "")}). " +
              "Cadastre a pessoa em Recepção › Profissionais e salas e escolha o nome dela aqui."
            : null;

    /// <summary>Nunca a senha: só a regra de tamanho, para a dica do campo.</summary>
    public static string AjudaDaSenha(bool novo, bool veProntuario = false) => novo
        ? $"Mínimo de {HashSenha.Minimo(veProntuario)} caracteres."
        : "Deixe em branco para manter a senha atual.";

    public const string AjudaDoLogin = "O login não muda depois de criado — é ele que aparece na auditoria.";

    public const string AjudaDoPerfil =
        "Médico: atendimento e prescrições. Enfermagem: evoluções BSV / BSV + acupuntura e infusões.";

    /// <summary>Explica a ausência do campo em vez de deixá-lo aceso e sem efeito.</summary>
    public static string AjudaDoCpf(bool temProfissional) => temProfissional
        ? "Necessário para assinar com certificado digital: o sistema compara este CPF com o que está dentro do certificado. Em branco, esta pessoa não assina."
        : "Vincule um profissional acima para poder cadastrar o CPF de assinatura.";

    // ================================================================ lista

    /// <summary>"Médico · Acupuntura" quando o perfil Profissional tem especialidade; senão o rótulo do perfil.</summary>
    public static string RotuloDoPerfil(UsuarioSistema u)
        => u.Perfil == PerfilAcesso.Profissional && u.Profissional?.EspecialidadeCodigo is { } especialidade
            ? "Médico · " + CatalogoEspecialidades.Nome(especialidade)
            : PerfisAcesso.Rotular(u.Perfil);

    public static IReadOnlyList<LinhaDeAcesso> Linhas(IEnumerable<UsuarioSistema> usuarios)
        => usuarios.Select(Linha).ToList();

    /// <summary>
    /// Dez/2026 (G2-D1): quem já entrou não se exclui, só se desativa — e cada teste de acesso
    /// deixava uma linha inativa para sempre no meio da lista. Por padrão a lista mostra só os
    /// ativos; os inativos continuam a um clique (e na auditoria, intactos).
    /// </summary>
    public static IReadOnlyList<LinhaDeAcesso> Visiveis(IReadOnlyList<LinhaDeAcesso> linhas, bool mostrarInativos)
        => mostrarInativos ? linhas : linhas.Where(l => l.Ativo).ToList();

    /// <summary>O rótulo da caixinha, com quantos estão escondidos — ou null quando não há inativo nenhum.</summary>
    public static string? RotuloMostrarInativos(IReadOnlyList<LinhaDeAcesso> linhas)
    {
        var inativos = linhas.Count(l => !l.Ativo);
        return inativos == 0 ? null : $"Mostrar inativos ({inativos})";
    }

    public static LinhaDeAcesso Linha(UsuarioSistema u)
    {
        var padrao = PerfisAcesso.Padrao(u.Perfil);
        var efetivas = u.Efetivas;
        var liberadas = ContarBits(efetivas & ~padrao);
        var tiradas = ContarBits(padrao & ~efetivas);
        return new LinhaDeAcesso(
            u.Id, u.Nome, u.Login, RotuloDoPerfil(u),
            Ajustes(liberadas, tiradas), liberadas + tiradas > 0,
            u.Profissional?.Nome ?? Travessao,
            u.Ativo ? "Ativo" : "Inativo",
            u.UltimoAcessoEm is { } quando
                ? quando.ToString("dd/MM/yyyy HH:mm", CultureInfo.InvariantCulture)
                : "nunca entrou",
            u.Ativo, u.DeveTrocarSenha,
            PodeExcluir: u.UltimoAcessoEm is null,
            VeProntuario: AcessoService.VeProntuario(u.Efetivas));
    }

    /// <summary>A frase curta da lista: o que foge do padrão do perfil, para que lado.</summary>
    public static string Ajustes(int liberadas, int tiradas) => (liberadas, tiradas) switch
    {
        (0, 0) => "padrão do perfil",
        (_, 0) => $"{Plural.Contar(liberadas, "liberada", "liberadas")} à mão",
        (0, _) => $"{Plural.Contar(tiradas, "tirada", "tiradas")} à mão",
        _ => $"{Plural.Contar(liberadas, "liberada", "liberadas")} · {Plural.Contar(tiradas, "tirada", "tiradas")} à mão"
    };

    public static ResumoDeAcessos Resumo(IReadOnlyCollection<UsuarioSistema> usuarios) => new(
        Ativos: usuarios.Count(u => u.Ativo),
        Inativos: usuarios.Count(u => !u.Ativo),
        ComAjuste: usuarios.Count(u => u.Efetivas != PerfisAcesso.Padrao(u.Perfil)),
        // Quem pode CONCEDER permissão — inclusive a si mesmo. É o número que a direção audita.
        Gestores: usuarios.Count(u => u.Ativo && u.Pode(Permissao.GerenciarUsuarios)));

    public static string PerguntaDeExclusao(string nome)
        => $"Excluir {nome}? Só é possível enquanto ele nunca entrou no sistema — "
           + "se já entrou, desative-o em vez de excluir.";

    public const string MotivoSemExcluir =
        "Já entrou no sistema: não pode ser excluído — desative-o em Editar, para a auditoria continuar dizendo quem fez o quê.";

    // ================================================================ formulário

    /// <summary>
    /// As permissões AGRUPADAS por assunto (parcela 49), na ordem em que cada assunto aparece
    /// no enum — a mesma ordem do agrupamento do WPF. Vinte e quatro caixinhas numa lista
    /// corrida não são uma decisão; é lendo por bloco que se percebe o bit solto.
    /// </summary>
    public static IReadOnlyList<GrupoDePermissoes> Grupos()
        => PerfisAcesso.Individuais
            .Select(p => (Assunto: PerfisAcesso.Assunto(p),
                Item: new PermissaoNaTela(p, PerfisAcesso.Rotular(p), PerfisAcesso.Explicar(p))))
            .GroupBy(x => x.Assunto)
            .Select(g => new GrupoDePermissoes(g.Key, g.Select(x => x.Item).ToList()))
            .ToList();

    /// <summary>
    /// "Quem pode o quê", por PERFIL: o padrão de cada um, assunto por assunto, na mesma
    /// ordem e com os mesmos assuntos do formulário (<see cref="Grupos"/>). É o padrão — o
    /// ajuste à mão de uma pessoa aparece na linha dela, não aqui.
    /// </summary>
    public static IReadOnlyList<PerfilNaTela> MapaDosPerfis()
    {
        var grupos = Grupos();
        return Enum.GetValues<PerfilAcesso>()
            .Select(perfil =>
            {
                var padrao = PerfisAcesso.Padrao(perfil);
                return new PerfilNaTela(perfil, PerfisAcesso.Rotular(perfil), grupos
                    .Select(g =>
                    {
                        var tem = g.Itens.Where(i => Tem(padrao, i.Valor)).Select(i => i.Rotulo).ToList();
                        return new AlcanceDoPerfil(g.Assunto, tem.Count, g.Itens.Count,
                            tem.Count == 0 ? "Nada deste assunto." : string.Join(" · ", tem));
                    })
                    .ToList());
            })
            .ToList();
    }

    /// <summary>
    /// De onde veio a decisão — "isto é o padrão da função ou alguém mexeu?", a pergunta da
    /// direção ao auditar. Os textos são os do WPF.
    /// </summary>
    public static string Procedencia(bool marcada, bool doPerfil)
        => marcada && doPerfil ? "padrão do perfil"
            : marcada ? "LIBERADA para esta pessoa"
            : doPerfil ? "TIRADA desta pessoa"
            : "não concedida";

    /// <summary>Difere do padrão do perfil — a tela destaca, porque é o que foi decidido à mão.</summary>
    public static bool EhExcecao(bool marcada, bool doPerfil) => marcada != doPerfil;

    public static bool Tem(Permissao conjunto, Permissao bit) => (conjunto & bit) == bit;

    /// <summary>
    /// Bits que NÃO valem para esta pessoa, marcados ou não: a psicologia (pelo perfil ou pela
    /// especialidade do profissional vinculado) não prescreve, não checa nem evolui como
    /// enfermagem — o <see cref="UsuarioSistema.Efetivas"/> os corta na leitura. O WPF deixava
    /// marcar e a caixinha não tinha efeito nenhum; a tela agora diz por quê.
    /// </summary>
    public static Permissao Ignoradas(PerfilAcesso perfil, string? especialidadeDoVinculado)
        => perfil == PerfilAcesso.Psicologia
           || string.Equals(especialidadeDoVinculado, "Psicologia", StringComparison.OrdinalIgnoreCase)
            ? Permissao.Prescrever | Permissao.ChecarPrescricao | Permissao.RegistrarEvolucaoEnfermagem
            : Permissao.Nenhuma;

    public const string MotivoIgnorada = "Não vale para Psicologia: o sistema ignora esta concessão.";

    /// <summary>
    /// Diz, em uma linha, quanto esta pessoa foge do padrão da função dela — e para que lado.
    /// "3 exceções" sem dizer se foram concessões ou cortes obrigaria a direção a percorrer os
    /// blocos para descobrir. Os textos são os do WPF.
    /// </summary>
    public static string ResumoDasExcecoes(PerfilAcesso perfil, Permissao marcadas, Permissao ignoradas = Permissao.Nenhuma)
    {
        var (extras, negadas) = Delta(perfil, marcadas, ignoradas);
        var liberadas = ContarBits(extras);
        var tiradas = ContarBits(negadas);
        var rotulo = PerfisAcesso.Rotular(perfil);
        return (liberadas, tiradas) switch
        {
            (0, 0) => $"Exatamente o padrão de {rotulo} — nada foi mexido à mão.",
            (_, 0) => $"{Plural.Contar(liberadas, "permissão LIBERADA", "permissões LIBERADAS")} além do padrão de {rotulo}.",
            (0, _) => $"{Plural.Contar(tiradas, "permissão TIRADA", "permissões TIRADAS")} do padrão de {rotulo}.",
            _ => $"{Plural.Contar(liberadas, "liberada", "liberadas")} e {Plural.Contar(tiradas, "tirada", "tiradas")} em relação ao padrão de {rotulo}."
        };
    }

    /// <summary>
    /// O que vai para o banco: marcada fora do padrão vira EXTRA; desmarcada dentro do padrão
    /// vira NEGADA. Só bits individuais conhecidos entram (nada de bit perdido no inteiro).
    /// </summary>
    /// <remarks>
    /// Os bits <paramref name="ignoradas"/> (ver <see cref="Ignoradas"/>) contam como o padrão: o
    /// sistema os corta na leitura, então gravá-los como exceção seria registrar uma decisão que
    /// não tem efeito — e a caixinha deles fica apagada na tela.
    /// </remarks>
    public static (Permissao Extras, Permissao Negadas) Delta(PerfilAcesso perfil, Permissao marcadas,
        Permissao ignoradas = Permissao.Nenhuma)
    {
        var padrao = PerfisAcesso.Padrao(perfil);
        marcadas = (marcadas & ~ignoradas) | (padrao & ignoradas);
        var extras = Permissao.Nenhuma;
        var negadas = Permissao.Nenhuma;
        foreach (var p in PerfisAcesso.Individuais)
        {
            var marcada = Tem(marcadas, p);
            var noPadrao = Tem(padrao, p);
            if (marcada && !noPadrao) extras |= p;
            if (!marcada && noPadrao) negadas |= p;
        }
        return (extras, negadas);
    }

    /// <summary>
    /// "— nenhum —" e os profissionais ATIVOS, com a especialidade. O vinculado ATUAL entra
    /// mesmo inativo, marcado "(inativo)": no WPF ele sumia da lista, a combo caía em
    /// "— nenhum —" e o Salvar DESFAZIA o vínculo de quem só abriu para trocar a senha.
    /// </summary>
    public static IReadOnlyList<OpcaoDeVinculo> Vinculos(IEnumerable<Profissional> profissionais, int? vinculadoAtual)
    {
        var opcoes = new List<OpcaoDeVinculo> { new(null, "— nenhum —", null) };
        foreach (var p in profissionais)
        {
            if (!p.Ativo && p.Id != vinculadoAtual) continue;
            var nome = p.Nome
                + (p.EspecialidadeCodigo is { } codigo ? " · " + CatalogoEspecialidades.Nome(codigo) : "")
                + (p.Ativo ? "" : " (inativo)");
            opcoes.Add(new OpcaoDeVinculo(p.Id, nome, p.EspecialidadeCodigo));
        }
        return opcoes;
    }

    /// <summary>O CPF mudou de fato? Comparar normalizado evita gravação e auditoria à toa.</summary>
    public static bool CpfMudou(string? gravado, string? digitado)
        => Cpf.Normalizar(gravado) != Cpf.Normalizar(string.IsNullOrWhiteSpace(digitado) ? null : digitado.Trim());

    /// <summary>
    /// A crítica da senha digitada no campo MASCARADO: a do domínio (a mesma do cadastro e da
    /// troca) e a repetição — sem ver o texto, a repetição é o que pega o erro de digitação.
    /// Devolve só a explicação, nunca a senha.
    /// </summary>
    public static string? CriticarSenha(string? senha, string? repeticao, string? login = null, bool veProntuario = false)
    {
        if (HashSenha.Criticar(senha, login is null ? null : UsuarioSistema.NormalizarLogin(login), veProntuario) is { } critica) return critica;
        return string.Equals(senha, repeticao, StringComparison.Ordinal)
            ? null
            : "As duas senhas não são iguais. Digite de novo.";
    }

    /// <summary>
    /// O que falta para gravar, antes de chamar o serviço (que critica de novo). Na edição a
    /// senha em branco significa "não mexer" — obrigar a redigitar faria a direção trocar a
    /// senha de alguém sem querer, em toda edição.
    /// </summary>
    public static string? CriticarCadastro(bool novo, string? nome, string? login, string? senha, string? repeticao,
        bool veProntuario = false)
    {
        if (string.IsNullOrWhiteSpace(nome)) return "Informe o nome do usuário.";
        if (novo && string.IsNullOrWhiteSpace(login)) return "Informe o login.";
        if (!novo && string.IsNullOrEmpty(senha) && string.IsNullOrEmpty(repeticao)) return null;
        return CriticarSenha(senha, repeticao, login, veProntuario);
    }

    /// <summary>
    /// A recusa do serviço como FRASE: <see cref="ArgumentException"/> acrescenta
    /// "(Parameter 'login')" ao texto, que não diz nada a quem está no balcão. Nunca carrega o
    /// valor digitado — as recusas do <see cref="AcessoService"/> falam da regra, não da senha.
    /// </summary>
    public static string Frase(Exception ex)
        => ex is ArgumentException { ParamName: { } nome } a
            ? a.Message.Replace($" (Parameter '{nome}')", string.Empty, StringComparison.Ordinal)
            : ex.Message;

    private static int ContarBits(Permissao p) => System.Numerics.BitOperations.PopCount((uint)(int)p);
}

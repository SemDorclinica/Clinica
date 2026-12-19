using Clinica.Domain.Entities;

namespace Clinica.Application.Tablet;

/// <summary>
/// Para onde o login do portal leva cada pessoa (nov/2026). Um login só para a equipe: quem
/// atende ou colhe assinatura vai ao POSTO (as telas do portal de hoje); quem tem o perfil
/// GERENTE vai à GESTÃO (o Gerente Geral no navegador) e, desde dez/2026, a RECEPÇÃO também (só o
/// menu do app Recepção). Quem tem os dois recebe os dois, a gestão primeiro.
///
/// A regra mora aqui, num lugar só, com teste: a API decide a resposta do login e a gestão web
/// decide quem entra com a MESMA função — duas réguas seriam duas portas.
/// </summary>
public static class AcessoAoPortal
{
    public const string Posto = "posto";

    /// <summary>
    /// A resposta do login quando a senha confere mas a direção marcou "trocar no próximo acesso"
    /// (G2-A4): o portal não troca senha, então diz onde trocar em vez de "senha não confere".
    /// </summary>
    public const string SenhaProvisoria =
        "Senha certa, mas ela é provisória e precisa ser trocada antes de entrar no portal. Entre uma vez no programa da clínica no computador para escolher a sua senha, ou peça à direção para, em Acessos › Editar, desmarcar \"Exigir troca de senha no próximo acesso\".";

    /// <summary>
    /// A resposta do login quando a senha confere mas o perfil não tem porta no portal (D22,
    /// homologação 18/12/2026): o Financeiro, ou quem atende sem o cadastro que o posto pede, ouvia
    /// "senha não confere" e achava que tinha errado. Como na <see cref="SenhaProvisoria"/>, a resposta
    /// diz onde a pessoa trabalha; não abre sessão nenhuma.
    /// </summary>
    public const string SemPortaNoPortal =
        "Senha certa, mas o seu acesso não abre nenhuma tela no portal. Use o programa da clínica no computador, ou peça à direção para conferir o seu perfil em Acessos › Editar.";
    public const string Gestao = "gestao";

    /// <summary>
    /// A gestão web é dos perfis que ela sabe mostrar (<see cref="NaGestao"/>): o Gerente e, desde
    /// dez/2026, a Recepção. Não é um bit novo de permissão de propósito: o perfil já é o que a
    /// direção atribui na tela de Acessos, e o enum de permissões está no último bit seguro do <c>int</c>.
    /// </summary>
    public static bool PodeGestao(UsuarioSistema u)
        => u.Ativo && !u.DeveTrocarSenha && NaGestao(u.Perfil) is not null;

    /// <summary>A área da gestão que é o menu do app Recepção (o rótulo que o catálogo gerado dá ao módulo).</summary>
    public const string AreaDaRecepcao = "Recepção";

    /// <summary>Recepção › Agenda › Dia (a Agenda do dia), a primeira tela de quem atende no balcão.</summary>
    public const string AgendaDoDia = "fila";

    /// <summary>
    /// O que a gestão web mostra a um perfil. <paramref name="Area"/> nula é o menu inteiro (as quatro
    /// áreas do Gerente Geral); com valor, só aquela área no menu — e, fora dele, só as telas que o
    /// app daquele perfil também abre por navegação (as ocultas: a ficha, a tela do paciente).
    /// <paramref name="TelaInicial"/> nula abre a primeira tela do menu. Dentro da área, quem decide
    /// tela a tela continuam sendo os bits do usuário (o catálogo e o <c>Exigir</c> da tela).
    /// </summary>
    public sealed record GestaoDoPerfil(string? Area, string? TelaInicial);

    /// <summary>
    /// A gestão por perfil (dez/2026, pedido do dono: "liberar o acesso da recepção no portal").
    /// O Gerente vê tudo e abre na Mesa da direção; a Recepção vê o menu do app Recepção e abre
    /// na Agenda do dia. Profissional e Psicologia entram DE PROPÓSITO, também na produção, para
    /// atender à distância (decisão da direção de 19/12/2026): veem a área Clínico, como no app
    /// Consultório, e abrem no Hoje. Os demais perfis não entram (nulo): o posto é o lugar deles.
    /// </summary>
    public static GestaoDoPerfil? NaGestao(PerfilAcesso perfil) => perfil switch
    {
        PerfilAcesso.Gerente => new GestaoDoPerfil(null, null),
        PerfilAcesso.Recepcao => new GestaoDoPerfil(AreaDaRecepcao, AgendaDoDia),
        // Quem atende abre a web como abriria o app Consultório (área Clínico), no "Hoje" — na homologação e na
        // produção, para atender à distância (decisão de 19/12/2026).
        PerfilAcesso.Profissional or PerfilAcesso.Psicologia => new GestaoDoPerfil(AreaDoConsultorio, MeuDiaDoConsultorio),
        _ => null,
    };

    /// <summary>A área da gestão que é o menu do app Consultório (o rótulo que o catálogo gerado dá ao módulo).</summary>
    public const string AreaDoConsultorio = "Clínico";

    /// <summary>Clínico › Minha agenda › Hoje, a primeira tela de quem atende.</summary>
    public const string MeuDiaDoConsultorio = "consultorio-meu-dia";

    /// <summary>Colher assinatura de paciente no tablet (a coleta dos termos).</summary>
    public static bool PodeColher(UsuarioSistema u) => u.Ativo && !u.DeveTrocarSenha
        && u.Pode(Permissao.ColherAssinaturaPaciente) && u.Pode(Permissao.VerAgenda);

    /// <summary>
    /// A régua do POSTO (as telas do portal em /profissional/): colher assinatura ou atender. A API
    /// decide os destinos com ela e a gestão web decide se mostra a porta "Meu dia" com ela —
    /// a mesma função, para a porta nunca levar a um posto que recusaria a pessoa.
    /// </summary>
    /// <param name="atendimentoHabilitado">A chave <c>Portal:AtendimentoHabilitado</c> da instalação.</param>
    public static bool PodePosto(UsuarioSistema u, bool atendimentoHabilitado)
        => PodeColher(u) || (atendimentoHabilitado && PoliticaAtendimentoTablet.PodeUsarPosto(u));

    /// <summary>
    /// A porta "Meu dia" da gestão web (homologação, dez/2026 — Recepção A3): ela leva à agenda
    /// clínica do portal, e o portal só a abre para quem ATENDE (o <c>atendimento</c> de
    /// <c>/api/sessao</c>). Quem só colhe assinatura (a recepção) passa no <see cref="PodePosto"/>
    /// e caía na tela de entrada com "precisa estar vinculado a um profissional"; por isso a
    /// porta usa a MESMA régua do <c>atendimento</c>, e não a do posto inteiro.
    /// </summary>
    public static bool PodeMeuDia(UsuarioSistema u, bool atendimentoHabilitado)
        => atendimentoHabilitado && PoliticaAtendimentoTablet.PodeUsarPosto(u);

    /// <param name="podePosto">A régua do posto, que mora no serviço do portal (depende da configuração do atendimento).</param>
    /// <summary>
    /// G5-D1 (rodada 2, dez/2026): a entrada é uma só (senha + segundo fator), mas quem cai na
    /// GESTÃO não usou o tablet. A trilha gravava "TabletEntrada · Acesso ao portal de coleta"
    /// também para o gerente que só abriu a gestão web, e quem audita concluía que ele pegou o
    /// tablet. O evento segue o PRIMEIRO destino (a gestão vem antes do posto, como no login);
    /// a saída já era <c>GestaoWebSaiu</c>.
    /// </summary>
    public static (string Acao, string Detalhe) EventoDeEntrada(IReadOnlyList<string> destinos)
        => destinos.Count > 0 && destinos[0] == Gestao
            ? ("GestaoWebEntrou", "entrou na gestão web")
            : ("TabletEntrada", "Acesso ao portal de coleta");

    public static IReadOnlyList<string> Destinos(UsuarioSistema u, bool podePosto)
    {
        var d = new List<string>(2);
        if (podePosto) d.Add(Posto);
        if (PodeGestao(u)) d.Add(Gestao);
        return d;
    }
}

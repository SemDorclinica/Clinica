using Clinica.Domain.Entities;
using Clinica.Ui.Blazor.Hospedagem;

namespace Clinica.Ui.Blazor.Moldura;

// A MOLDURA DOS APPS EM BLAZOR (out/2026).
//
// Até aqui a janela principal, o menu, o login, a configuração do banco e a troca de senha eram
// WPF, e o Blazor rodava DENTRO deles (um navegador por janela, posicionado sobre a área da
// tela). Agora a janela nativa só existe porque o Windows exige uma: ela tem UM BlazorWebView
// que ocupa tudo, e o que se vê — entrada, configuração, cabeçalho, menu, abas, sino, telas — é
// Razor deste projeto.
//
// Este projeto é `net8.0` puro e não conhece o shell WPF (módulos, ShellViewModel, ConexaoStore).
// Por isso a moldura conversa com o hospedeiro por estes contratos: quem os implementa é o
// `Clinica.Desktop.Shell` (MolduraDaSuite, EntradaDaSuite, ConfiguracaoDaSuite), e os testes
// e a prévia implementam versões de mentira. As REGRAS continuam onde estavam: a navegação, o
// filtro de permissões e o sino no ShellViewModel; a senha e o travamento no AcessoService.

/// <summary>
/// Um item do menu do topo (uma tela, ou um item com abas). <paramref name="Contador"/>: o número ao lado do
/// rótulo — quantos pacientes esperam resposta no "WhatsApp" (25/10); nulo = nenhum. <paramref name="Coluna"/>: a área do item no menu em colunas da Gestão (21/12/2026); nulo = lista comum.
/// </summary>
public sealed record ItemDaBarra(string Chave, string Rotulo, string? Descricao, bool Ativo, string? Contador = null, string? Coluna = null);

/// <summary>
/// Uma entrada da barra do topo: ou um item DIRETO (a Recepção, com os principais à mostra),
/// ou uma categoria com submenu.
/// </summary>
public sealed record GrupoDaBarra(string Rotulo, ItemDaBarra? Direto, IReadOnlyList<ItemDaBarra> Itens)
{
    public bool Ativo => Direto?.Ativo ?? Itens.Any(i => i.Ativo);

    /// <summary>
    /// As colunas do submenu, na ordem em que aparecem ("Direção", "Dinheiro"…); vazio quando o submenu é a lista
    /// comum. O item sem coluna de um menu em colunas vai para "Mais", no fim: nada some do menu.
    /// </summary>
    public IReadOnlyList<(string Titulo, IReadOnlyList<ItemDaBarra> Itens)> Colunas => Itens.All(i => i.Coluna is null) ? []
        : Itens.GroupBy(i => i.Coluna ?? "Mais").OrderBy(g => g.Key == "Mais")
            .Select(g => (g.Key, (IReadOnlyList<ItemDaBarra>)g.ToList())).ToList();

    /// <summary>
    /// O número da entrada: o do item direto, ou a SOMA dos itens do submenu (o submenu fechado não esconde a
    /// espera; acima de 99, "99+" — Gerente v2, #108). A regra mora em <see cref="Clinica.Application.Servicos.ContadoresDosSetoresService.SomaDoGrupo"/>.
    /// </summary>
    public string? Contador => Direto is not null ? Direto.Contador
        : Clinica.Application.Servicos.ContadoresDosSetoresService.SomaDoGrupo(Itens.Select(i => i.Contador));
}

/// <summary>
/// O setor que o sobretítulo da v2 mostra (D48 e D99, homologação 20/12/2026): o ITEM ativo do grupo ativo
/// ("Entradas", "Equipe e repasse"), e não o nome do grupo da barra ("Gestão"), que é o mesmo em todos os
/// setores. Grupo de item direto, ou sem item ativo, diz o nome do grupo. Fora da v2, nulo: vale o da tela.
/// </summary>
public static class SetorDaBarra
{
    public static string? Do(bool navegacaoV2, IEnumerable<GrupoDaBarra> barra)
        => !navegacaoV2 || barra.FirstOrDefault(g => g.Ativo) is not { } grupo ? null
           : grupo.Itens.FirstOrDefault(i => i.Ativo)?.Rotulo ?? grupo.Rotulo;
}

/// <summary>Uma aba da tela composta à vista ("Caixa" → Movimento, Fechamento…).</summary>
public sealed record AbaDaTela(string Rotulo, bool Ativa);

/// <summary>
/// Uma linha da paleta de busca (Ctrl+F, Ctrl K). <paramref name="Caminho"/> é o item pai quando o achado é uma aba.
/// <paramref name="Coluna"/> é a área do menu Gestão, à frente do caminho ("Operação › Estoque e compras").
/// <paramref name="Acao"/>: a linha FAZ algo (abre o formulário); sai no grupo "Fazer", acima de "Ir para".
/// </summary>
public sealed record ResultadoDaPesquisa(string Rotulo, string? Caminho, object Alvo, string? Coluna = null, bool Acao = false)
{
    /// <summary>O caminho como a linha o mostra; nulo quando o achado é uma linha do próprio menu, sem área.</summary>
    public string? CaminhoCompleto => Coluna is null ? Caminho : Caminho is null || Caminho == Rotulo ? Coluna : $"{Coluna} › {Caminho}";
}

/// <summary>Um aviso já exibido nesta sessão — a segunda via que o sino guarda.</summary>
public sealed record AvisoDaSessao(string Texto, TomNotificacao Tom, string Hora);

/// <summary>
/// Um pedido da enfermagem no sino. <paramref name="NaoLida"/>: ainda sem leitura de quem está
/// logado — o destaque (negrito e ponto) e a aba "Não lidas".
/// </summary>
public sealed record PedidoNoSino(int Id, string Titulo, string Quando, string Origem, bool Novo, bool NaoLida = false);

/// <summary>
/// Uma resposta de paciente no sino. <paramref name="Tom"/>: "nao-vem", "sem-resposta" ou
/// "confirmou". <paramref name="Paciente"/> é o nome que abre o <paramref name="Titulo"/> (sai em
/// destaque); vazio quando o título não começa por ele.
/// </summary>
public sealed record RespostaNoSino(object Alvo, string Titulo, string Sessao, string Detalhe, string Tom,
    bool NaoLida = false, string Paciente = "");

/// <summary>
/// Um aviso "Atenção" do @SemDor no sino (Clinica#307): a mensagem de paciente que a IA do CRM leu
/// como urgente e que ainda não teve resposta. <paramref name="Alvo"/> volta no clique, que abre a
/// conversa no CRM.
/// </summary>
public sealed record AvisoDoSemDorNoSino(object Alvo, string Paciente, string Assunto, string Quando, bool NaoLida = false);

/// <summary>
/// Uma conversa em que o paciente espera resposta (25/10, R8): <paramref name="Quando"/> é "há 12 min". O clique abre a
/// conversa na aba WhatsApp (<paramref name="Alvo"/> volta no clique) e marca a leitura.
/// </summary>
public sealed record EsperaNoSino(object Alvo, string Nome, string Quando, bool NaoLida = false);

/// <summary>
/// Os horários de um profissional com a conclusão automática ligada que passaram do prazo SEM chegada
/// (nov/2026): <paramref name="Frase"/> é "3 horários sem chegada na agenda de Dra. Ana: confirme falta ou
/// presença"; <paramref name="Desde"/>, "desde 10/11 09:00". O clique abre a agenda.
/// </summary>
public sealed record SemChegadaNoSino(object Alvo, string Frase, string Desde, bool NaoLida = false);

/// <summary>Uma seção do sino: só aparece para quem a tela que resolve existe.</summary>
public sealed record SecaoDoSino<T>(bool Visivel, string Contador, IReadOnlyList<T> Linhas, string Situacao)
{
    public static SecaoDoSino<T> Oculta { get; } = new(false, "", [], "");
}

/// <summary>
/// A janela principal de um app depois da entrada: o que o cabeçalho mostra e o que os
/// cliques pedem. Implementada pelo shell sobre o ShellViewModel — a moldura só desenha.
/// </summary>
public interface IMolduraDoApp
{
    /// <summary>"Recepção", "Consultório"… — ao lado da logo.</summary>
    string NomeDoApp { get; }

    /// <summary>
    /// O menu do Gerente v2 (barra por setores) está ligado. Em telas estreitas a marca deixa de
    /// repetir o nome do setor ativo. Quem não tem a v2 não precisa dizer nada: vale o padrão.
    /// </summary>
    bool NavegacaoV2 => false;

    /// <summary>
    /// A busca também FAZ (Ctrl K, "Ir para ou fazer"): há ações na lista. Sem isto, ela é a busca de telas de sempre.
    /// </summary>
    bool BuscaComAcoes => false;

    /// <summary>O texto do campo de busca.</summary>
    string RotuloDaBusca => BuscaComAcoes ? "Ir para ou fazer (Ctrl K)" : "Buscar tela (Ctrl+F)";
    string UsuarioRotulo { get; }
    string DataHoje { get; }

    /// <summary>As telas abertas, montadas no navegador desta janela.</summary>
    Palco Palco { get; }

    IReadOnlyList<GrupoDaBarra> Barra { get; }
    string TituloTela { get; }

    /// <summary>As abas da tela à vista; vazio quando ela é uma tela só.</summary>
    IReadOnlyList<AbaDaTela> Abas { get; }

    /// <summary>
    /// A tela à vista não é uma tela Blazor (uma aba que falhou ao montar): a moldura diz
    /// isso no lugar dela, em vez de deixar a área em branco.
    /// </summary>
    string? FalhaDaTela { get; }

    /// <summary>A tela voltou do histórico com o que mostrava e relê por trás.</summary>
    bool AtualizandoTela { get; }

    // ----- busca (Ctrl+F) -----
    string TextoPesquisa { get; set; }
    bool PesquisaAberta { get; }
    IReadOnlyList<ResultadoDaPesquisa> ResultadosPesquisa { get; }
    /// <summary>Abre o resultado; nulo abre o primeiro (Enter na busca).</summary>
    void AbrirResultado(ResultadoDaPesquisa? resultado);
    void FecharPesquisa();

    // ----- navegação -----
    void Navegar(string chave);
    void SelecionarAba(int indice);

    // ----- assinaturas de infusão pendentes -----
    int AssinaturasPendentes { get; }
    string ResumoAssinaturas { get; }
    void AbrirFilaDeInfusao();

    // ----- sino -----
    bool SinoAberto { get; }
    /// <summary>"" sem nada a ver; um número; "!" quando a leitura falhou.</summary>
    string ContadorDoSino { get; }
    string ResumoDoSino { get; }
    SecaoDoSino<PedidoNoSino> Pedidos { get; }
    SecaoDoSino<RespostaNoSino> Respostas { get; }
    /// <summary>Os avisos "Atenção" do @SemDor (vêm do CRM pela ponte). Padrão: oculta (a prévia e os testes não têm CRM).</summary>
    SecaoDoSino<AvisoDoSemDorNoSino> AvisosDoSemDor => SecaoDoSino<AvisoDoSemDorNoSino>.Oculta;
    IReadOnlyList<AvisoDaSessao> Historico { get; }
    /// <summary>Quantos avisos do sino ainda estão sem leitura (a aba "Não lidas").</summary>
    int NaoLidas { get; }
    /// <summary>"Marcar todas como lidas": o destaque some de tudo o que está no sino.</summary>
    void MarcarTodasComoLidas();
    void AlternarSino();
    void AbrirPedido(PedidoNoSino pedido);
    void AbrirTodosOsPedidos();
    void AbrirResposta(RespostaNoSino resposta);
    /// <summary>Abre a conversa do aviso no CRM (navegador) e marca a leitura. Padrão: não faz nada.</summary>
    void AbrirAvisoDoSemDor(AvisoDoSemDorNoSino aviso) { }
    /// <summary>Quem espera resposta no WhatsApp (25/10). Padrão: oculta (a prévia e os testes da moldura sem CRM).</summary>
    SecaoDoSino<EsperaNoSino> EsperasNoWhatsApp => SecaoDoSino<EsperaNoSino>.Oculta;
    /// <summary>Abre a conversa que espera na aba WhatsApp e marca a leitura. Padrão: não faz nada.</summary>
    void AbrirEspera(EsperaNoSino espera) { }
    /// <summary>Horários sem chegada da conclusão automática por profissional (nov/2026). Padrão: oculta.</summary>
    SecaoDoSino<SemChegadaNoSino> HorariosSemChegada => SecaoDoSino<SemChegadaNoSino>.Oculta;
    /// <summary>Abre a agenda para a recepção confirmar falta ou presença, e marca a leitura. Padrão: não faz nada.</summary>
    void AbrirSemChegada(SemChegadaNoSino aviso) { }
    void AbrirConfirmacoes();

    /// <summary>
    /// Abre um pedido da enfermagem pelo id — o cartão do pedido no chat da equipe (# Recepção)
    /// leva à MESMA tela de Pedidos que o sino abre. Padrão: não faz nada (a prévia e os testes
    /// não têm a tela de pedidos).
    /// </summary>
    void AbrirPedidoDaEnfermagem(int id) { }

    /// <summary>Esc: fecha o sino e a paleta da busca.</summary>
    void FecharSobreposicoes();

    /// <summary>Reabre o app na tela de entrada (a confirmação é da moldura, antes).</summary>
    void TrocarUsuario();

    /// <summary>O sino. A gestão web (nov/2026) ainda não vigia pedidos e respostas — o vigia é do shell do app.</summary>
    bool TemSino => true;

    /// <summary>
    /// O botão de sair e a pergunta antes dele. No app é "Trocar usuário" (o sistema fecha e reabre);
    /// na gestão web é "Sair" (encerra a sessão do portal e volta ao login).
    /// </summary>
    TextosDeSaida Saida => TextosDeSaida.DoApp;

    /// <summary>
    /// A moldura entrega ao hospedeiro as NOTIFICAÇÕES deste navegador: os avisos das telas WPF que
    /// ainda abrem por cima (o snackbar) saem aqui, em HTML. As perguntas são do <c>Dialogos</c>, que
    /// as telas Blazor pedem diretamente.
    /// </summary>
    void Ligar(Notificacoes notificacoes);

    /// <summary>Algo do cabeçalho mudou — a moldura redesenha.</summary>
    event Action? Mudou;
}

/// <summary>A porta de entrada de um app: quem pode entrar e o que acontece depois.</summary>
public interface IEntradaDoApp
{
    string NomeDoApp { get; }

    /// <summary>Base sem nenhum usuário: a entrada oferece criar o primeiro (Gerente).</summary>
    bool PrimeiroAcesso { get; }

    /// <summary>
    /// Recusa quem entrou mas não tem o que fazer neste app (o Faturamento exige "Ver
    /// faturamento"). Devolve a frase da recusa, ou nulo para deixar entrar.
    /// </summary>
    string? Recusar(UsuarioSistema usuario);

    /// <summary>Entrou (senha conferida e, se provisória, já trocada).</summary>
    void Entrou(UsuarioSistema usuario);

    /// <summary>A pessoa desistiu ("Sair"): o app fecha.</summary>
    void Desistiu();
}

/// <summary>A configuração do banco no primeiro acesso de uma máquina.</summary>
public interface IConfiguracaoDoBanco
{
    string NomeDoApp { get; }

    /// <summary>Converte o que foi colado (URL da Neon ou connection string). Lança quando não entende.</summary>
    string Normalizar(string entrada);

    Task<(bool Ok, string Mensagem)> TestarAsync(string conexao);

    /// <summary>Grava a conexão já testada. Lança quando o disco recusa.</summary>
    void Salvar(string conexao);

    /// <summary>Fim da configuração: <paramref name="salvou"/> falso quando a pessoa desistiu.</summary>
    void Concluir(bool salvou);
}

/// <summary>A escolha da pessoa diante de uma falha na partida do app.</summary>
public enum EscolhaDeFalha { TentarDeNovo, InformarOutraConexao, Sair }

/// <summary>
/// Uma falha que impede a partida (o banco não respondeu, a conexão gravada não pôde ser lida). É
/// uma PERGUNTA com botões no navegador da janela — o que era caixa nativa (MessageBox) antes da
/// partida: a mesma cara das telas, e nenhum "Sim/Não" sem contexto.
/// </summary>
public interface IFalhaDeInicio
{
    string NomeDoApp { get; }
    string Titulo { get; }
    string Mensagem { get; }

    /// <summary>Oferece "Tentar de novo" (falha de rede, que a configuração não causou).</summary>
    bool PodeTentarDeNovo { get; }

    /// <summary>Oferece "Informar outra conexão" (a configuração gravada pode estar errada).</summary>
    bool PodeInformarOutraConexao { get; }

    void Escolheu(EscolhaDeFalha escolha);
}

/// <summary>
/// O que a janela nativa está mostrando agora. Uma janela só para a vida inteira do app: a
/// entrada e depois a moldura trocam DENTRO do mesmo navegador — criar um segundo navegador é
/// o instante preto que a clínica filmou em out/2026.
/// </summary>
public sealed class EstadoDaJanela
{
    public IConfiguracaoDoBanco? Configuracao { get; private set; }
    public IFalhaDeInicio? Falha { get; private set; }
    public IEntradaDoApp? Entrada { get; private set; }
    public IMolduraDoApp? Moldura { get; private set; }

    public void MostrarFalha(IFalhaDeInicio falha)
    {
        Falha = falha;
        Mudou?.Invoke();
    }

    public event Action? Mudou;

    /// <summary>A raiz desenhou pela primeira vez: o hospedeiro pode mostrar o navegador.</summary>
    public event Action? Desenhou;

    public void MostrarConfiguracao(IConfiguracaoDoBanco configuracao)
    {
        Configuracao = configuracao;
        Mudou?.Invoke();
    }

    public void MostrarEntrada(IEntradaDoApp entrada)
    {
        Entrada = entrada;
        Mudou?.Invoke();
    }

    public void MostrarMoldura(IMolduraDoApp moldura)
    {
        Moldura = moldura;
        Mudou?.Invoke();
    }

    private bool _desenhou;

    public void AvisarDesenho()
    {
        if (_desenhou) return;
        _desenhou = true;
        Desenhou?.Invoke();
    }
}

/// <summary>
/// Os textos do botão de sair e da confirmação (ver <see cref="IMolduraDoApp.Saida"/>). <paramref name="Voltar"/>
/// é o botão que desiste; sem ele, o "Cancelar" de todo diálogo.
/// </summary>
public sealed record TextosDeSaida(string Botao, string Titulo, string Texto, string Confirmar, string? Voltar = null)
{
    public static TextosDeSaida DoApp { get; } = new("Trocar usuário", "Trocar usuário",
        "O sistema vai fechar e abrir de novo na tela de entrada. Salve o que estiver editando antes de continuar.", "Fechar e trocar");
}

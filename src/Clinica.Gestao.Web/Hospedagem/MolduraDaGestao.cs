using System.Globalization;
using Clinica.Application.Modelos;
using Clinica.Application.Tablet;
using Clinica.Domain.Entities;
using Clinica.Ui.Blazor.Hospedagem;
using Clinica.Ui.Blazor.Moldura;

namespace Clinica.Gestao.Web.Hospedagem;

/// <summary>
/// A moldura da gestão no navegador: o MESMO <see cref="MolduraDoApp"/> que os apps desenham
/// (logo, menu do topo, abas, palco), com o menu vindo do <see cref="CatalogoDaGestao"/> e
/// filtrado pelo acesso de quem entrou. Uma por conexão (Scoped = circuito).
///
/// O PERFIL decide as áreas (<see cref="AcessoAoPortal.NaGestao"/>, dez/2026): o Gerente vê as
/// quatro; a Recepção, só a área Recepção — o menu do app Recepção — e, fora dela, só as telas
/// ocultas que o app também abre por navegação (a ficha), nunca um composto nem a aba de um. Dentro
/// da área, os BITS decidem tela a tela, como sempre (<see cref="CatalogoDaGestao.Alcanca"/>), e a
/// tela confere de novo (Exigir).
///
/// O que depende da máquina da clínica ou do shell WPF fica quieto aqui, e a tela diz isso
/// quando é o caso: o sino (pedidos e respostas são vigiados pelo ShellViewModel do app),
/// e a fila de assinaturas.
/// </summary>
public sealed class MolduraDaGestao : IMolduraDoApp
{
    private readonly CatalogoDaGestao _catalogo;
    private readonly SessaoUsuario _sessao;
    private readonly Action _sair;
    private readonly Action? _abrirPosto;
    private readonly AcessoAoPortal.GestaoDoPerfil? _perfil;
    private readonly HashSet<string> _daArea;
    private readonly HashSet<string> _abas;
    // D156: os itens do app da área que moram noutra área (o Prontuário do Consultório), com as abas do app.
    private readonly Dictionary<string, HashSet<string>> _doApp;
    private CatalogoDaGestao.Item? _pai;
    private int _aba;
    private Notificacoes? _notificacoes;

    /// <summary>A chave da porta "Meu dia": não é tela da gestão, é a volta ao posto do portal.</summary>
    public const string ChaveDoPosto = "portal-meu-dia";

    /// <param name="abrirPosto">
    /// Só para quem TAMBÉM atende (<c>AcessoAoPortal.PodeMeuDia</c>): leva ao "Meu dia" do portal.
    /// Nulo, a barra não mostra a porta — botão para um posto que recusaria a pessoa é função morta.
    /// </param>
    /// <param name="telaInicial">
    /// A tela do endereço (<c>?tela=chave</c>): o F5 e o voltar do navegador reabrem a MESMA tela
    /// (homologação dez/2026). Chave que a pessoa não alcança NÃO abre — abre a tela inicial, como sempre,
    /// e a moldura DIZ por quê (<see cref="AvisoDeAbertura"/>).
    /// </param>
    public MolduraDaGestao(CatalogoDaGestao catalogo, SessaoUsuario sessao, Action sair, Action? abrirPosto = null,
        string? telaInicial = null)
    {
        _catalogo = catalogo;
        _sessao = sessao;
        _sair = sair;
        _abrirPosto = abrirPosto;
        _perfil = AcessoAoPortal.NaGestao(sessao.Perfil);
        // A árvore da área do perfil: os itens do menu dela e as abas deles (nula = o catálogo inteiro).
        _daArea = _catalogo.Areas.Where(DoPerfil).SelectMany(a => a.Itens)
            .SelectMany(c => (_catalogo.ItemDe(c)?.Abas.Select(x => x.Chave) ?? []).Prepend(c)).ToHashSet();
        // D156: só quem vê UMA área recebe os itens do app dela que a dedupe pôs noutra (o Gerente já os tem).
        _doApp = _perfil is { Area: not null }
            ? _catalogo.Areas.Where(DoPerfil).SelectMany(a => a.DoApp).Where(d => !_daArea.Contains(d.Chave))
                .GroupBy(d => d.Chave).ToDictionary(g => g.Key, g => g.SelectMany(d => d.Abas).ToHashSet())
            : [];
        foreach (var (chave, abas) in _doApp)
        {
            _daArea.Add(chave);
            _daArea.UnionWith(abas);
        }
        // As chaves que são aba de algum composto: elas são do composto, não da navegação (NoPerfil).
        _abas = _catalogo.Todos.SelectMany(i => i.Abas).Select(a => a.Chave).ToHashSet();
        var pedida = NavegacaoDaGestao.ChaveValida(telaInicial);
        Abrir(pedida is { } t && Conhece(t) ? t : PrimeiraChave());
        // Homologação de 21/12/2026: o endereço de uma tela que saiu da Gestão abre o destino e diz por quê.
        if (pedida is { } velha && _catalogo.Saiu(velha) && Conhece(velha) && ChaveAtual.Length > 0)
            RecadoDeAbertura = _catalogo.Retirada(velha) ? RecadoDeTelaRetirada(TituloTela, AbaAtiva) : RecadoDeTelaQueSaiu(TituloTela, AbaAtiva);
        // G1-D6 (homologação 11/12): a tela pedida pelo endereço que o acesso não alcança abria a primeira
        // CALADA ("para onde fui?"). Agora a pessoa lê o porquê, assim que a moldura liga as notificações.
        if (pedida is { } recusada && _catalogo.ItemDe(_catalogo.Destino(recusada)) is not null && !Conhece(recusada) && ChaveAtual.Length > 0)
            AvisoDeAbertura = AvisoDeTelaRecusada(_catalogo.ItemDe(_catalogo.Destino(recusada))?.Rotulo, TituloTela);
        // QA de design (#63): endereço de tela que não existe voltava à tela inicial CALADO.
        else if (telaInicial is { Length: > 0 } && (pedida is null || _catalogo.ItemDe(_catalogo.Destino(pedida)) is null) && ChaveAtual.Length > 0)
            AvisoDeAbertura = AvisoDeTelaInexistente(TituloTela);
    }

    /// <summary>
    /// O voltar/avançar do navegador levou a um endereço de tela que a pessoa não alcança: a tela à
    /// vista FICA, e o aviso diz por quê (homologação R2, R1-D13/R2-D11 — antes o voltar ficava parado,
    /// sem palavra). O mesmo aviso da abertura (<see cref="AvisoDeTelaRecusada"/>), pelas notificações.
    /// </summary>
    public void AvisarForaDoPerfil(string chave)
        => _notificacoes?.Erro(AvisoDeTelaRecusada(_catalogo.ItemDe(_catalogo.Destino(chave))?.Rotulo, TituloTela, ficou: true));

    /// <summary>O recado (informativo) mostrado ao ligar a moldura: a tela do endereço saiu e abrimos outra no lugar.</summary>
    public string? RecadoDeAbertura { get; private set; }

    /// <summary>A frase do recado: a tela pedida virou parte de outra, e a frase diz qual setor e qual aba.</summary>
    public static string RecadoDeTelaQueSaiu(string aberta, string? aba)
        => $"Essa tela mudou de lugar. O que ela mostrava está em “{aberta}”" + (aba is null ? "." : $", na aba {aba}.");

    /// <summary>A tela que saiu do sistema inteiro: a frase não promete que a função está na tela aberta.</summary>
    public static string RecadoDeTelaRetirada(string aberta, string? aba)
        => $"Essa tela não faz mais parte do sistema. Abrimos “{aberta}”" + (aba is null ? "." : $", na aba {aba}.");

    private string? AbaAtiva => Abas.FirstOrDefault(a => a.Ativa)?.Rotulo;

    /// <summary>O aviso mostrado ao ligar a moldura (a tela do endereço não está liberada); nulo quando não há.</summary>
    public string? AvisoDeAbertura { get; private set; }

    /// <summary>
    /// A frase do aviso: diz qual tela foi recusada e onde a pessoa está agora — "Abrimos" quando a moldura
    /// acabou de abrir outra tela, "Você continua em" quando o voltar do navegador não saiu do lugar.
    /// </summary>
    public static string AvisoDeTelaRecusada(string? pedida, string aberta, bool ficou = false)
        => (pedida is { Length: > 0 } p ? $"A tela “{p}” não está liberada para o seu acesso." : "Esse endereço não está liberado para o seu acesso.")
           + (aberta.Length > 0 ? (ficou ? $" Você continua em “{aberta}”." : $" Abrimos “{aberta}”.") : "")
           + " Se precisar dela, fale com a direção da clínica.";

    /// <summary>O endereço pede uma tela que não existe no catálogo: o aviso diz isso e onde a pessoa está agora.</summary>
    public static string AvisoDeTelaInexistente(string aberta)
        => "Tela não encontrada." + (aberta.Length > 0 ? $" Abrimos “{aberta}”." : "");

    // "Portal", e não "Gestão": a primeira área do menu já se chama Gestão. Na v2 a moldura nem o escreve (21/12/2026).
    public string NomeDoApp => "Portal";

    /// <summary>Ligado pela tela que escolhe o catálogo v2 (a chave GerenteV2Navegacao alcança a pessoa).</summary>
    public bool NavegacaoV2 { get; init; }
    public string UsuarioRotulo => _sessao.Rotulo;
    public string DataHoje { get; } = DateTime.Today.ToString("ddd, dd/MM/yyyy", new CultureInfo("pt-BR"));
    public Palco Palco { get; } = new();

    /// <summary>A chave da tela à vista.</summary>
    public string ChaveAtual { get; private set; } = "";

    // O gerente que também atende (nov/2026): o portal o traz à gestão primeiro, e o "Meu dia" é a
    // porta de volta ao posto — entrada DIRETA no fim da barra, sem lista (não é área da gestão).
    //
    // 21/12/2026 (nova Gestão): na v2 a porta é a PRIMEIRA linha do Clínico ("Abrir o consultório"), que é onde se
    // atende: a barra fica com as três áreas. Quem não vê a área Clínico segue com a entrada direta.
    public IReadOnlyList<GrupoDaBarra> Barra
    {
        get
        {
            var barra = BarraDoCatalogo.ToList();
            if (_abrirPosto is null) return barra;
            var clinico = NavegacaoV2 ? barra.FindIndex(g => g.Rotulo == "Clínico") : -1;
            if (clinico >= 0)
                barra[clinico] = barra[clinico] with
                {
                    Itens = [new ItemDaBarra(ChaveDoPosto, RotuloDaPorta, "Seus pacientes no portal de atendimento", false), .. barra[clinico].Itens]
                };
            else
                barra.Add(new GrupoDaBarra(RotuloDaPorta,
                    new ItemDaBarra(ChaveDoPosto, RotuloDaPorta, "Seus pacientes no portal de atendimento", false), []));
            return barra;
        }
    }

    private IEnumerable<GrupoDaBarra> BarraDoCatalogo => _catalogo.Areas.Where(DoPerfil)
        .Select(a => new GrupoDaBarra(a.Rotulo, null, a.Itens.Concat(a.DoApp.Select(d => d.Chave).Where(_doApp.ContainsKey))
            .Select(_catalogo.ItemDe).OfType<CatalogoDaGestao.Item>()
            .Where(Visivel).Select(i => new ItemDaBarra(i.Chave, i.Rotulo, i.Descricao, i.Chave == _pai?.Chave,
                _contadores.TryGetValue(i.Chave, out var n) ? Clinica.Application.Servicos.ContadoresDosSetoresService.Rotulo(n) : null, i.Coluna)).ToList()))
        .Where(g => g.Itens.Count > 0);

    /// <summary>
    /// O nome da porta do posto (D70, homologação 19/12/2026): na v2 o Clínico já tem "Meu dia" (a tela da gestão),
    /// e dois "Meu dia" na barra levavam a lugares diferentes. Na v2 a porta se chama "Abrir o consultório"; na navegação
    /// de sempre o item do Clínico é "Minha agenda" e a porta continua "Meu dia".
    /// </summary>
    public string RotuloDaPorta => NavegacaoV2 ? "Abrir o consultório" : "Meu dia";

    private IReadOnlyDictionary<string, int> _contadores = new Dictionary<string, int>();

    /// <summary>
    /// Os contadores de pendência por setor (Gerente v2): chave do item → quantos há para resolver. Quem lê é
    /// a raiz (<see cref="Clinica.Application.Servicos.ContadoresDosSetoresService"/>); aqui só se desenha.
    /// </summary>
    public void DefinirContadores(IReadOnlyDictionary<string, int> contadores)
    {
        _contadores = contadores;
        Mudou?.Invoke();
    }

    private bool Visivel(CatalogoDaGestao.Item i) => CatalogoDaGestao.Alcanca(i, _sessao)
        && (i.Tela is not null || AbasVisiveis(i).Any());

    /// <summary>A área entra no menu deste perfil? Perfil que a gestão não conhece não vê área nenhuma.</summary>
    private bool DoPerfil(CatalogoDaGestao.Area a) => _perfil is { } p && (p.Area is null || p.Area == a.Rotulo);

    /// <summary>
    /// A chave está ao alcance do PERFIL: o Gerente, tudo; a Recepção, a árvore da área dela e as
    /// telas ocultas (abertas só por navegação, como no app Recepção). Os bits vêm depois.
    /// Homologação do PR 108 (D21): a exceção do oculto é só da tela com conteúdo PRÓPRIO que não é aba
    /// de nada (a ficha, a tela do paciente). A v2 esconde da barra os compostos antigos (Preços, Pacientes
    /// da direção) e as abas deles, e a exceção abria essas telas da direção pelo endereço para a Recepção.
    /// Nova Gestão (21/12/2026): no catálogo de sempre, o que a Recepção usa, as telas novas (Profissionais, Faltas e
    /// pendências…) são ocultas e não são aba de nada, e a exceção as abria. Quem é aba ou atalho de um setor da direção na v2
    /// (<see cref="DosSetoresDaDirecao"/>) também não é tela de navegação.
    /// </summary>
    private bool NoPerfil(CatalogoDaGestao.Item i) => _perfil is { } p
        && (p.Area is null || _daArea.Contains(i.Chave)
            || (i.Oculto && i.Tela is not null && !_abas.Contains(i.Chave) && !DosSetoresDaDirecao.Value.Contains(i.Chave)));

    /// <summary>As abas e os atalhos dos setores da Gestão v2, lidos do catálogo dela (uma vez por processo).</summary>
    private static readonly Lazy<HashSet<string>> DosSetoresDaDirecao = new(() => CatalogoDaGestao.EmbutidoV2().Todos
        .Where(i => i.Coluna is not null).SelectMany(i => i.Abas.Concat(i.Atalhos)).Select(a => a.Chave).ToHashSet());

    // Cada aba passa também pelo perfil (D21), não só pelos bits.
    private IEnumerable<CatalogoDaGestao.Aba> AbasVisiveis(CatalogoDaGestao.Item i)
        => i.Abas.Where(a => (!_doApp.TryGetValue(i.Chave, out var doApp) || doApp.Contains(a.Chave))
            && _catalogo.ItemDe(a.Chave) is { } d && d.Tela is not null && NoPerfil(d) && CatalogoDaGestao.Alcanca(d, _sessao));

    // A tela inicial do perfil (a Recepção abre na Agenda do dia) — se os bits dela a alcançam;
    // senão, a primeira do menu, como para o Gerente.
    private string PrimeiraChave()
        => _perfil?.TelaInicial is { } inicial && Conhece(inicial)
            ? inicial
            : Barra.SelectMany(g => g.Itens).Select(i => i.Chave).FirstOrDefault(c => c != ChaveDoPosto) ?? "";

    public string TituloTela { get; private set; } = "";

    public IReadOnlyList<AbaDaTela> Abas => _pai is { } p && AbasVisiveis(p).ToList() is { Count: > 1 } abas
        ? abas.Select((a, i) => new AbaDaTela(a.Rotulo, i == _aba)).ToList()
        : [];

    public string? FalhaDaTela { get; private set; }
    public bool AtualizandoTela => false;

    /// <summary>A chave existe e a pessoa a alcança (chave desconhecida não navega, como no shell).</summary>
    public bool Conhece(string chave)
        => _catalogo.ItemDe(_catalogo.Destino(chave)) is { } i && NoPerfil(i) && CatalogoDaGestao.Alcanca(i, _sessao) && (i.Tela is not null || AbasVisiveis(i).Any());

    /// <summary>A tela pedida por um link ou atalho não é do perfil: o lugar dela diz isso (e o bloqueio fica).</summary>
    public const string FraseNaoAlcanca = "Esta tela não é do seu perfil. Se você precisa dela, fale com a direção da clínica.";

    public void Abrir(string chave)
    {
        var pedida = chave;
        chave = _catalogo.Destino(chave);
        if (!Conhece(chave))
        {
            FalhaDaTela = string.IsNullOrEmpty(chave)
                ? "Seu acesso não alcança nenhuma tela da gestão. Fale com a direção da clínica."
                : FraseNaoAlcanca;
            Palco.Desativar();
            Mudou?.Invoke();
            return;
        }
        var item = _catalogo.ItemDe(chave)!;
        var abas = AbasVisiveis(item).ToList();
        if (abas.Count > 0)
        {
            _pai = item;
            _aba = 0;
            Mostrar(abas[0].Chave);
            return;
        }
        // A chave é aba de um item da barra? Abre o pai, na aba certa. É atalho de um setor (D23)? Abre com o setor
        // aceso e NENHUMA aba ativa (índice -1): a tela não é uma das abas, e acender uma diria que é.
        var visiveis = Barra.SelectMany(g => g.Itens).Select(i => i.Chave).ToHashSet();
        // A tela que mora em dois lugares (a Ocupação, na Agenda da Recepção e na da Gestão) abre no SETOR da Gestão;
        // quem já está num dos dois (o voltar do navegador) fica onde está.
        var antes = _pai;
        _pai = _catalogo.Todos.Where(p => visiveis.Contains(p.Chave) && AbasVisiveis(p).Any(a => a.Chave == chave))
                   .OrderByDescending(p => p == antes).ThenByDescending(p => p.Coluna is not null).FirstOrDefault()
               ?? _catalogo.Todos.FirstOrDefault(p => visiveis.Contains(p.Chave) && p.Atalhos.Any(a => a.Chave == chave))
               ?? (visiveis.Contains(chave) ? item : null);
        _aba = _pai is null ? 0 : AbasVisiveis(_pai).ToList().FindIndex(a => a.Chave == chave);
        Mostrar(chave);
        // O endereço de uma tela que virou PARTE de outra (as Taxas, uma seção das Configurações) diz à tela em que
        // parte abrir. A tela que não conhece a chave antiga não a consome, e nada muda nela.
        if (pedida != chave) Pedir(pedida);
    }

    private void Mostrar(string chave)
    {
        ChaveAtual = chave;
        var item = _catalogo.ItemDe(chave);
        TituloTela = _pai?.Rotulo ?? item?.Rotulo ?? chave;
        if (item?.Tela is not { } tipo)
        {
            FalhaDaTela = "Esta tela não está disponível na gestão web.";
            Palco.Desativar();
        }
        else
        {
            FalhaDaTela = null;
            Palco.Ativar(tipo);
        }
        Mudou?.Invoke();
    }

    // ----- busca: as telas que a pessoa alcança (Ctrl+F) -----
    private string _texto = "";
    public string TextoPesquisa
    {
        get => _texto;
        set { _texto = value ?? ""; Mudou?.Invoke(); }
    }
    public bool PesquisaAberta => _texto.Trim().Length >= 2;
    public IReadOnlyList<ResultadoDaPesquisa> ResultadosPesquisa
    {
        get
        {
            var t = _texto.Trim();
            if (t.Length < 2) return [];
            // Homologação dez/2026: a aba se acha também pelo NOME da tela ("Auditoria do atendimento"
            // é a aba "Atendimento" de Desempenho). Homologação R2 (R2-D1/D2/D3): sem acento ("convenio"),
            // pelas palavras do balcão ("recibo", "caixa", "férias" — BuscaDeTelas) e o resultado aparece
            // com o NOME DO MENU e o caminho ("Grade — em Agenda"): antes "Agenda — em Agenda" abria a
            // Grade e a Visão geral aparecia como "Ocupação da agenda", nomes que o menu não mostra.
            // Uma tela, um resultado: o mesmo item em duas áreas não se repete.
            var termo = BuscaDeTelas.Normalizar(t);
            var resultados = AcoesQueCasam(termo);
            var vistas = new HashSet<string>();
            var porNome = new List<ResultadoDaPesquisa>();
            var porPalavra = new List<ResultadoDaPesquisa>();
            bool Casa(string texto) => BuscaDeTelas.Contem(texto, termo);
            foreach (var i in Barra.SelectMany(g => g.Itens).Select(x => _catalogo.ItemDe(x.Chave)).OfType<CatalogoDaGestao.Item>())
            {
                var abas = AbasVisiveis(i).ToList();
                if (Casa(i.Rotulo) && vistas.Add(i.Chave))
                    porNome.Add(new ResultadoDaPesquisa(i.Rotulo, null, i.Chave, i.Coluna));
                else if (abas.Count == 0 && BuscaDeTelas.CasaPalavra(i.Chave, termo) && vistas.Add(i.Chave))
                    porPalavra.Add(new ResultadoDaPesquisa(i.Rotulo, null, i.Chave, i.Coluna));
                // O setor de uma aba só com o mesmo nome (a Visão geral): uma linha, não duas iguais.
                if (abas.Count == 1 && abas[0].Rotulo == i.Rotulo)
                {
                    if (BuscaDeTelas.CasaPalavra(abas[0].Chave, termo) && vistas.Add(i.Chave))
                        porPalavra.Add(new ResultadoDaPesquisa(i.Rotulo, null, i.Chave, i.Coluna));
                    vistas.Add(abas[0].Chave);
                    continue;
                }
                foreach (var a in abas)
                {
                    var nome = _catalogo.ItemDe(a.Chave)?.Rotulo ?? a.Rotulo;
                    // Nome que é também uma PORTA da barra ("Meu dia" abre o posto) não casa pelo nome:
                    // a busca levaria a uma aba da gestão com o nome de outro lugar.
                    var nomeVale = !Barra.Any(g => g.Direto is not null && string.Equals(g.Rotulo, nome, StringComparison.CurrentCultureIgnoreCase));
                    if ((Casa(a.Rotulo) || (nomeVale && Casa(nome))) && vistas.Add(a.Chave))
                        porNome.Add(new ResultadoDaPesquisa(a.Rotulo, i.Rotulo, a.Chave, i.Coluna));
                    else if (BuscaDeTelas.CasaPalavra(a.Chave, termo) && vistas.Add(a.Chave))
                        porPalavra.Add(new ResultadoDaPesquisa(a.Rotulo, i.Rotulo, a.Chave, i.Coluna));
                }
                // Homologação do PR 108 (D23): a tela do setor que não cabe nas abas (Materiais dos atendimentos,
                // Custo por sessão) só abria pelo endereço. O atalho se acha como a aba, com o setor no caminho.
                foreach (var a in i.Atalhos.Where(a => Conhece(a.Chave)))
                {
                    if (Casa(a.Rotulo) && vistas.Add(a.Chave))
                        porNome.Add(new ResultadoDaPesquisa(a.Rotulo, i.Rotulo, a.Chave, i.Coluna));
                    else if (BuscaDeTelas.CasaPalavra(a.Chave, termo) && vistas.Add(a.Chave))
                        porPalavra.Add(new ResultadoDaPesquisa(a.Rotulo, i.Rotulo, a.Chave, i.Coluna));
                }
            }
            // Quem casou pelo NOME vem antes de quem casou por uma palavra do balcão.
            resultados.AddRange(porNome);
            resultados.AddRange(porPalavra);
            return resultados.Take(12).ToList();
        }
    }

    // ----- "Fazer" (Ctrl K, 21/12/2026): as ações que o acesso permite -----
    /// <summary>Leva o pedido ("abra Receber compra") à tela que vai abrir; a raiz o liga ao <c>PedidoDeAcao</c> da conexão.</summary>
    public Action<string>? PedirAcao
    {
        get => _pedirAcao;
        init
        {
            _pedirAcao = value;
            // A tela do endereço abre no construtor, antes de a raiz ligar isto.
            if (_pedidoDaAbertura is { } p) { _pedidoDaAbertura = null; value?.Invoke(p); }
        }
    }
    private readonly Action<string>? _pedirAcao;
    private string? _pedidoDaAbertura;

    private void Pedir(string acao)
    {
        if (_pedirAcao is { } levar) levar(acao); else _pedidoDaAbertura = acao;
    }

    public bool BuscaComAcoes => NavegacaoV2;

    private List<ResultadoDaPesquisa> AcoesQueCasam(string termo)
        => _catalogo.Acoes
            .Where(a => (a.RequerAlgum == Permissao.Nenhuma || _sessao.PodeAlgum(a.RequerAlgum)) && Conhece(a.Tela))
            .Where(a => BuscaDeTelas.Contem(a.Rotulo, termo) || a.Palavras.Any(p => BuscaDeTelas.Contem(p, termo)))
            .Take(4)
            .Select(a => new ResultadoDaPesquisa(a.Rotulo, SetorDaTela(a.Tela)?.Rotulo, a, SetorDaTela(a.Tela)?.Coluna, Acao: true))
            .ToList();

    private CatalogoDaGestao.Item? SetorDaTela(string chave) => _catalogo.Todos.FirstOrDefault(i => i.Coluna is not null
        && (i.Abas.Any(a => a.Chave == chave) || i.Atalhos.Any(a => a.Chave == chave)));

    public void AbrirResultado(ResultadoDaPesquisa? resultado)
    {
        var escolhido = resultado ?? ResultadosPesquisa.FirstOrDefault();
        if (escolhido?.Alvo is CatalogoDaGestao.Acao acao)
        {
            _texto = "";
            Abrir(acao.Tela);
            // Depois de abrir: a tela que já estava à vista ouve o pedido na hora, e a que está nascendo o lê ao abrir.
            PedirAcao?.Invoke(acao.Id);
            return;
        }
        var alvo = escolhido?.Alvo as string;
        // QA de design (#63): Enter sem resultado limpava o campo calado. Sem tela para abrir, o texto FICA e a
        // moldura mostra "Nenhuma tela encontrada" (BuscaDeTelas.NadaEncontrado) — a pessoa corrige o que digitou.
        if (alvo is null) { Mudou?.Invoke(); return; }
        _texto = "";
        // Gerente v2 (dez/2026): a mesma tela é aba de dois lugares ("Ocupação" da Agenda da Gestão é a "Visão
        // geral" da Agenda da Recepção). O resultado diz "Ocupação — em Agenda" e abria na Recepção, com outra
        // aba acesa e outra área marcada na barra. Abre no lugar que o resultado NOMEIA.
        if (PaiDoResultado(escolhido!, alvo) is { } pai)
        {
            var abas = AbasVisiveis(pai).ToList();
            _pai = pai;
            _aba = abas.FindIndex(a => a.Chave == alvo);
            Mostrar(alvo);
            return;
        }
        Abrir(alvo);
    }

    /// <summary>O item da barra em que a busca achou a aba (o do caminho e do rótulo do resultado); nulo fora de aba.</summary>
    private CatalogoDaGestao.Item? PaiDoResultado(ResultadoDaPesquisa r, string alvo)
        => r.Caminho is null || !Conhece(alvo) ? null
            : Barra.SelectMany(g => g.Itens).Select(x => _catalogo.ItemDe(x.Chave)).OfType<CatalogoDaGestao.Item>()
                .FirstOrDefault(i => i.Rotulo == r.Caminho && AbasVisiveis(i).Any(a => a.Chave == alvo && a.Rotulo == r.Rotulo));
    public void FecharPesquisa()
    {
        if (_texto.Length == 0) return;
        _texto = "";
        Mudou?.Invoke();
    }

    // ----- navegação -----
    public void Navegar(string chave)
    {
        if (chave == ChaveDoPosto && _abrirPosto is { } posto) { posto(); return; }
        Abrir(chave);
    }

    public void SelecionarAba(int indice)
    {
        if (_pai is null) return;
        var abas = AbasVisiveis(_pai).ToList();
        if (indice < 0 || indice >= abas.Count) return;
        _aba = indice;
        Mostrar(abas[indice].Chave);
    }


    // ----- o que mora no shell do app: quieto na web -----
    public int AssinaturasPendentes => 0;
    public string ResumoAssinaturas => "";
    public void AbrirFilaDeInfusao() { }
    public bool SinoAberto => false;
    public string ContadorDoSino => "";
    public string ResumoDoSino => "Notificações";
    public SecaoDoSino<PedidoNoSino> Pedidos => SecaoDoSino<PedidoNoSino>.Oculta;
    public SecaoDoSino<RespostaNoSino> Respostas => SecaoDoSino<RespostaNoSino>.Oculta;
    public IReadOnlyList<AvisoDaSessao> Historico => [];
    public int NaoLidas => 0;
    public void MarcarTodasComoLidas() { }
    public void AlternarSino() { }
    public void AbrirPedido(PedidoNoSino pedido) { }
    public void AbrirTodosOsPedidos() { }
    public void AbrirResposta(RespostaNoSino resposta) { }
    public void AbrirConfirmacoes() => Abrir("agenda-confirmacoes");
    public void FecharSobreposicoes() => FecharPesquisa();

    /// <summary>"Trocar usuário" na web é SAIR: encerra a sessão do portal e volta ao login.</summary>
    public void TrocarUsuario() => _sair();

    public void Ligar(Notificacoes notificacoes)
    {
        _notificacoes = notificacoes;
        if (AvisoDeAbertura is { } aviso) notificacoes.Erro(aviso);
        if (RecadoDeAbertura is { } recado) notificacoes.Info(recado);
    }

    public bool TemSino => false;
    /// <summary>
    /// D18 (dez/2026): o mesmo diálogo do Sair do posto (clinica-site, portal/profissional/clinico.js), com o mesmo
    /// título e os mesmos botões. A sessão é uma só, e a pessoa que sai de um lugar não pode ler outra pergunta no outro.
    /// </summary>
    public TextosDeSaida Saida { get; } = new("Sair", "Sair do portal",
        "Sua sessão no portal será encerrada. Salve o que estiver editando antes de continuar.", "Sair", "Voltar");

    public event Action? Mudou;
}

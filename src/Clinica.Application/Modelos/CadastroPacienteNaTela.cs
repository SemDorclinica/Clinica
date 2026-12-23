using Clinica.Application.Servicos;
using Clinica.Domain;
using Clinica.Domain.Entities;
using Clinica.Domain.Regras;

namespace Clinica.Application.Modelos;

/// <summary>
/// O que a pessoa preencheu no cadastro do paciente (out/2026 — era o estado do
/// <c>CadastroPacienteViewModel</c> WPF). Mutável de propósito: o formulário Blazor amarra os
/// campos direto aqui, e a regra de <see cref="CadastroPacienteNaTela"/> confere e copia.
/// </summary>
public sealed class DadosDoCadastro
{
    public string Nome { get; set; } = string.Empty;
    public string? Documento { get; set; }
    public string? Telefone { get; set; }
    public string? Email { get; set; }
    public string? Endereco { get; set; }
    public DateOnly? DataNascimento { get; set; }
    /// <summary>
    /// Nasce NULO: a pessoa tem de escolher (homologação 11/12/2026, R1-D5 — o "Feminino" de partida ficava marcado
    /// em quem ninguém perguntou, e o leigo não troca). O Salvar recusa sem resposta.
    /// </summary>
    public Sexo? Sexo { get; set; }

    /// <summary>
    /// G6-A1: a ficha veio da importação com o sexo "a conferir". O formulário abre com o sexo EM
    /// BRANCO (o padrão da coluna não é resposta) e diz por quê; gravar o sexo escolhido destrava a guia.
    /// </summary>
    public bool SexoVeioAConferir { get; set; }

    /// <summary>
    /// Nasce NULO no cadastro novo: "convênio ou particular?" é respondido por quem está com o
    /// paciente na frente, e o Salvar recusa sem resposta.
    /// </summary>
    public OpcaoDeConvenio? Convenio { get; set; }

    public string? Carteirinha { get; set; }
    public DateOnly? ValidadeCarteirinha { get; set; }
    /// <summary>Nulo = "ainda não definida" (R4-D3): quem nunca veio não tem um "de sempre" no Marcar.</summary>
    public EntradaModalidade? ModalidadePreferida { get; set; }
    public bool PossuiApp { get; set; }
    public string? Observacoes { get; set; }

    /// <summary>Nulo = ninguém perguntou. Origem chutada é pior que origem em branco.</summary>
    public OrigemPaciente? Origem { get; set; }

    public string? IndicadoPor { get; set; }

    public Categoria Categoria { get; set; }

    /// <summary>A categoria foi escolhida à mão (e então o convênio deixa de sugeri-la).</summary>
    public bool CategoriaManual { get; set; }

    /// <summary>O campo "quem indicou" só vale para a origem Indicação.</summary>
    public bool EhIndicacao => Origem == OrigemPaciente.Indicacao;
}

/// <summary>
/// O cadastro como estava no BANCO quando o formulário abriu (homologação 11/12/2026, R22-A1): duas
/// recepcionistas com a mesma ficha aberta — a segunda a salvar regravava TODOS os campos e desfazia,
/// sem aviso, o telefone que a primeira tinha acabado de corrigir. No Salvar, o formulário compara
/// este retrato com o banco de agora; se alguém mudou algo no meio, recusa e diz o quê.
/// </summary>
public sealed record RetratoDoCadastro(string Nome, string? Documento, string? Telefone, string? Email,
    string? Endereco, DateOnly? DataNascimento, Sexo? Sexo, string? Convenio, string? Carteirinha,
    DateOnly? ValidadeCarteirinha, bool PossuiApp, string? Observacoes, OrigemPaciente? Origem,
    string? IndicadoPor, Categoria Categoria, string? Modalidade = null)
{
    public static RetratoDoCadastro De(Paciente p) => new(p.Nome, p.Documento, p.Telefone, p.Email, p.Endereco,
        p.DataNascimento, p.SexoAConferir ? null : p.Sexo, p.ConvenioCodigo ?? p.Convenio.ToString(), p.Carteirinha, p.ValidadeCarteirinha,
        p.PossuiApp, p.Observacoes, p.Origem, p.IndicadoPor, p.Categoria, p.ModalidadePreferidaCodigo);

    /// <summary>Os rótulos dos campos que mudaram entre os dois retratos, na ordem do formulário.</summary>
    public static IReadOnlyList<string> CamposMudados(RetratoDoCadastro antes, RetratoDoCadastro agora)
    {
        var mudou = new List<string>();
        void Ver<T>(string rotulo, T a, T b) { if (!EqualityComparer<T>.Default.Equals(a, b)) mudou.Add(rotulo); }
        Ver("nome", antes.Nome, agora.Nome);
        Ver("documento", antes.Documento, agora.Documento);
        Ver("telefone", antes.Telefone, agora.Telefone);
        Ver("e-mail", antes.Email, agora.Email);
        Ver("endereço", antes.Endereco, agora.Endereco);
        Ver("nascimento", antes.DataNascimento, agora.DataNascimento);
        Ver("sexo", antes.Sexo, agora.Sexo);
        Ver("convênio", antes.Convenio, agora.Convenio);
        Ver("carteirinha", antes.Carteirinha, agora.Carteirinha);
        Ver("validade da carteirinha", antes.ValidadeCarteirinha, agora.ValidadeCarteirinha);
        Ver("aplicativo", antes.PossuiApp, agora.PossuiApp);
        Ver("modalidade habitual", antes.Modalidade, agora.Modalidade);
        Ver("observações", antes.Observacoes, agora.Observacoes);
        Ver("origem", antes.Origem, agora.Origem);
        Ver("indicado por", antes.IndicadoPor, agora.IndicadoPor);
        Ver("categoria", antes.Categoria, agora.Categoria);
        return mudou;
    }

    /// <summary>A recusa do Salvar quando alguém mudou a ficha no meio; nulo = pode gravar.</summary>
    public static string? RecusaPorMudancaDeOutro(RetratoDoCadastro? aoAbrir, Paciente noBanco)
    {
        if (aoAbrir is null) return null;
        var campos = CamposMudados(aoAbrir, De(noBanco));
        return campos.Count == 0 ? null
            : $"Outra pessoa mudou este cadastro depois que você o abriu ({string.Join(", ", campos)}). "
              + "Feche e abra o cadastro de novo para ver a versão atual — salvar agora desfaria a mudança dela.";
    }
}

/// <summary>O resultado da conferência do Salvar: a frase geral e o erro de cada campo sinalizado.</summary>
public sealed record ConferenciaDoCadastro(string? Mensagem, string? ErroDocumento = null, string? ErroEndereco = null)
{
    public bool Valido => Mensagem is null;
}

/// <summary>
/// O cadastro do paciente (out/2026 — migrado do <c>CadastroPacienteWindow</c> +
/// <c>CadastroPacienteViewModel</c> do shell WPF, que serviam à ficha, ao Lançar/Marcar e à
/// tela Pacientes, e saíram junto com a ficha WPF). Tudo o que o formulário DECIDE mora aqui, com teste: a ordem das recusas
/// do Salvar, a categoria sugerida pelo convênio, o convênio e a modalidade que a ficha já tem
/// e a cópia campo a campo para a entidade. O Razor só desenha e chama o <c>PacienteService</c>.
/// </summary>
public static class CadastroPacienteNaTela
{
    /// <summary>O convite quando nada foi escolhido — é a linha que diz que existe o particular.</summary>
    public const string ConviteDoConvenio = "Escolha o convênio do paciente — ou \"Particular\", se ele paga do bolso.";

    public const string FotoCapturada = "Foto capturada — ela será gravada ao salvar o cadastro.";
    public const string FotoSeraApagada = "A foto será apagada ao salvar o cadastro.";
    public const string CameraSemImagem = "A câmera não devolveu a imagem. Tente capturar de novo.";
    public const string AguardeCarregamento = "Aguarde o carregamento do cadastro. Se houve falha, feche e abra novamente.";
    public const string SemPermissao = "Seu acesso não permite editar o cadastro de pacientes.";
    public const string EscolhaOSexo = "Escolha o sexo do paciente.";

    /// <summary>A dica do campo Sexo na ficha importada "a conferir" (G6-A1).</summary>
    public const string SexoAConferirNoCadastro =
        "Veio da importação sem sexo. Escolha e salve: o atendimento pelo convênio deste paciente fica liberado na hora.";

    // O Salvar sempre responde (Clínico R9-D4).
    public const string Gravando = "Gravando o cadastro…";
    public const string AindaGravando = "Ainda gravando o cadastro — aguarde.";
    public const string GravacaoDemorando =
        "A gravação está demorando mais que o normal (internet ou servidor lento). Aguarde e não feche esta janela.";
    public const string Salvo = "Cadastro salvo.";
    public const string SalvoMasTelaFalhou =
        "O cadastro FOI salvo, mas a tela não conseguiu se atualizar. Feche este formulário e procure o paciente pelo nome — não cadastre de novo.";

    /// <summary>A falha da gravação: diz que NÃO salvou e o que fazer, com o motivo técnico no fim.</summary>
    public static string FalhaAoSalvar(string motivo) =>
        $"O cadastro não foi salvo. Confira a internet e clique em Salvar cadastro de novo. ({motivo})";

    public const string NascimentoNoFuturo = "A data de nascimento está no futuro. Confira o ano.";

    /// <summary>O piso do nascimento (R1-D4/R2-D7/R12-D1): 01/01/1800 é ano digitado errado, não paciente de 226 anos.</summary>
    public static readonly DateOnly NascimentoMinimo = new(1900, 1, 1);

    public const string NascimentoAntesDe1900 = "A data de nascimento está antes de 1900. Confira o ano.";

    /// <summary>A opção vazia da modalidade habitual (R4-D3).</summary>
    public const string ModalidadeNaoDefinida = "Ainda não definida";


    public static IReadOnlyList<Sexo> Sexos { get; } = [Sexo.Feminino, Sexo.Masculino];

    /// <summary>Origens oferecidas, com o vazio na frente ("não perguntado").</summary>
    public static IReadOnlyList<OrigemPaciente?> Origens { get; } =
        [null, .. Enum.GetValues<OrigemPaciente>().Cast<OrigemPaciente?>()];

    public static IReadOnlyList<Categoria> Categorias { get; } = Enum.GetValues<Categoria>();

    public static string Titulo(int? pacienteId) => pacienteId is null ? "Novo paciente" : "Editar paciente";

    /// <summary>O que a escolha do convênio significa, ao lado do campo — ou o convite.</summary>
    public static string ExplicacaoDoConvenio(OpcaoDeConvenio? convenio) => convenio?.Explicacao ?? ConviteDoConvenio;

    /// <summary>
    /// As opções do cadastro: o "a definir" fica na LISTA (a ficha importada continua mostrando
    /// o convênio que tem), mas nada vem pré-selecionado.
    /// </summary>
    public static IReadOnlyList<OpcaoDeConvenio> Convenios(IEnumerable<EntradaConvenio> catalogo)
        => OpcoesDeConvenio.Montar(catalogo, incluirADefinir: true);

    /// <summary>A modalidade habitual de quem é cadastrado agora: acupuntura com eletro, ou a primeira.</summary>
    public static EntradaModalidade? ModalidadePadrao(IReadOnlyList<EntradaModalidade> modalidades)
        => modalidades.FirstOrDefault(m => m.Base == ModalidadeAtendimento.AcupunturaComEletro)
           ?? modalidades.FirstOrDefault();

    /// <summary>
    /// O cadastro novo: nada de convênio, de sexo nem de modalidade habitual (R1-D5/R4-D3 — o que vem marcado e
    /// ninguém confere vira dado errado), e a categoria que o convênio sugerir quando ele for escolhido.
    /// </summary>
    public static DadosDoCadastro Novo(IReadOnlyList<EntradaModalidade> modalidades) => new();

    /// <summary>
    /// O que a busca sem resultado já sabe (R3-D2): o texto digitado vai para o NOME quando tem letra; só com
    /// dígitos, vai para o CPF quando é um CPF válido, senão para o TELEFONE (8 a 13 dígitos). Fora disso, nada.
    /// </summary>
    public static (string? Nome, string? Telefone, string? Documento) PreenchimentoDaBusca(string? termo)
    {
        var t = termo?.Trim();
        if (string.IsNullOrEmpty(t)) return (null, null, null);
        if (t.Any(char.IsLetter)) return (t, null, null);
        var digitos = Cpf.Normalizar(t);
        if (Cpf.Valido(digitos)) return (null, null, Cpf.Formatar(digitos));
        return digitos.Length is >= 8 and <= 13 ? (null, t, null) : (null, null, null);
    }

    private static readonly HashSet<string> Particulas = new(StringComparer.Ordinal)
        { "da", "de", "do", "das", "dos", "e", "di", "du", "van", "von" };

    /// <summary>
    /// O nome como ele é gravado (Clínico R8-D1 — "hml   r8 fluxo um   fictício" ia para o banco assim, e o PDF
    /// mostrava): os espaços repetidos viram um, e cada palavra toda MINÚSCULA ganha a inicial maiúscula, menos as
    /// partículas (da, de, do, das, dos, e) no meio do nome. Palavra que já tem alguma maiúscula fica como a pessoa
    /// escreveu ("McDonald", "HML", "DA" de propósito) — corrigir quem digitou certo seria pior.
    /// </summary>
    public static string NormalizarNome(string? nome)
    {
        var partes = (nome ?? string.Empty).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        for (var i = 0; i < partes.Length; i++)
        {
            var parte = partes[i];
            if (parte.Any(char.IsUpper) || !parte.Any(char.IsLetter)) continue;
            if (i > 0 && Particulas.Contains(parte)) continue;
            partes[i] = string.Join('-', parte.Split('-').Select(Capitalizar));
        }
        return string.Join(' ', partes);

        static string Capitalizar(string s)
        {
            var idx = s.ToList().FindIndex(char.IsLetter);
            return idx < 0 ? s : s[..idx] + char.ToUpper(s[idx], System.Globalization.CultureInfo.GetCultureInfo("pt-BR")) + s[(idx + 1)..];
        }
    }

    /// <summary>
    /// O que a ficha já tem, nos campos do formulário. O CÓDIGO do convênio vence; a família é
    /// o caminho de baixo, para a ficha antiga cujo código é o próprio nome do enum. Sem achar
    /// nenhum dos dois o convênio fica vazio e o Salvar cobra a escolha — melhor do que marcar
    /// uma operadora qualquer na ficha de quem talvez seja particular.
    /// </summary>
    public static DadosDoCadastro Da(Paciente p, IReadOnlyList<OpcaoDeConvenio> convenios,
        IReadOnlyList<EntradaModalidade> modalidades)
    {
        ArgumentNullException.ThrowIfNull(p);
        return new DadosDoCadastro
        {
            Nome = p.Nome,
            // Formatado como no cadastro novo (R2-D9): "900.477.945-00", não "90047794500".
            Documento = Cpf.Normalizar(p.Documento).Length == 11 ? Cpf.Formatar(p.Documento) : p.Documento,
            Telefone = p.Telefone,
            Email = p.Email,
            Endereco = p.Endereco,
            DataNascimento = p.DataNascimento,
            Sexo = p.SexoAConferir ? null : p.Sexo,
            SexoVeioAConferir = p.SexoAConferir,
            Convenio = convenios.FirstOrDefault(c => c.Codigo == p.ConvenioCodigo)
                       ?? convenios.FirstOrDefault(c => c.Familia == p.Convenio),
            Carteirinha = p.Carteirinha,
            ValidadeCarteirinha = p.ValidadeCarteirinha,
            // Só pelo CÓDIGO (R4-D3): a família sozinha é o padrão da entidade (eletro), não uma escolha — e a
            // migration de jul/2026 já deu código às fichas antigas. Sem código, "Ainda não definida".
            ModalidadePreferida = p.ModalidadePreferidaCodigo is null ? null
                : modalidades.FirstOrDefault(m => m.Codigo == p.ModalidadePreferidaCodigo),
            PossuiApp = p.PossuiApp,
            Observacoes = p.Observacoes,
            Origem = p.Origem,
            IndicadoPor = p.IndicadoPor,
            Categoria = p.Categoria,
            CategoriaManual = p.Categoria != CategoriaConvenio.Base(p.Convenio, p.PossuiApp)
        };
    }

    /// <summary>
    /// O convênio ou o aplicativo mudou: a categoria acompanha a sugestão — a não ser que
    /// alguém a tenha escolhido à mão, e aí ela fica.
    /// </summary>
    public static void SugerirCategoria(DadosDoCadastro d)
    {
        if (d.CategoriaManual || d.Convenio is null) return;
        d.Categoria = CategoriaConvenio.Base(d.Convenio.Familia, d.PossuiApp);
    }

    /// <summary>
    /// As recusas do Salvar, na ordem em que os campos aparecem no formulário (homologação, dez/2026:
    /// o CPF fica ACIMA do convênio, e a recusa antiga pedia o convênio enquanto o CPF errado esperava):
    /// nome, sexo (sempre: ele nasce em branco), CPF e endereço
    /// juntos (os dois campos sinalizados de uma vez), nascimento, convênio e por último o e-mail.
    /// </summary>
    /// <param name="telefoneGravado">O telefone que a ficha já tinha. Ficha importada com telefone fora do
    /// padrão continua editável: a recusa vale para o telefone que a pessoa DIGITOU agora.</param>
    public static ConferenciaDoCadastro Conferir(DadosDoCadastro d, DateOnly? hoje = null, string? telefoneGravado = null)
    {
        ArgumentNullException.ThrowIfNull(d);
        if (string.IsNullOrWhiteSpace(d.Nome))
            return new("Informe o nome do paciente.");

        if (d.Sexo is null)
            return new(EscolhaOSexo);

        var erroCpf = ValidacaoCadastroPaciente.ErroCpf(d.Documento);
        var erroEndereco = ValidacaoCadastroPaciente.ErroEndereco(d.Endereco);
        if (erroCpf is not null || erroEndereco is not null)
            return new("Confira os campos sinalizados. Os dados preenchidos foram mantidos.", erroCpf, erroEndereco);

        // Nascimento no futuro é ano digitado errado (2099 no lugar de 1999): a ficha gravava e só
        // mostrava "data a conferir" depois.
        if (d.DataNascimento is { } nasc && nasc > (hoje ?? DateOnly.FromDateTime(DateTime.Today)))
            return new(NascimentoNoFuturo);
        // E o mesmo erro no outro sentido (R1-D4/R12-D1): 1800 no lugar de 1980.
        if (d.DataNascimento is { } antigo && antigo < NascimentoMinimo)
            return new(NascimentoAntesDe1900);

        // A frase diz as duas saídas, porque "escolha o convênio" não responde a quem não tem
        // convênio nenhum.
        if (d.Convenio is null)
            return new("Escolha o convênio — ou \"Particular\", se o paciente paga do bolso.");

        if (!string.Equals(d.Telefone?.Trim(), telefoneGravado?.Trim(), StringComparison.Ordinal)
            && ValidacaoCadastroPaciente.ErroTelefone(d.Telefone) is { } erroTelefone)
            return new(erroTelefone);

        // E-mail errado gravado é lembrete que nunca chega — e ninguém descobre, porque o envio
        // conta o endereço inválido como "sem e-mail" e segue.
        if (!string.IsNullOrWhiteSpace(d.Email) && !EnderecoDeEmail.Valido(d.Email))
            return new("E-mail inválido. Confira o endereço (ou deixe em branco).");

        return new(null);
    }

    /// <summary>
    /// Copia o formulário para a ficha, campo a campo. A categoria só é escrita quando foi
    /// escolhida à mão — senão quem decide é o serviço, pela regra do convênio.
    /// </summary>
    public static void Aplicar(DadosDoCadastro d, Paciente paciente)
    {
        ArgumentNullException.ThrowIfNull(d);
        ArgumentNullException.ThrowIfNull(paciente);
        if (d.Convenio is null) throw new InvalidOperationException("Escolha o convênio do paciente.");

        paciente.Nome = NormalizarNome(d.Nome);
        paciente.Documento = Limpar(d.Documento);
        paciente.Telefone = Limpar(d.Telefone);
        paciente.Email = EnderecoDeEmail.Normalizar(d.Email);
        paciente.Endereco = Limpar(d.Endereco);
        paciente.DataNascimento = d.DataNascimento;
        paciente.Sexo = d.Sexo ?? throw new InvalidOperationException(EscolhaOSexo);
        // G6-A1: o sexo agora foi ESCOLHIDO por quem está com o paciente — a guia do convênio destrava.
        paciente.SexoAConferir = false;
        paciente.Convenio = d.Convenio.Familia;
        paciente.ConvenioCodigo = d.Convenio.Codigo;
        paciente.Carteirinha = Limpar(d.Carteirinha);
        paciente.ValidadeCarteirinha = d.ValidadeCarteirinha;
        paciente.ModalidadePreferida = d.ModalidadePreferida?.Base ?? paciente.ModalidadePreferida;
        paciente.ModalidadePreferidaCodigo = d.ModalidadePreferida?.Codigo;
        paciente.PossuiApp = d.PossuiApp;
        paciente.Observacoes = Limpar(d.Observacoes);
        paciente.Origem = d.Origem;
        // Quem indicou só faz sentido com a origem "Indicação": o nome preso a outra origem
        // seria um dado órfão que ninguém sabe ler depois.
        paciente.IndicadoPor = d.Origem == OrigemPaciente.Indicacao ? Limpar(d.IndicadoPor) : null;
        if (d.CategoriaManual) paciente.Categoria = d.Categoria;
    }

    public static string? Limpar(string? valor) => string.IsNullOrWhiteSpace(valor) ? null : valor.Trim();
}

/// <summary>Uma linha da escolha do convênio — o cadastro do catálogo, o nome e o que ele significa.</summary>
public sealed record LinhaDeConvenio(ConvenioCadastro Entrada, string Nome, string Detalhe, bool GeraGuia);

/// <summary>
/// "Qual é o convênio deste paciente?" — a pergunta feita NO MEIO do lançamento (parcela 92;
/// out/2026 migrada da <c>EscolhaDeConvenioWindow</c> do shell, que saiu). O lançamento sem convênio é
/// RECUSADO pelo serviço; isto é a metade VISÍVEL, que pergunta antes, com o paciente na frente.
/// O convênio é obrigatório; carteirinha e validade são opcionais e, em branco, preservam o que
/// a ficha já tinha.
/// </summary>
public static class EscolhaDeConvenioNaTela
{
    public const string SemPermissao =
        "Seu acesso não permite editar a ficha do paciente. Peça a quem tem essa permissão para "
        + "escolher o convênio — ou peça o bit em Acessos.";

    /// <summary>
    /// A lista nunca nasce vazia (o catálogo garante os embutidos e o Particular); vazia, alguém
    /// desativou todos — e a frase aponta o app CERTO, o único que tem o cadastro de convênios.
    /// </summary>
    public const string CatalogoVazio =
        "Nenhum convênio ativo no catálogo. Reative um em Configurações → Convênios, no aplicativo de Faturamento.";

    public const string EscolhaObrigatoria = "Escolha o convênio do paciente.";

    /// <summary>
    /// As linhas na ordem e com a frase de <see cref="OpcoesDeConvenio"/>, SEM o "a definir": ele
    /// é a pergunta, e oferecê-lo como resposta devolveria um sucesso e um lançamento recusado.
    /// </summary>
    public static IReadOnlyList<LinhaDeConvenio> Linhas(IReadOnlyList<ConvenioCadastro> catalogo)
    {
        var porCodigo = catalogo
            .GroupBy(c => c.Codigo, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
        return OpcoesDeConvenio.Montar(catalogo, incluirADefinir: false)
            .Select(o => new LinhaDeConvenio(porCodigo[o.Codigo], o.Nome, o.Explicacao, o.GeraGuia))
            .ToList();
    }

    /// <summary>O botão acende só com uma escolha, fora da carga e da gravação, e com o bit.</summary>
    public static bool PodeVincular(LinhaDeConvenio? selecionado, bool carregando, bool gravando, bool podeEditarFicha)
        => selecionado is not null && !carregando && !gravando && podeEditarFicha;
}

using Clinica.Application.Abstracoes;
using Clinica.Domain;
using Clinica.Domain.Entities;

namespace Clinica.Application.Servicos;

/// <summary>
/// O que aconteceu numa tentativa de entrar. Nunca diz "login não existe" ou "senha
/// errada" separadamente para a tela: distinguir os dois entrega a lista de logins
/// válidos a quem estiver tentando adivinhar.
/// </summary>
public sealed record ResultadoAutenticacao(
    bool Sucesso,
    UsuarioSistema? Usuario,
    string? Erro)
{
    public static ResultadoAutenticacao Ok(UsuarioSistema usuario) => new(true, usuario, null);
    public static ResultadoAutenticacao Falha(string erro) => new(false, null, erro);
}

/// <summary>
/// Tudo o que o formulário de usuário grava num Salvar só (21/12/2026). <paramref name="UsuarioId"/> zero cria.
/// Nulo quer dizer "não mexer": senha em branco na edição, celular e aprovação que esta tela não mudou.
/// </summary>
public sealed record CadastroDeUsuario(
    int UsuarioId, string Nome, string Login, string? Senha, bool DeveTrocarSenha,
    PerfilAcesso Perfil, int? ProfissionalId, Permissao Extras, Permissao Negadas, bool Ativo)
{
    /// <summary>O celular do WhatsApp: vazio desliga, nulo não mexe.</summary>
    public string? WhatsApp { get; init; }
    public bool? AprovaLiberacao { get; init; }
    /// <summary>Só na edição, e só quando a tela mudou a exigência sem trocar a senha.</summary>
    public bool MudouTrocaObrigatoria { get; init; }
    public string? CarimboAoAbrir { get; init; }
}

/// <summary>
/// Usuários, senhas e perfis da suíte (a metade que faltava da feature 13 — a LGPD
/// saiu na parcela 2, no balcão).
///
/// Duas decisões que valem registrar:
///
/// 1. O usuário APONTA para o <see cref="Profissional"/> da parcela 1 em vez de
///    duplicá-lo. Quem atende já está cadastrado com registro no conselho, cor na
///    agenda e duração padrão; criar um segundo cadastro de pessoa faria a clínica
///    manter dois nomes para a mesma pessoa e escolher o errado na hora de assinar o
///    prontuário.
///
/// 2. Toda ação administrativa (criar, trocar senha, mudar permissão, desativar) grava
///    na trilha de auditoria no MESMO SaveChanges — a regra que já vale para baixa e
///    glosa. Permissão que muda sem deixar rastro é pior do que não ter permissão.
///
/// Desde a parcela 45 o app de FATURAMENTO também entra por aqui. Ele foi o último posto
/// sem login, e a razão de ganhar um não foi arquitetura: sem sessão, toda baixa, estorno e
/// glosa iam para a trilha de auditoria assinadas pelo usuário do WINDOWS — o mesmo nome
/// para as duas pessoas que dividem o balcão. A pergunta "quem fez isso?" não tinha
/// resposta justamente na tela onde ela mais importa.
/// </summary>
public sealed class AcessoService
{
    /// <summary>A recusa do login com acento ou símbolo (G14-D1).</summary>
    public const string LoginComCaractereProibido =
        "O login aceita só letras sem acento, números, ponto, hífen e sublinhado (é o que se digita igual em qualquer teclado).";

    private readonly IClinicaRepositorio _repo;

    /// <summary>Erros seguidos antes de travar o login.</summary>
    public const int TentativasAteTravar = 5;

    /// <summary>Quanto tempo o login fica travado depois de estourar as tentativas.</summary>
    public static readonly TimeSpan DuracaoDoTravamento = TimeSpan.FromMinutes(5);

    /// <summary>Mensagem única para login inexistente E senha errada (ver <see cref="ResultadoAutenticacao"/>).</summary>
    private const string CredencialInvalida = "Usuário ou senha inválidos.";

    public AcessoService(IClinicaRepositorio repo) => _repo = repo;

    // ---------------------------------------------------------------- consulta

    public Task<IReadOnlyList<UsuarioSistema>> UsuariosAsync(CancellationToken ct = default)
        => _repo.UsuariosAsync(ct);

    public Task<UsuarioSistema?> ObterAsync(int usuarioId, CancellationToken ct = default)
        => _repo.ObterUsuarioAsync(usuarioId, ct);

    /// <summary>
    /// Existe alguém que consiga entrar? É o que decide se a abertura pede login ou
    /// oferece criar o primeiro acesso — base vazia não pode trancar ninguém do lado
    /// de fora.
    /// </summary>
    public async Task<bool> ExisteUsuarioAtivoAsync(CancellationToken ct = default)
        => (await _repo.UsuariosAsync(ct)).Any(u => u.Ativo);

    // ---------------------------------------------------------------- cadastro

    /// <summary>
    /// Cria um usuário. O primeiro da base nasce Gerente por construção (é quem vai
    /// cadastrar os outros) — quem chama decide, mas a tela de primeiro acesso não
    /// oferece outra opção.
    /// </summary>
    public async Task<UsuarioSistema> CriarAsync(
        string nome,
        string login,
        string senha,
        PerfilAcesso perfil,
        int? profissionalId = null,
        string? operador = null,
        bool deveTrocarSenha = false,
        CancellationToken ct = default,
        bool ativo = true)
    {
        if (string.IsNullOrWhiteSpace(nome))
            throw new ArgumentException("Informe o nome do usuário.", nameof(nome));

        var normalizado = UsuarioSistema.NormalizarLogin(login);
        if (normalizado.Length < 3)
            throw new ArgumentException("O login precisa de pelo menos 3 caracteres.", nameof(login));
        if (normalizado.Any(char.IsWhiteSpace))
            throw new ArgumentException("O login não pode ter espaços.", nameof(login));
        // Só no login NOVO (dez/2026, G14-D1): "noité" salvava e ninguém digita igual no celular ou noutro
        // teclado. Os logins que já existem não mudam — a entrada continua aceitando todos.
        if (normalizado.Any(c => !(c is >= 'a' and <= 'z' or >= '0' and <= '9' or '.' or '-' or '_' or '@')))
            throw new ArgumentException(LoginComCaractereProibido, nameof(login));

        if (HashSenha.Criticar(senha, normalizado, VeProntuario(PerfisAcesso.Padrao(perfil))) is { } critica)
            throw new ArgumentException(critica, nameof(senha));

        if (await _repo.ObterUsuarioPorLoginAsync(normalizado, ct) is not null)
            throw new InvalidOperationException($"Já existe um usuário com o login \"{normalizado}\".");

        await CriticarVinculoAsync(profissionalId, usuarioId: 0, ct);
        await CriticarPerfilClinicoAsync(perfil, profissionalId, ct);

        var (hash, sal) = HashSenha.Gerar(senha);

        var usuario = new UsuarioSistema
        {
            Nome = nome.Trim(),
            Login = normalizado,
            SenhaHash = hash,
            SenhaSalt = sal,
            Perfil = perfil,
            ProfissionalId = profissionalId,
            Ativo = ativo,
            DeveTrocarSenha = deveTrocarSenha
        };

        await _repo.AdicionarUsuarioAsync(usuario, ct);
        await AuditarAsync("UsuarioCriado",
            $"{usuario.Nome} ({usuario.Login}) — perfil {PerfisAcesso.Rotular(perfil)}, {(ativo ? "ativo" : "inativo")}", operador, ct);
        await _repo.SalvarAsync(ct);
        return usuario;
    }

    /// <summary>
    /// O Salvar do formulário inteiro numa transação só: ou entra tudo, ou nada (21/12/2026). Eram quatro ou cinco
    /// gravações em fila. Se a segunda falhasse, o login novo ficava criado com o padrão do perfil, isto é, com as
    /// permissões que a direção tinha acabado de tirar, e tentar de novo respondia "já existe um usuário".
    /// </summary>
    public Task<UsuarioSistema> SalvarCadastroAsync(CadastroDeUsuario c, string? operador = null, CancellationToken ct = default)
        => _repo.ExecutarGestaoAtomicaAsync(async () =>
        {
            UsuarioSistema usuario;
            if (c.UsuarioId == 0)
            {
                var efetivas = new UsuarioSistema { Perfil = c.Perfil, PermissoesExtras = c.Extras, PermissoesNegadas = c.Negadas }.Efetivas;
                if (HashSenha.Criticar(c.Senha ?? string.Empty, UsuarioSistema.NormalizarLogin(c.Login), VeProntuario(efetivas)) is { } critica)
                    throw new ArgumentException(critica, nameof(c));
                usuario = await CriarAsync(c.Nome, c.Login, c.Senha!, c.Perfil, c.ProfissionalId, operador, c.DeveTrocarSenha, ct, c.Ativo);
                if (c.Extras != Permissao.Nenhuma || c.Negadas != Permissao.Nenhuma)
                    usuario = await AtualizarAsync(usuario.Id, c.Nome, c.Perfil, c.ProfissionalId, c.Extras, c.Negadas, c.Ativo, operador, ct);
            }
            else
            {
                usuario = await AtualizarAsync(c.UsuarioId, c.Nome, c.Perfil, c.ProfissionalId, c.Extras, c.Negadas, c.Ativo,
                    operador, ct, c.CarimboAoAbrir);
                if (!string.IsNullOrEmpty(c.Senha))
                    await DefinirSenhaAsync(usuario.Id, c.Senha, c.DeveTrocarSenha, operador, ct);
                else if (c.MudouTrocaObrigatoria)
                    await DefinirTrocaObrigatoriaAsync(usuario.Id, c.DeveTrocarSenha, operador, ct);
            }
            if (c.WhatsApp is not null)
                await DefinirWhatsAppAsync(usuario.Id, c.WhatsApp, operador, ct);
            // Saiu do perfil de gerente: a marca de quem aprova sai junto, mexida ou não.
            if (c.Perfil != PerfilAcesso.Gerente)
                await DefinirAprovacaoDeLiberacaoAsync(usuario.Id, false, operador, ct);
            else if (c.AprovaLiberacao is { } aprova)
                await DefinirAprovacaoDeLiberacaoAsync(usuario.Id, aprova, operador, ct);
            return usuario;
        }, ct);

    /// <summary>Este cadastro deixa a pessoa sem gerenciar acessos (desativada ou sem a permissão)?</summary>
    public static bool FicaSemGestao(PerfilAcesso perfil, Permissao extras, Permissao negadas, bool ativo)
        => !ativo || !new UsuarioSistema { Perfil = perfil, PermissoesExtras = extras, PermissoesNegadas = negadas }
            .Pode(Permissao.GerenciarUsuarios);

    /// <summary>Altera dados e permissões. A senha tem caminho próprio (<see cref="DefinirSenhaAsync"/>).</summary>
    public Task<UsuarioSistema> AtualizarAsync(
        int usuarioId,
        string nome,
        PerfilAcesso perfil,
        int? profissionalId,
        Permissao extras,
        Permissao negadas,
        bool ativo,
        string? operador = null,
        CancellationToken ct = default,
        string? carimboAoAbrir = null)
        // Dez/2026 (G5-D3): a trava do "último gestor" lia e gravava sem transação; dois gerentes
        // tirando a gestão um do outro ao mesmo tempo passavam os dois pela conferência e a
        // clínica ficava sem ninguém que crie usuário. Agora conferência e gravação correm na
        // MESMA transação, sob a trava única da gestão (pg_advisory_xact_lock): o segundo espera
        // o primeiro terminar e então vê que é ele o último.
        => _repo.ExecutarGestaoAtomicaAsync(() => AtualizarNaTravaAsync(
            usuarioId, nome, perfil, profissionalId, extras, negadas, ativo, operador, ct, carimboAoAbrir), ct);

    private async Task<UsuarioSistema> AtualizarNaTravaAsync(
        int usuarioId,
        string nome,
        PerfilAcesso perfil,
        int? profissionalId,
        Permissao extras,
        Permissao negadas,
        bool ativo,
        string? operador,
        CancellationToken ct,
        string? carimboAoAbrir)
    {
        if (string.IsNullOrWhiteSpace(nome))
            throw new ArgumentException("Informe o nome do usuário.", nameof(nome));

        var usuario = await _repo.ObterUsuarioAsync(usuarioId, ct)
            ?? throw new InvalidOperationException("Usuário não encontrado.");

        // Dez/2026 (G1-A1/G2-A1): o formulário grava o usuário INTEIRO. Uma aba aberta antes
        // de outra salvar devolvia em silêncio a permissão que a outra tirou. Quem abriu
        // manda o carimbo do que viu; se o usuário mudou desde então, a gravação é recusada.
        if (carimboAoAbrir is not null && !string.Equals(carimboAoAbrir, Carimbo(usuario), StringComparison.Ordinal))
            throw new InvalidOperationException(MudouEmOutraAba);

        var antes = (usuario.Nome, usuario.Perfil, usuario.Efetivas, usuario.Ativo);

        // Desativar (ou tirar a permissão de) o ÚLTIMO gerente deixa a clínica sem
        // ninguém capaz de criar usuário — e o conserto seria no banco, na mão.
        if (FicaSemGestao(perfil, extras, negadas, ativo) && await EhUltimoGestorAsync(usuarioId, ct))
            throw new InvalidOperationException(
                "Este é o último usuário que pode gerenciar acessos. " +
                "Dê a permissão a outra pessoa antes de tirar a dele.");

        await CriticarVinculoAsync(profissionalId, usuarioId, ct);
        await CriticarPerfilClinicoAsync(perfil, profissionalId, ct);

        usuario.Nome = nome.Trim();
        usuario.Perfil = perfil;
        usuario.ProfissionalId = profissionalId;
        usuario.PermissoesExtras = extras;
        usuario.PermissoesNegadas = negadas;
        usuario.Ativo = ativo;

        await AuditarAsync("UsuarioAlterado",
            $"{usuario.Login} — perfil {PerfisAcesso.Rotular(perfil)}, {(ativo ? "ativo" : "inativo")}"
            + Mudancas(antes, usuario),
            operador, ct);
        await _repo.SalvarAsync(ct);
        return usuario;
    }

    public const string MudouEmOutraAba =
        "Este usuário foi alterado em outra aba ou por outra pessoa depois que você abriu esta tela. "
        + "Nada foi gravado. Feche, abra de novo para ver como ele está agora e refaça a sua mudança.";

    /// <summary>
    /// O que o formulário viu ao abrir: nome, perfil, vínculo, permissões e situação. Igual ao
    /// do banco = ninguém mexeu no meio do caminho.
    /// </summary>
    public static string Carimbo(UsuarioSistema u)
        => string.Join("|", u.Nome, (int)u.Perfil, u.ProfissionalId?.ToString() ?? "-",
            (long)u.PermissoesExtras, (long)u.PermissoesNegadas, u.Ativo ? 1 : 0);

    /// <summary>
    /// Dez/2026 (G5-A2): a linha de UsuarioAlterado dizia só o perfil, e dar "Ver prontuário" a
    /// uma recepcionista ficava igual a trocar o nome. Agora diz o que entrou e o que saiu.
    /// </summary>
    internal static string Mudancas((string Nome, PerfilAcesso Perfil, Permissao Efetivas, bool Ativo) antes, UsuarioSistema depois)
    {
        var partes = new List<string>();
        if (!string.Equals(antes.Nome, depois.Nome, StringComparison.Ordinal))
            partes.Add($"nome \"{antes.Nome}\" → \"{depois.Nome}\"");
        if (antes.Perfil != depois.Perfil)
            partes.Add($"perfil {PerfisAcesso.Rotular(antes.Perfil)} → {PerfisAcesso.Rotular(depois.Perfil)}");
        if (antes.Ativo != depois.Ativo)
            partes.Add(depois.Ativo ? "reativado" : "desativado");
        var ganhou = Bits(depois.Efetivas & ~antes.Efetivas);
        var perdeu = Bits(antes.Efetivas & ~depois.Efetivas);
        if (ganhou.Count > 0) partes.Add("permissões + " + string.Join(", ", ganhou));
        if (perdeu.Count > 0) partes.Add("permissões − " + string.Join(", ", perdeu));
        return partes.Count == 0 ? " · nada mudou" : " · " + string.Join("; ", partes);
    }

    private static List<string> Bits(Permissao p)
        => Enum.GetValues<Permissao>()
            .Where(b => b != Permissao.Nenhuma && System.Numerics.BitOperations.PopCount((uint)(int)b) == 1 && (p & b) == b)
            .Select(b => PerfisAcesso.Rotular(b))
            .ToList();

    /// <summary>Quem lê ou escreve prontuário (R5-D1): a senha nova pede o mínimo maior.</summary>
    public static bool VeProntuario(Permissao efetivas)
        => (efetivas & (Permissao.VerProntuario | Permissao.EditarProntuario)) != Permissao.Nenhuma;

    /// <summary>Define (ou redefine) a senha. Zera o travamento e as tentativas.</summary>
    public async Task DefinirSenhaAsync(
        int usuarioId, string senha, bool deveTrocar = false,
        string? operador = null, CancellationToken ct = default)
    {
        var usuario = await _repo.ObterUsuarioAsync(usuarioId, ct)
            ?? throw new InvalidOperationException("Usuário não encontrado.");
        if (HashSenha.Criticar(senha, usuario.Login, VeProntuario(usuario.Efetivas)) is { } critica)
            throw new ArgumentException(critica, nameof(senha));

        var (hash, sal) = HashSenha.Gerar(senha);
        usuario.SenhaHash = hash;
        usuario.SenhaSalt = sal;
        usuario.DeveTrocarSenha = deveTrocar;
        usuario.TentativasFalhas = 0;
        usuario.BloqueadoAte = null;

        await AuditarAsync("SenhaDefinida", usuario.Login, operador, ct);
        await _repo.SalvarAsync(ct);
    }

    /// <summary>Altera a exigência de troca sem redefinir a senha existente.</summary>
    public async Task DefinirTrocaObrigatoriaAsync(
        int usuarioId, bool deveTrocar, string? operador = null, CancellationToken ct = default)
    {
        var usuario = await _repo.ObterUsuarioAsync(usuarioId, ct)
            ?? throw new InvalidOperationException("Usuário não encontrado.");

        if (usuario.DeveTrocarSenha == deveTrocar) return;

        usuario.DeveTrocarSenha = deveTrocar;
        await AuditarAsync("ObrigacaoTrocaSenhaAlterada",
            $"{usuario.Login} — {(deveTrocar ? "exigida" : "removida")}", operador, ct);
        await _repo.SalvarAsync(ct);
    }

    /// <summary>
    /// Quem APROVA a liberação da trava de consulta dos convênios (nov/2026): a clínica tem mais
    /// de um gerente, e a direção escolhe quais respondem aos pedidos da recepção. Só gerente
    /// pode ser marcado — é a esta pessoa que o pedido chega (WhatsApp e conversa com o
    /// sistema), e a resposta dela marca uma consulta que o convênio pode glosar.
    /// </summary>
    public async Task DefinirAprovacaoDeLiberacaoAsync(
        int usuarioId, bool aprova, string? operador = null, CancellationToken ct = default)
    {
        var usuario = await _repo.ObterUsuarioAsync(usuarioId, ct)
            ?? throw new InvalidOperationException("Usuário não encontrado.");
        if (aprova && usuario.Perfil != PerfilAcesso.Gerente)
            throw new InvalidOperationException("Só quem tem o perfil de gerente pode aprovar liberações de trava de consulta.");
        if (usuario.AprovaLiberacaoDeTrava == aprova) return;

        usuario.AprovaLiberacaoDeTrava = aprova;
        await AuditarAsync("AprovacaoDeLiberacaoAlterada",
            $"{usuario.Login} — {(aprova ? "passa a aprovar" : "deixa de aprovar")} liberações de trava de consulta", operador, ct);
        await _repo.SalvarAsync(ct);
    }

    /// <summary>
    /// O celular com que esta pessoa pergunta ao sistema pelo WhatsApp da clínica (out/2026). Em
    /// branco desliga. É dado de quem administra acessos: é para ESTE número que vão a agenda e os
    /// nomes dos pacientes — um dígito errado manda a agenda para um desconhecido. Por isso o
    /// número precisa ser celular brasileiro válido e não pode estar em outro usuário.
    /// </summary>
    public async Task DefinirWhatsAppAsync(
        int usuarioId, string? telefone, string? operador = null, CancellationToken ct = default)
    {
        var usuario = await _repo.ObterUsuarioAsync(usuarioId, ct)
            ?? throw new InvalidOperationException("Usuário não encontrado.");

        string? chave = null;
        if (!string.IsNullOrWhiteSpace(telefone))
        {
            chave = TelefoneDaEquipe.Chave(telefone)
                ?? throw new ArgumentException("Informe o celular com DDD (ex.: 22 99999-9999). Telefone fixo não tem o WhatsApp do sistema.", nameof(telefone));
            var outro = (await _repo.UsuariosAsync(ct)).FirstOrDefault(u => u.Id != usuarioId && u.TelefoneWhatsApp == chave);
            if (outro is not null)
                throw new InvalidOperationException($"Este celular já está no usuário {outro.Nome} ({outro.Login}). Um número responde por uma pessoa só.");
        }
        if (usuario.TelefoneWhatsApp == chave) return;

        usuario.TelefoneWhatsApp = chave;
        usuario.WhatsAppLigadoEm = chave is null ? null : DateTime.Now;
        await AuditarAsync("UsuarioWhatsAppAlterado",
            $"{usuario.Login} — {(chave is null ? "WhatsApp do sistema desligado" : "WhatsApp do sistema: " + Telefone.Formatar(chave[2..]))}", operador, ct);
        await _repo.SalvarAsync(ct);
    }

    /// <summary>
    /// Troca de senha pelo próprio usuário: exige a senha atual. Sem isso, uma estação
    /// deixada aberta viraria a senha de outra pessoa.
    /// </summary>
    public async Task TrocarSenhaAsync(
        int usuarioId, string senhaAtual, string senhaNova, CancellationToken ct = default)
    {
        var usuario = await _repo.ObterUsuarioAsync(usuarioId, ct)
            ?? throw new InvalidOperationException("Usuário não encontrado.");

        if (!HashSenha.Confere(senhaAtual, usuario.SenhaHash, usuario.SenhaSalt))
            throw new InvalidOperationException("A senha atual está incorreta.");

        if (HashSenha.Criticar(senhaNova, usuario.Login, VeProntuario(usuario.Efetivas)) is { } critica)
            throw new ArgumentException(critica, nameof(senhaNova));

        var (hash, sal) = HashSenha.Gerar(senhaNova);
        usuario.SenhaHash = hash;
        usuario.SenhaSalt = sal;
        usuario.DeveTrocarSenha = false;
        usuario.TentativasFalhas = 0;
        usuario.BloqueadoAte = null;

        await AuditarAsync("SenhaTrocada", usuario.Login, usuario.Login, ct);
        await _repo.SalvarAsync(ct);
    }

    /// <summary>
    /// Exclui um usuário. Só vale enquanto ele nunca entrou — depois disso o caminho é
    /// DESATIVAR, para a auditoria continuar sabendo quem era o "operador" gravado nas
    /// ações antigas. Mesma regra do cadastro de profissionais.
    /// </summary>
    public Task ExcluirAsync(int usuarioId, string? operador = null, CancellationToken ct = default)
        // G5-D3: mesma trava do AtualizarAsync — excluir um gestor enquanto outro perde a gestão.
        => _repo.ExecutarGestaoAtomicaAsync(async () => { await ExcluirNaTravaAsync(usuarioId, operador, ct); return true; }, ct);

    private async Task ExcluirNaTravaAsync(int usuarioId, string? operador, CancellationToken ct)
    {
        var usuario = await _repo.ObterUsuarioAsync(usuarioId, ct)
            ?? throw new InvalidOperationException("Usuário não encontrado.");

        if (usuario.UltimoAcessoEm is not null)
            throw new InvalidOperationException(
                "Este usuário já entrou no sistema e não pode ser excluído — desative-o, " +
                "para a auditoria continuar dizendo quem fez o quê.");

        if (await EhUltimoGestorAsync(usuarioId, ct))
            throw new InvalidOperationException(
                "Este é o último usuário que pode gerenciar acessos.");

        await _repo.RemoverUsuarioAsync(usuarioId, ct);
        await AuditarAsync("UsuarioExcluido", usuario.Login, operador, ct);
        await _repo.SalvarAsync(ct);
    }

    // ----------------------------------------------------------- autenticação

    /// <summary>
    /// Confere login e senha. Erra 5 vezes seguidas e o login trava por 5 minutos —
    /// o suficiente para inviabilizar tentativa por força bruta sem transformar um dia
    /// ruim de digitação em chamado de suporte.
    /// </summary>
    /// <param name="migrarHash">
    /// Regrava o hash antigo no formato novo ao acertar a senha (o padrão). A ponte do CRM
    /// passa <c>false</c>: o usuário de banco dela grava só as colunas do travamento e do
    /// último acesso — nunca a senha —, e é isso que limita o estrago se a credencial vazar.
    /// </param>
    public async Task<ResultadoAutenticacao> AutenticarAsync(
        string login, string senha, DateTime? agora = null, CancellationToken ct = default, bool migrarHash = true,
        Func<UsuarioSistema, bool>? entraDeFato = null)
    {
        var instante = agora ?? DateTime.Now;
        var normalizado = UsuarioSistema.NormalizarLogin(login);

        var usuario = await _repo.ObterUsuarioPorLoginAsync(normalizado, ct);
        if (usuario is null)
            return ResultadoAutenticacao.Falha(CredencialInvalida);

        if (!usuario.Ativo)
            return ResultadoAutenticacao.Falha("Este usuário está desativado. Procure a direção da clínica.");

        if (usuario.Travado(instante))
        {
            var faltam = (int)Math.Ceiling((usuario.BloqueadoAte!.Value - instante).TotalMinutes);
            return ResultadoAutenticacao.Falha(
                $"Muitas tentativas erradas. Tente de novo em {Math.Max(faltam, 1)} min.");
        }

        if (!HashSenha.Confere(senha, usuario.SenhaHash, usuario.SenhaSalt))
        {
            usuario.TentativasFalhas++;
            if (usuario.TentativasFalhas >= TentativasAteTravar)
            {
                usuario.BloqueadoAte = instante.Add(DuracaoDoTravamento);
                usuario.TentativasFalhas = 0;
                await AuditarAsync("LoginTravado",
                    $"{usuario.Login} — {TentativasAteTravar} tentativas erradas", usuario.Login, ct);
            }
            await _repo.SalvarAsync(ct);
            return ResultadoAutenticacao.Falha(CredencialInvalida);
        }

        if (migrarHash && HashSenha.PrecisaRehash(usuario.SenhaHash))
        {
            // Login migra hashes antigos sem alterar a política de troca de senha.
            // O tamanho mínimo continua valendo ao criar ou substituir uma senha, mas
            // reativar a trava aqui prende contas do portal, que não tem troca própria.
            (usuario.SenhaHash, usuario.SenhaSalt) = HashSenha.Gerar(senha);
        }
        usuario.TentativasFalhas = 0;
        usuario.BloqueadoAte = null;
        // Rodada 2 (R5-D3): "Último acesso" é de quem ENTROU. O portal confere a senha e só depois
        // recusa quem não tem destino (enfermagem sem profissional, troca de senha pendente); sem
        // esta régua, Acessos mostrava um acesso que nunca aconteceu.
        if (entraDeFato?.Invoke(usuario) ?? true)
            usuario.UltimoAcessoEm = instante;
        await _repo.SalvarAsync(ct);

        return ResultadoAutenticacao.Ok(usuario);
    }

    /// <summary>
    /// Um profissional tem UM acesso.
    ///
    /// Não é preciosismo de modelagem: <c>SessaoUsuario.ProfissionalId</c> é o que faz o
    /// Consultório saber de quem é "meu dia". Dois usuários ativos apontando para a mesma
    /// pessoa tornam ambígua a resposta a "quem entrou?". A entrada por certificado (SafeID) é
    /// PLANO, ainda não existe (docs/safeid-assinatura-em-nuvem.md, "A segunda metade"): quando
    /// vier, vai casar o CPF do e-CPF com o profissional e, com dois acessos, teria de escolher um
    /// perfil em silêncio, que é pior do que não entrar. Hoje o CPF do e-CPF só é conferido na
    /// assinatura.
    ///
    /// A recusa mora na ESCRITA, e não num índice único do banco, pela mesma razão do CPF
    /// repetido: migration com índice único falharia no <c>MigrateAsync</c> da abertura se a
    /// base da clínica já tivesse duplicata, e quem não abriria seria o faturamento, que
    /// roda em produção.
    /// </summary>
    private async Task CriticarVinculoAsync(int? profissionalId, int usuarioId, CancellationToken ct)
    {
        if (profissionalId is not { } alvo) return;

        var jaVinculado = (await _repo.UsuariosAsync(ct))
            .FirstOrDefault(u => u.Id != usuarioId && u.Ativo && u.ProfissionalId == alvo);

        if (jaVinculado is not null)
            throw new InvalidOperationException(
                $"O profissional já está vinculado ao usuário \"{jaVinculado.Login}\". "
                + "Cada profissional tem um acesso — desative o outro antes, ou vincule "
                + "este usuário a outro profissional.");
    }

    private async Task CriticarPerfilClinicoAsync(PerfilAcesso perfil, int? profissionalId, CancellationToken ct)
    {
        if (perfil is not (PerfilAcesso.Psicologia or PerfilAcesso.Profissional)) return;
        if (perfil == PerfilAcesso.Profissional && profissionalId is null) return;
        if (profissionalId is not { } id)
            throw new InvalidOperationException("Vincule o perfil Psicologia a um profissional cadastrado.");
        var profissional = await _repo.ObterProfissionalAsync(id, ct);
        var psicologia = string.Equals(profissional?.EspecialidadeCodigo, "Psicologia", StringComparison.OrdinalIgnoreCase);
        if (perfil == PerfilAcesso.Profissional && psicologia)
            throw new InvalidOperationException("Este profissional é de Psicologia. Escolha o perfil Psicóloga(o).");
        if (perfil == PerfilAcesso.Psicologia && (profissional is not { Ativo: true } || !psicologia))
            throw new InvalidOperationException("O perfil Psicologia exige profissional ativo com especialidade Psicologia.");
    }

    // ---------------------------------------------------------------- interno

    /// <summary>É o último usuário ativo capaz de gerenciar acessos?</summary>
    private async Task<bool> EhUltimoGestorAsync(int usuarioId, CancellationToken ct)
    {
        var usuarios = await _repo.UsuariosAsync(ct);
        return !usuarios.Any(u =>
            u.Id != usuarioId && u.Ativo && u.Pode(Permissao.GerenciarUsuarios));
    }

    private Task AuditarAsync(string acao, string detalhe, string? operador, CancellationToken ct)
        => _repo.RegistrarAuditoriaAsync(new EventoAuditoria
        {
            Acao = acao,
            Detalhe = detalhe,
            Operador = string.IsNullOrWhiteSpace(operador) ? "?" : operador!
        }, ct);
}

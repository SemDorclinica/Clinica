using System.Security.Cryptography;
using Clinica.Application.Servicos;
using Clinica.Domain;
using Clinica.Domain.Entities;
using Clinica.Infrastructure;
using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Clinica.Tests;

/// <summary>
/// Usuários, senhas e permissões (parcela 5 — feature 13).
///
/// As três regras que sustentam a tela: a senha nunca é gravada em claro, a permissão
/// efetiva é resolvida na LEITURA (perfil + extras − negadas) e a clínica não pode
/// ficar sem ninguém capaz de gerenciar acessos.
/// </summary>
public class AcessoServiceTests : IDisposable
{
    private readonly SqliteConnection _conn;
    private readonly ClinicaDbContext _db;
    private readonly ClinicaRepositorio _repo;
    private readonly AcessoService _acesso;

    public AcessoServiceTests()
    {
        _conn = new SqliteConnection("DataSource=:memory:");
        _conn.Open();
        var options = new DbContextOptionsBuilder<ClinicaDbContext>().UseSqlite(_conn).Options;
        _db = new ClinicaDbContext(options);
        _db.Database.EnsureCreated();
        _repo = new ClinicaRepositorio(_db);
        _acesso = new AcessoService(_repo);
    }

    private Task<UsuarioSistema> CriarGerenteAsync(string login = "direcao")
        => _acesso.CriarAsync("Direção", login, "SenhaFicticia#2026", PerfilAcesso.Gerente);

    // ===== O celular do WhatsApp do sistema (out/2026) =====

    [Fact]
    public async Task WhatsApp_grava_a_chave_recusa_fixo_e_numero_de_outra_pessoa()
    {
        var a = await CriarGerenteAsync("direcao");
        var b = await CriarGerenteAsync("outra");
        await _acesso.DefinirWhatsAppAsync(a.Id, "(22) 99942-2253", "direcao");
        (await _acesso.ObterAsync(a.Id))!.TelefoneWhatsApp.Should().Be("5522999422253");
        (await _acesso.ObterAsync(a.Id))!.WhatsAppLigadoEm.Should().NotBeNull();

        await FluentActions.Awaiting(() => _acesso.DefinirWhatsAppAsync(b.Id, "22 2500-0002"))
            .Should().ThrowAsync<ArgumentException>("fixo não tem o WhatsApp do sistema");
        await FluentActions.Awaiting(() => _acesso.DefinirWhatsAppAsync(b.Id, "+55 22 99942-2253"))
            .Should().ThrowAsync<InvalidOperationException>().WithMessage("*já está no usuário Direção*");

        await _acesso.DefinirWhatsAppAsync(a.Id, "  ");
        (await _acesso.ObterAsync(a.Id))!.TelefoneWhatsApp.Should().BeNull("em branco desliga");
    }

    // ===== O Salvar do formulário inteiro (21/12/2026) =====

    private static CadastroDeUsuario NovaRecepcao(string login = "balcao") => new(
        0, "Balcão", login, "SenhaFicticia#2026", DeveTrocarSenha: true, PerfilAcesso.Recepcao, ProfissionalId: null,
        Extras: Permissao.VerAuditoria, Negadas: Permissao.Nenhuma, Ativo: true);

    [Fact]
    public async Task Cadastro_que_falha_no_meio_nao_deixa_login_criado()
    {
        var gerente = await CriarGerenteAsync();
        await _acesso.DefinirWhatsAppAsync(gerente.Id, "(22) 99942-2253");

        // O celular é o ÚLTIMO passo, e é de outra pessoa: nada do cadastro pode ficar.
        await FluentActions.Awaiting(() => _acesso.SalvarCadastroAsync(NovaRecepcao() with { WhatsApp = "22 99942-2253" }, "direcao"))
            .Should().ThrowAsync<InvalidOperationException>().WithMessage("*já está no usuário*");
        (await _db.Usuarios.AsNoTracking().CountAsync(u => u.Login == "balcao")).Should().Be(0);

        // Corrigido o celular, a segunda tentativa entra (antes respondia "já existe um usuário").
        await _acesso.SalvarCadastroAsync(NovaRecepcao() with { WhatsApp = "22 99942-2254" }, "direcao");
        var criado = await _db.Usuarios.AsNoTracking().SingleAsync(u => u.Login == "balcao");
        criado.PermissoesExtras.Should().Be(Permissao.VerAuditoria);
        criado.DeveTrocarSenha.Should().BeTrue();
        criado.TelefoneWhatsApp.Should().Be("5522999422254");
    }

    [Fact]
    public async Task Edicao_com_senha_recusada_nao_muda_permissao_e_o_que_a_tela_nao_mandou_fica()
    {
        await CriarGerenteAsync();
        var id = (await _acesso.SalvarCadastroAsync(NovaRecepcao() with { WhatsApp = "22 99942-2254" })).Id;
        var edicao = NovaRecepcao() with { UsuarioId = id, Extras = Permissao.Nenhuma, Senha = "1" };

        await FluentActions.Awaiting(() => _acesso.SalvarCadastroAsync(edicao)).Should().ThrowAsync<ArgumentException>();
        var intacto = await _db.Usuarios.AsNoTracking().SingleAsync(u => u.Id == id);
        intacto.PermissoesExtras.Should().Be(Permissao.VerAuditoria, "a senha recusada desfaz a edição inteira");

        await _acesso.SalvarCadastroAsync(edicao with { Senha = null });
        var salvo = await _db.Usuarios.AsNoTracking().SingleAsync(u => u.Id == id);
        salvo.PermissoesExtras.Should().Be(Permissao.Nenhuma);
        salvo.SenhaHash.Should().Be(intacto.SenhaHash, "senha em branco não mexe na senha");
        salvo.TelefoneWhatsApp.Should().Be("5522999422254", "nulo quer dizer que a tela não mudou o celular");
    }

    [Fact]
    public void Fica_sem_gestao_quem_e_desativado_ou_perde_a_permissao()
    {
        AcessoService.FicaSemGestao(PerfilAcesso.Gerente, Permissao.Nenhuma, Permissao.Nenhuma, ativo: true).Should().BeFalse();
        AcessoService.FicaSemGestao(PerfilAcesso.Gerente, Permissao.Nenhuma, Permissao.Nenhuma, ativo: false).Should().BeTrue();
        AcessoService.FicaSemGestao(PerfilAcesso.Gerente, Permissao.Nenhuma, Permissao.GerenciarUsuarios, ativo: true).Should().BeTrue();
        AcessoService.FicaSemGestao(PerfilAcesso.Recepcao, Permissao.GerenciarUsuarios, Permissao.Nenhuma, ativo: true).Should().BeFalse();
    }

    // ===== A junção acesso → profissional → certificado (parcela 45) =====

    [Fact]
    public async Task DoisUsuariosAtivos_NaoPodemApontarParaOMesmoProfissional()
    {
        // SessaoUsuario.ProfissionalId é o que faz o Consultório saber de quem é "meu dia",
        // e a entrada por certificado casa o CPF com o profissional. Dois usuários ativos
        // para a mesma pessoa tornam ambígua a resposta a "quem entrou?".
        var profissional = new Profissional { Nome = "Dra. Ana Souza", Cpf = "12345678909" };
        _db.Profissionais.Add(profissional);
        await _db.SaveChangesAsync();

        await _acesso.CriarAsync("Ana", "ana", "SenhaFicticia#2026", PerfilAcesso.Gerente, profissional.Id);

        var erro = await Assert.ThrowsAsync<InvalidOperationException>(
            () => _acesso.CriarAsync("Ana 2", "ana2", "SenhaFicticia#2026", PerfilAcesso.Gerente, profissional.Id));

        erro.Message.Should().Contain("ana");
    }

    [Fact]
    public async Task ProfissionalDeUsuarioDESATIVADO_PodeSerVinculadoAOutro()
    {
        // Desativado não disputa nada: exigir que a direção apague o acesso antigo para
        // cadastrar o substituto perderia a trilha de quem era o operador do histórico.
        var profissional = new Profissional { Nome = "Dra. Ana Souza" };
        _db.Profissionais.Add(profissional);
        await _db.SaveChangesAsync();

        var antigo = await _acesso.CriarAsync(
            "Ana", "ana", "SenhaFicticia#2026", PerfilAcesso.Gerente, profissional.Id);

        await CriarGerenteAsync("suporte");   // não deixa a base sem gestor
        await _acesso.AtualizarAsync(
            antigo.Id, "Ana", PerfilAcesso.Gerente, profissional.Id,
            Permissao.Nenhuma, Permissao.Nenhuma, ativo: false);

        var novo = await _acesso.CriarAsync(
            "Ana nova", "ana2", "SenhaFicticia#2026", PerfilAcesso.Profissional, profissional.Id);

        novo.ProfissionalId.Should().Be(profissional.Id);
    }

    // ===== Hash de senha =====

    [Fact]
    public void Hash_NuncaGuardaASenhaEmClaro()
    {
        var (hash, sal) = HashSenha.Gerar("SenhaFicticia#2026");

        hash.Should().NotContain("SenhaFicticia#2026");
        sal.Should().NotBeNullOrWhiteSpace();
        HashSenha.Confere("SenhaFicticia#2026", hash, sal).Should().BeTrue();
        HashSenha.Confere("Segredo123", hash, sal).Should().BeFalse();
    }

    [Fact]
    public void Hash_DuasSenhasIguais_GeramHashesDiferentes()
    {
        var (hash1, _) = HashSenha.Gerar("SenhaFicticia#2026");
        var (hash2, _) = HashSenha.Gerar("SenhaFicticia#2026");

        // Sal por usuário: sem ele, quem visse o banco saberia quem repetiu senha.
        hash1.Should().NotBe(hash2);
    }

    [Fact]
    public void Hash_ParGravadoCorrompido_NaoLanca()
    {
        HashSenha.Confere("SenhaFicticia#2026", "isto-não-é-base64!", "nem-isto").Should().BeFalse();
    }

    [Fact]
    public void Criticar_RecusaSenhaCurta_e_aceita_a_forte()
    {
        HashSenha.Criticar("12345").Should().NotBeNull();
        HashSenha.Criticar("segredo123").Should().BeNull();
        HashSenha.Criticar("SenhaFicticia#2026").Should().BeNull();
        HashSenha.Criticar("Ana#2026", "ana").Should().BeNull();
    }

    /// <summary>Homologação 11/12/2026 (G13-A1): a tela de Acessos aceitava "123456" e a senha igual ao login.</summary>
    [Theory]
    [InlineData("123456", null)]
    [InlineData("654321", null)]
    [InlineData("111111", null)]
    [InlineData("abcdef", null)]
    [InlineData("Clínica@123", null)]
    [InlineData("SENHA123", null)]
    [InlineData("hml.recepcao", "hml.recepcao")]
    [InlineData("HmlRecepcao", "hml.recepcao")]
    [InlineData("oacpecerlmh", "hml.recepcao")]
    public void Criticar_recusa_senha_adivinhavel_e_igual_ao_login(string senha, string? login)
        => HashSenha.Criticar(senha, login).Should().NotBeNull();

    [Theory]
    // G14-D1 (homologação de 11/12): "hml.noité.r14d" salvava com o "é".
    [InlineData("hml.noité.r14d")]
    [InlineData("joão")]
    [InlineData("ana/recepcao")]
    public async Task Login_novo_com_acento_ou_simbolo_e_recusado(string login)
        => await FluentActions.Invoking(() => _acesso.CriarAsync("Fictícia", login, "SenhaFicticia#2026", PerfilAcesso.Recepcao))
            .Should().ThrowAsync<ArgumentException>().WithMessage(AcessoService.LoginComCaractereProibido + "*");

    [Fact]
    public async Task Login_com_ponto_hifen_e_numero_passa()
        => (await _acesso.CriarAsync("Fictícia", "Hml.Recepcao-2", "SenhaFicticia#2026", PerfilAcesso.Recepcao))
            .Login.Should().Be("hml.recepcao-2");

    [Fact]
    public async Task Cadastro_redefinicao_e_troca_recusam_senha_fraca_e_igual_ao_login()
    {
        await FluentActions.Invoking(() => _acesso.CriarAsync("Bia", "bia.teste", "123456", PerfilAcesso.Recepcao))
            .Should().ThrowAsync<ArgumentException>().WithMessage("*fácil de adivinhar*");
        await FluentActions.Invoking(() => _acesso.CriarAsync("Bia", "bia.teste", "bia.teste", PerfilAcesso.Recepcao))
            .Should().ThrowAsync<ArgumentException>().WithMessage("*igual ao login*");
        var bia = await _acesso.CriarAsync("Bia", "bia.teste", "SenhaFicticia#2026", PerfilAcesso.Recepcao);
        await FluentActions.Invoking(() => _acesso.DefinirSenhaAsync(bia.Id, "BiaTeste", deveTrocar: true))
            .Should().ThrowAsync<ArgumentException>().WithMessage("*igual ao login*");
        await FluentActions.Invoking(() => _acesso.TrocarSenhaAsync(bia.Id, "SenhaFicticia#2026", "12345678"))
            .Should().ThrowAsync<ArgumentException>().WithMessage("*fácil de adivinhar*");
        AcessosNaTela.CriticarCadastro(true, "Bia", "Bia.Teste", "bia.teste", "bia.teste").Should().Contain("igual ao login");
    }

    [Fact]
    public async Task Hash_legado_com_senha_longa_e_atualizado_no_login()
    {
        const string senha = "SenhaFicticia#2026";
        var usuario = await _acesso.CriarAsync("Ana", "ana", senha, PerfilAcesso.Recepcao);
        DefinirHashLegado(usuario, senha);
        await _db.SaveChangesAsync();

        (await _acesso.AutenticarAsync("ana", senha)).Sucesso.Should().BeTrue();
        usuario.SenhaHash.Should().StartWith("pbkdf2-sha256:600000:");
        usuario.DeveTrocarSenha.Should().BeFalse();
    }

    [Fact]
    public async Task Hash_legado_com_senha_curta_e_atualizado_sem_reativar_troca_no_login()
    {
        const string senha = "12345";
        var usuario = await _acesso.CriarAsync("Ana", "ana", "SenhaFicticia#2026", PerfilAcesso.Recepcao);
        DefinirHashLegado(usuario, senha);
        await _db.SaveChangesAsync();

        (await _acesso.AutenticarAsync("ana", senha)).Sucesso.Should().BeTrue();
        usuario.SenhaHash.Should().StartWith("pbkdf2-sha256:600000:");
        usuario.DeveTrocarSenha.Should().BeFalse();
        HashSenha.Confere(senha, usuario.SenhaHash, usuario.SenhaSalt).Should().BeTrue();
    }

    private static void DefinirHashLegado(UsuarioSistema usuario, string senha)
    {
        var sal = RandomNumberGenerator.GetBytes(16);
        usuario.SenhaSalt = Convert.ToBase64String(sal);
        usuario.SenhaHash = Convert.ToBase64String(Rfc2898DeriveBytes.Pbkdf2(
            senha, sal, 210_000, HashAlgorithmName.SHA256, 32));
    }

    // ===== Cadastro =====

    [Fact]
    public async Task Criar_NormalizaOLoginEGuardaOPerfil()
    {
        var usuario = await _acesso.CriarAsync(
            "Ana Souza", "  ANA  ", "SenhaFicticia#2026", PerfilAcesso.Recepcao);

        usuario.Login.Should().Be("ana");
        usuario.Perfil.Should().Be(PerfilAcesso.Recepcao);
        usuario.SenhaHash.Should().NotBeNullOrWhiteSpace();
        usuario.Ativo.Should().BeTrue();
    }

    [Theory]
    [InlineData(PerfilAcesso.Profissional, false)]
    [InlineData(PerfilAcesso.Enfermagem, false)]
    [InlineData(PerfilAcesso.Profissional, true)]
    [InlineData(PerfilAcesso.Enfermagem, true)]
    public async Task Criar_RespeitaEstadoAtivoEControlaLogin(PerfilAcesso perfil, bool ativo)
    {
        var usuario = await _acesso.CriarAsync(
            "Acesso clínico", "acesso.clinico", "SenhaFicticia#2026", perfil, ativo: ativo);

        // Releitura do banco, sem depender do objeto devolvido pelo cadastro.
        _db.ChangeTracker.Clear();
        var salvo = await _acesso.ObterAsync(usuario.Id);
        salvo!.Ativo.Should().Be(ativo);
        salvo.Perfil.Should().Be(perfil);
        salvo.Efetivas.Should().Be(PerfisAcesso.Padrao(perfil));
        var login = await _acesso.AutenticarAsync("acesso.clinico", "SenhaFicticia#2026");
        login.Sucesso.Should().Be(ativo);
        var eventos = await _repo.EventosAuditoriaAsync();
        eventos.Should().Contain(e => e.Acao == "UsuarioCriado"
            && e.Detalhe != null && e.Detalhe.EndsWith(ativo ? ", ativo" : ", inativo"));
    }

    [Fact]
    public async Task Criar_LoginRepetido_EhRecusado()
    {
        await _acesso.CriarAsync("Ana", "ana", "SenhaFicticia#2026", PerfilAcesso.Recepcao);

        var acao = () => _acesso.CriarAsync("Outra Ana", "ANA", "SenhaFicticia#2026", PerfilAcesso.Recepcao);

        await acao.Should().ThrowAsync<InvalidOperationException>();
    }

    [Fact]
    public async Task Criar_SenhaCurta_EhRecusada()
    {
        var acao = () => _acesso.CriarAsync("Ana", "ana", "12345", PerfilAcesso.Recepcao);

        await acao.Should().ThrowAsync<ArgumentException>();
    }

    [Fact]
    public async Task Criar_RegistraNaTrilhaDeAuditoria()
    {
        await CriarGerenteAsync();

        var eventos = await _repo.EventosAuditoriaAsync();
        eventos.Should().Contain(e => e.Acao == "UsuarioCriado");
    }

    [Fact]
    public async Task Criar_PodeApontarParaOProfissionalDaParcela1()
    {
        var profissional = new Profissional { Nome = "Dra. Ana" };
        _db.Profissionais.Add(profissional);
        await _db.SaveChangesAsync();

        var usuario = await _acesso.CriarAsync(
            "Ana", "ana", "SenhaFicticia#2026", PerfilAcesso.Profissional, profissional.Id);

        usuario.ProfissionalId.Should().Be(profissional.Id);
    }

    // ===== Permissões =====

    [Fact]
    public void Perfil_DefineOConjuntoBase()
    {
        var recepcao = new UsuarioSistema { Perfil = PerfilAcesso.Recepcao };

        recepcao.Pode(Permissao.EditarAgenda).Should().BeTrue();
        recepcao.Pode(Permissao.VerFinanceiro).Should().BeFalse();
        recepcao.Pode(Permissao.GerenciarUsuarios).Should().BeFalse();
    }

    [Fact]
    public void Gerente_PodeTudo()
    {
        var gerente = new UsuarioSistema { Perfil = PerfilAcesso.Gerente };

        foreach (var permissao in PerfisAcesso.Individuais)
            gerente.Pode(permissao).Should().BeTrue($"o Gerente precisa de {permissao}");
    }

    [Fact]
    public void PermissaoExtra_SomaAoPerfil()
    {
        var usuario = new UsuarioSistema
        {
            Perfil = PerfilAcesso.Recepcao,
            PermissoesExtras = Permissao.VerFinanceiro
        };

        usuario.Pode(Permissao.VerFinanceiro).Should().BeTrue();
        usuario.Pode(Permissao.EditarAgenda).Should().BeTrue("o perfil continua valendo");
    }

    [Fact]
    public void PermissaoNegada_VenceAExtra()
    {
        // Tirar acesso é a decisão que não pode ser anulada por engano de configuração.
        var usuario = new UsuarioSistema
        {
            Perfil = PerfilAcesso.Recepcao,
            PermissoesExtras = Permissao.VerFinanceiro,
            PermissoesNegadas = Permissao.VerFinanceiro
        };

        usuario.Pode(Permissao.VerFinanceiro).Should().BeFalse();
    }

    [Fact]
    public void PermissaoNegada_TiraOQueOPerfilDava()
    {
        var usuario = new UsuarioSistema
        {
            Perfil = PerfilAcesso.Recepcao,
            PermissoesNegadas = Permissao.EditarPaciente
        };

        usuario.Pode(Permissao.EditarPaciente).Should().BeFalse();
        usuario.Pode(Permissao.VerFichaPaciente).Should().BeTrue();
    }

    [Fact]
    public async Task Atualizar_GravaExtrasENegadas()
    {
        var usuario = await _acesso.CriarAsync("Ana", "ana", "SenhaFicticia#2026", PerfilAcesso.Recepcao);
        await CriarGerenteAsync();

        await _acesso.AtualizarAsync(
            usuario.Id, "Ana Souza", PerfilAcesso.Recepcao, null,
            extras: Permissao.VerFinanceiro, negadas: Permissao.EditarProntuario, ativo: true);

        var salvo = await _acesso.ObterAsync(usuario.Id);
        salvo!.Pode(Permissao.VerFinanceiro).Should().BeTrue();
        salvo.Pode(Permissao.EditarProntuario).Should().BeFalse();
    }

    [Fact]
    public async Task Alterar_usuario_diz_na_auditoria_as_permissoes_e_o_nome_que_mudaram()
    {
        // G5-A2 (homologação 11/12/2026): tirar "Ver agenda e fila" aparecia só como
        // "perfil Recepção, ativo", igual a trocar o nome.
        var usuario = await _acesso.CriarAsync("Ana Fictícia", "ana.ficticia", "SenhaFicticia#2026", PerfilAcesso.Recepcao);
        await CriarGerenteAsync();

        await _acesso.AtualizarAsync(usuario.Id, "Ana Fictícia Souza", PerfilAcesso.Recepcao, null,
            extras: Permissao.VerFinanceiro, negadas: Permissao.VerAgenda, ativo: true, operador: "direcao");

        var linha = _db.Auditoria.AsNoTracking().Where(e => e.Acao == "UsuarioAlterado").OrderBy(e => e.Id).Last();
        linha.Detalhe.Should().Contain("nome \"Ana Fictícia\" → \"Ana Fictícia Souza\"")
            .And.Contain("permissões + " + PerfisAcesso.Rotular(Permissao.VerFinanceiro))
            .And.Contain("permissões − Ver agenda e fila");
    }

    [Fact]
    public async Task A_aba_aberta_antes_nao_devolve_a_permissao_tirada_na_outra()
    {
        // G1-A1/G2-A1: aba A tira "Ver agenda e fila" e salva; aba B, aberta antes, troca só o
        // nome e salvava o usuário INTEIRO, devolvendo a permissão em silêncio.
        var usuario = await _acesso.CriarAsync("Bia Fictícia", "bia.ficticia", "SenhaFicticia#2026", PerfilAcesso.Recepcao);
        await CriarGerenteAsync();
        var carimboDaAbaB = AcessoService.Carimbo((await _acesso.ObterAsync(usuario.Id))!);
        var carimboDaAbaA = carimboDaAbaB;

        await _acesso.AtualizarAsync(usuario.Id, "Bia Fictícia", PerfilAcesso.Recepcao, null,
            Permissao.Nenhuma, Permissao.VerAgenda, ativo: true, carimboAoAbrir: carimboDaAbaA);

        var abaB = () => _acesso.AtualizarAsync(usuario.Id, "Bia Fictícia Nova", PerfilAcesso.Recepcao, null,
            Permissao.Nenhuma, Permissao.Nenhuma, ativo: true, carimboAoAbrir: carimboDaAbaB);

        await abaB.Should().ThrowAsync<InvalidOperationException>().WithMessage("*outra aba*Nada foi gravado*");
        _db.ChangeTracker.Clear();
        var salvo = (await _acesso.ObterAsync(usuario.Id))!;
        salvo.Pode(Permissao.VerAgenda).Should().BeFalse("a permissão tirada na aba A continua tirada");
        salvo.Nome.Should().Be("Bia Fictícia");
    }

    // ===== O último gestor =====

    [Fact]
    public async Task Atualizar_NaoDeixaAClinicaSemNinguemQueGerencieAcessos()
    {
        var gerente = await CriarGerenteAsync();

        var acao = () => _acesso.AtualizarAsync(
            gerente.Id, "Direção", PerfilAcesso.Recepcao, null,
            Permissao.Nenhuma, Permissao.Nenhuma, ativo: true);

        await acao.Should().ThrowAsync<InvalidOperationException>()
            .WithMessage("*último usuário*");
    }

    [Fact]
    public async Task Atualizar_ComOutroGestorAtivo_Libera()
    {
        var primeiro = await CriarGerenteAsync("direcao");
        await CriarGerenteAsync("socio");

        await _acesso.AtualizarAsync(
            primeiro.Id, "Direção", PerfilAcesso.Recepcao, null,
            Permissao.Nenhuma, Permissao.Nenhuma, ativo: true);

        var salvo = await _acesso.ObterAsync(primeiro.Id);
        salvo!.Perfil.Should().Be(PerfilAcesso.Recepcao);
    }

    // ===== Autenticação =====

    [Fact]
    public async Task Autenticar_ComSenhaCerta_Entra()
    {
        await _acesso.CriarAsync("Ana", "ana", "SenhaFicticia#2026", PerfilAcesso.Recepcao);

        var r = await _acesso.AutenticarAsync("ANA", "SenhaFicticia#2026");

        r.Sucesso.Should().BeTrue();
        r.Usuario!.Login.Should().Be("ana");
        r.Usuario.UltimoAcessoEm.Should().NotBeNull();
    }

    [Fact]
    public async Task Autenticar_SenhaCertaSemDestino_NaoMarcaUltimoAcesso()
    {
        // Rodada 2 (R5-D3): a senha confere, mas o portal recusa a entrada (sem destino, troca
        // pendente). "Último acesso" em Acessos não pode mostrar uma entrada que não houve.
        await _acesso.CriarAsync("Ana", "ana", "SenhaFicticia#2026", PerfilAcesso.Recepcao);
        await _acesso.AutenticarAsync("ana", "errada");

        var recusado = await _acesso.AutenticarAsync("ana", "SenhaFicticia#2026", entraDeFato: _ => false);

        recusado.Sucesso.Should().BeTrue("a senha confere; quem recusa é a porta");
        _db.ChangeTracker.Clear();
        var gravado = await _db.Usuarios.AsNoTracking().SingleAsync(u => u.Login == "ana");
        gravado.UltimoAcessoEm.Should().BeNull();
        gravado.TentativasFalhas.Should().Be(0, "a senha certa zera o contador de erros");

        await _acesso.AutenticarAsync("ana", "SenhaFicticia#2026", entraDeFato: _ => true);
        _db.ChangeTracker.Clear();
        (await _db.Usuarios.AsNoTracking().SingleAsync(u => u.Login == "ana")).UltimoAcessoEm.Should().NotBeNull();
    }

    [Fact]
    public async Task Autenticar_LoginInexistenteESenhaErrada_DaoAMesmaResposta()
    {
        await _acesso.CriarAsync("Ana", "ana", "SenhaFicticia#2026", PerfilAcesso.Recepcao);

        var inexistente = await _acesso.AutenticarAsync("ninguem", "SenhaFicticia#2026");
        var senhaErrada = await _acesso.AutenticarAsync("ana", "outra-coisa");

        // Distinguir os dois entregaria a lista de logins válidos a quem tentasse adivinhar.
        inexistente.Sucesso.Should().BeFalse();
        senhaErrada.Sucesso.Should().BeFalse();
        senhaErrada.Erro.Should().Be(inexistente.Erro);
    }

    [Fact]
    public async Task Autenticar_UsuarioDesativado_NaoEntra()
    {
        var usuario = await _acesso.CriarAsync("Ana", "ana", "SenhaFicticia#2026", PerfilAcesso.Recepcao);
        await CriarGerenteAsync();
        await _acesso.AtualizarAsync(
            usuario.Id, "Ana", PerfilAcesso.Recepcao, null,
            Permissao.Nenhuma, Permissao.Nenhuma, ativo: false);

        var r = await _acesso.AutenticarAsync("ana", "SenhaFicticia#2026");

        r.Sucesso.Should().BeFalse();
    }

    [Fact]
    public async Task Autenticar_CincoErrosSeguidos_TravamOLogin()
    {
        await _acesso.CriarAsync("Ana", "ana", "SenhaFicticia#2026", PerfilAcesso.Recepcao);
        var agora = new DateTime(2026, 8, 3, 9, 0, 0);

        for (var i = 0; i < AcessoService.TentativasAteTravar; i++)
            await _acesso.AutenticarAsync("ana", "errada", agora);

        // Agora nem a senha CERTA entra: é o travamento, não a senha.
        var comSenhaCerta = await _acesso.AutenticarAsync("ana", "SenhaFicticia#2026", agora);
        comSenhaCerta.Sucesso.Should().BeFalse();
        comSenhaCerta.Erro.Should().Contain("tentativas");
    }

    [Fact]
    public async Task Autenticar_DepoisDoTravamentoExpirar_VoltaAEntrar()
    {
        await _acesso.CriarAsync("Ana", "ana", "SenhaFicticia#2026", PerfilAcesso.Recepcao);
        var agora = new DateTime(2026, 8, 3, 9, 0, 0);

        for (var i = 0; i < AcessoService.TentativasAteTravar; i++)
            await _acesso.AutenticarAsync("ana", "errada", agora);

        var depois = agora.Add(AcessoService.DuracaoDoTravamento).AddMinutes(1);
        var r = await _acesso.AutenticarAsync("ana", "SenhaFicticia#2026", depois);

        r.Sucesso.Should().BeTrue();
    }

    [Fact]
    public async Task Autenticar_AcertoZeraAsTentativas()
    {
        await _acesso.CriarAsync("Ana", "ana", "SenhaFicticia#2026", PerfilAcesso.Recepcao);

        await _acesso.AutenticarAsync("ana", "errada");
        await _acesso.AutenticarAsync("ana", "SenhaFicticia#2026");

        var usuario = await _repo.ObterUsuarioPorLoginAsync("ana");
        usuario!.TentativasFalhas.Should().Be(0);
    }

    // ===== Troca de senha =====

    [Fact]
    public async Task TrocarSenha_ExigeASenhaAtual()
    {
        var usuario = await _acesso.CriarAsync("Ana", "ana", "SenhaFicticia#2026", PerfilAcesso.Recepcao);

        var acao = () => _acesso.TrocarSenhaAsync(usuario.Id, "chute", "novasenha1");

        await acao.Should().ThrowAsync<InvalidOperationException>();
    }

    [Fact]
    public async Task DefinirSenha_ProvisoriaObrigaATrocarNoProximoAcesso()
    {
        var usuario = await _acesso.CriarAsync("Ana", "ana", "SenhaFicticia#2026", PerfilAcesso.Recepcao);

        await _acesso.DefinirSenhaAsync(usuario.Id, "SenhaTemporaria#2026", deveTrocar: true);

        var r = await _acesso.AutenticarAsync("ana", "SenhaTemporaria#2026");
        r.Sucesso.Should().BeTrue();
        r.Usuario!.DeveTrocarSenha.Should().BeTrue();
    }

    // ===== Exclusão =====

    [Fact]
    public async Task Excluir_UsuarioQueJaEntrou_EhRecusado()
    {
        await CriarGerenteAsync();
        var usuario = await _acesso.CriarAsync("Ana", "ana", "SenhaFicticia#2026", PerfilAcesso.Recepcao);
        await _acesso.AutenticarAsync("ana", "SenhaFicticia#2026");

        var acao = () => _acesso.ExcluirAsync(usuario.Id);

        // Excluir apagaria o nome que a auditoria gravou nas ações antigas.
        await acao.Should().ThrowAsync<InvalidOperationException>()
            .WithMessage("*desative*");
    }

    [Fact]
    public async Task Excluir_UsuarioQueNuncaEntrou_Funciona()
    {
        await CriarGerenteAsync();
        var usuario = await _acesso.CriarAsync("Ana", "ana", "SenhaFicticia#2026", PerfilAcesso.Recepcao);

        await _acesso.ExcluirAsync(usuario.Id);

        (await _acesso.ObterAsync(usuario.Id)).Should().BeNull();
    }

    [Fact]
    public async Task ExisteUsuarioAtivo_BaseVazia_EhFalso()
    {
        // É o que decide se a abertura pede login ou oferece o primeiro acesso.
        (await _acesso.ExisteUsuarioAtivoAsync()).Should().BeFalse();

        await CriarGerenteAsync();

        (await _acesso.ExisteUsuarioAtivoAsync()).Should().BeTrue();
    }

    public void Dispose()
    {
        _db.Dispose();
        _conn.Dispose();
        GC.SuppressFinalize(this);
    }
}

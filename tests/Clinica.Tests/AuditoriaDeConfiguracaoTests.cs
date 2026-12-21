using Clinica.Application.Modelos;
using Clinica.Application.Servicos;
using Clinica.Domain;
using Clinica.Domain.Entities;
using Clinica.Infrastructure;
using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Clinica.Tests;

/// <summary>
/// G5-A1 (homologação de 11/12/2026): ~20 gravações de Configurações numa noite e nenhuma
/// linha na Auditoria. Quem troca a chave Pix, a razão social ou desliga o backup tem de
/// aparecer, com o antes e o depois, e o segredo nunca vai para a trilha. Dados fictícios.
/// </summary>
public class AuditoriaDeConfiguracaoTests : IDisposable
{
    private readonly SqliteConnection _conn;
    private readonly ClinicaDbContext _db;
    private readonly ClinicaRepositorio _repo;
    private readonly ParametrosService _parametros;

    public AuditoriaDeConfiguracaoTests()
    {
        _conn = new SqliteConnection("DataSource=:memory:");
        _conn.Open();
        _db = new ClinicaDbContext(new DbContextOptionsBuilder<ClinicaDbContext>().UseSqlite(_conn).Options);
        _db.Database.EnsureCreated();
        _repo = new ClinicaRepositorio(_db);
        _parametros = new ParametrosService(_repo);
    }

    public void Dispose()
    {
        _db.Dispose();
        _conn.Dispose();
    }

    private static IDisposable Gerente()
        => SessaoUsuario.UsarNesteFluxo(SessaoUsuario.Fotografar(new UsuarioSistema
        {
            Id = 7, Login = "hml.gerente", Nome = "Gerente Fictícia", Perfil = PerfilAcesso.Gerente, Ativo = true
        }));

    private Task<List<EventoAuditoria>> TrilhaAsync()
        => _db.Auditoria.AsNoTracking().Where(e => e.Acao == AuditoriaDeConfiguracao.Acao)
            .OrderBy(e => e.Id).ToListAsync();

    [Fact]
    public async Task Mudar_configuracao_deixa_quem_antes_e_depois_no_mesmo_salvar()
    {
        using var _ = Gerente();
        await _parametros.SalvarIntervaloBackupAsync(1);
        await _parametros.SalvarIntervaloBackupAsync(7);

        var trilha = await TrilhaAsync();
        trilha.Should().HaveCount(2);
        trilha[1].Operador.Should().Be("hml.gerente");
        trilha[1].Detalhe.Should().Be("Intervalo do backup (dias): \"1\" → \"7\"");

        // Regravar o mesmo valor não é mudança.
        await _parametros.SalvarIntervaloBackupAsync(7);
        (await TrilhaAsync()).Should().HaveCount(2);
    }

    [Fact]
    public async Task Dados_da_clinica_dizem_so_o_campo_que_mudou()
    {
        using var _ = Gerente();
        await _parametros.SalvarPrestadorAsync(new DadosPrestador { RazaoSocial = "Clínica Fictícia Ltda", Cnpj = "11222333000181" });
        await _parametros.SalvarPrestadorAsync(new DadosPrestador { RazaoSocial = "Clínica Fictícia Ltda", Cnpj = "11444777000161" });

        var ultima = (await TrilhaAsync()).Last();
        ultima.Detalhe.Should().StartWith("Dados da clínica:")
            .And.Contain("\"11222333000181\" → \"11444777000161\"")
            .And.NotContain("Clínica Fictícia Ltda", "o que não mudou não vai para a linha");
    }

    [Fact]
    public async Task Segredo_aparece_como_trocado_sem_o_valor()
    {
        using var _ = Gerente();
        await _parametros.SalvarCredenciaisArmazenamentoAsync("https://s3.ficticio.test", "br", "balde", "chave-ficticia", "segredo-ficticio-123");

        var trilha = await TrilhaAsync();
        trilha.Should().Contain(e => e.Detalhe!.StartsWith("Armazenamento: segredo: trocado"));
        trilha.Should().NotContain(e => e.Detalhe!.Contains("segredo-ficticio-123") || e.Detalhe!.Contains("chave-ficticia"));
    }

    [Fact]
    public async Task O_que_o_sistema_grava_sozinho_nao_polui_a_trilha()
    {
        using var _ = Gerente();
        await _parametros.SalvarUltimoBackupAsync(new DateTime(2026, 12, 11, 3, 0, 0));
        await _parametros.ConfirmarNumeroLoteTissAsync(41);

        (await TrilhaAsync()).Should().BeEmpty();
    }

    [Fact]
    public void A_regra_ignora_valor_igual_e_chave_com_trilha_propria()
    {
        AuditoriaDeConfiguracao.Descrever("BackupPasta", "C:\\b", "C:\\b").Should().BeNull();
        AuditoriaDeConfiguracao.Descrever(PoliticaConclusaoService.Chave, "{}", "{\"Automatica\":true}").Should().BeNull();
        AuditoriaDeConfiguracao.Descrever(PautaDaDirecaoService.Chave, "[]", "[{}]").Should().BeNull();
        AuditoriaDeConfiguracao.Descrever("TissLogin:AMIL", "", "x").Should().BeNull();
        AuditoriaDeConfiguracao.Descrever("BackupPasta", null, "C:\\b").Should().Be("Pasta do backup: (vazio) → \"C:\\b\"");
    }

    // ===== Configurações › Clínica em duas abas e campos obrigatórios (G4-A1, G1-A3, G1-A4) =====

    private static DadosDaClinica Dados(string? razao = "Clínica Fictícia Ltda", string? email = null,
        string? endereco = null, string? telefone = null)
        => new(razao, null, null, null, endereco, telefone, email, null, null, null, null);

    [Fact]
    public async Task A_aba_velha_nao_apaga_o_email_que_a_outra_salvou()
    {
        using var _ = Gerente();
        await _parametros.SalvarDadosDaClinicaAsync(Dados());
        var abriuA = Dados();
        var abriuB = Dados();

        await _parametros.SalvarDadosDaClinicaAsync(Dados(email: "contato@ficticia.test"), comoAbriu: abriuA);
        await _parametros.SalvarDadosDaClinicaAsync(Dados(endereco: "Rua Fictícia, 1"), comoAbriu: abriuB);

        var salvo = await _parametros.ObterPrestadorAsync();
        salvo.Email.Should().Be("contato@ficticia.test", "a aba B não mexeu no e-mail");
        salvo.Endereco.Should().Be("Rua Fictícia, 1");
    }

    [Fact]
    public async Task O_mesmo_campo_mudado_nas_duas_abas_e_recusado_sem_gravar()
    {
        using var _ = Gerente();
        await _parametros.SalvarDadosDaClinicaAsync(Dados());
        var abriu = Dados();
        await _parametros.SalvarDadosDaClinicaAsync(Dados(email: "a@ficticia.test"), comoAbriu: abriu);

        var abaB = () => _parametros.SalvarDadosDaClinicaAsync(Dados(email: "b@ficticia.test"), comoAbriu: abriu);

        await abaB.Should().ThrowAsync<InvalidOperationException>().WithMessage("*o e-mail*Nada foi gravado*");
        (await _parametros.ObterPrestadorAsync()).Email.Should().Be("a@ficticia.test");
    }

    [Theory]
    [InlineData("", null, "*razão social*")]
    [InlineData("Clínica Fictícia Ltda", "abc", "*Telefone*")]
    [InlineData("Clínica Fictícia Ltda", "1", "*Telefone*")]
    public async Task Razao_social_vazia_e_telefone_sem_numero_sao_recusados(string razao, string? telefone, string mensagem)
    {
        using var _ = Gerente();
        await _parametros.SalvarDadosDaClinicaAsync(Dados());

        var salvar = () => _parametros.SalvarDadosDaClinicaAsync(Dados(razao, telefone: telefone));

        await salvar.Should().ThrowAsync<InvalidOperationException>().WithMessage(mensagem);
        (await _parametros.ObterPrestadorAsync()).RazaoSocial.Should().Be("Clínica Fictícia Ltda");
    }

    [Fact]
    public async Task Telefone_com_ddd_passa()
    {
        using var _ = Gerente();
        await _parametros.SalvarDadosDaClinicaAsync(Dados(telefone: "(22) 2772-0000"));
        (await _parametros.ObterPrestadorAsync()).Telefone.Should().Be("(22) 2772-0000");
    }

    [Fact]
    public async Task Postgres_papel_da_gestao_perde_update_no_historico_e_delete_nos_anexos()
    {
        // X2-A2: o papel da gestão (aqui o de homologação) com o que o papel-gestao.sql antigo dava.
        if (!BancoDosTestes.NoPostgres) return; // privilégio só existe no Postgres
        await _db.Database.ExecuteSqlRawAsync("""
            DO $$ BEGIN IF NOT EXISTS (SELECT FROM pg_roles WHERE rolname = 'clinica-gestao-hml')
                THEN CREATE ROLE "clinica-gestao-hml" NOLOGIN; END IF; END $$;
            GRANT SELECT, INSERT, UPDATE, DELETE ON "VersoesEvolucao", "VersoesAnamnese", "AnexosPaciente",
                "ArquivosAnexoPaciente", "RespostasAvaliacao", "TracosAssinatura", "ColetasRemotasTermo",
                "CertificadosA1", "Pacientes" TO "clinica-gestao-hml";
            """);

        await _db.Database.ExecuteSqlRawAsync(
            Clinica.Infrastructure.Migrations.GestaoNaoReescreveHistoricoClinico.SqlDeRevogar);

        async Task<bool> Pode(string tabela, string acao)
            => await _db.Database.SqlQueryRaw<bool>(
                $"SELECT has_table_privilege('clinica-gestao-hml', 'public.\"{tabela}\"', '{acao}') AS \"Value\"").SingleAsync();

        (await Pode("VersoesEvolucao", "UPDATE")).Should().BeFalse();
        (await Pode("VersoesAnamnese", "UPDATE")).Should().BeFalse();
        foreach (var t in new[] { "AnexosPaciente", "ArquivosAnexoPaciente", "RespostasAvaliacao", "TracosAssinatura", "ColetasRemotasTermo", "CertificadosA1" })
            (await Pode(t, "DELETE")).Should().BeFalse(t);
        // O resto continua: a gestão lê e acrescenta histórico, e o cadastro comum não muda.
        (await Pode("VersoesEvolucao", "INSERT")).Should().BeTrue();
        (await Pode("AnexosPaciente", "UPDATE")).Should().BeTrue();
        (await Pode("Pacientes", "DELETE")).Should().BeTrue();
    }
}

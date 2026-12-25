using Clinica.Application.Servicos;
using Clinica.Domain;
using Clinica.Domain.Entities;
using Clinica.Infrastructure;
using Clinica.Ui.Blazor.Hospedagem;
using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Clinica.Tests;

/// <summary>
/// D26 e D27 (homologação do PR 108, caso F2.3, 19/12/2026): o profissional cancelava e via
/// Assinar no documento de OUTRO profissional. Uma regra só (<see cref="QuemCancelaODocumento"/>):
/// cancela quem emitiu, o profissional do documento ou a chefia; a recepção, só o que ela emitiu;
/// e só o profissional do documento vê Assinar. Provada nas duas barreiras: a frase que a tela
/// mostra e o serviço que recusa. Dados fictícios.
/// </summary>
public class QuemCancelaODocumentoTests : IDisposable
{
    private readonly SqliteConnection _conn;
    private readonly ClinicaDbContext _db;
    private readonly ClinicaRepositorio _repo;
    private readonly DocumentoClinicoService _clinicos;
    private readonly CentralDocumentosService _central;

    private static readonly DateOnly Dia = new(2026, 12, 19);

    private const int DaMedica = 1;
    private const int DoProfissional = 2;

    private static SessaoUsuario Sessao(int id, string login, PerfilAcesso perfil, int? profissionalId = null)
        => SessaoUsuario.Fotografar(new UsuarioSistema
            { Id = id, Nome = "Usuário Fictício", Login = login, Perfil = perfil, ProfissionalId = profissionalId });

    private static readonly SessaoUsuario Medica = Sessao(11, "hml.medica", PerfilAcesso.Profissional, DaMedica);
    private static readonly SessaoUsuario Profissional = Sessao(12, "hml.profissional", PerfilAcesso.Profissional, DoProfissional);
    private static readonly SessaoUsuario Gerente = Sessao(9, "hml.gerente", PerfilAcesso.Gerente);
    /// <summary>O médico que também é gerente geral (#235): é chefia, cancela tudo.</summary>
    private static readonly SessaoUsuario GerenteMedico = Sessao(13, "hml.diretor", PerfilAcesso.Gerente, DoProfissional);
    private static readonly SessaoUsuario Recepcao = Sessao(7, "hml.recepcao", PerfilAcesso.Recepcao);
    private static readonly SessaoUsuario Financeiro = Sessao(10, "hml.financeiro", PerfilAcesso.Financeiro);

    public QuemCancelaODocumentoTests()
    {
        _conn = new SqliteConnection("DataSource=:memory:");
        _conn.Open();
        _db = new ClinicaDbContext(new DbContextOptionsBuilder<ClinicaDbContext>().UseSqlite(_conn).Options);
        _db.Database.EnsureCreated();
        _repo = new ClinicaRepositorio(_db);
        _clinicos = new DocumentoClinicoService(_repo, new ProntuarioService(_repo), new ConsentimentoService(_repo));
        _central = new CentralDocumentosService(_repo,
            new FechamentoPdfService(_repo, new RelatorioService(_repo)), new ParametrosService(_repo));
    }

    public void Dispose()
    {
        _db.Dispose();
        _conn.Dispose();
    }

    /// <summary>O paciente e os dois profissionais, com as sessões ligadas a eles pelo id do banco.</summary>
    private async Task<(int Paciente, int DaMedica, int DoProfissional, SessaoUsuario Medica, SessaoUsuario Profissional, SessaoUsuario GerenteMedico)> CadastroAsync()
    {
        var paciente = new Paciente { Nome = "Paciente Fictício", Convenio = Convenio.UnimedIntercambio };
        var dra = new Profissional { Nome = "Dra. Fictícia", RegistroConselho = "CRM-SP 000000" };
        var dr = new Profissional { Nome = "Dr. Fictício", RegistroConselho = "CRM-SP 000001" };
        _db.Pacientes.Add(paciente);
        _db.Profissionais.AddRange(dra, dr);
        await _db.SaveChangesAsync();
        return (paciente.Id, dra.Id, dr.Id,
            Sessao(11, "hml.medica", PerfilAcesso.Profissional, dra.Id),
            Sessao(12, "hml.profissional", PerfilAcesso.Profissional, dr.Id),
            Sessao(13, "hml.diretor", PerfilAcesso.Gerente, dr.Id));
    }

    private async Task<DocumentoClinico> DeclaracaoAsync(int paciente, int profissional, string emitidaPor)
        => await _clinicos.EmitirAsync(new DocumentoClinico
        {
            Tipo = TipoDocumentoClinico.Comparecimento,
            PacienteId = paciente,
            ProfissionalId = profissional,
            Data = Dia,
            HoraChegada = new TimeOnly(9, 0),
            HoraSaida = new TimeOnly(9, 40)
        }, operador: emitidaPor);

    [Fact]
    public void Cancela_quem_emitiu_o_profissional_do_documento_ou_a_chefia()
    {
        // O documento da Dra. (profissional 1), emitido por ela.
        QuemCancelaODocumento.Recusa(Medica, "hml.medica", DaMedica, false, null).Should().BeNull();
        QuemCancelaODocumento.Recusa(Medica, "HML.Medica ", null, false, null).Should().BeNull("login sem caixa");
        QuemCancelaODocumento.Recusa(Profissional, "hml.medica", DaMedica, false, null)
            .Should().Be(QuemCancelaODocumento.EmitidoPorOutraPessoa, "o documento é de outro profissional");

        // Emitido pelo gerente em nome da Dra.: é dela também.
        QuemCancelaODocumento.Recusa(Medica, "hml.gerente", DaMedica, false, null).Should().BeNull();
        QuemCancelaODocumento.Recusa(Profissional, "hml.gerente", DaMedica, false, null)
            .Should().Be(QuemCancelaODocumento.EmitidoPorOutraPessoa);

        // Sem autor gravado nem profissional: não há como dizer que é dele.
        QuemCancelaODocumento.Recusa(Profissional, null, null, false, null)
            .Should().Be(QuemCancelaODocumento.EmitidoPorOutraPessoa);
        QuemCancelaODocumento.Recusa(Sessao(14, "hml.psicologia", PerfilAcesso.Psicologia), "hml.medica", null, false, null)
            .Should().Be(QuemCancelaODocumento.EmitidoPorOutraPessoa, "acesso sem vínculo não casa com documento sem profissional");
        QuemCancelaODocumento.Recusa(Financeiro, "hml.medica", DaMedica, false, null)
            .Should().Be(QuemCancelaODocumento.EmitidoPorOutraPessoa);

        // A chefia cancela tudo — inclusive o médico que também é gerente geral, no documento de outro.
        QuemCancelaODocumento.Recusa(Gerente, "hml.medica", DaMedica, true, 11).Should().BeNull();
        QuemCancelaODocumento.Recusa(GerenteMedico, "hml.medica", DaMedica, true, 11).Should().BeNull();

        // Sem login (testes, tablet) quem decide é o bit.
        QuemCancelaODocumento.Recusa(new SessaoUsuario(), "hml.medica", DaMedica, false, null).Should().BeNull();
    }

    [Fact]
    public void A_recepcao_continua_cancelando_so_o_que_emitiu()
    {
        QuemCancelaODocumento.Recusa(Recepcao, "hml.recepcao", DaMedica, false, null).Should().BeNull();
        QuemCancelaODocumento.Recusa(Recepcao, "hml.medica", DaMedica, false, null)
            .Should().Be(PapeisDaRecepcao.EmitidoPorOutraPessoa, "a frase da recepção não muda");
        QuemCancelaODocumento.Recusa(Recepcao, "hml.recepcao", DaMedica, true, 11)
            .Should().Be(PapeisDaRecepcao.AssinadoPorOutraPessoa);
    }

    [Fact]
    public void So_o_profissional_do_documento_ve_Assinar()
    {
        QuemCancelaODocumento.Assina(Medica, DaMedica).Should().BeTrue();
        QuemCancelaODocumento.Assina(Profissional, DaMedica).Should().BeFalse();
        QuemCancelaODocumento.Assina(GerenteMedico, DoProfissional).Should().BeTrue("o documento é dele");
        QuemCancelaODocumento.Assina(GerenteMedico, DaMedica).Should().BeFalse("a chefia cancela, mas não assina por outro");
        QuemCancelaODocumento.Assina(Gerente, DaMedica).Should().BeFalse();
        QuemCancelaODocumento.Assina(Gerente, null).Should().BeFalse("sem vínculo não casa com documento sem profissional");
        QuemCancelaODocumento.Assina(new SessaoUsuario(), null).Should().BeFalse();
    }

    /// <summary>
    /// D173: o menu do aplicativo Windows (<c>DocumentoNaTela</c>) lê estas duas perguntas, e
    /// não só o bit do tipo — o "⋯" oferecia Assinar e Cancelar no documento de outro profissional.
    /// </summary>
    [Fact]
    public void O_menu_oferece_Cancelar_e_Assinar_pela_mesma_regra_do_servico()
    {
        const TipoDocumentoClinico Receita = TipoDocumentoClinico.Receita;

        // O profissional, na receita da Dra. emitida por ela: tem o bit, mas o documento não é dele.
        QuemCancelaODocumento.OfereceCancelar(Profissional, Receita, false, "hml.medica", DaMedica, false, null)
            .Should().BeFalse("o documento é de outro profissional");
        QuemCancelaODocumento.OfereceAssinar(Profissional, Receita, false, false, DaMedica)
            .Should().BeFalse("só o profissional do documento assina");

        // A própria Dra.
        QuemCancelaODocumento.OfereceCancelar(Medica, Receita, false, "hml.medica", DaMedica, false, null).Should().BeTrue();
        QuemCancelaODocumento.OfereceAssinar(Medica, Receita, false, false, DaMedica).Should().BeTrue();

        // A chefia cancela, mas não assina por outro.
        QuemCancelaODocumento.OfereceCancelar(Gerente, Receita, false, "hml.medica", DaMedica, true, 11).Should().BeTrue();
        QuemCancelaODocumento.OfereceAssinar(Gerente, Receita, false, false, DaMedica).Should().BeFalse();

        // O estado continua valendo: cancelado não se cancela nem se assina; assinado não se reassina.
        QuemCancelaODocumento.OfereceCancelar(Medica, Receita, true, "hml.medica", DaMedica, false, null).Should().BeFalse();
        QuemCancelaODocumento.OfereceAssinar(Medica, Receita, false, true, DaMedica).Should().BeFalse();

        // E o bit do tipo também: a recepção não tem Prescrever, então não cancela a receita que emitiu.
        QuemCancelaODocumento.OfereceCancelar(Recepcao, Receita, false, "hml.recepcao", DaMedica, false, null).Should().BeFalse();
        QuemCancelaODocumento.OfereceCancelar(Recepcao, TipoDocumentoClinico.Comparecimento, false, "hml.recepcao", DaMedica, false, null)
            .Should().BeTrue("a declaração que ela emitiu");

        // D178: a psicóloga emite a declaração, então cancela a que emitiu — e não a de outra pessoa.
        var psicologa = Sessao(14, "hml.psicologia", PerfilAcesso.Psicologia, 3);
        QuemCancelaODocumento.OfereceCancelar(psicologa, TipoDocumentoClinico.Comparecimento, false, "hml.psicologia", 3, false, null)
            .Should().BeTrue("a declaração que ela emitiu");
        QuemCancelaODocumento.OfereceCancelar(psicologa, TipoDocumentoClinico.Comparecimento, false, "hml.recepcao", DaMedica, false, null)
            .Should().BeFalse("o documento é de outro profissional");
    }

    [Fact]
    public async Task O_servico_recusa_o_profissional_no_documento_de_outro_e_a_chefia_cancela_com_motivo()
    {
        var c = await CadastroAsync();
        var daMedica = await DeclaracaoAsync(c.Paciente, c.DaMedica, "hml.medica");
        var emNomeDela = await DeclaracaoAsync(c.Paciente, c.DaMedica, "hml.gerente");
        var doProfissional = await DeclaracaoAsync(c.Paciente, c.DoProfissional, "hml.profissional");

        using (SessaoUsuario.UsarNesteFluxo(c.Profissional))
        {
            var aoCancelar = () => _clinicos.CancelarAsync(daMedica.Id, "teste fictício", "hml.profissional");
            (await aoCancelar.Should().ThrowAsync<InvalidOperationException>())
                .WithMessage(QuemCancelaODocumento.EmitidoPorOutraPessoa);
            await _clinicos.CancelarAsync(doProfissional.Id, "teste fictício", "hml.profissional");
        }
        (await _repo.ObterDocumentoAsync(daMedica.Id))!.Cancelado.Should().BeFalse("a recusa não grava nada");
        (await _repo.ObterDocumentoAsync(doProfissional.Id))!.Cancelado.Should().BeTrue("o profissional cancela o que é dele");

        using (SessaoUsuario.UsarNesteFluxo(c.Medica))
            await _clinicos.CancelarAsync(emNomeDela.Id, "teste fictício", "hml.medica");
        (await _repo.ObterDocumentoAsync(emNomeDela.Id))!.Cancelado.Should().BeTrue("o gerente emitiu em nome dela");

        using (SessaoUsuario.UsarNesteFluxo(c.GerenteMedico))
            await _clinicos.CancelarAsync(daMedica.Id, "Emitido no paciente errado", "hml.diretor");
        var cancelado = (await _repo.ObterDocumentoAsync(daMedica.Id))!;
        cancelado.Cancelado.Should().BeTrue("a chefia cancela o documento de outro profissional");
        cancelado.MotivoCancelamento.Should().Be("Emitido no paciente errado");
        _db.Auditoria.Any(e => e.Acao == "DocumentoClinicoCancelado" && e.Operador == "hml.diretor").Should().BeTrue();
    }

    private Task<DocumentoClinico> LaudoAsync(int paciente, int profissional, string emitidoPor)
        => _clinicos.EmitirAsync(LaudoNovo(paciente, profissional, "Texto fictício da primeira versão."), emitidoPor);

    private static DocumentoClinico LaudoNovo(int paciente, int profissional, string corpo) => new()
    {
        Tipo = TipoDocumentoClinico.LaudoMedico,
        PacienteId = paciente,
        ProfissionalId = profissional,
        Data = Dia,
        Titulo = "Laudo fictício",
        Corpo = corpo
    };

    /// <summary>
    /// D172: a nova versão CANCELA o anterior ("Substituído pela nova versão"), então só a
    /// emite quem pode cancelá-lo. A recusa não gasta número nem cancela o anterior.
    /// </summary>
    [Fact]
    public async Task A_nova_versao_segue_a_regra_de_quem_cancela()
    {
        var c = await CadastroAsync();
        var daMedica = await LaudoAsync(c.Paciente, c.DaMedica, "hml.medica");
        var antes = _db.DocumentosClinicos.Count();

        using (SessaoUsuario.UsarNesteFluxo(c.Profissional))
        {
            var deOutro = () => _clinicos.EmitirNovaVersaoAsync(
                daMedica.Id, LaudoNovo(c.Paciente, c.DoProfissional, "Texto fictício alterado."), "hml.profissional");
            (await deOutro.Should().ThrowAsync<InvalidOperationException>())
                .WithMessage(QuemCancelaODocumento.EmitidoPorOutraPessoa);
        }
        _db.ChangeTracker.Clear();
        (await _repo.ObterDocumentoAsync(daMedica.Id))!.Cancelado.Should().BeFalse("a recusa não cancela o anterior");
        _db.DocumentosClinicos.Count().Should().Be(antes, "a recusa não gasta número");

        // O autor substitui o seu.
        DocumentoClinico daAutora;
        using (SessaoUsuario.UsarNesteFluxo(c.Medica))
            daAutora = await _clinicos.EmitirNovaVersaoAsync(
                daMedica.Id, LaudoNovo(c.Paciente, c.DaMedica, "Texto fictício corrigido."), "hml.medica");
        _db.ChangeTracker.Clear();
        (await _repo.ObterDocumentoAsync(daMedica.Id))!.MotivoCancelamento.Should().Contain(daAutora.Numero);

        // A chefia substitui o de outro profissional.
        using (SessaoUsuario.UsarNesteFluxo(Gerente))
            await _clinicos.EmitirNovaVersaoAsync(
                daAutora.Id, LaudoNovo(c.Paciente, c.DaMedica, "Texto fictício da chefia."), "hml.gerente");
        _db.ChangeTracker.Clear();
        (await _repo.ObterDocumentoAsync(daAutora.Id))!.Cancelado.Should().BeTrue("a chefia substitui o de outro");
    }

    /// <summary>D172: o menu só oferece "Alterar (emitir nova versão)" a quem pode substituir.</summary>
    [Fact]
    public async Task O_menu_so_oferece_a_nova_versao_a_quem_cancela_o_laudo()
    {
        var c = await CadastroAsync();
        var laudo = DocumentoEmitido.De(await LaudoAsync(c.Paciente, c.DaMedica, "hml.medica"), "Laudo médico", Dia);

        laudo.OfereceNovaVersao(c.Profissional).Should().BeFalse("o laudo é de outro profissional");
        laudo.OfereceNovaVersao(c.Medica).Should().BeTrue();
        laudo.OfereceNovaVersao(Gerente).Should().BeTrue("a chefia substitui");
        using (SessaoUsuario.UsarNesteFluxo(c.Profissional))
            DocumentosDaRecepcaoIndisponiveis.Instancia.Atos(laudo).NovaVersao.Should().BeFalse();
        using (SessaoUsuario.UsarNesteFluxo(c.Medica))
            DocumentosDaRecepcaoIndisponiveis.Instancia.Atos(laudo).NovaVersao.Should().BeTrue();
    }

    [Fact]
    public async Task A_lista_e_os_atos_leem_a_mesma_regra()
    {
        var c = await CadastroAsync();
        var doc = await DeclaracaoAsync(c.Paciente, c.DaMedica, "hml.gerente");
        var daRecepcao = await DeclaracaoAsync(c.Paciente, c.DaMedica, "hml.recepcao");
        var folhas = await _central.EmitidasAsync(Dia, Dia);
        var folha = folhas.Single(f => f.DocumentoId == doc.Id);

        folha.ProfissionalId.Should().Be(c.DaMedica, "a linha leva o profissional para o menu decidir");
        PapeisDaRecepcao.RecusaCancelar(c.Profissional, folha).Should().Be(QuemCancelaODocumento.EmitidoPorOutraPessoa);
        PapeisDaRecepcao.RecusaCancelar(c.Medica, folha).Should().BeNull();
        PapeisDaRecepcao.RecusaCancelar(c.GerenteMedico, folha).Should().BeNull();

        var emitido = DocumentoEmitido.De(folha, Dia)!;
        emitido.CriadoPor.Should().Be("hml.gerente");
        emitido.ProfissionalId.Should().Be(c.DaMedica);
        emitido.RecusaCancelar(c.Profissional).Should().Be(QuemCancelaODocumento.EmitidoPorOutraPessoa);
        DocumentoEmitido.De(doc, "Declaração de comparecimento", Dia).ProfissionalId.Should().Be(c.DaMedica);

        // A ponte das telas sem o aplicativo responde pela mesma regra (o bit do tipo continua à parte).
        var daRecepcaoNaLista = DocumentoEmitido.De(folhas.Single(f => f.DocumentoId == daRecepcao.Id), Dia)!;
        using (SessaoUsuario.UsarNesteFluxo(Recepcao))
        {
            DocumentosDaRecepcaoIndisponiveis.Instancia.Atos(emitido).Cancelar.Should().BeFalse("a recepção não emitiu");
            DocumentosDaRecepcaoIndisponiveis.Instancia.Atos(daRecepcaoNaLista).Cancelar.Should().BeTrue();
        }
        using (SessaoUsuario.UsarNesteFluxo(Gerente))
            DocumentosDaRecepcaoIndisponiveis.Instancia.Atos(emitido).Cancelar.Should().BeTrue();
    }
}

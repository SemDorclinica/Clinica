using Clinica.Application.Servicos;
using Clinica.Domain;
using Clinica.Domain.Entities;
using Clinica.Infrastructure;
using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Clinica.Tests;

/// <summary>
/// As três regras de permissão da Recepção que o dono aprovou na Rodada 2 (12/12/2026):
/// <list type="bullet">
/// <item><b>R16-A3</b> — a recepção cancela só o papel que ela emitiu; o de outra pessoa é do gerente.</item>
/// <item><b>R17-A3</b> — a recepção vê e tira a 2ª via do orçamento que emitiu; cancelar é do gerente.</item>
/// <item><b>R7-D1 / A20</b> — a recepção só vende; catálogo e preço são do gerente e do
/// financeiro, pelo bit novo <see cref="Permissao.EditarCatalogoEPrecos"/>.</item>
/// </list>
/// Cada regra é provada nas duas barreiras: a frase que a tela mostra e o serviço que recusa.
/// </summary>
public class DecisoesDoDonoRodada2Tests : IDisposable
{
    private readonly SqliteConnection _conn;
    private readonly ClinicaDbContext _db;
    private readonly ClinicaRepositorio _repo;
    private readonly DocumentoClinicoService _clinicos;
    private readonly DocumentoFinanceiroService _financeiros;
    private readonly CentralDocumentosService _central;

    private static readonly DateOnly Dia = new(2026, 12, 12);

    private static readonly SessaoUsuario Recepcao = SessaoUsuario.Fotografar(new UsuarioSistema
        { Id = 7, Nome = "Recepção Fictícia", Login = "hml.recepcao", Perfil = PerfilAcesso.Recepcao });
    private static readonly SessaoUsuario OutraRecepcao = SessaoUsuario.Fotografar(new UsuarioSistema
        { Id = 8, Nome = "Outra Recepção Fictícia", Login = "outra.recepcao", Perfil = PerfilAcesso.Recepcao });
    private static readonly SessaoUsuario Gerente = SessaoUsuario.Fotografar(new UsuarioSistema
        { Id = 9, Nome = "Gerente Fictício", Login = "hml.gerente", Perfil = PerfilAcesso.Gerente });
    private static readonly SessaoUsuario Financeiro = SessaoUsuario.Fotografar(new UsuarioSistema
        { Id = 10, Nome = "Financeiro Fictício", Login = "hml.financeiro", Perfil = PerfilAcesso.Financeiro });
    private static readonly SessaoUsuario Medica = SessaoUsuario.Fotografar(new UsuarioSistema
        { Id = 11, Nome = "Médica Fictícia", Login = "hml.medica", Perfil = PerfilAcesso.Profissional });

    public DecisoesDoDonoRodada2Tests()
    {
        _conn = new SqliteConnection("DataSource=:memory:");
        _conn.Open();
        _db = new ClinicaDbContext(new DbContextOptionsBuilder<ClinicaDbContext>().UseSqlite(_conn).Options);
        _db.Database.EnsureCreated();
        _repo = new ClinicaRepositorio(_db);
        _clinicos = new DocumentoClinicoService(_repo, new ProntuarioService(_repo), new ConsentimentoService(_repo));
        _financeiros = new DocumentoFinanceiroService(_repo);
        _central = new CentralDocumentosService(_repo,
            new FechamentoPdfService(_repo, new RelatorioService(_repo)), new ParametrosService(_repo));
    }

    public void Dispose()
    {
        _db.Dispose();
        _conn.Dispose();
    }

    private async Task<(int Paciente, int Profissional)> CadastroAsync()
    {
        var paciente = new Paciente { Nome = "Paciente Fictício", Convenio = Convenio.UnimedIntercambio };
        var profissional = new Profissional { Nome = "Dra. Fictícia", RegistroConselho = "CRM-SP 000000" };
        _db.Pacientes.Add(paciente);
        _db.Profissionais.Add(profissional);
        await _db.SaveChangesAsync();
        return (paciente.Id, profissional.Id);
    }

    private async Task<DocumentoClinico> DeclaracaoAsync(string emitidaPor)
    {
        var (paciente, profissional) = await CadastroAsync();
        return await _clinicos.EmitirAsync(new DocumentoClinico
        {
            Tipo = TipoDocumentoClinico.Comparecimento,
            PacienteId = paciente,
            ProfissionalId = profissional,
            Data = Dia,
            HoraChegada = new TimeOnly(9, 0),
            HoraSaida = new TimeOnly(9, 40)
        }, operador: emitidaPor);
    }

    private Task<DocumentoFinanceiro> OrcamentoAsync(string emitidoPor)
        => _financeiros.EmitirAsync(new DocumentoFinanceiro
        {
            Tipo = TipoDocumentoFinanceiro.Orcamento,
            Destinatario = "Paciente Fictício",
            Data = Dia,
            Itens = [new ItemDocumentoFinanceiro { Descricao = "Pacote fictício", Quantidade = 1, ValorUnitario = 100m }]
        }, operador: emitidoPor);

    // ==================== R7-D1 / A20 — o bit novo ====================

    [Fact]
    public void O_bit_novo_e_o_31_e_ocupa_um_bit_so()
    {
        ((int)Permissao.EditarCatalogoEPrecos).Should().Be(int.MinValue,
            "é o bit de sinal do int — cabe na coluna int sem migration");
        System.Numerics.BitOperations.PopCount(unchecked((uint)(int)Permissao.EditarCatalogoEPrecos)).Should().Be(1);
        PerfisAcesso.Individuais.Should().Contain(Permissao.EditarCatalogoEPrecos);
        PerfisAcesso.Todas.HasFlag(Permissao.EditarCatalogoEPrecos).Should().BeTrue("o gerente recebe tudo");
    }

    [Fact]
    public void Gerente_e_financeiro_tem_o_bit_e_a_recepcao_nao()
    {
        PerfisAcesso.Padrao(PerfilAcesso.Gerente).HasFlag(Permissao.EditarCatalogoEPrecos).Should().BeTrue();
        PerfisAcesso.Padrao(PerfilAcesso.Financeiro).HasFlag(Permissao.EditarCatalogoEPrecos).Should().BeTrue();
        PerfisAcesso.Padrao(PerfilAcesso.Recepcao).HasFlag(Permissao.EditarCatalogoEPrecos).Should().BeFalse();
        PerfisAcesso.Padrao(PerfilAcesso.Recepcao).HasFlag(Permissao.VenderPacote).Should().BeTrue("a recepção continua vendendo");

        Recepcao.PodeAlgum(PacotesNaTela.QuemVende).Should().BeTrue();
        Recepcao.Pode(PacotesNaTela.QuemEditaCatalogo).Should().BeFalse();
        Recepcao.Pode(PrecosParticularNaTela.QuemEdita).Should().BeFalse();
        Gerente.Pode(PacotesNaTela.QuemEditaCatalogo).Should().BeTrue();
        Financeiro.Pode(PacotesNaTela.QuemEditaCatalogo).Should().BeTrue();
        Financeiro.Pode(PrecosParticularNaTela.QuemEdita).Should().BeTrue();
    }

    [Fact]
    public void A_trilha_de_acessos_conta_o_bit_de_sinal_como_um_bit()
    {
        // (ulong)(long) estendia o sinal e o bit 31 virava 33 bits: a linha da auditoria o omitia.
        var depois = new UsuarioSistema { Nome = "X", Perfil = PerfilAcesso.Recepcao, PermissoesExtras = Permissao.EditarCatalogoEPrecos };
        var antes = ("X", PerfilAcesso.Recepcao, PerfisAcesso.Padrao(PerfilAcesso.Recepcao), true);
        AcessoService.Mudancas(antes, depois).Should().Contain(PerfisAcesso.Rotular(Permissao.EditarCatalogoEPrecos));
    }

    [Fact]
    public void O_rotulo_da_venda_nao_promete_mais_o_preco()
    {
        PerfisAcesso.Rotular(Permissao.VenderPacote).Should().NotContainEquivalentOf("preço");
        PerfisAcesso.Rotular(Permissao.EditarCatalogoEPrecos).Should().Contain("catálogo").And.Contain("preços");
        PerfisAcesso.Assunto(Permissao.EditarCatalogoEPrecos).Should().Be("Financeiro");
    }

    [Fact]
    public async Task O_servico_recusa_a_recepcao_no_catalogo_e_no_preco()
    {
        var pacotes = new PacoteService(_repo);
        var precos = new PrecoParticularService(_repo);

        using (SessaoUsuario.UsarNesteFluxo(Recepcao))
        {
            var aoSalvar = () => pacotes.SalvarCatalogoAsync(new PacoteCatalogo { Nome = "Pacote fictício", SessoesIncluidas = 5, Valor = 100m });
            (await aoSalvar.Should().ThrowAsync<InvalidOperationException>()).WithMessage("*catálogo de pacotes*");
            var aoExcluir = () => pacotes.ExcluirDoCatalogoAsync(1);
            await aoExcluir.Should().ThrowAsync<InvalidOperationException>();
            var aoPrecificar = () => precos.SalvarAsync(new PrecoParticular { ModalidadeCodigo = "ACU", Valor = 80m });
            (await aoPrecificar.Should().ThrowAsync<InvalidOperationException>()).WithMessage("*preço do particular*");
            var aoExcluirPreco = () => precos.ExcluirAsync(1);
            await aoExcluirPreco.Should().ThrowAsync<InvalidOperationException>();
        }

        using (SessaoUsuario.UsarNesteFluxo(Financeiro))
        {
            var gravado = await pacotes.SalvarCatalogoAsync(new PacoteCatalogo { Nome = "Pacote fictício", SessoesIncluidas = 5, Valor = 100m });
            gravado.Id.Should().BeGreaterThan(0, "o financeiro continua mexendo no catálogo");
        }
        using (SessaoUsuario.UsarNesteFluxo(Gerente))
        {
            var aoExcluir = () => pacotes.ExcluirDoCatalogoAsync(1);
            await aoExcluir.Should().NotThrowAsync("o gerente continua mexendo no catálogo");
        }
    }

    // ==================== R16-A3 — cancelar papel clínico ====================

    [Fact]
    public void A_recepcao_cancela_so_o_que_emitiu()
    {
        PapeisDaRecepcao.RecusaCancelarClinico(Recepcao, "hml.recepcao", false, null).Should().BeNull();
        PapeisDaRecepcao.RecusaCancelarClinico(Recepcao, "HML.Recepcao ", false, null).Should().BeNull("login sem caixa");
        PapeisDaRecepcao.RecusaCancelarClinico(Recepcao, "hml.medica", false, null)
            .Should().Be(PapeisDaRecepcao.EmitidoPorOutraPessoa);
        PapeisDaRecepcao.RecusaCancelarClinico(Recepcao, null, false, null)
            .Should().Be(PapeisDaRecepcao.EmitidoPorOutraPessoa, "sem autor gravado não há como dizer que é dela");
        PapeisDaRecepcao.RecusaCancelarClinico(Recepcao, "hml.recepcao", true, 11)
            .Should().Be(PapeisDaRecepcao.AssinadoPorOutraPessoa);

        // Quem não é recepção não muda: o gerente cancela tudo, a médica segue pelo bit do tipo.
        PapeisDaRecepcao.RecusaCancelarClinico(Gerente, "hml.medica", true, 11).Should().BeNull();
        PapeisDaRecepcao.RecusaCancelarClinico(Medica, "hml.recepcao", false, null).Should().BeNull();
        PapeisDaRecepcao.RecusaCancelarClinico(new SessaoUsuario(), "hml.medica", false, null)
            .Should().BeNull("sem login (testes, tablet) quem decide é o bit");
    }

    [Fact]
    public async Task O_servico_recusa_a_recepcao_no_papel_da_medica()
    {
        var daMedica = await DeclaracaoAsync("hml.medica");
        var daRecepcao = await DeclaracaoAsync("hml.recepcao");

        using (SessaoUsuario.UsarNesteFluxo(Recepcao))
        {
            var aoCancelar = () => _clinicos.CancelarAsync(daMedica.Id, "teste fictício", "hml.recepcao");
            (await aoCancelar.Should().ThrowAsync<InvalidOperationException>())
                .WithMessage(PapeisDaRecepcao.EmitidoPorOutraPessoa);
            await _clinicos.CancelarAsync(daRecepcao.Id, "teste fictício", "hml.recepcao");
        }
        using (SessaoUsuario.UsarNesteFluxo(OutraRecepcao))
        {
            (await _repo.ObterDocumentoAsync(daMedica.Id))!.Cancelado.Should().BeFalse();
        }
        using (SessaoUsuario.UsarNesteFluxo(Gerente))
            await _clinicos.CancelarAsync(daMedica.Id, "teste fictício", "hml.gerente");

        (await _repo.ObterDocumentoAsync(daMedica.Id))!.Cancelado.Should().BeTrue("o gerente cancela o papel da médica");
        (await _repo.ObterDocumentoAsync(daRecepcao.Id))!.Cancelado.Should().BeTrue("a recepção cancela o que emitiu");
    }

    [Fact]
    public async Task A_lista_leva_quem_assinou_para_o_menu_decidir()
    {
        var doc = await DeclaracaoAsync("hml.medica");
        var folha = (await _central.EmitidasAsync(Dia, Dia)).Single(f => f.DocumentoId == doc.Id);

        folha.CriadoPor.Should().Be("hml.medica");
        PapeisDaRecepcao.RecusaCancelar(Recepcao, folha).Should().Be(PapeisDaRecepcao.EmitidoPorOutraPessoa);
        PapeisDaRecepcao.RecusaCancelar(Gerente, folha).Should().BeNull();
        PapeisDaRecepcao.RecusaCancelar(Recepcao, folha with { Cancelado = true })
            .Should().BeNull("papel já cancelado não oferece cancelar");
    }

    // ==================== R17-A3 — o orçamento da recepção ====================

    [Fact]
    public async Task A_recepcao_ve_o_proprio_orcamento_e_nao_o_dos_outros()
    {
        var proprio = await OrcamentoAsync("hml.recepcao");
        var deOutro = await OrcamentoAsync("hml.gerente");
        var acessos = Recepcao.Efetivas;

        var semRegra = await _central.EmitidasAsync(Dia, Dia, acessos: acessos);
        semRegra.Should().NotContain(f => f.DocumentoId == proprio.Id, "sem o login, a recepção não vê o financeiro");

        var lista = await _central.EmitidasAsync(Dia, Dia, acessos: acessos,
            orcamentosDe: PapeisDaRecepcao.OrcamentosProprios(Recepcao));
        lista.Where(f => f.Natureza == NaturezaFolha.Financeiro).Select(f => f.DocumentoId)
            .Should().Equal([proprio.Id], "só o orçamento que ela emitiu, e nenhum recibo");
        lista.Should().NotContain(f => f.DocumentoId == deOutro.Id);

        var folha = lista.Single(f => f.DocumentoId == proprio.Id);
        PapeisDaRecepcao.TiraSegundaViaDoProprio(Recepcao, folha).Should().BeTrue();
        PapeisDaRecepcao.TiraSegundaViaDoProprio(OutraRecepcao, folha).Should().BeFalse();
        PapeisDaRecepcao.RecusaCancelar(Recepcao, folha).Should().Be(PapeisDaRecepcao.OrcamentoEDoGerente);
        PapeisDaRecepcao.RecusaCancelar(Gerente, folha).Should().BeNull();
        PapeisDaRecepcao.RecusaCancelar(Financeiro, folha).Should().BeNull("o financeiro não perde o que já fazia");
    }

    [Fact]
    public void Quem_nao_orca_nao_ganha_a_lista_de_orcamentos()
    {
        PapeisDaRecepcao.OrcamentosProprios(Medica).Should().BeNull();
        PapeisDaRecepcao.OrcamentosProprios(new SessaoUsuario()).Should().BeNull();
        PapeisDaRecepcao.OrcamentosProprios(Recepcao).Should().Be("hml.recepcao");
    }

    [Fact]
    public async Task O_servico_recusa_a_recepcao_ao_cancelar_orcamento()
    {
        var orcamento = await OrcamentoAsync("hml.recepcao");
        using (SessaoUsuario.UsarNesteFluxo(Recepcao))
        {
            var aoCancelar = () => _financeiros.CancelarAsync(orcamento.Id, "teste fictício", "hml.recepcao");
            (await aoCancelar.Should().ThrowAsync<InvalidOperationException>())
                .WithMessage(PapeisDaRecepcao.OrcamentoEDoGerente);
        }
        using (SessaoUsuario.UsarNesteFluxo(Gerente))
            await _financeiros.CancelarAsync(orcamento.Id, "teste fictício", "hml.gerente");

        (await _repo.ObterDocumentoFinanceiroAsync(orcamento.Id))!.Cancelado.Should().BeTrue();
    }
}

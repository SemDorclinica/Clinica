using Clinica.Application.Servicos;
using Clinica.Domain;
using Clinica.Domain.Entities;
using Clinica.Infrastructure;
using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Clinica.Tests;

/// <summary>
/// Produção da GESTÃO (dez/2026): quantas sessões de convênio foram realizadas e quanto valem
/// pela tabela. Conta pelo atendimento com presença confirmada — a baixa da guia não entra.
///
/// O que estes testes protegem:
/// 1. A sessão REALIZADA é a unidade; a marcada para depois não é produção.
/// 2. O valor é o da TABELA; sessão sem preço conta na quantidade e fica fora do valor.
/// 3. Particular não é produção de convênio.
/// 4. Mês sem atendimento aparece com zero, não some da série.
/// </summary>
public class ProducaoPorAtendimentoTests : IDisposable
{
    private readonly SqliteConnection _conn;
    private readonly ClinicaDbContext _db;
    private readonly ClinicaRepositorio _repo;
    private readonly PrecoConvenioService _precos;
    private readonly ProducaoPorAtendimentoService _producao;
    private readonly AtendimentoService _atendimentos;

    private static readonly DateOnly Hoje = new(2025, 9, 18);

    public ProducaoPorAtendimentoTests()
    {
        _conn = new SqliteConnection("DataSource=:memory:");
        _conn.Open();
        var options = new DbContextOptionsBuilder<ClinicaDbContext>().UseSqlite(_conn).Options;
        _db = new ClinicaDbContext(options);
        _db.Database.EnsureCreated();
        _repo = new ClinicaRepositorio(_db);
        _precos = new PrecoConvenioService(_repo);
        _producao = new ProducaoPorAtendimentoService(_repo, _precos);
        _atendimentos = new AtendimentoService(_repo);
    }

    private Task CriarPrecoAsync(string convenio, decimal valor)
        => _precos.SalvarAsync(new PrecoConvenio
        {
            ConvenioCodigo = convenio,
            Tipo = TipoCodigo.Acupuntura,
            Valor = valor,
            VigenteDe = new DateOnly(2025, 1, 1)
        }, operador: "ana");

    /// <summary>Uma sessão lançada no dia; com <paramref name="realizada"/>, a presença foi confirmada.</summary>
    private async Task<Atendimento> SessaoAsync(string codigo, DateOnly dia, bool realizada = true, bool particular = false)
    {
        var paciente = new Paciente
        {
            Nome = $"Paciente {codigo} {Guid.NewGuid():N}",
            Convenio = Convenio.UnimedPadrao,
            ConvenioCodigo = codigo
        };
        await _repo.AdicionarPacienteAsync(paciente);
        await _repo.SalvarAsync();

        var at = (await _atendimentos.LancarAsync(paciente.Id, dia, ModalidadeAtendimento.AcupunturaSimples)).Atendimento;
        // O lançamento já carimba a presença; a marcada para depois precisa voltar a nula.
        at.RealizadoEm = realizada ? dia.ToDateTime(TimeOnly.MinValue) : null;
        if (particular)
        {
            at.Particular = true;
            foreach (var c in at.Codigos) c.Status = StatusCodigo.NaoAplicavel;
        }
        await _repo.SalvarAsync();
        return at;
    }

    [Fact]
    public async Task Sessao_realizada_vale_o_preco_da_tabela()
    {
        await CriarPrecoAsync("Unimed", 145m);
        await SessaoAsync("Unimed", Hoje);
        await SessaoAsync("Unimed", Hoje);

        var lidos = await _producao.LerAsync(new DateOnly(2025, 9, 1), new DateOnly(2025, 9, 30));

        lidos.Should().HaveCount(2);
        lidos.Sum(a => a.ValorTabela).Should().Be(290m);
        lidos.Should().OnlyContain(a => !a.SemPreco && a.ConvenioChave == "Unimed");
    }

    [Fact]
    public async Task Paciente_sem_codigo_de_convenio_gravado_usa_a_tabela_do_mesmo_convenio_que_o_agrupa()
    {
        // Paciente legado: só o enum (UnimedPadrao), sem ConvenioCodigo. A produção o agrupa por
        // "UnimedPadrao" (ChaveDoConvenio); o preço tem de sair da MESMA chave, não ficar "sem preço".
        await CriarPrecoAsync("UnimedPadrao", 100m);
        await SessaoAsync(null!, new DateOnly(2025, 9, 10));

        var meses = await _producao.ComparativoMensalAsync(new DateOnly(2025, 9, 18), 1);

        meses.Single().Atendimentos.Should().Be(1);
        meses.Single().SemPreco.Should().Be(0);
        meses.Single().Valor.Should().Be(100m);
    }

    [Fact]
    public async Task Sessao_marcada_para_depois_nao_e_producao()
    {
        await CriarPrecoAsync("Unimed", 145m);
        await SessaoAsync("Unimed", Hoje, realizada: false);

        var lidos = await _producao.LerAsync(new DateOnly(2025, 9, 1), new DateOnly(2025, 9, 30));

        lidos.Should().BeEmpty("sem presença confirmada a sessão ainda não aconteceu");
    }

    [Fact]
    public async Task Sessao_particular_nao_e_producao_de_convenio()
    {
        await CriarPrecoAsync("Unimed", 145m);
        await SessaoAsync("Unimed", Hoje, particular: true);

        (await _producao.LerAsync(new DateOnly(2025, 9, 1), new DateOnly(2025, 9, 30))).Should().BeEmpty();
    }

    [Fact]
    public async Task Ficha_no_convenio_particular_nao_e_producao_de_convenio_mesmo_com_guia_antiga()
    {
        // A ficha do PARTICULAR do catálogo (não gera guia) com uma guia que não está
        // NaoAplicavel — a lançada antes de a ficha mudar. Contar a sessão punha "Particular"
        // na Rentabilidade por convênio, com "sem preço na tabela" (o preço dele é outra tabela).
        var at = await SessaoAsync(ConvenioCadastro.CodigoParticular, Hoje);
        at.Codigos.Should().NotBeEmpty("sem guia o teste passaria pelo motivo errado");
        foreach (var c in at.Codigos) c.Status = StatusCodigo.Aberto;
        await _repo.SalvarAsync();

        (await _producao.LerAsync(new DateOnly(2025, 9, 1), new DateOnly(2025, 9, 30))).Should().BeEmpty();
    }

    [Fact]
    public async Task Sem_preco_na_tabela_conta_na_quantidade_e_fica_fora_do_valor()
    {
        await CriarPrecoAsync("Unimed", 145m);
        await SessaoAsync("Unimed", Hoje);
        await SessaoAsync("Amil", Hoje);   // sem tabela para a Amil

        var meses = await _producao.ComparativoMensalAsync(Hoje, 1);

        var setembro = meses.Single();
        setembro.Atendimentos.Should().Be(2, "a sessão da Amil aconteceu");
        setembro.SemPreco.Should().Be(1);
        setembro.ComPreco.Should().Be(1);
        setembro.Valor.Should().Be(145m, "sem preço não se inventa valor");
        setembro.ValorMedio.Should().Be(145m);
    }

    [Fact]
    public async Task Precos_que_faltam_dizem_convenio_e_tipo_de_guia_e_contam_cada_atendimento_uma_vez()
    {
        await CriarPrecoAsync("Unimed", 145m);
        await SessaoAsync("Unimed", Hoje);                // tem preço: não falta nada
        await SessaoAsync("Amil", Hoje.AddDays(-3));
        await SessaoAsync("Amil", Hoje);                  // a mais recente
        await SessaoAsync("Amil", Hoje, realizada: false); // marcada para depois não é atendimento

        var faltam = await _producao.PrecosQueFaltamAsync(new DateOnly(2025, 9, 1), new DateOnly(2025, 9, 30));

        var amil = faltam.Should().ContainSingle().Subject;
        amil.ConvenioCodigo.Should().Be("Amil");
        amil.Tipo.Should().Be(TipoCodigo.Acupuntura);
        amil.Especialidade.Should().BeNull("a especialidade só distingue a consulta");
        amil.Atendimentos.Should().Be(2, "a sessão com 1º e 2º código conta uma vez, e a não realizada não conta");
        amil.UltimoAtendimento.Should().Be(Hoje);
        amil.Descricao.Should().Be("Acupuntura");
    }

    [Fact]
    public void Precos_que_faltam_vem_do_que_mais_aparece_para_o_que_menos()
    {
        AtendimentoDeConvenio At(string conv, TipoCodigo tipo, Especialidade? esp = null) =>
            new(1, Hoje, conv, [1], 0m, true, false) { TiposSemPreco = [(tipo, esp)] };

        var faltam = ProducaoPorAtendimentoService.PrecosQueFaltam(
        [
            At("Petrobras", TipoCodigo.ConsultaEspecialidade, Especialidade.Geriatria),
            At("Amil", TipoCodigo.Consulta),
            At("Amil", TipoCodigo.Consulta),
            At("Petrobras", TipoCodigo.ConsultaEspecialidade, Especialidade.Psiquiatria),
        ]);

        faltam.Select(f => (f.ConvenioCodigo, f.Atendimentos)).Should().Equal(
            ("Amil", 2), ("Petrobras", 1), ("Petrobras", 1));
        faltam.Skip(1).Select(f => f.Especialidade).Should().BeEquivalentTo(
            new Especialidade?[] { Especialidade.Geriatria, Especialidade.Psiquiatria },
            "na consulta a especialidade separa as linhas: o preço pode ser por especialidade");
    }

    [Fact]
    public async Task Comparativo_traz_os_meses_sem_atendimento_com_zero()
    {
        await CriarPrecoAsync("Unimed", 145m);
        await SessaoAsync("Unimed", new DateOnly(2025, 7, 10));
        await SessaoAsync("Unimed", new DateOnly(2025, 9, 3));

        var meses = await _producao.ComparativoMensalAsync(Hoje, 3);

        meses.Select(m => (m.Ano, m.Mes)).Should().Equal((2025, 7), (2025, 8), (2025, 9));
        meses[0].Valor.Should().Be(145m);
        meses[1].Atendimentos.Should().Be(0, "agosto existe na série, só não teve sessão");
        meses[1].ValorMedio.Should().BeNull("média sobre nenhum atendimento com preço é invenção");
        meses[2].Atendimentos.Should().Be(1);
    }

    [Fact]
    public async Task Estornado_nao_conta()
    {
        await CriarPrecoAsync("Unimed", 145m);
        var at = await SessaoAsync("Unimed", Hoje);
        at.EstornadoEm = DateTime.Now;
        at.MotivoEstorno = "lançado por engano";
        await _repo.SalvarAsync();

        (await _producao.ComparativoMensalAsync(Hoje, 1)).Single().Atendimentos.Should().Be(0);
    }

    public void Dispose()
    {
        _db.Dispose();
        _conn.Dispose();
    }
}

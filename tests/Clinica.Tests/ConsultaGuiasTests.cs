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

public class ConsultaGuiasTests : IDisposable
{
    private readonly SqliteConnection _conn;
    private readonly ClinicaDbContext _db;
    private readonly ClinicaRepositorio _repo;
    private static readonly System.Globalization.CultureInfo PtBr = System.Globalization.CultureInfo.GetCultureInfo("pt-BR");

    public ConsultaGuiasTests()
    {
        _conn = new SqliteConnection("DataSource=:memory:");
        _conn.Open();
        var options = new DbContextOptionsBuilder<ClinicaDbContext>().UseSqlite(_conn).Options;
        _db = new ClinicaDbContext(options);
        _db.Database.EnsureCreated();
        _repo = new ClinicaRepositorio(_db);
    }

    private async Task SemearAsync()
    {
        var maria = new Paciente { Nome = "Maria Silva", Documento = "52998224725", Convenio = Convenio.UnimedIntercambio, Sexo = Sexo.Feminino };
        var joao = new Paciente { Nome = "João Souza", Convenio = Convenio.Amil, Sexo = Sexo.Masculino };
        _db.AddRange(maria, joao);
        await _db.SaveChangesAsync();

        var atServ = new AtendimentoService(_repo);
        var rMaria = await atServ.LancarAsync(maria.Id, new DateOnly(2026, 7, 10), ModalidadeAtendimento.AcupunturaComEletro);
        await atServ.LancarAsync(joao.Id, new DateOnly(2026, 7, 12), ModalidadeAtendimento.AcupunturaSimples);

        // Baixa em uma guia da Maria (para filtrar por status Baixado).
        await new FaturamentoService(_repo).DarBaixaAsync(rMaria.Atendimento.Codigos.First().Id, new DateOnly(2026, 7, 11), "90777", "sec", null);
    }

    [Fact] // R8-A4 (homologação 11/12/2026): nenhuma tela mostrava o valor nem o executante da guia.
    public async Task Consulta_traz_o_valor_e_o_profissional_da_guia_conferida()
    {
        await SemearAsync();
        var guia = await _db.Codigos.Include(c => c.Atendimento!).ThenInclude(a => a.Paciente!)
            .FirstAsync(c => c.Atendimento!.Paciente!.Nome == "Maria Silva");
        guia.GuiaAns = new GuiaTissConsulta
        {
            RegistroAns = "422631", NumeroCarteira = "00000000000000000", NomeBeneficiario = "Maria Silva",
            CodigoPrestadorNaOperadora = "00000000000191", Cnes = "9999999", NomeProfissional = "Profissional Fictício",
            ConselhoProfissional = "06", NumeroConselho = "000000", UfConselho = "33", Cbos = "225133",
            IndicacaoAcidente = "9", RegimeAtendimento = "01", DataAtendimento = new DateOnly(2026, 7, 10),
            CodigoTabela = "22", TipoConsulta = "1", CodigoProcedimento = "10101012", ValorProcedimento = 139m,
            ConferidaPor = "hml.teste", ConferidaEm = new DateTime(2026, 7, 11, 9, 0, 0)
        };
        await _db.SaveChangesAsync();
        _db.ChangeTracker.Clear();

        var r = await _repo.ConsultarCodigosAsync(new FiltroConsultaGuias { TermoPaciente = "maria" });

        var conferida = r.Single(c => c.Id == guia.Id);
        ConsultaDeGuiasNaTela.ValorEProfissional(conferida).Should().Be($"{139m.ToString("C", PtBr)} · Profissional Fictício");
        // Guia ainda sem conferência: nada a afirmar, a tela não inventa valor.
        r.Where(c => c.Id != guia.Id).Should().OnlyContain(c => ConsultaDeGuiasNaTela.ValorEProfissional(c) == null);
    }

    [Theory]
    [InlineData(0, "Dra. Fictícia", "Dra. Fictícia")]
    [InlineData(80.5, " ", "80.5")]
    [InlineData(0, null, null)]
    public void Valor_e_profissional_mostra_so_o_que_a_guia_tem(double valor, string? profissional, string? esperado)
    {
        var c = new CodigoFaturamento { GuiaAns = new GuiaTissConsulta { ValorProcedimento = (decimal)valor, NomeProfissional = profissional! } };
        // "80.5" = só o valor, no formato de moeda da tela (o espaço depois do R$ varia com a ICU).
        var esperadoNaTela = esperado == "80.5" ? 80.5m.ToString("C", PtBr) : esperado;
        ConsultaDeGuiasNaTela.ValorEProfissional(c).Should().Be(esperadoNaTela);
        ConsultaDeGuiasNaTela.ValorEProfissional(new CodigoFaturamento()).Should().BeNull();
    }

    [Fact]
    public async Task Filtra_PorPaciente()
    {
        await SemearAsync();
        var r = await _repo.ConsultarCodigosAsync(new FiltroConsultaGuias { TermoPaciente = "maria" });
        r.Should().OnlyContain(c => c.Atendimento!.Paciente!.Nome == "Maria Silva");
        r.Should().NotBeEmpty();
    }

    [Fact]
    public async Task Filtra_PorStatusBaixado_ENumeroGuia()
    {
        await SemearAsync();
        var baixados = await _repo.ConsultarCodigosAsync(new FiltroConsultaGuias { Status = FiltroStatusGuia.Baixado });
        baixados.Should().OnlyContain(c => c.Baixado);

        var porGuia = await _repo.ConsultarCodigosAsync(new FiltroConsultaGuias { NumeroGuia = "90777" });
        porGuia.Should().ContainSingle().Which.NumeroGuiaReal.Should().Be("90777");
    }

    [Theory] // A42 (homologação 11/12/2026): número colado do portal/e-mail vem com espaço.
    [InlineData("90777 ")]
    [InlineData(" 90777")]
    [InlineData("\t90777  ")]
    public async Task Numero_da_guia_com_espaco_antes_ou_depois_acha_a_mesma_guia(string digitado)
    {
        await SemearAsync();
        var porGuia = await _repo.ConsultarCodigosAsync(new FiltroConsultaGuias { NumeroGuia = digitado });
        porGuia.Should().ContainSingle().Which.NumeroGuiaReal.Should().Be("90777");
    }

    [Fact]
    public async Task Filtra_PorConvenioEPeriodo()
    {
        await SemearAsync();
        var r = await _repo.ConsultarCodigosAsync(new FiltroConsultaGuias
        {
            Convenio = Convenio.Amil,
            Inicio = new DateOnly(2026, 7, 12),
            Fim = new DateOnly(2026, 7, 12)
        });
        r.Should().OnlyContain(c => c.Atendimento!.Paciente!.Convenio == Convenio.Amil);
    }

    /// <summary>
    /// Filtro por MODALIDADE (parcela 45) — "o que vem sendo feito". A Maria fez
    /// acupuntura com eletro e o João, acupuntura simples.
    /// </summary>
    [Fact]
    public async Task Filtra_PorModalidade()
    {
        await SemearAsync();

        var r = await _repo.ConsultarCodigosAsync(new FiltroConsultaGuias
        {
            Modalidade = ModalidadeAtendimento.AcupunturaComEletro
        });

        r.Should().NotBeEmpty();
        r.Should().OnlyContain(c =>
            c.Atendimento!.Modalidade == ModalidadeAtendimento.AcupunturaComEletro);
        r.Should().OnlyContain(c => c.Atendimento!.Paciente!.Nome == "Maria Silva");
    }

    /// <summary>
    /// Filtro por ESPECIALIDADE. A especialidade da GUIA vem primeiro; a do atendimento é o
    /// caminho de baixo — sem ele, guia de um atendimento com especialidade declarada
    /// ficaria de fora do filtro da própria especialidade.
    /// </summary>
    [Fact]
    public async Task Filtra_PorEspecialidade()
    {
        await SemearAsync();

        var ana = new Paciente { Nome = "Ana Lima", Convenio = Convenio.Amil, Sexo = Sexo.Feminino };
        _db.Add(ana);
        await _db.SaveChangesAsync();

        await new AtendimentoService(_repo).LancarAsync(
            ana.Id, new DateOnly(2026, 7, 15), ModalidadeAtendimento.Consulta,
            especialidadeConsulta: Especialidade.Psiquiatria);

        var r = await _repo.ConsultarCodigosAsync(new FiltroConsultaGuias
        {
            Especialidade = Especialidade.Psiquiatria
        });

        r.Should().NotBeEmpty();
        r.Should().OnlyContain(c => c.Atendimento!.Paciente!.Nome == "Ana Lima");
    }

    /// <summary>
    /// Os dois filtros novos se combinam com os antigos: a pergunta da direção é sempre
    /// "quantas consultas de psiquiatria da Amil em julho", não uma dimensão de cada vez.
    /// </summary>
    [Fact]
    public async Task Filtros_novos_combinam_com_convenio_e_periodo()
    {
        await SemearAsync();

        var r = await _repo.ConsultarCodigosAsync(new FiltroConsultaGuias
        {
            Convenio = Convenio.Amil,
            Modalidade = ModalidadeAtendimento.AcupunturaComEletro
        });

        // O João é da Amil, mas fez acupuntura SIMPLES: o cruzamento não devolve nada, e
        // é isso que separa um filtro que soma de um que intersecta.
        r.Should().BeEmpty();
    }

    // ---- D248 (homologação 23/12/2026): a coluna, o filtro e a capa dizem quem PAGA a sessão ----

    private async Task<Paciente> SemearParticularesAsync()
    {
        await SemearAsync();
        var marta = new Paciente { Nome = "Marta Plano", Convenio = Convenio.UnimedPadrao, Sexo = Sexo.Feminino };
        var rita = new Paciente { Nome = "Rita Paga", Convenio = Convenio.Personalizado, ConvenioCodigo = ConvenioCadastro.CodigoParticular, Sexo = Sexo.Feminino };
        var social = new ConvenioCadastro { Codigo = "Social", Nome = "Preço social", Familia = Convenio.Personalizado, Ativo = true, GeraGuia = false };
        var sonia = new Paciente { Nome = "Sônia Social", Convenio = Convenio.Personalizado, ConvenioCodigo = social.Codigo, Sexo = Sexo.Feminino };
        var porto = new ConvenioCadastro { Codigo = "Porto", Nome = "Porto Saúde", Familia = Convenio.Personalizado, Ativo = true };
        var paulo = new Paciente { Nome = "Paulo Porto", Convenio = Convenio.Personalizado, ConvenioCodigo = porto.Codigo, Sexo = Sexo.Masculino };
        var ivo = new Paciente { Nome = "Ivo Importado", Convenio = Convenio.Personalizado, ConvenioCodigo = ConvenioCadastro.CodigoADefinir, Sexo = Sexo.Masculino };
        _db.AddRange(ConvenioCadastro.ADefinir(), social, porto, marta, rita, sonia, paulo, ivo);
        await _db.SaveChangesAsync();

        // A mesma Marta: uma sessão pelo plano, outra que ela pagou.
        Sessao(marta, new DateOnly(2026, 7, 13), particular: false);
        Sessao(marta, new DateOnly(2026, 7, 20), particular: true);
        foreach (var p in new[] { rita, sonia, paulo, ivo }) Sessao(p, new DateOnly(2026, 7, 14), particular: false);
        await _db.SaveChangesAsync();
        _db.ChangeTracker.Clear();
        return marta;
    }

    private void Sessao(Paciente p, DateOnly dia, bool particular)
        => _db.Add(new Atendimento
        {
            PacienteId = p.Id, Data = dia, Modalidade = ModalidadeAtendimento.AcupunturaSimples, Particular = particular,
            Codigos = { new CodigoFaturamento { Tipo = TipoCodigo.Acupuntura, Ordem = OrdemCodigo.Primeiro, DataPrevistaFaturamento = dia,
                Status = particular ? StatusCodigo.NaoAplicavel : StatusCodigo.Aberto } }
        });

    private async Task<List<string>> AchadasAsync(FiltroConsultaGuias f)
        => (await _repo.ConsultarCodigosAsync(f)).Select(c => $"{c.Atendimento!.Paciente!.Nome} {c.Atendimento.Data:dd/MM}").Order().ToList();

    [Fact]
    public async Task D248_a_coluna_e_a_capa_dizem_Particular_na_sessao_particular_de_quem_tem_plano()
    {
        var marta = await SemearParticularesAsync();
        var linhas = await _repo.ConsultarCodigosAsync(new FiltroConsultaGuias { TermoPaciente = "Marta" });

        var paga = linhas.Single(c => c.Atendimento!.Particular);
        ConsultaDeGuiasNaTela.Convenio(paga).Should().Be("Particular");
        CapaFaturamentoService.ConvenioNaCapa(paga.Atendimento!).Should().Be("Particular");
        var peloPlano = linhas.Single(c => !c.Atendimento!.Particular);
        ConsultaDeGuiasNaTela.Convenio(peloPlano).Should().Be(marta.ConvenioNome);
        CapaFaturamentoService.ConvenioNaCapa(peloPlano.Atendimento!).Should().Be(marta.ConvenioNome);
    }

    [Fact]
    public async Task D248_o_filtro_Particular_traz_so_a_sessao_que_o_paciente_paga()
    {
        await SemearParticularesAsync();
        (await AchadasAsync(new FiltroConsultaGuias { Particular = true }))
            .Should().Equal("Marta Plano 20/07", "Rita Paga 14/07", "Sônia Social 14/07");
    }

    [Fact]
    public async Task D248_o_filtro_do_plano_nao_traz_a_sessao_particular_nem_a_ficha_particular()
    {
        await SemearParticularesAsync();
        (await AchadasAsync(new FiltroConsultaGuias { Convenio = Convenio.UnimedPadrao })).Should().Equal("Marta Plano 13/07");
        // A família genérica é dividida com o particular da ficha: fica só a operadora, e a ficha que ninguém definiu.
        (await AchadasAsync(new FiltroConsultaGuias { Convenio = Convenio.Personalizado }))
            .Should().Equal("Ivo Importado 14/07", "Paulo Porto 14/07");
        // Ninguém some: o que sai do plano está em Particular, e a soma das opções é a lista inteira.
        var todas = (await AchadasAsync(new FiltroConsultaGuias())).Count;
        var soma = (await AchadasAsync(new FiltroConsultaGuias { Particular = true })).Count;
        foreach (var familia in Enum.GetValues<Convenio>())
            soma += (await AchadasAsync(new FiltroConsultaGuias { Convenio = familia })).Count;
        soma.Should().Be(todas);
    }

    [Fact]
    public void D248_o_resumo_diz_o_filtro_Particular_e_o_Limpar_acende()
    {
        var f = new FiltroConsultaGuias { Particular = true };
        ConsultaDeGuiasNaTela.FiltroAtivo(f).Should().BeTrue();
        ConsultaDeGuiasNaTela.Resumo(f, 3).Should().Be("3 guias encontradas — Particular");
    }

    public void Dispose()
    {
        _db.Dispose();
        _conn.Dispose();
    }
}

using Clinica.Application.Modelos;
using Clinica.Application.Servicos;
using Clinica.Domain;
using Clinica.Domain.Entities;
using Clinica.Infrastructure;
using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Clinica.Tests;

/// <summary>#15 (17/12/2026): eletro "obtida" na previsão, TUSS da eletro vazio e avisos de preço da Petrobras.</summary>
public class EletroEPetrobrasDoConveniosTests : IDisposable
{
    private readonly SqliteConnection _conn;
    private readonly ClinicaDbContext _db;
    private readonly ParametrosService _parametros;

    public EletroEPetrobrasDoConveniosTests()
    {
        _conn = new SqliteConnection("DataSource=:memory:");
        _conn.Open();
        _db = new ClinicaDbContext(new DbContextOptionsBuilder<ClinicaDbContext>().UseSqlite(_conn).Options);
        _db.Database.EnsureCreated();
        _parametros = new ParametrosService(new ClinicaRepositorio(_db));
    }

    public void Dispose() { _db.Dispose(); _conn.Dispose(); }

    private static GuiaNaPrevisao Eletro(bool baixada, bool obtido) =>
        new(1, "UNIMED", baixada, 0m, null, null, 350m, Eletro: true, Obtido: obtido);

    [Fact]
    public void Eletro_obtida_e_nao_baixada_entra_a_apurar_e_a_sem_codigo_fica_de_fora()
    {
        var p = PrevisaoDeRecebimentoDoMes.Montar([Eletro(false, true), Eletro(false, false)], [], null);

        p.AApurarComPreco.Valor.Should().Be(350m);
        p.EletroSemSegundoCodigo.Should().Be(1);
        p.EletroContada!.Guias.Should().Be(1);
        p.Fecha.Should().BeTrue();
    }

    [Fact]
    public void Codigo_obtido_e_a_baixa_ou_o_numero_real_da_guia()
    {
        new CodigoFaturamento().CodigoObtido.Should().BeFalse();
        new CodigoFaturamento { DataBaixa = new DateOnly(2026, 12, 1) }.CodigoObtido.Should().BeTrue();
        new CodigoFaturamento { NumeroGuiaReal = "123" }.CodigoObtido.Should().BeTrue();
        new CodigoFaturamento { NumeroGuiaReal = "  " }.CodigoObtido.Should().BeFalse();
    }

    [Fact]
    public async Task Tuss_da_eletro_nasce_vazio_e_recusa_o_da_acupuntura()
    {
        (await _parametros.ObterTussDaEletroAsync()).Should().BeNull();

        var igual = () => _parametros.SalvarTussDaEletroAsync("31601014");
        await igual.Should().ThrowAsync<InvalidOperationException>();
        var curto = () => _parametros.SalvarTussDaEletroAsync("123");
        await curto.Should().ThrowAsync<InvalidOperationException>();

        await _parametros.SalvarTussDaEletroAsync("31601022");
        (await _parametros.ObterTussDaEletroAsync()).Should().Be("31601022");
        await _parametros.SalvarTussDaEletroAsync("");
        (await _parametros.ObterTussDaEletroAsync()).Should().BeNull();
    }

    [Fact]
    public async Task O_prestador_do_lote_real_nunca_leva_a_eletro_com_o_TUSS_da_acupuntura()
    {
        await _parametros.SalvarPrestadorAsync(new DadosPrestador
        {
            CodigosTuss = new() { [TipoCodigo.Acupuntura] = "31601014", [TipoCodigo.Eletroacupuntura] = "31601014" }
        });
        (await _parametros.ObterPrestadorAsync()).CodigoTuss(TipoCodigo.Eletroacupuntura).Should().BeEmpty("o lote acusa 'não configurado'");

        await _parametros.SalvarPrestadorAsync(new DadosPrestador { CodigosTuss = new() { [TipoCodigo.Eletroacupuntura] = "abc" } });
        (await _parametros.ObterPrestadorAsync()).CodigoTuss(TipoCodigo.Eletroacupuntura).Should().BeEmpty();

        await _parametros.SalvarTussDaEletroAsync("31602030");
        var prestador = await _parametros.ObterPrestadorAsync();
        prestador.CodigoTuss(TipoCodigo.Eletroacupuntura).Should().Be("31602030");
        prestador.CodigoTuss(TipoCodigo.Acupuntura).Should().NotBe("31602030");
    }

    [Fact]
    public void Petrobras_sem_preco_avisa_por_tipo_e_com_preco_nao_avisa()
    {
        var hoje = new DateOnly(2026, 12, 17);
        AvisosDePrecoDoConvenio.Montar([], hoje).Should().HaveCount(2);

        var completo = new List<PrecoConvenio>
        {
            new() { ConvenioCodigo = "Petrobras", Tipo = TipoCodigo.Acupuntura, Valor = 100m },
            new() { ConvenioCodigo = "Petrobras", Tipo = TipoCodigo.ConsultaEspecialidade, Valor = 120m }
        };
        AvisosDePrecoDoConvenio.Montar(completo, hoje).Should().BeEmpty();
    }
}

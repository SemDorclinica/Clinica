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
    public async Task Apagar_o_TUSS_da_eletro_apaga_tambem_a_copia_que_os_codigos_do_prestador_guardam()
    {
        await _parametros.SalvarTussDaEletroAsync("31601022");
        // O Salvar dos códigos TUSS grava tudo o que a tela mostra, a eletro junto.
        await _parametros.SalvarPrestadorAsync(await _parametros.ObterPrestadorAsync());
        await _parametros.SalvarTussDaEletroAsync("");
        (await _parametros.ObterPrestadorAsync()).CodigoTuss(TipoCodigo.Eletroacupuntura).Should().BeEmpty();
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
    public async Task D33_o_codigo_da_consulta_nao_vira_TUSS_da_eletro_em_nenhuma_porta()
    {
        var consulta = () => _parametros.SalvarTussDaEletroAsync("10101012");
        await consulta.Should().ThrowAsync<InvalidOperationException>().WithMessage(GuiaAnsNaBaixa.CodigoInvalidoParaEletro);
        (await _parametros.ObterTussDaEletroAsync()).Should().BeNull();

        // Pela tela de códigos do faturamento, a reserva: a autorização e o PDF leem o prestador.
        await _parametros.SalvarPrestadorAsync(new DadosPrestador { CodigosTuss = new() { [TipoCodigo.Eletroacupuntura] = "10101012" } });
        (await _parametros.ObterPrestadorAsync()).CodigoTuss(TipoCodigo.Eletroacupuntura).Should().BeEmpty();

        // O teste do conector (testar-lote --exemplo --tipo eletroacupuntura) também recusa.
        Clinica.Tiss.Conector.ComandosDoConector.ProcedimentoDaEletro("10101012", null).Recusa
            .Should().Be(GuiaAnsNaBaixa.CodigoInvalidoParaEletro);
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

    [Fact]
    public void D126_os_avisos_usam_o_nome_do_catalogo_o_mesmo_da_lista_de_convenios()
    {
        // F5.4: o catálogo chama a operadora de "Petrobras"; os avisos diziam "Saúde Petrobras".
        Clinica.Domain.Regras.CatalogoConvenios.Atualizar(
            [new Clinica.Domain.Regras.EntradaConvenio("Petrobras", "Petrobras", Convenio.Petrobras, true)]);
        try
        {
            var avisos = AvisosDePrecoDoConvenio.Montar([], new DateOnly(2026, 12, 17));
            avisos.Should().HaveCount(2).And.OnlyContain(a => a.StartsWith("Petrobras · "));
            avisos.Should().NotContain(a => a.Contains("Saúde Petrobras"));
        }
        finally { Clinica.Domain.Regras.CatalogoConvenios.Atualizar([]); }
    }
}

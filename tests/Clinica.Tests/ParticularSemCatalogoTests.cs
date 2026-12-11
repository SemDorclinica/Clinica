using Clinica.Application.Servicos;
using Clinica.Domain;
using Clinica.Domain.Entities;
using Clinica.Domain.Regras;
using Clinica.Infrastructure;
using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Clinica.Tests;

/// <summary>
/// Homologação 11/12/2026, R8-B1 (Clínico) e R34-A1 (Recepção): paciente PARTICULAR atendido no
/// posto gerou guia "Unimed Costa do Sol (Padrão)" "A faturar". O posto não carregava o catálogo
/// de convênios, e com o cache vazio o código "Particular" caía no palpite "gera guia".
/// </summary>
public class ParticularSemCatalogoTests : IDisposable
{
    private readonly SqliteConnection _conn;
    private readonly ClinicaDbContext _db;
    private readonly AtendimentoService _atendimentos;

    public ParticularSemCatalogoTests()
    {
        _conn = new SqliteConnection("DataSource=:memory:");
        _conn.Open();
        _db = new ClinicaDbContext(new DbContextOptionsBuilder<ClinicaDbContext>().UseSqlite(_conn).Options);
        _db.Database.EnsureCreated();
        _atendimentos = new AtendimentoService(new ClinicaRepositorio(_db));
        CatalogoConvenios.Atualizar([]); // o cache como o posto o tinha: vazio
    }

    public void Dispose()
    {
        CatalogoConvenios.Atualizar([]);
        _db.Dispose();
        _conn.Dispose();
        GC.SuppressFinalize(this);
    }

    private async Task<int> PacienteAsync(string? codigo, Convenio familia)
    {
        var p = new Paciente { Nome = "Fictício J2", Convenio = familia, ConvenioCodigo = codigo, Sexo = Sexo.Feminino };
        _db.Pacientes.Add(p);
        await _db.SaveChangesAsync();
        return p.Id;
    }

    [Fact]
    public void Catalogo_vazio_reconhece_o_particular_garantido()
    {
        CatalogoConvenios.GeraGuia(ConvenioCadastro.CodigoParticular).Should().BeFalse();
        CatalogoConvenios.Nome(ConvenioCadastro.CodigoParticular, Convenio.Personalizado)
            .Should().Be("Particular", "a conferência da médica dizia \"Unimed Costa do Sol (Padrão)\"");
        SessaoParticular.PelaFicha(new Paciente { Convenio = Convenio.Personalizado, ConvenioCodigo = "Particular" })
            .Should().BeTrue();
    }

    [Fact]
    public async Task Ficha_particular_com_catalogo_vazio_nao_gera_guia_a_faturar()
    {
        var id = await PacienteAsync(ConvenioCadastro.CodigoParticular, Convenio.Personalizado);

        // O "Atender agora" do posto: encaixe sem a marca de particular no horário.
        var montado = await _atendimentos.MontarAsync(id, new DateOnly(2026, 12, 11), ModalidadeAtendimento.Consulta,
            especialidadeConsulta: Especialidade.Acupuntura, particular: false);

        montado.Atendimento.Codigos.Should().OnlyContain(c => c.Status == StatusCodigo.NaoAplicavel,
            "particular não vira guia de convênio \"A faturar\"");
    }

    [Fact]
    public async Task Convenio_desconhecido_continua_presumido_faturavel()
    {
        // A assimetria original continua: só o código fixo do particular mudou de lado.
        CatalogoConvenios.GeraGuia("SulAmericaQueSaiuDoCatalogo").Should().BeTrue();
        var id = await PacienteAsync("UnimedPadrao", Convenio.UnimedPadrao);
        var montado = await _atendimentos.MontarAsync(id, new DateOnly(2026, 12, 11), ModalidadeAtendimento.AcupunturaSimples);
        montado.Atendimento.Codigos.Should().Contain(c => c.Status != StatusCodigo.NaoAplicavel);
    }

    [Fact]
    public void Catalogo_carregado_continua_vencendo_o_fallback()
    {
        CatalogoConvenios.Atualizar([new EntradaConvenio("Particular", "Particular da clínica", Convenio.Personalizado, true, GeraGuia: true)]);
        CatalogoConvenios.GeraGuia("Particular").Should().BeTrue("o que a clínica salvou vale mais que o padrão");
        CatalogoConvenios.Nome("Particular").Should().Be("Particular da clínica");
    }
}

using Clinica.Application.Servicos;
using Clinica.Application.Tablet;
using Clinica.Domain;
using Clinica.Domain.Entities;
using Clinica.Domain.Medidas;
using Clinica.Domain.Regras;
using Clinica.Infrastructure;
using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Clinica.Tests.Homologacao20261211;

/// <summary>
/// Homologação da noite de 11/12/2026, Clínico (2ª rodada): datas da vida do paciente.
/// R1-A6, R1-A7, R1-A8 (a, e, g), R1-A10, R5-A4, R5-A5 e a data do R1-A16. A regra mora nos
/// serviços (posto do tablet e gestão Blazor chamam os mesmos) e toda recusa de data é frase
/// pública: o posto deixa de responder "Confira os dados informados.".
/// Dados fictícios: paciente nascido em 15/01/1980.
/// </summary>
public class ClinicoDatasDigitadasTests : IDisposable
{
    private static readonly DateOnly Nascimento = new(1980, 1, 15);
    private static readonly DateOnly Hoje = DateOnly.FromDateTime(DateTime.Today);
    private static readonly DateOnly Em1900 = new(1900, 1, 1);
    private static readonly DateOnly Em2099 = new(2099, 12, 31);

    private readonly SqliteConnection _conn;
    private readonly ClinicaDbContext _db;
    private readonly ClinicaRepositorio _repo;
    private readonly PrescricaoInternaService _prescricoes;

    public ClinicoDatasDigitadasTests()
    {
        _conn = new SqliteConnection("DataSource=:memory:");
        _conn.Open();
        var options = new DbContextOptionsBuilder<ClinicaDbContext>().UseSqlite(_conn).Options;
        _db = new ClinicaDbContext(options);
        _db.Database.EnsureCreated();
        _repo = new ClinicaRepositorio(_db);
        _prescricoes = new PrescricaoInternaService(_repo, new PrescricaoService(_repo));
    }

    public void Dispose()
    {
        _db.Dispose();
        _conn.Dispose();
        GC.SuppressFinalize(this);
    }

    private async Task<int> PacienteAsync()
    {
        var p = new Paciente { Nome = "Paciente Fictício Datas", Convenio = Convenio.UnimedIntercambio,
            Sexo = Sexo.Feminino, DataNascimento = Nascimento };
        _db.Pacientes.Add(p);
        await _db.SaveChangesAsync();
        return p.Id;
    }

    /// <summary>A recusa chega ao posto como frase (não o genérico) e diz o campo.</summary>
    private static async Task<string> RecusaPublicaAsync(Func<Task> acao)
    {
        var erro = await Assert.ThrowsAnyAsync<InvalidOperationException>(acao);
        ErroFormularioTablet.EhPublico(erro).Should().BeTrue($"o posto mostraria o genérico em vez de \"{erro.Message}\"");
        return erro.Message;
    }

    // ---------- o ajudante comum ----------

    [Fact]
    public void ConferirClinica_recusa_antes_do_nascimento_e_no_futuro_dizendo_o_campo()
    {
        DatasDigitadas.ConferirClinica(Em1900, "a data da medida", Hoje, Nascimento)
            .Should().Be("A data da medida (01/01/1900) é antes do nascimento do paciente (15/01/1980): confira o ano digitado.");
        DatasDigitadas.ConferirClinica(Em2099, "a data da medida", Hoje, Nascimento)
            .Should().Be("A data da medida (31/12/2099) não pode ser no futuro.");
        DatasDigitadas.ConferirClinica(new DateOnly(1899, 12, 31), "a data do exame", Hoje, null)
            .Should().Contain("ano errado");
        // Sem nascimento na ficha, uma data clínica antiga (mas plausível) continua aceita.
        DatasDigitadas.ConferirClinica(new DateOnly(1995, 3, 1), "o início", Hoje, null).Should().BeNull();
        DatasDigitadas.ConferirClinica(Nascimento, "o início", Hoje, Nascimento).Should().BeNull();
        DatasDigitadas.ConferirClinica(Hoje, "a data da medida", Hoje, Nascimento).Should().BeNull();
    }

    // ---------- R1-A7 / R1-A8a: medida ----------

    [Fact]
    public async Task R1_A7_A8a_medida_de_1900_ou_2099_e_recusada_com_a_frase_do_campo()
    {
        var p = await PacienteAsync();
        var medidas = new MedidaClinicaService(_repo);
        Task Colher(DateOnly dia) => medidas.RegistrarAsync(new MedidaClinica
            { PacienteId = p, Data = dia, TipoCodigo = CatalogoMedidas.Peso, Valor = 70 }, "dra.teste");

        (await RecusaPublicaAsync(() => Colher(Em1900))).Should().Contain("antes do nascimento");
        (await RecusaPublicaAsync(() => Colher(Em2099))).Should().StartWith("A data da medida").And.Contain("não pode ser no futuro");
        await Colher(Hoje);
        (await _db.MedidasClinicas.CountAsync()).Should().Be(1);
    }

    // ---------- R1-A7: alergia e exame ----------

    [Fact]
    public async Task R1_A7_alergia_com_inicio_antes_do_nascimento_e_recusada()
    {
        var p = await PacienteAsync();
        var acao = () => new ProblemaPacienteService(_repo).SalvarAsync(new ProblemaPaciente
        {
            PacienteId = p, Natureza = NaturezaProblema.Alergia, Descricao = "Dipirona (fictícia)", Inicio = Em1900
        }, "dra.teste");

        (await RecusaPublicaAsync(acao)).Should().StartWith("O início (01/01/1900) é antes do nascimento");
        (await _db.ProblemasPaciente.CountAsync()).Should().Be(0);
    }

    [Fact]
    public async Task R1_A7_exame_de_1900_para_paciente_de_1980_e_recusado()
    {
        var p = await PacienteAsync();
        var acao = () => new ResultadoExameService(_repo).RegistrarAsync(new ResultadoExame
            { PacienteId = p, Data = Em1900, Nome = "TESTE FICTÍCIO exame", Valor = "6,1" }, "dra.teste");

        (await RecusaPublicaAsync(acao)).Should().StartWith("A data do exame (01/01/1900) é antes do nascimento");
    }

    // ---------- R1-A8e: anexo ----------

    [Fact]
    public async Task R1_A8e_anexo_com_data_2099_diz_o_campo()
    {
        var p = await PacienteAsync();
        var acao = () => new AnexoPacienteService(_repo).AnexarAsync(p, Em2099, "Laudo fictício", "x.pdf", [1, 2, 3]);

        (await RecusaPublicaAsync(acao)).Should().Be("A data do documento (31/12/2099) não pode ser no futuro.");
    }

    // ---------- R1-A10: problema resolvido ----------

    [Fact]
    public async Task R1_A10_resolver_com_data_futura_antes_do_inicio_ou_do_nascimento_e_recusado()
    {
        var p = await PacienteAsync();
        var servico = new ProblemaPacienteService(_repo);
        var problema = await servico.SalvarAsync(new ProblemaPaciente
        {
            PacienteId = p, Natureza = NaturezaProblema.Diagnostico, Descricao = "Lombalgia fictícia",
            Inicio = new DateOnly(2020, 3, 1)
        }, "dra.teste");

        (await RecusaPublicaAsync(() => servico.ResolverAsync(problema.Id, Em2099, "dra.teste")))
            .Should().Be("A data de resolução (31/12/2099) não pode ser no futuro.");
        (await RecusaPublicaAsync(() => servico.ResolverAsync(problema.Id, new DateOnly(2019, 1, 1), "dra.teste")))
            .Should().Contain("anterior ao início");

        var semInicio = await servico.SalvarAsync(new ProblemaPaciente
            { PacienteId = p, Natureza = NaturezaProblema.Diagnostico, Descricao = "Cefaleia fictícia" }, "dra.teste");
        (await RecusaPublicaAsync(() => servico.ResolverAsync(semInicio.Id, Em1900, "dra.teste")))
            .Should().Contain("antes do nascimento");

        (await servico.ResolverAsync(problema.Id, Hoje, "dra.teste")).Situacao.Should().Be(SituacaoProblema.Resolvido);
    }

    // ---------- R1-A6 / R1-A8g: data da prescrição no rascunho/correção ----------

    [Fact]
    public async Task R1_A6_A8g_rascunho_de_infusao_recusa_1900_e_2099_na_data_da_prescricao()
    {
        var p = await PacienteAsync();
        var medica = new Profissional { Nome = "Dra. Teste Fictícia", RegistroConselho = "CRM-SP 000001" };
        _db.Profissionais.Add(medica);
        await _db.SaveChangesAsync();
        var rascunho = await _prescricoes.CriarAsync(p, medica.Id);
        Task Salvar(DateOnly dia) => _prescricoes.SalvarRascunhoAsync(rascunho.Id, "Indicação fictícia", null,
            [new ItemPrescricaoInterna { Descricao = "Item fictício", Via = ViaAdministracao.Endovenosa }],
            dataPrescricao: dia, horaPrescricao: new TimeOnly(8, 0));

        (await RecusaPublicaAsync(() => Salvar(Em1900)))
            .Should().Be("A data da prescrição (01/01/1900) é antes do nascimento do paciente (15/01/1980): confira o ano digitado.");
        (await RecusaPublicaAsync(() => Salvar(Em2099)))
            .Should().Be("A data da prescrição (31/12/2099) não pode ser no futuro.");
        await Salvar(Hoje.AddDays(-1));
    }

    // ---------- R5-A4 / R5-A5: infusão externa ----------

    private async Task<(int Paciente, int Medica, int Enfermeira)> CenarioExternoAsync()
    {
        var paciente = await PacienteAsync();
        var medica = new Profissional { Nome = "Dra. Teste Fictícia", RegistroConselho = "CRM-SP 000001", Cpf = "12345678909" };
        var enfermeira = new Profissional { Nome = "Enf. Teste Fictícia", RegistroConselho = "COREN-SP 000001", Cpf = "98765432100" };
        _db.Profissionais.AddRange(medica, enfermeira);
        await _db.SaveChangesAsync();
        _db.Usuarios.AddRange(
            new UsuarioSistema { Nome = "Dra. Teste", Login = "dra.teste", Perfil = PerfilAcesso.Profissional, ProfissionalId = medica.Id },
            new UsuarioSistema { Nome = "Enf. Teste", Login = "enf.teste", Perfil = PerfilAcesso.Enfermagem, ProfissionalId = enfermeira.Id });
        await _db.SaveChangesAsync();
        var usuaria = await _db.Usuarios.SingleAsync(u => u.Login == "enf.teste");
        return (paciente, medica.Id, usuaria.Id);
    }

    private static RegistroInfusaoExterna Registro((int Paciente, int Medica, int Enfermeira) c) =>
        new(c.Paciente, c.Medica, null, Hoje.AddDays(-1), new TimeOnly(9, 30), "Infusão fictícia", "Orientação fictícia",
            Volume: "250 mL", Diluente: null, Tempo: "1 h",
            DataPrescricao: Hoje.AddDays(-1), HoraPrescricao: new TimeOnly(8, 15));

    public static TheoryData<string, string?, string?, string?> ExternosAbsurdos => new()
    {
        // caso, volume, tempo, trecho esperado
        { "volume abc", "abc", "1 h", "O volume precisa" },
        { "volume -5", "-5", "1 h", "O volume precisa" },
        { "volume 99999", "99999", "1 h", "O volume precisa" },
        { "tempo 999 horas", "250 mL", "999 horas", "O tempo de infusão vai até 24 horas" },
    };

    [Theory]
    [MemberData(nameof(ExternosAbsurdos))]
    public async Task R5_A4_infusao_externa_recusa_volume_e_tempo_como_o_posto_da_medica(
        string caso, string? volume, string? tempo, string esperado)
    {
        var c = await CenarioExternoAsync();
        var acao = () => _prescricoes.RegistrarExecucaoExternaAsync(Registro(c) with { Volume = volume, Tempo = tempo }, c.Enfermeira);

        (await RecusaPublicaAsync(acao)).Should().StartWith(esperado, caso);
        (await _db.PrescricoesInternas.CountAsync()).Should().Be(0);
    }

    [Fact]
    public async Task R5_A4_infusao_externa_recusa_prescricao_de_1900_e_execucao_antes_da_prescricao()
    {
        var c = await CenarioExternoAsync();

        (await RecusaPublicaAsync(() => _prescricoes.RegistrarExecucaoExternaAsync(
                Registro(c) with { DataPrescricao = Em1900 }, c.Enfermeira)))
            .Should().StartWith("A data da prescrição (01/01/1900) é antes do nascimento");

        var ontem = Hoje.AddDays(-1);
        (await RecusaPublicaAsync(() => _prescricoes.RegistrarExecucaoExternaAsync(
                Registro(c) with { Data = ontem, Hora = new TimeOnly(0, 30), DataPrescricao = ontem, HoraPrescricao = new TimeOnly(1, 30) },
                c.Enfermeira)))
            .Should().StartWith("A execução (").And.Contain("é antes da prescrição");

        (await _db.PrescricoesInternas.CountAsync()).Should().Be(0);
        (await _prescricoes.RegistrarExecucaoExternaAsync(Registro(c), c.Enfermeira)).Id.Should().BePositive();
    }

    [Fact]
    public async Task R5_A5_corrigir_horarios_usa_a_mesma_regra_e_a_mesma_frase_da_criacao()
    {
        var c = await CenarioExternoAsync();
        var ontem = Hoje.AddDays(-1);
        var invertido = Registro(c) with { Data = ontem, Hora = new TimeOnly(0, 30), DataPrescricao = ontem, HoraPrescricao = new TimeOnly(1, 30) };
        var naCriacao = await RecusaPublicaAsync(() => _prescricoes.RegistrarExecucaoExternaAsync(invertido, c.Enfermeira));

        var p = await _prescricoes.RegistrarExecucaoExternaAsync(Registro(c), c.Enfermeira);
        var naCorrecao = await RecusaPublicaAsync(() => _prescricoes.CorrigirHorariosInfusaoExternaAsync(p.Id, c.Enfermeira,
            ontem, new TimeOnly(1, 30), ontem, new TimeOnly(0, 30), "Horário conferido (fictício)"));
        naCorrecao.Should().Be(naCriacao);

        (await RecusaPublicaAsync(() => _prescricoes.CorrigirHorariosInfusaoExternaAsync(p.Id, c.Enfermeira,
                Em1900, new TimeOnly(8, 0), ontem, new TimeOnly(9, 0), "Horário conferido (fictício)")))
            .Should().StartWith("A data da prescrição (01/01/1900) é antes do nascimento");
        (await RecusaPublicaAsync(() => _prescricoes.CorrigirHorariosInfusaoExternaAsync(p.Id, c.Enfermeira,
                ontem, new TimeOnly(8, 0), Em2099, new TimeOnly(9, 0), "Horário conferido (fictício)")))
            .Should().Be("A data da execução (31/12/2099) não pode ser no futuro.");

        await _prescricoes.CorrigirHorariosInfusaoExternaAsync(p.Id, c.Enfermeira,
            ontem, new TimeOnly(8, 20), ontem, new TimeOnly(9, 35), "Horário conferido (fictício)");
        p.Hora.Should().Be(new TimeOnly(8, 20));
    }

    // ---------- R1-A16 (data): atestado da gestão ----------

    [Fact]
    public async Task R1_A16_atestado_com_inicio_antes_do_nascimento_e_recusado()
    {
        var p = await PacienteAsync();
        var medica = new Profissional { Nome = "Dra. Teste Fictícia", RegistroConselho = "CRM-SP 000001" };
        _db.Profissionais.Add(medica);
        await _db.SaveChangesAsync();
        var documentos = new DocumentoClinicoService(_repo, new ProntuarioService(_repo), new ConsentimentoService(_repo));
        DocumentoClinico Atestado(DateOnly inicio) => new()
        {
            Tipo = TipoDocumentoClinico.Atestado, PacienteId = p, ProfissionalId = medica.Id, Data = Hoje,
            Corpo = "Atestado fictício.", DiasAfastamento = 3, PeriodoInicio = inicio
        };

        (await RecusaPublicaAsync(() => documentos.EmitirAsync(Atestado(Em1900))))
            .Should().Be("O início do afastamento (01/01/1900) é antes do nascimento do paciente (15/01/1980): confira o ano digitado.");
        (await RecusaPublicaAsync(() => documentos.EmitirAsync(Atestado(Em2099))))
            .Should().Contain("O início do afastamento (31/12/2099) está a mais de");
        (await _db.DocumentosClinicos.CountAsync()).Should().Be(0);
        (await documentos.EmitirAsync(Atestado(Hoje))).Numero.Should().NotBeNullOrEmpty();
    }
}

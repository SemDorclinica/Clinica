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
/// #15 v2 (17/12/2026): o repasse de convênio sai do ATENDIDO a preço de tabela, não do recebido.
/// Sem nenhum lançamento de entrada, a sessão de convênio paga repasse; a eletro só entra com o 2º código.
/// </summary>
public sealed class RepasseDoConvenioPeloAtendidoTests : IDisposable
{
    private const string Cod = "UnimedPadrao";
    private static readonly DateOnly Dia = new(2026, 12, 10);
    private static readonly DateOnly Inicio = new(2026, 12, 1);
    private static readonly DateOnly Fim = new(2026, 12, 31);

    private readonly SqliteConnection _conn;
    private readonly ClinicaDbContext _db;
    private readonly RepasseService _repasses;
    private int _profissional;
    private int _paciente;

    public RepasseDoConvenioPeloAtendidoTests()
    {
        _conn = new SqliteConnection("DataSource=:memory:");
        _conn.Open();
        _db = new ClinicaDbContext(new DbContextOptionsBuilder<ClinicaDbContext>().UseSqlite(_conn).Options);
        _db.Database.EnsureCreated();
        _repasses = new RepasseService(new ClinicaRepositorio(_db));
    }

    public void Dispose() { _db.Dispose(); _conn.Dispose(); }

    private async Task PrepararAsync(BaseRepasse baseDoRepasse, decimal percentualOuFixo)
    {
        var pac = new Paciente { Nome = "Maria Teste", Convenio = Domain.Convenio.UnimedPadrao, ConvenioCodigo = Cod, Sexo = Sexo.Feminino };
        var pro = new Profissional { Nome = "Dra. Ana", RegistroConselho = "CRM-RJ 1" };
        _db.AddRange(pac, pro);
        _db.PrecosConvenio.AddRange(
            new PrecoConvenio { ConvenioCodigo = Cod, Tipo = TipoCodigo.Acupuntura, Valor = 106.33m },
            new PrecoConvenio { ConvenioCodigo = Cod, Tipo = TipoCodigo.Eletroacupuntura, Valor = 350m });
        await _db.SaveChangesAsync();
        (_paciente, _profissional) = (pac.Id, pro.Id);
        await _repasses.SalvarRegraAsync(new RegraRepasse
        {
            ProfissionalId = _profissional, Base = baseDoRepasse, Ativa = true, VigenteDe = Inicio,
            Percentual = baseDoRepasse == BaseRepasse.PercentualDaReceita ? percentualOuFixo : null,
            ValorPorAtendimento = baseDoRepasse == BaseRepasse.ValorPorAtendimento ? percentualOuFixo : null
        }, "teste");
    }

    /// <summary>Uma sessão com acupuntura e, se pedido, eletro (obtida ou não). Nenhum lançamento de entrada.</summary>
    private async Task SessaoAsync(bool eletro, bool eletroObtida)
    {
        var atendimento = new Atendimento { PacienteId = _paciente, Data = Dia, Modalidade = ModalidadeAtendimento.AcupunturaComEletro };
        _db.Atendimentos.Add(atendimento);
        await _db.SaveChangesAsync();
        _db.Codigos.Add(new CodigoFaturamento
        {
            AtendimentoId = atendimento.Id, Tipo = TipoCodigo.Acupuntura, Ordem = OrdemCodigo.Primeiro,
            DataPrevistaFaturamento = Dia, Status = StatusCodigo.Baixado, DataBaixa = Dia
        });
        if (eletro)
            _db.Codigos.Add(new CodigoFaturamento
            {
                AtendimentoId = atendimento.Id, Tipo = TipoCodigo.Eletroacupuntura, Ordem = OrdemCodigo.Segundo,
                DataPrevistaFaturamento = Dia.AddDays(1),
                Status = eletroObtida ? StatusCodigo.Baixado : StatusCodigo.Aberto,
                DataBaixa = eletroObtida ? Dia.AddDays(1) : null
            });
        _db.Agendamentos.Add(new Agendamento
        {
            PacienteId = _paciente, ProfissionalId = _profissional, AtendimentoId = atendimento.Id,
            DataHora = Dia.ToDateTime(new TimeOnly(14, 0)), Status = StatusAgendamento.Realizado,
            ModalidadePrevista = ModalidadeAtendimento.AcupunturaComEletro
        });
        await _db.SaveChangesAsync();
    }

    [Fact]
    public async Task Sessao_de_convenio_paga_repasse_sem_nenhum_recebimento_lancado()
    {
        await PrepararAsync(BaseRepasse.PercentualDaReceita, 50m);
        await SessaoAsync(eletro: false, eletroObtida: false);

        var r = (await _repasses.CalcularAsync(Inicio, Fim)).Single();

        r.ReceitaVinculada.Should().Be(106.33m);
        r.Valor.Should().Be(53.17m); // 106,33 x 50% = 53,165 -> 53,17
    }

    [Fact]
    public async Task Eletro_sem_segundo_codigo_fica_fora_da_base()
    {
        await PrepararAsync(BaseRepasse.PercentualDaReceita, 50m);
        await SessaoAsync(eletro: true, eletroObtida: false);

        var r = (await _repasses.CalcularAsync(Inicio, Fim)).Single();

        r.ReceitaVinculada.Should().Be(106.33m);
        r.Valor.Should().Be(53.17m);
    }

    [Fact]
    public async Task Eletro_obtida_entra_na_base_do_percentual()
    {
        await PrepararAsync(BaseRepasse.PercentualDaReceita, 50m);
        await SessaoAsync(eletro: true, eletroObtida: true);

        var r = (await _repasses.CalcularAsync(Inicio, Fim)).Single();

        r.ReceitaVinculada.Should().Be(456.33m);
        r.Valor.Should().Be(228.17m); // (106,33 + 350) x 50% = 228,165 -> 228,17
    }

    [Fact]
    public async Task Valor_fixo_paga_uma_vez_por_sessao_com_ou_sem_eletro()
    {
        await PrepararAsync(BaseRepasse.ValorPorAtendimento, 80m);
        await SessaoAsync(eletro: true, eletroObtida: true);

        (await _repasses.CalcularAsync(Inicio, Fim)).Single().Valor.Should().Be(80m);
    }

    [Fact]
    public async Task Convenio_sem_preco_na_tabela_nao_inventa_base()
    {
        await PrepararAsync(BaseRepasse.PercentualDaReceita, 50m);
        _db.PrecosConvenio.RemoveRange(_db.PrecosConvenio);
        await _db.SaveChangesAsync();
        await SessaoAsync(eletro: false, eletroObtida: false);

        var r = (await _repasses.CalcularAsync(Inicio, Fim)).Single();

        r.ReceitaVinculada.Should().Be(0m);
        r.Valor.Should().Be(0m);
    }
}

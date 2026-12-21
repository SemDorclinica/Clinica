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
/// A grade de valores da tela Repasse (dez/2026, pedido do dono: "Dr. Lucas 150,00 80,00 40,00 30,00 — BSV,
/// Acupuntura, Consulta e Eletro"): o valor PADRÃO por tipo vale para todos os convênios e o particular, a
/// EXCEÇÃO por convênio vence o padrão, e mudar o valor não reescreve o mês que já passou. Sem guia nenhuma.
/// </summary>
public sealed class RepasseValoresDaGradeTests : IDisposable
{
    private static readonly DateOnly Novembro = new(2026, 11, 1);
    private static readonly DateOnly Dezembro = new(2026, 12, 1);
    private static readonly DateOnly Dia = new(2026, 12, 10);

    private readonly SqliteConnection _conn;
    private readonly ClinicaDbContext _db;
    private readonly RepasseService _repasses;
    private readonly int _profissional;

    public RepasseValoresDaGradeTests()
    {
        _conn = new SqliteConnection("DataSource=:memory:");
        _conn.Open();
        _db = new ClinicaDbContext(new DbContextOptionsBuilder<ClinicaDbContext>().UseSqlite(_conn).Options);
        _db.Database.EnsureCreated();
        _repasses = new RepasseService(new ClinicaRepositorio(_db));
        var pro = new Profissional { Nome = "Dr. Lucas Teste", RegistroConselho = "CRM-RJ 2" };
        _db.Add(pro);
        _db.SaveChanges();
        _profissional = pro.Id;
    }

    public void Dispose() { _db.Dispose(); _conn.Dispose(); }

    private Task<List<RegraRepasse>> RegrasAsync() => _db.RegrasRepasse.AsNoTracking().OrderBy(r => r.Id).ToListAsync();

    [Fact]
    public async Task Salvar_o_padrao_grava_a_regra_do_tipo_para_todos_os_convenios_a_partir_do_mes()
    {
        await _repasses.DefinirValorAsync(_profissional, TipoCodigo.Acupuntura, null, 80m, Dia, "gerente");

        var r = (await RegrasAsync()).Single();
        r.Base.Should().Be(BaseRepasse.ValorPorAtendimento);
        r.ValorPorAtendimento.Should().Be(80m);
        r.TipoGuia.Should().Be(TipoCodigo.Acupuntura);
        r.ConvenioCodigo.Should().BeNull();
        r.ModalidadeCodigo.Should().BeNull();
        r.VigenteDe.Should().Be(Dezembro, "vale a partir do 1º dia do mês da tela");
        r.VigenteAte.Should().BeNull();
    }

    [Fact]
    public async Task Salvar_a_excecao_grava_a_regra_do_convenio_e_o_padrao_fica_como_estava()
    {
        await _repasses.DefinirValorAsync(_profissional, TipoCodigo.Consulta, null, 40m, Dia, "gerente");
        await _repasses.DefinirValorAsync(_profissional, TipoCodigo.Consulta, "Amil", 65m, Dia, "gerente");

        var regras = await RegrasAsync();
        regras.Should().HaveCount(2);
        regras.Single(r => r.ConvenioCodigo is null).ValorPorAtendimento.Should().Be(40m);
        regras.Single(r => r.ConvenioCodigo == "Amil").ValorPorAtendimento.Should().Be(65m);

        var celula = ValoresDoRepasseNaTela.Celula(regras, TipoCodigo.Consulta);
        celula.Texto.Should().Be("40,00");
        celula.Selo.Should().Be("+1 convênio");
        celula.Excecoes.Single().Valor.Should().Be(65m);
    }

    [Fact]
    public async Task Mudar_o_valor_encerra_a_regra_no_mes_anterior_e_abre_a_nova_e_no_mesmo_mes_so_corrige()
    {
        await _repasses.DefinirValorAsync(_profissional, TipoCodigo.Bsv, null, 150m, Novembro, "gerente");
        await _repasses.DefinirValorAsync(_profissional, TipoCodigo.Bsv, null, 160m, Dezembro, "gerente");

        var regras = await RegrasAsync();
        regras.Should().HaveCount(2);
        var antiga = regras.Single(r => r.ValorPorAtendimento == 150m);
        antiga.VigenteDe.Should().Be(Novembro);
        antiga.VigenteAte.Should().Be(new DateOnly(2026, 11, 30), "novembro continua pagando 150");
        regras.Single(r => r.ValorPorAtendimento == 160m).VigenteDe.Should().Be(Dezembro);

        // No mesmo mês, só corrige: nada de terceira regra.
        await _repasses.DefinirValorAsync(_profissional, TipoCodigo.Bsv, null, 165m, Dezembro, "gerente");
        regras = await RegrasAsync();
        regras.Should().HaveCount(2);
        regras.Should().ContainSingle(r => r.ValorPorAtendimento == 165m && r.VigenteDe == Dezembro);
    }

    [Fact]
    public async Task Mes_ja_apurado_recusa_mudar_o_valor()
    {
        _db.RepassesApurados.Add(new RepasseApurado
        {
            ProfissionalId = _profissional, Inicio = Dezembro, Fim = new DateOnly(2026, 12, 31), Valor = 100m, Atendimentos = 1
        });
        await _db.SaveChangesAsync();

        var mudar = () => _repasses.DefinirValorAsync(_profissional, TipoCodigo.Bsv, null, 150m, Dezembro, "gerente");
        await mudar.Should().ThrowAsync<InvalidOperationException>().WithMessage("*já foi apurado*");
        (await RegrasAsync()).Should().BeEmpty();
    }

    [Fact]
    public async Task Tirar_o_valor_encerra_no_mes_anterior_e_a_do_proprio_mes_e_desativada()
    {
        await _repasses.DefinirValorAsync(_profissional, TipoCodigo.Eletroacupuntura, null, 30m, Novembro, "gerente");
        await _repasses.RemoverValorAsync(_profissional, TipoCodigo.Eletroacupuntura, null, Dezembro, "gerente");
        (await RegrasAsync()).Single().VigenteAte.Should().Be(new DateOnly(2026, 11, 30));

        await _repasses.DefinirValorAsync(_profissional, TipoCodigo.Consulta, "Amil", 65m, Dezembro, "gerente");
        await _repasses.RemoverValorAsync(_profissional, TipoCodigo.Consulta, "Amil", Dezembro, "gerente");
        (await RegrasAsync()).Single(r => r.ConvenioCodigo == "Amil").Ativa.Should().BeFalse();
    }

    [Fact]
    public async Task Repasse_do_mes_paga_a_excecao_no_convenio_dela_e_o_padrao_nos_outros()
    {
        await _repasses.DefinirValorAsync(_profissional, TipoCodigo.Consulta, null, 40m, Dia, "gerente");
        await _repasses.DefinirValorAsync(_profissional, TipoCodigo.Consulta, "Amil", 65m, Dia, "gerente");
        await SessaoDeConvenioAsync("Amil", Convenio.Amil, TipoCodigo.Consulta);
        await SessaoDeConvenioAsync("UnimedPadrao", Convenio.UnimedPadrao, TipoCodigo.Consulta);

        var linha = (await _repasses.DoMesAsync(Dezembro)).Single();
        linha.Itens.Single(i => i.ConvenioCodigo == "Amil").Valor.Should().Be(65m);
        linha.Itens.Single(i => i.ConvenioCodigo == "UnimedPadrao").Valor.Should().Be(40m);
        linha.Calculado.Should().Be(105m);
    }

    [Fact]
    public async Task Consulta_e_consulta_de_especialidade_tem_valores_proprios()
    {
        await _repasses.DefinirValorAsync(_profissional, TipoCodigo.Consulta, null, 40m, Dia, "gerente");
        // A consulta de especialidade SEM especialidade, como a grade gravava antes do seletor (dez/2026): a grade nova
        // pede a especialidade (RepasseConsultaDeEspecialidadeTests), e a gravada antes continua valendo.
        await _repasses.SalvarRegraAsync(new RegraRepasse
        {
            ProfissionalId = _profissional, Base = BaseRepasse.ValorPorAtendimento, ValorPorAtendimento = 60m,
            TipoGuia = TipoCodigo.ConsultaEspecialidade, VigenteDe = Dezembro, Ativa = true
        }, "gerente");
        await SessaoDeConvenioAsync("Petrobras", Convenio.Petrobras, TipoCodigo.ConsultaEspecialidade);
        await SessaoDeConvenioAsync("Amil", Convenio.Amil, TipoCodigo.Consulta);

        var linha = (await _repasses.DoMesAsync(Dezembro)).Single();
        linha.Itens.Single(i => i.TipoCodigo == TipoCodigo.ConsultaEspecialidade).Valor.Should().Be(60m);
        linha.Itens.Single(i => i.TipoCodigo == TipoCodigo.Consulta).Valor.Should().Be(40m);
    }

    [Fact]
    public async Task O_padrao_do_tipo_vale_no_particular_e_a_regra_escrita_para_o_particular_continua_vencendo()
    {
        await _repasses.DefinirValorAsync(_profissional, TipoCodigo.Acupuntura, null, 80m, Dia, "gerente");
        await SessaoParticularAsync(pago: 200m);

        var item = (await _repasses.DoMesAsync(Dezembro)).Single().Itens.Single();
        item.Valor.Should().Be(80m, "o padrão diz \"todos os convênios e particular\"");

        // A regra antiga escrita para o particular vence o padrão do tipo, como sempre venceu.
        await _repasses.SalvarRegraAsync(new RegraRepasse
        {
            ProfissionalId = _profissional, Base = BaseRepasse.PercentualDaReceita, Percentual = 50m, Ativa = true,
            ConvenioCodigo = RegraDoRepasse.CodigoParticular, VigenteDe = Dezembro
        }, "teste");
        (await _repasses.DoMesAsync(Dezembro)).Single().Itens.Single().Valor.Should().Be(100m);
    }

    [Fact]
    public async Task Usar_so_a_grade_encerra_as_regras_antigas_no_mes_anterior()
    {
        await _repasses.SalvarRegraAsync(new RegraRepasse
        {
            ProfissionalId = _profissional, Base = BaseRepasse.PercentualDaReceita, Percentual = 40m, Ativa = true, VigenteDe = Novembro
        }, "teste");
        await _repasses.DefinirValorAsync(_profissional, TipoCodigo.Acupuntura, null, 80m, Dezembro, "gerente");

        (await _repasses.EncerrarRegrasAntigasAsync(_profissional, Dezembro, "gerente")).Should().Be(1);

        var regras = await RegrasAsync();
        regras.Single(r => r.Base == BaseRepasse.PercentualDaReceita).VigenteAte.Should().Be(new DateOnly(2026, 11, 30));
        regras.Single(r => r.Base == BaseRepasse.ValorPorAtendimento).VigenteAte.Should().BeNull("a da grade fica");
    }

    private async Task SessaoDeConvenioAsync(string codigo, Convenio familia, TipoCodigo tipo)
    {
        var paciente = new Paciente { Nome = $"Paciente {codigo} {tipo}", Convenio = familia, ConvenioCodigo = codigo, Sexo = Sexo.Feminino };
        _db.Pacientes.Add(paciente);
        await _db.SaveChangesAsync();
        var modalidade = tipo is TipoCodigo.Consulta ? ModalidadeAtendimento.Consulta : ModalidadeAtendimento.AcupunturaSimples;
        var atendimento = new Atendimento
        {
            PacienteId = paciente.Id, Data = Dia, Modalidade = modalidade, RealizadoEm = Dia.ToDateTime(new TimeOnly(9, 30))
        };
        _db.Atendimentos.Add(atendimento);
        await _db.SaveChangesAsync();
        _db.Codigos.Add(new CodigoFaturamento
        {
            AtendimentoId = atendimento.Id, Tipo = tipo, Ordem = OrdemCodigo.Primeiro,
            DataPrevistaFaturamento = Dia, Status = StatusCodigo.Baixado, DataBaixa = Dia
        });
        _db.Agendamentos.Add(new Agendamento
        {
            PacienteId = paciente.Id, ProfissionalId = _profissional, AtendimentoId = atendimento.Id,
            DataHora = Dia.ToDateTime(new TimeOnly(9, 0)), Status = StatusAgendamento.Realizado, ModalidadePrevista = modalidade
        });
        await _db.SaveChangesAsync();
    }

    private async Task SessaoParticularAsync(decimal pago)
    {
        var paciente = new Paciente
        {
            Nome = "Paciente particular", Sexo = Sexo.Feminino, Convenio = Convenio.Personalizado, ConvenioCodigo = ConvenioCadastro.CodigoParticular
        };
        _db.Pacientes.Add(paciente);
        await _db.SaveChangesAsync();
        var atendimento = new Atendimento
        {
            PacienteId = paciente.Id, Data = Dia, Modalidade = ModalidadeAtendimento.AcupunturaSimples, RealizadoEm = Dia.ToDateTime(new TimeOnly(10, 30))
        };
        _db.Atendimentos.Add(atendimento);
        await _db.SaveChangesAsync();
        _db.Codigos.Add(new CodigoFaturamento
        {
            AtendimentoId = atendimento.Id, Tipo = TipoCodigo.Acupuntura, Ordem = OrdemCodigo.Primeiro,
            DataPrevistaFaturamento = Dia, Status = StatusCodigo.NaoAplicavel
        });
        _db.Agendamentos.Add(new Agendamento
        {
            PacienteId = paciente.Id, ProfissionalId = _profissional, AtendimentoId = atendimento.Id,
            DataHora = Dia.ToDateTime(new TimeOnly(10, 0)), Status = StatusAgendamento.Realizado,
            ModalidadePrevista = ModalidadeAtendimento.AcupunturaSimples
        });
        _db.Lancamentos.Add(new LancamentoFinanceiro
        {
            Tipo = TipoLancamento.Entrada, Status = StatusLancamento.Realizado, Valor = pago, Data = Dia, DataPagamento = Dia,
            Descricao = "Sessão particular", AtendimentoId = atendimento.Id, FormaPagamento = FormaPagamento.Pix
        });
        await _db.SaveChangesAsync();
    }
}

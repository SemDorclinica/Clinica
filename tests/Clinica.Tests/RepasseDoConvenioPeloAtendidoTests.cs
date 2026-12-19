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
/// Sem nenhum lançamento de entrada, a sessão de convênio paga repasse; a eletro conta pelo atendimento, sem esperar o 2º código.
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
            new PrecoConvenio { ConvenioCodigo = Cod, Tipo = TipoCodigo.Eletroacupuntura, Valor = 243.67m });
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
        var atendimento = new Atendimento
        {
            PacienteId = _paciente, Data = Dia, Modalidade = ModalidadeAtendimento.AcupunturaComEletro, RealizadoEm = Dia.ToDateTime(new TimeOnly(9, 30))
        };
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
    public async Task Eletro_sem_segundo_codigo_conta_pelo_atendimento()
    {
        await PrepararAsync(BaseRepasse.PercentualDaReceita, 50m);
        await SessaoAsync(eletro: true, eletroObtida: false);

        var r = (await _repasses.CalcularAsync(Inicio, Fim)).Single();

        r.ReceitaVinculada.Should().Be(350m, "sempre atendimento, nada de guia (18/12/2026)");
        r.Valor.Should().Be(175m);
    }

    [Fact]
    public async Task Eletro_obtida_entra_na_base_do_percentual()
    {
        await PrepararAsync(BaseRepasse.PercentualDaReceita, 50m);
        await SessaoAsync(eletro: true, eletroObtida: true);

        var r = (await _repasses.CalcularAsync(Inicio, Fim)).Single();

        // R$ 350,00 é a sessão inteira: acupuntura 106,33 + complemento da eletro 243,67.
        r.ReceitaVinculada.Should().Be(350m);
        r.Valor.Should().Be(175m);
    }

    [Fact]
    public async Task Sessao_inteira_de_350_vale_o_mesmo_com_e_sem_o_segundo_codigo()
    {
        await PrepararAsync(BaseRepasse.PercentualDaReceita, 50m);
        await SessaoAsync(eletro: true, eletroObtida: true);
        var com = (await _repasses.CalcularAsync(Inicio, Fim)).Single();
        com.Valor.Should().Be(175m);

        _db.ChangeTracker.Clear();
        var eletro = await _db.Codigos.SingleAsync(c => c.Tipo == TipoCodigo.Eletroacupuntura);
        eletro.Status = StatusCodigo.Aberto;
        eletro.DataBaixa = null;
        await _db.SaveChangesAsync();

        var sem = (await _repasses.CalcularAsync(Inicio, Fim)).Single();
        sem.ReceitaVinculada.Should().Be(350m);
        sem.Valor.Should().Be(175m);
    }

    [Fact]
    public async Task Codigo_nao_aplicavel_fica_fora_da_base()
    {
        await PrepararAsync(BaseRepasse.PercentualDaReceita, 50m);
        await SessaoAsync(eletro: false, eletroObtida: false);
        var acupuntura = await _db.Codigos.SingleAsync();
        acupuntura.Status = StatusCodigo.NaoAplicavel;
        acupuntura.DataBaixa = null;
        await _db.SaveChangesAsync();

        var r = (await _repasses.CalcularAsync(Inicio, Fim)).Single();

        r.ReceitaVinculada.Should().Be(0m);
        r.Valor.Should().Be(0m);
        (await _repasses.DoMesAsync(Inicio)).Should().BeEmpty("sem código que conte e sem entrada, não há item");
    }

    /// <summary>18/12/2026: a não conformidade é problema da GUIA; o atendimento aconteceu e o repasse sai igual.</summary>
    [Fact]
    public async Task Nao_conformidade_da_guia_conta_na_base_como_se_nao_houvesse()
    {
        await PrepararAsync(BaseRepasse.PercentualDaReceita, 50m);
        await SessaoAsync(eletro: true, eletroObtida: true);
        var semNc = (await _repasses.CalcularAsync(Inicio, Fim)).Single();
        var doMesSemNc = (await _repasses.DoMesAsync(Inicio)).Single();

        _db.ChangeTracker.Clear();
        foreach (var c in _db.Codigos) { c.Status = StatusCodigo.NaoConformidade; c.DataBaixa = null; }
        await _db.SaveChangesAsync();

        var comNc = (await _repasses.CalcularAsync(Inicio, Fim)).Single();
        comNc.ReceitaVinculada.Should().Be(semNc.ReceitaVinculada).And.Be(350m);
        comNc.Valor.Should().Be(semNc.Valor);
        (await _repasses.DoMesAsync(Inicio)).Single().Calculado.Should().Be(doMesSemNc.Calculado).And.BeGreaterThan(0m);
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

    /// <summary>
    /// D98 (homologação do PR 108): o código de convênio sem preço na tabela não sai R$ 0,00 calado. Na regra de
    /// percentual o Apurar recusa e diz quantas sessões; com o preço cadastrado, a mesma sessão apura inteira.
    /// </summary>
    [Fact]
    public async Task D98_percentual_com_sessao_sem_preco_recusa_o_apurar_e_apura_depois_do_preco()
    {
        await PrepararAsync(BaseRepasse.PercentualDaReceita, 50m);
        _db.PrecosConvenio.RemoveRange(_db.PrecosConvenio.Where(p => p.Tipo == TipoCodigo.Eletroacupuntura));
        await _db.SaveChangesAsync();
        await SessaoAsync(eletro: true, eletroObtida: false);

        var linha = (await _repasses.DoMesAsync(Inicio)).Single();
        linha.PodeApurar.Should().BeTrue("a acupuntura tem preço e soma 53,17");
        linha.SessoesSemPreco.Should().Be(1);
        linha.SessoesSemPrecoNoPercentual.Should().Be(1);

        var apurar = () => _repasses.ApurarDoMesAsync(_profissional, Inicio, "gerente");
        await apurar.Should().ThrowAsync<InvalidOperationException>().WithMessage(
            "1 sessão de convênio está sem preço na Tabela de preço, e a regra de percentual pagaria R$ 0,00 por ela. "
            + "Cadastre o preço antes de apurar.");
        _db.ChangeTracker.Clear();
        (await _db.RepassesApurados.CountAsync()).Should().Be(0);
        (await _db.Lancamentos.CountAsync()).Should().Be(0);

        _db.PrecosConvenio.Add(new PrecoConvenio { ConvenioCodigo = Cod, Tipo = TipoCodigo.Eletroacupuntura, Valor = 243.67m });
        await _db.SaveChangesAsync();
        _db.ChangeTracker.Clear();
        (await _repasses.DoMesAsync(Inicio)).Single().SessoesSemPreco.Should().Be(0);
        (await _repasses.ApurarDoMesAsync(_profissional, Inicio, "gerente")).Valor.Should().Be(175.01m);
    }

    [Fact]
    public async Task D98_valor_fixo_com_sessao_sem_preco_conta_a_sessao_e_apura_o_fixo()
    {
        await PrepararAsync(BaseRepasse.ValorPorAtendimento, 80m);
        _db.PrecosConvenio.RemoveRange(_db.PrecosConvenio);
        await _db.SaveChangesAsync();
        await SessaoAsync(eletro: false, eletroObtida: false);

        var linha = (await _repasses.DoMesAsync(Inicio)).Single();
        linha.SessoesSemPreco.Should().Be(1);
        linha.SessoesSemPrecoNoPercentual.Should().Be(0, "o valor fixo não depende do preço");
        (await _repasses.ApurarDoMesAsync(_profissional, Inicio, "gerente")).Valor.Should().Be(80m);
    }

    [Fact]
    public async Task Repasse_do_mes_apura_cancela_e_nao_paga_duas_vezes_o_que_o_fechamento_por_guia_pagou()
    {
        await PrepararAsync(BaseRepasse.PercentualDaReceita, 50m);
        await SessaoAsync(eletro: true, eletroObtida: false);

        var linha = (await _repasses.DoMesAsync(Inicio)).Single();
        linha.Situacao.Should().Be(Clinica.Application.Modelos.SituacaoDoRepasseDoMes.AApurar);
        linha.Sessoes.Should().Be(1);
        linha.Itens.Should().HaveCount(2, "acupuntura e eletro, cada uma ao seu preço, sem esperar o 2º código");
        linha.Base.Should().Be(350m);
        linha.Valor.Should().Be(175.01m, "53,17 + 121,84: cada item arredondado, como no fechamento");
        Clinica.Application.Modelos.ContaDoRepasseDoMes.Resumir([linha]).AApurar.Should().Be(175.01m);

        var apurado = await _repasses.ApurarDoMesAsync(_profissional, Inicio, "gerente");
        apurado.Valor.Should().Be(175.01m);
        (await _db.Lancamentos.SingleAsync()).Status.Should().Be(StatusLancamento.Previsto);
        _db.ChangeTracker.Clear();
        var depois = (await _repasses.DoMesAsync(Inicio)).Single();
        depois.Situacao.Should().Be(Clinica.Application.Modelos.SituacaoDoRepasseDoMes.Apurado);
        depois.PodeApurar.Should().BeFalse();
        var deNovoNoMes = () => _repasses.ApurarDoMesAsync(_profissional, Inicio, "gerente");
        await deNovoNoMes.Should().ThrowAsync<InvalidOperationException>().WithMessage("*Já existe repasse apurado*");

        await _repasses.CancelarApuracaoAsync(apurado.Id, "lançado errado", "gerente");
        _db.ChangeTracker.Clear();
        (await _repasses.DoMesAsync(Inicio)).Single().Situacao.Should().Be(Clinica.Application.Modelos.SituacaoDoRepasseDoMes.AApurar);

        // Um fechamento por guia recebida (modelo de nov/2026) já pagou uma sessão do mês: apurar de novo é recusado.
        var atendimento = await _db.Atendimentos.SingleAsync();
        _db.Add(new RepasseFechamento
        {
            ProfissionalId = _profissional, Competencia = Inicio, RecebidosAte = Fim, ProfissionalNome = "Dra. Ana",
            Quantidade = 1, Valor = 53.17m, ConferidoPor = "financeiro",
            Itens = [new ItemRepasse { Origem = OrigemItemRepasse.Convenio, Chave = "G:1", AtendimentoId = atendimento.Id,
                PacienteId = _paciente, PacienteNome = "Maria Teste", DataAtendimento = Dia, ConvenioCodigo = Cod, ConvenioNome = "Unimed" }]
        });
        await _db.SaveChangesAsync();
        _db.ChangeTracker.Clear();
        var deNovo = () => _repasses.ApurarDoMesAsync(_profissional, Inicio, "gerente");
        await deNovo.Should().ThrowAsync<InvalidOperationException>().WithMessage("*fechamento de repasse por guia recebida*");
    }

    [Fact]
    public async Task Repasse_do_mes_escolhe_a_regra_por_convenio_item_a_item_e_paga_o_fixo_uma_vez_por_sessao()
    {
        await PrepararAsync(BaseRepasse.ValorPorAtendimento, 60m);
        // Uma regra só da eletro, por tipo: ela paga à parte; a acupuntura segue a geral de R$ 60.
        await _repasses.SalvarRegraAsync(new RegraRepasse
        {
            ProfissionalId = _profissional, Base = BaseRepasse.ValorPorAtendimento, ValorPorAtendimento = 25m,
            Ativa = true, VigenteDe = Inicio, ConvenioCodigo = Cod, TipoGuia = TipoCodigo.Eletroacupuntura
        }, "teste");
        await SessaoAsync(eletro: true, eletroObtida: false);

        var linha = (await _repasses.DoMesAsync(Inicio)).Single();
        linha.Itens.Select(i => i.Valor).Should().BeEquivalentTo([60m, 25m]);
        linha.Valor.Should().Be(85m);

        // Sem a regra da eletro, as duas caem na geral: o fixo é pago UMA vez na sessão.
        var daEletro = await _db.RegrasRepasse.SingleAsync(r => r.TipoGuia == TipoCodigo.Eletroacupuntura);
        _db.RegrasRepasse.Remove(daEletro);
        await _db.SaveChangesAsync();
        _db.ChangeTracker.Clear();
        (await _repasses.DoMesAsync(Inicio)).Single().Valor.Should().Be(60m);
    }
}

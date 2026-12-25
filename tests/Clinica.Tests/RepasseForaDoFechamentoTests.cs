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
/// D250 (homologação do PR 112, 23/12/2026): com dezembro já apurado, a sessão de pacote e a guia concluídas depois do
/// fechamento não entravam em repasse nenhum, e a lista de dezembro as mostrava com valor, sem bater com o apurado. A
/// regra é a da D94 para o recebimento atrasado: entram uma vez só, no primeiro mês aberto a partir do mês da sessão, com
/// a regra e o preço do dia dela; a linha do mês fechado diz para onde foram e não soma. Um teste por caso da decisão.
/// D293 (24/12/2026): e a lista do mês fechado é o que o fechamento gravou, somando o valor fechado, mesmo que o mês da
/// sessão seja reaberto ou que a sessão, a regra ou o preço mudem depois.
/// </summary>
public sealed class RepasseForaDoFechamentoTests : IDisposable
{
    private static readonly DateOnly Dezembro = new(2026, 12, 1);
    private static readonly DateOnly Janeiro = new(2027, 1, 1);
    private static readonly DateOnly Fevereiro = new(2027, 2, 1);
    private static readonly DateOnly Dia = new(2026, 12, 23);

    private readonly SqliteConnection _conn;
    private readonly ClinicaDbContext _db;
    private readonly ClinicaRepositorio _repo;
    private readonly RepasseService _repasses;
    private int _profissional;

    public RepasseForaDoFechamentoTests()
    {
        _conn = new SqliteConnection("DataSource=:memory:");
        _conn.Open();
        _db = new ClinicaDbContext(new DbContextOptionsBuilder<ClinicaDbContext>().UseSqlite(_conn).Options);
        _db.Database.EnsureCreated();
        _repo = new ClinicaRepositorio(_db);
        _repasses = new RepasseService(_repo);
    }

    public void Dispose() { _db.Dispose(); _conn.Dispose(); }

    /// <summary>O Dr. Caio, os preços do convênio e uma regra geral: valor fixo por sessão, ou percentual.</summary>
    private async Task PrepararAsync(decimal? fixo = null, decimal? percentual = null)
    {
        var pro = new Profissional { Nome = "Dr. Caio TESTE", RegistroConselho = "CRM-RJ 1" };
        _db.Add(pro);
        _db.PrecosConvenio.AddRange(
            new PrecoConvenio { ConvenioCodigo = "UnimedPadrao", Tipo = TipoCodigo.Acupuntura, Valor = 100m },
            new PrecoConvenio { ConvenioCodigo = "UnimedPadrao", Tipo = TipoCodigo.Eletroacupuntura, Valor = 240m });
        await _db.SaveChangesAsync();
        _profissional = pro.Id;
        await RegraAsync(fixo, percentual, Dezembro);
    }

    private Task RegraAsync(decimal? fixo, decimal? percentual, DateOnly desde) => _repasses.SalvarRegraAsync(new RegraRepasse
    {
        ProfissionalId = _profissional, Ativa = true, VigenteDe = desde, Percentual = percentual, ValorPorAtendimento = fixo,
        Base = fixo is null ? BaseRepasse.PercentualDaReceita : BaseRepasse.ValorPorAtendimento
    }, "teste");

    private async Task<Atendimento> SessaoAsync(string nome, DateOnly dia, bool particular, params TipoCodigo[] guias)
    {
        var paciente = particular
            ? new Paciente { Nome = nome, Sexo = Sexo.Feminino, Convenio = Convenio.Personalizado, ConvenioCodigo = ConvenioCadastro.CodigoParticular }
            : new Paciente { Nome = nome, Sexo = Sexo.Feminino, Convenio = Convenio.UnimedPadrao, ConvenioCodigo = "UnimedPadrao" };
        _db.Pacientes.Add(paciente);
        await _db.SaveChangesAsync();
        var atendimento = new Atendimento
        {
            PacienteId = paciente.Id, Data = dia, Modalidade = ModalidadeAtendimento.AcupunturaSimples,
            RealizadoEm = dia.ToDateTime(new TimeOnly(10, 30))
        };
        _db.Atendimentos.Add(atendimento);
        await _db.SaveChangesAsync();
        _db.Agendamentos.Add(new Agendamento
        {
            PacienteId = paciente.Id, ProfissionalId = _profissional, AtendimentoId = atendimento.Id,
            DataHora = dia.ToDateTime(new TimeOnly(10, 0)), Status = StatusAgendamento.Realizado,
            ModalidadePrevista = ModalidadeAtendimento.AcupunturaSimples
        });
        await _db.SaveChangesAsync();
        foreach (var tipo in guias) await GuiaAsync(atendimento, tipo);
        _db.ChangeTracker.Clear();
        return atendimento;
    }

    private async Task<CodigoFaturamento> GuiaAsync(Atendimento sessao, TipoCodigo tipo)
    {
        var codigo = new CodigoFaturamento
        {
            AtendimentoId = sessao.Id, Tipo = tipo, Ordem = tipo == TipoCodigo.Acupuntura ? OrdemCodigo.Primeiro : OrdemCodigo.Segundo,
            DataPrevistaFaturamento = sessao.Data, Status = StatusCodigo.Aberto
        };
        _db.Codigos.Add(codigo);
        await _db.SaveChangesAsync();
        _db.ChangeTracker.Clear();
        return codigo;
    }

    private Task<Atendimento> GuiaDeConvenioAsync(string nome, DateOnly dia) => SessaoAsync(nome, dia, particular: false, TipoCodigo.Acupuntura);

    /// <summary>A sessão particular que debitou um pacote do paciente (sem recebimento na sessão).</summary>
    private async Task<Atendimento> SessaoDePacoteAsync(string nome, DateOnly dia)
    {
        var sessao = await SessaoAsync(nome, dia, particular: true);
        await DebitarPacoteAsync(sessao);
        return sessao;
    }

    private async Task DebitarPacoteAsync(Atendimento sessao)
    {
        var pacote = new PacotePaciente
        {
            PacienteId = sessao.PacienteId, Nome = "Pacote 10 sessões", Tipo = TipoPacote.Sessoes, SessoesContratadas = 10,
            Valor = 1000m, DataCompra = Dezembro
        };
        _db.PacotesPaciente.Add(pacote);
        await _db.SaveChangesAsync();
        _db.ConsumosPacote.Add(new ConsumoPacote { PacotePacienteId = pacote.Id, Data = sessao.Data, AtendimentoId = sessao.Id });
        await _db.SaveChangesAsync();
        _db.ChangeTracker.Clear();
    }

    private async Task PagarAsync(Atendimento sessao, decimal valor, DateOnly dia)
    {
        _db.Lancamentos.Add(new LancamentoFinanceiro
        {
            Tipo = TipoLancamento.Entrada, Status = StatusLancamento.Realizado, Valor = valor, Data = dia, DataPagamento = dia,
            Descricao = "Sessão particular", AtendimentoId = sessao.Id, FormaPagamento = FormaPagamento.Pix
        });
        await _db.SaveChangesAsync();
        _db.ChangeTracker.Clear();
    }

    private async Task<LinhaDoRepasseDoMes?> LinhaAsync(DateOnly mes)
    {
        _db.ChangeTracker.Clear();
        return (await _repasses.DoMesAsync(mes)).SingleOrDefault();
    }

    private async Task<RepasseApurado> ApurarAsync(DateOnly mes)
    {
        _db.ChangeTracker.Clear();
        var apurado = await _repasses.ApurarDoMesAsync(_profissional, mes, "gerente");
        _db.ChangeTracker.Clear();
        return apurado;
    }

    /// <summary>Dezembro fechado com uma sessão de convênio do dia 03, para o fechamento ter o que pagar.</summary>
    private async Task<RepasseApurado> FecharDezembroAsync()
    {
        await GuiaDeConvenioAsync("Ana Antes TESTE", new DateOnly(2026, 12, 3));
        return await ApurarAsync(Dezembro);
    }

    [Fact]
    public async Task A_sessao_de_pacote_e_a_guia_entram_no_primeiro_mes_aberto_e_o_mes_fechado_diz_para_onde_foram()
    {
        await PrepararAsync(fixo: 60m);
        await FecharDezembroAsync();
        var pacote = await SessaoDePacoteAsync("Bia Pacote TESTE", Dia);
        var guia = await GuiaDeConvenioAsync("Caio Guia TESTE", Dia);

        var dezembro = (await LinhaAsync(Dezembro))!;
        dezembro.Valor.Should().Be(60m, "o fechado não muda");
        dezembro.Calculado.Should().Be(60m, "a lista das sessões bate com o apurado: o que ficou fora não soma (antes, 180)");
        foreach (var fora in new[] { pacote, guia })
            dezembro.Itens.Single(i => i.AtendimentoId == fora.Id).Should().Match<ItemDoRepasseDoMes>(i =>
                i.Valor == 0m && i.Motivo == "Ficou fora do fechamento: entra no repasse de janeiro de 2027");
        dezembro.ForaDoFechamento.Should().ContainSingle().Which.Should().Be((Janeiro, 2));

        var janeiro = (await LinhaAsync(Janeiro))!;
        janeiro.Itens.Should().HaveCount(2).And.OnlyContain(i => i.DeOutroMes && i.Valor == 60m && i.Motivo == null && i.Data == Dia);
        janeiro.Itens.Single(i => i.AtendimentoId == guia.Id).Nota.Should().Be("Ficou fora do fechamento de dezembro de 2026");
        janeiro.Itens.Single(i => i.AtendimentoId == pacote.Id).Nota
            .Should().Be($"{ContaDoRepasseDoMes.NotaSessaoDePacote} · Ficou fora do fechamento de dezembro de 2026");
        janeiro.Sessoes.Should().Be(0, "nenhuma sessão foi atendida em janeiro");
        janeiro.SessoesDeMesesApurados.Should().Be(2);
        janeiro.ForaDoFechamento.Should().BeEmpty("janeiro está aberto");
        janeiro.PodeApurar.Should().BeTrue();
    }

    [Fact]
    public async Task Entram_uma_vez_so_e_o_mes_que_pagou_continua_mostrando()
    {
        await PrepararAsync(fixo: 60m);
        await FecharDezembroAsync();
        var pacote = await SessaoDePacoteAsync("Bia Pacote TESTE", Dia);
        var guia = await GuiaDeConvenioAsync("Caio Guia TESTE", Dia);

        var apurado = await ApurarAsync(Janeiro);

        apurado.Valor.Should().Be(120m);
        var gravados = await _db.ItensRepasseApurado.Where(i => i.RepasseApuradoId == apurado.Id).ToListAsync();
        gravados.Select(i => (i.AtendimentoId, i.Chave.Split(':')[0], i.DataAtendimento, i.Valor))
            .Should().BeEquivalentTo([(pacote.Id, "S", Dia, 60m), (guia.Id, "C", Dia, 60m)]);
        (await LinhaAsync(Janeiro))!.Itens.Should().HaveCount(2).And.OnlyContain(i => i.Valor == 60m, "o mês fechado mostra o que pagou");
        (await LinhaAsync(Fevereiro)).Should().BeNull("cada uma entra uma vez só");
        var dezembro = (await LinhaAsync(Dezembro))!;
        dezembro.Calculado.Should().Be(60m);
        dezembro.Itens.Where(i => i.AtendimentoId == pacote.Id || i.AtendimentoId == guia.Id)
            .Should().HaveCount(2).And.OnlyContain(i => i.Valor == 0m && i.Motivo == "Paga no repasse de janeiro de 2027");
        dezembro.ForaDoFechamento.Should().ContainSingle().Which.Should().Be((Janeiro, 2));
    }

    [Fact]
    public async Task Com_janeiro_tambem_fechado_entram_em_fevereiro()
    {
        await PrepararAsync(fixo: 60m);
        await FecharDezembroAsync();
        await GuiaDeConvenioAsync("Davi Janeiro TESTE", new DateOnly(2027, 1, 12));
        await ApurarAsync(Janeiro);
        var pacote = await SessaoDePacoteAsync("Bia Pacote TESTE", Dia);
        var guia = await GuiaDeConvenioAsync("Caio Guia TESTE", Dia);

        (await LinhaAsync(Janeiro))!.Itens.Should().NotContain(i => i.AtendimentoId == pacote.Id || i.AtendimentoId == guia.Id);
        (await LinhaAsync(Fevereiro))!.Itens.Select(i => i.AtendimentoId).Should().BeEquivalentTo([pacote.Id, guia.Id]);
        (await LinhaAsync(Dezembro))!.ForaDoFechamento.Should().ContainSingle().Which.Should().Be((Fevereiro, 2));
        (await LinhaAsync(new DateOnly(2027, 3, 1))).Should().BeNull("fevereiro é o primeiro mês aberto");
    }

    [Fact]
    public async Task Com_dezembro_aberto_ficam_em_dezembro()
    {
        await PrepararAsync(fixo: 60m);
        await SessaoDePacoteAsync("Bia Pacote TESTE", Dia);
        await GuiaDeConvenioAsync("Caio Guia TESTE", Dia);

        (await LinhaAsync(Dezembro))!.Calculado.Should().Be(120m);
        (await LinhaAsync(Janeiro)).Should().BeNull();
    }

    [Fact]
    public async Task A_estornada_nao_entra()
    {
        await PrepararAsync(fixo: 60m);
        await FecharDezembroAsync();
        var pacote = await SessaoDePacoteAsync("Bia Pacote TESTE", Dia);
        var guia = await GuiaDeConvenioAsync("Caio Guia TESTE", Dia);
        await _db.Atendimentos.Where(a => a.Id == pacote.Id || a.Id == guia.Id)
            .ExecuteUpdateAsync(s => s.SetProperty(a => a.EstornadoEm, Dia.ToDateTime(new TimeOnly(18, 0))));

        (await LinhaAsync(Janeiro)).Should().BeNull();
        (await LinhaAsync(Dezembro))!.ForaDoFechamento.Should().BeEmpty();
    }

    [Fact]
    public async Task A_sem_regra_no_dia_dela_nao_entra()
    {
        await PrepararAsync(fixo: 60m);
        await FecharDezembroAsync();
        // A regra deixou de valer no dia 20: a sessão do dia 23 não tem regra.
        await _db.RegrasRepasse.ExecuteUpdateAsync(s => s.SetProperty(r => r.VigenteAte, new DateOnly(2026, 12, 20)));
        await SessaoDePacoteAsync("Bia Pacote TESTE", Dia);
        await GuiaDeConvenioAsync("Caio Guia TESTE", Dia);

        (await LinhaAsync(Janeiro)).Should().BeNull();
        (await LinhaAsync(Dezembro))!.ForaDoFechamento.Should().BeEmpty();
    }

    [Fact]
    public async Task A_de_antes_do_marco_nao_entra()
    {
        await PrepararAsync(fixo: 60m);
        await FecharDezembroAsync();
        await SessaoDePacoteAsync("Bia Pacote TESTE", new DateOnly(2026, 12, 10));
        await GuiaDeConvenioAsync("Caio Guia TESTE", new DateOnly(2026, 12, 10));
        // No MESMO repositório: ele guarda as configurações por alguns segundos e só esquece no que ele mesmo grava.
        await _repo.SalvarConfiguracaoAsync(RepasseService.ChaveRecebidosDesde, "2026-12-15");
        await _repo.SalvarAsync();

        (await LinhaAsync(Janeiro)).Should().BeNull();
        (await LinhaAsync(Dezembro))!.ForaDoFechamento.Should().BeEmpty("a de antes do marco diz só isso");
    }

    [Fact]
    public async Task A_apuracao_antiga_sem_itens_cobre_o_mes_inteiro()
    {
        await PrepararAsync(fixo: 60m);
        _db.RepassesApurados.Add(new RepasseApurado
        {
            ProfissionalId = _profissional, Inicio = Dezembro, Fim = new DateOnly(2026, 12, 31), Atendimentos = 1,
            BaseCalculo = 0m, Valor = 60m, RegraDescricao = "R$ 60,00 por atendimento", CriadoEm = new DateTime(2026, 12, 21, 18, 0, 0)
        });
        await _db.SaveChangesAsync();
        await SessaoDePacoteAsync("Bia Pacote TESTE", Dia);
        await GuiaDeConvenioAsync("Caio Guia TESTE", Dia);

        (await LinhaAsync(Janeiro)).Should().BeNull();
        (await LinhaAsync(Dezembro))!.ForaDoFechamento.Should().BeEmpty();
    }

    [Fact]
    public async Task Vale_a_regra_e_o_preco_do_dia_da_sessao()
    {
        await PrepararAsync(percentual: 50m);
        await FecharDezembroAsync();
        // Janeiro muda tudo: a regra passa a 10% e a tabela a R$ 999,00.
        await _db.RegrasRepasse.ExecuteUpdateAsync(s => s.SetProperty(r => r.VigenteAte, new DateOnly(2026, 12, 31)));
        _db.ChangeTracker.Clear();
        await RegraAsync(null, 10m, Janeiro);
        _db.PrecosConvenio.Add(new PrecoConvenio { ConvenioCodigo = "UnimedPadrao", Tipo = TipoCodigo.Acupuntura, Valor = 999m, VigenteDe = Janeiro });
        await _db.SaveChangesAsync();
        await GuiaDeConvenioAsync("Caio Guia TESTE", Dia);

        (await LinhaAsync(Janeiro))!.Itens.Should().ContainSingle().Which.Should().Match<ItemDoRepasseDoMes>(i => i.Base == 100m && i.Valor == 50m);
    }

    [Fact]
    public async Task O_valor_fixo_nao_se_repete_na_segunda_guia_lancada_depois_do_fechamento()
    {
        await PrepararAsync(fixo: 60m);
        var sessao = await GuiaDeConvenioAsync("Ana Antes TESTE", new DateOnly(2026, 12, 3));
        await ApurarAsync(Dezembro);

        await GuiaAsync(sessao, TipoCodigo.Eletroacupuntura);

        (await LinhaAsync(Janeiro)).Should().BeNull("o fixo da sessão já foi pago em dezembro");
        var dezembro = (await LinhaAsync(Dezembro))!;
        dezembro.Calculado.Should().Be(60m);
        dezembro.ForaDoFechamento.Should().BeEmpty();
    }

    [Fact]
    public async Task No_percentual_a_segunda_guia_entra_sozinha()
    {
        await PrepararAsync(percentual: 50m);
        var sessao = await GuiaDeConvenioAsync("Ana Antes TESTE", new DateOnly(2026, 12, 3));
        await ApurarAsync(Dezembro);

        await GuiaAsync(sessao, TipoCodigo.Eletroacupuntura);

        (await LinhaAsync(Janeiro))!.Itens.Should().ContainSingle().Which.Should().Match<ItemDoRepasseDoMes>(i =>
            i.TipoCodigo == TipoCodigo.Eletroacupuntura && i.Base == 240m && i.Valor == 120m);
        var dezembro = (await LinhaAsync(Dezembro))!;
        dezembro.Calculado.Should().Be(50m, "só a acupuntura, que o fechamento pagou");
        dezembro.ForaDoFechamento.Should().ContainSingle().Which.Should().Be((Janeiro, 1));
    }

    [Fact]
    public async Task A_sessao_ja_paga_pelo_recebimento_nao_e_paga_de_novo_pela_guia()
    {
        await PrepararAsync(fixo: 60m);
        // D207: a de convênio sem guia entra pelo que o paciente pagou no balcão. A guia dela é lançada depois.
        var sessao = await SessaoAsync("Eva Balcao TESTE", new DateOnly(2026, 12, 5), particular: false);
        await PagarAsync(sessao, 200m, new DateOnly(2026, 12, 5));
        await ApurarAsync(Dezembro);

        await GuiaAsync(sessao, TipoCodigo.Acupuntura);

        (await LinhaAsync(Janeiro)).Should().BeNull();
        var dezembro = (await LinhaAsync(Dezembro))!;
        // D293: a guia fica com R$ 0,00 e o motivo, e o recebimento que o fechamento pagou soma ao lado dela. Antes a lista
        // tinha só a guia: somava R$ 0,00 com R$ 60,00 fechados.
        dezembro.Itens.Should().HaveCount(2);
        dezembro.Itens.Single(i => i.TipoCodigo is not null).Should().Match<ItemDoRepasseDoMes>(i =>
            i.Valor == 0m && i.Motivo == "Paga no repasse de dezembro de 2026");
        dezembro.Itens.Single(i => i.TipoCodigo is null).Should().Match<ItemDoRepasseDoMes>(i =>
            i.Base == 200m && i.Valor == 60m && i.Motivo == null && i.Nota == "Paga neste fechamento; a sessão mudou depois");
        dezembro.Sessoes.Should().Be(1, "é uma sessão só");
        dezembro.ForaDoFechamento.Should().BeEmpty("foi paga neste mesmo repasse");
    }

    [Fact]
    public async Task Cancelada_a_apuracao_voltam_para_o_mes_delas()
    {
        await PrepararAsync(fixo: 60m);
        var fechamento = await FecharDezembroAsync();
        await SessaoDePacoteAsync("Bia Pacote TESTE", Dia);
        await GuiaDeConvenioAsync("Caio Guia TESTE", Dia);

        await _repasses.CancelarApuracaoAsync(fechamento.Id, "refazer", "gerente");

        (await LinhaAsync(Janeiro)).Should().BeNull();
        var dezembro = (await LinhaAsync(Dezembro))!;
        dezembro.Calculado.Should().Be(180m);
        dezembro.Itens.Should().OnlyContain(i => i.Motivo == null);
        (await ApurarAsync(Dezembro)).Valor.Should().Be(180m);
    }

    [Fact]
    public async Task Cancelada_a_apuracao_o_que_janeiro_ja_pagou_nao_volta()
    {
        await PrepararAsync(fixo: 60m);
        var fechamento = await FecharDezembroAsync();
        await SessaoDePacoteAsync("Bia Pacote TESTE", Dia);
        await GuiaDeConvenioAsync("Caio Guia TESTE", Dia);
        await ApurarAsync(Janeiro);

        await _repasses.CancelarApuracaoAsync(fechamento.Id, "refazer", "gerente");

        var dezembro = (await LinhaAsync(Dezembro))!;
        dezembro.Calculado.Should().Be(60m, "só a sessão do dia 03");
        dezembro.Itens.Where(i => i.Data == Dia).Should().HaveCount(2)
            .And.OnlyContain(i => i.Valor == 0m && i.Motivo == "Paga no repasse de janeiro de 2027");
    }

    [Fact]
    public async Task A_margem_conta_a_guia_uma_vez_no_mes_da_sessao()
    {
        await PrepararAsync(fixo: 60m);
        await FecharDezembroAsync();
        await GuiaDeConvenioAsync("Caio Guia TESTE", Dia);
        await ApurarAsync(Janeiro);
        var repo = new ClinicaRepositorio(_db);
        var margem = new MargemService(repo, new EstoqueService(repo), _repasses);

        foreach (var fim in new[] { new DateOnly(2026, 12, 31), new DateOnly(2027, 1, 31) })
        {
            var total = (await margem.CalcularAsync(Dezembro, fim)).Total;
            total.Receita.Should().Be(200m, "duas guias de R$ 100,00, com ou sem janeiro no período");
            total.Repasse.Should().Be(120m, "as duas sessões geraram repasse");
        }
    }

    // ── D293: a lista do mês fechado é o que o fechamento gravou ──────────────────────────────────────────────────

    /// <summary>A lista do mês fechado: soma o valor fechado e traz cada chave gravada uma vez, com a base e o valor dela.</summary>
    private async Task<LinhaDoRepasseDoMes> ConferirFechadoAsync(DateOnly mes, string quando)
    {
        var linha = (await LinhaAsync(mes))!;
        linha.Should().NotBeNull("o fechamento pagou ({0})", quando);
        var gravados = linha.Apuracao!.Itens.Where(i => i.CanceladoEm is null).ToList();
        linha.Itens.Sum(i => i.Valor).Should().Be(linha.Apuracao.Valor, "a lista soma o valor fechado ({0})", quando);
        linha.Itens.SelectMany(i => i.PartesGravadas).Select(p => (p.Chave, p.Base, p.Valor))
            .Should().BeEquivalentTo(gravados.Select(i => (i.Chave, i.Base, i.Valor)), "cada item gravado aparece uma vez ({0})", quando);
        return linha;
    }

    /// <summary>
    /// A Margem e a DRE do mesmo mês: a mesma receita por pagador e, quando nada da sessão saiu no repasse de outro mês, o
    /// mesmo repasse (a Margem conta no mês da sessão o que a DRE conta no mês em que o repasse sai, D290).
    /// </summary>
    private async Task ConferirMargemEDreAsync(DateOnly mes, string quando, bool comRepasse = true)
    {
        _db.ChangeTracker.Clear();
        var repo = new ClinicaRepositorio(_db);
        var margem = await new MargemService(repo, new EstoqueService(repo), _repasses).SessoesAsync(mes, mes.AddMonths(1).AddDays(-1));
        var dre = await new DreGerencialService(repo, new ValorDoAtendimentoService(repo, new PrecoConvenioService(repo)), _repasses)
            .CalcularAsync(mes.Year, mes.Month);
        dre.Pagadores.Where(p => p.Atendimentos > 0).Select(p => (p.Nome, p.Receita, comRepasse ? p.Repasse : 0m)).Should().BeEquivalentTo(
            margem.GroupBy(s => s.Pagador).Select(g => (g.Key, g.Sum(s => s.Receita), comRepasse ? g.Sum(s => s.Repasse) : 0m)), "{0}", quando);
    }

    [Theory]
    [InlineData(null, 23.5)]
    [InlineData(60, 60)]
    public async Task D293_reabrir_o_mes_da_sessao_nao_tira_a_sessao_da_lista_do_mes_que_a_pagou(int? fixo, double pago)
    {
        await PrepararAsync(fixo, fixo is null ? 50m : null);
        var fechamento = await FecharDezembroAsync();
        var sessao = await SessaoAsync("Bia Paga Depois TESTE", new DateOnly(2026, 12, 8), particular: true);
        await PagarAsync(sessao, 47m, new DateOnly(2027, 1, 10));
        var valor = (decimal)pago;
        (await ApurarAsync(Janeiro)).Valor.Should().Be(valor);
        await ConferirFechadoAsync(Janeiro, "dezembro fechado");
        await ConferirMargemEDreAsync(Dezembro, "dezembro fechado", comRepasse: false);

        await _repasses.CancelarApuracaoAsync(fechamento.Id, "refazer", "gerente");
        var janeiro = await ConferirFechadoAsync(Janeiro, "dezembro reaberto");
        janeiro.Itens.Should().ContainSingle().Which.Should().Match<ItemDoRepasseDoMes>(i =>
            i.AtendimentoId == sessao.Id && i.Base == 47m && i.Valor == valor && i.DeOutroMes && !i.SoNoFechamento
            && i.Nota == "Paga depois da apuração de dezembro de 2026", "antes a lista ficava vazia com o valor fechado");
        (await LinhaAsync(Dezembro))!.Itens.Single(i => i.AtendimentoId == sessao.Id).Motivo.Should().Be("Paga no repasse de janeiro de 2027");
        await ConferirMargemEDreAsync(Dezembro, "dezembro reaberto", comRepasse: false);
        await ConferirMargemEDreAsync(Janeiro, "dezembro reaberto");

        await ApurarAsync(Dezembro);
        (await ConferirFechadoAsync(Janeiro, "dezembro refeito")).Apuracao!.Valor.Should().Be(valor, "refazer dezembro não muda janeiro");
        await ConferirFechadoAsync(Dezembro, "dezembro refeito");
        await ConferirMargemEDreAsync(Dezembro, "dezembro refeito", comRepasse: false);
    }

    [Fact]
    public async Task D293_reabrir_o_mes_da_guia_e_do_pacote_tambem_nao_os_tira_da_lista()
    {
        await PrepararAsync(fixo: 60m);
        var fechamento = await FecharDezembroAsync();
        await SessaoDePacoteAsync("Bia Pacote TESTE", Dia);
        await GuiaDeConvenioAsync("Caio Guia TESTE", Dia);
        await ApurarAsync(Janeiro);

        await _repasses.CancelarApuracaoAsync(fechamento.Id, "refazer", "gerente");

        (await ConferirFechadoAsync(Janeiro, "dezembro reaberto")).Itens.Should().HaveCount(2)
            .And.OnlyContain(i => i.DeOutroMes && !i.SoNoFechamento && i.Valor == 60m && i.Nota!.Contains("Ficou fora do fechamento de dezembro de 2026"));
        await ConferirMargemEDreAsync(Dezembro, "dezembro reaberto", comRepasse: false);
    }

    [Fact]
    public async Task D293_mudar_a_regra_e_o_preco_depois_nao_refaz_a_conta_do_mes_fechado()
    {
        await PrepararAsync(percentual: 50m);
        var paga = await SessaoAsync("Bia Particular TESTE", Dia, particular: true);
        await PagarAsync(paga, 200m, Dia);
        await FecharDezembroAsync();
        await _db.RegrasRepasse.ExecuteUpdateAsync(s => s.SetProperty(r => r.Percentual, 10m));
        await _db.PrecosConvenio.ExecuteUpdateAsync(s => s.SetProperty(p => p.Valor, 300m));

        var dezembro = await ConferirFechadoAsync(Dezembro, "regra e preço novos");
        dezembro.Apuracao!.Valor.Should().Be(150m, "50% de R$ 100,00 e de R$ 200,00");
        var guia = dezembro.Itens.Single(i => i.TipoCodigo is not null);
        guia.Should().Match<ItemDoRepasseDoMes>(i => i.Base == 100m && i.Valor == 50m && i.BaseDeHoje == 300m);
        dezembro.Itens.Should().OnlyContain(i => i.Regra == dezembro.Apuracao.RegraDescricao, "a lista mostra o valor que pagou, e não o de hoje");
        // A receita é a de hoje nas duas telas, e o repasse é o que foi pago.
        await ConferirMargemEDreAsync(Dezembro, "regra e preço novos");
    }

    [Theory]
    [InlineData("estornada", "Paga neste fechamento; a sessão foi estornada depois")]
    [InlineData("recebimento cancelado", "Paga neste fechamento; a sessão mudou depois")]
    [InlineData("outro profissional", "Paga neste fechamento; a sessão mudou depois")]
    [InlineData("marco depois", null)]
    public async Task D293_a_sessao_que_mudou_depois_continua_na_lista_do_fechamento(string mudanca, string? nota)
    {
        await PrepararAsync(percentual: 50m);
        var sessao = await SessaoAsync("Bia Mudou TESTE", Dia, particular: true);
        await PagarAsync(sessao, 80m, Dia);
        await ApurarAsync(Dezembro);

        switch (mudanca)
        {
            case "estornada":
                await _db.Atendimentos.Where(a => a.Id == sessao.Id).ExecuteUpdateAsync(s => s.SetProperty(a => a.EstornadoEm, new DateTime(2027, 1, 4)));
                break;
            case "recebimento cancelado":
                await _db.Lancamentos.Where(l => l.AtendimentoId == sessao.Id).ExecuteUpdateAsync(s => s.SetProperty(l => l.Status, StatusLancamento.Cancelado));
                break;
            case "outro profissional":
                var outro = new Profissional { Nome = "Dra. Outra TESTE", RegistroConselho = "CRM-RJ 2" };
                _db.Add(outro);
                await _db.SaveChangesAsync();
                await _db.Agendamentos.Where(a => a.AtendimentoId == sessao.Id).ExecuteUpdateAsync(s => s.SetProperty(a => a.ProfissionalId, outro.Id));
                break;
            default:
                _db.Configuracoes.Add(new ConfiguracaoGlobal { Chave = RepasseService.ChaveRecebidosDesde, Valor = "2027-01-01" });
                await _db.SaveChangesAsync();
                break;
        }
        _db.ChangeTracker.Clear();

        var linhas = await _repasses.DoMesAsync(Dezembro);
        var dezembro = linhas.Single(l => l.ProfissionalId == _profissional);
        dezembro.Itens.Sum(i => i.Valor).Should().Be(40m).And.Be(dezembro.Apuracao!.Valor);
        var pago = dezembro.Itens.Single(i => i.Valor == 40m);
        pago.Should().Match<ItemDoRepasseDoMes>(i => i.Base == 80m && i.Paciente == "Bia Mudou TESTE" && i.Data == Dia && !i.DeOutroMes && i.Motivo == null);
        pago.Nota.Should().Be(nota);
        dezembro.Sessoes.Should().Be(mudanca is "estornada" or "outro profissional" ? 0 : 1, "a lista mostra o que pagou sem contar sessão a mais");
        await ConferirMargemEDreAsync(Dezembro, mudanca);
    }

    [Fact]
    public async Task O_banco_devolve_os_atendimentos_pelo_numero_com_os_estornados()
    {
        await PrepararAsync(percentual: 50m);
        var estornada = await GuiaDeConvenioAsync("Ana Estornada TESTE", Dia);
        var outra = await GuiaDeConvenioAsync("Bia Fora TESTE", Dia);
        await _db.Atendimentos.Where(a => a.Id == estornada.Id).ExecuteUpdateAsync(s => s.SetProperty(a => a.EstornadoEm, new DateTime(2027, 1, 4)));

        var lidos = await _repo.AtendimentosPorIdAsync([estornada.Id]);
        lidos.Should().ContainSingle().Which.Should().Match<Atendimento>(a =>
            a.Id == estornada.Id && a.Estornado && a.Paciente!.Nome == "Ana Estornada TESTE" && a.Codigos.Count == 1);
        (await _repo.AtendimentosPorIdAsync([])).Should().BeEmpty();
        lidos.Should().NotContain(a => a.Id == outra.Id);
    }

    [Fact]
    public async Task O_banco_devolve_so_as_sessoes_que_nenhuma_apuracao_viva_pagou()
    {
        await PrepararAsync(percentual: 50m);
        var fechamento = await FecharDezembroAsync();
        var pacote = await SessaoDePacoteAsync("Bia Pacote TESTE", Dia);
        var guia = await GuiaDeConvenioAsync("Caio Guia TESTE", Dia);
        await SessaoAsync("Dora Sem Nada TESTE", Dia, particular: true);
        var repo = new ClinicaRepositorio(_db);

        (await repo.SessoesForaDoRepasseAsync(Dezembro, new DateOnly(2026, 12, 31))).Should().Equal(pacote.Id, guia.Id);
        (await repo.SessoesForaDoRepasseAsync(Janeiro, new DateOnly(2027, 1, 31))).Should().BeEmpty();

        await _repasses.CancelarApuracaoAsync(fechamento.Id, "refazer", "gerente");
        (await repo.SessoesForaDoRepasseAsync(Dezembro, new DateOnly(2026, 12, 31))).Should().HaveCount(3, "o item cancelado não segura a sessão");
    }

    [Fact]
    public void As_frases_da_linha()
    {
        ContaDoRepasseDoMes.ForaDesteFechamento(Janeiro, 1).Should().Be("1 sessão tem valor fora deste fechamento: vai no repasse de janeiro de 2027");
        ContaDoRepasseDoMes.ForaDesteFechamento(Janeiro, 3).Should().Be("3 sessões têm valor fora deste fechamento: vai no repasse de janeiro de 2027");
        ContaDoRepasseDoMes.ValorDoFechamento("50% da receita").Should().Be("50% da receita");
        foreach (var varios in new[] { null, "", "—", "3 valores diferentes" })
            ContaDoRepasseDoMes.ValorDoFechamento(varios).Should().Be("valor do fechamento");
        ContaDoRepasseDoMes.PagasDepoisDaApuracao(1).Should().Be("1 sessão de mês já fechado, que ficou fora daquele fechamento");
        ContaDoRepasseDoMes.PagasDepoisDaApuracao(2).Should().Be("2 sessões de meses já fechados, que ficaram fora daqueles fechamentos");
    }
}

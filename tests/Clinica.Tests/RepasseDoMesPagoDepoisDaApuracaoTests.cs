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
/// D94, passos 2 a 4 (homologação do PR 108, caso F1.6, dez/2026): a sessão particular paga DEPOIS da apuração
/// do mês dela nunca entrava em repasse nenhum, e cancelar e refazer uma apuração podia pagar o mesmo dinheiro
/// duas vezes. Agora cada apuração grava o que pagou em <c>ItensRepasseApurado</c> (chave única entre as linhas
/// vivas), a base é o recebido que ainda não está num item vivo, o pagamento que chega depois da apuração entra
/// no primeiro mês aberto a partir do mês do pagamento ("Paga depois da apuração de …"), o valor fixo entra uma
/// vez só, e a apuração antiga, sem itens, cobre o período dela e os pagamentos até o dia em que foi gravada.
/// </summary>
public sealed class RepasseDoMesPagoDepoisDaApuracaoTests : IDisposable
{
    private static readonly DateOnly Dezembro = new(2026, 12, 1);
    private static readonly DateOnly Janeiro = new(2027, 1, 1);
    private static readonly DateOnly Fevereiro = new(2027, 2, 1);

    private readonly SqliteConnection _conn;
    private readonly ClinicaDbContext _db;
    private readonly RepasseService _repasses;
    private int _profissional;

    public RepasseDoMesPagoDepoisDaApuracaoTests()
    {
        _conn = new SqliteConnection("DataSource=:memory:");
        _conn.Open();
        _db = new ClinicaDbContext(new DbContextOptionsBuilder<ClinicaDbContext>().UseSqlite(_conn).Options);
        _db.Database.EnsureCreated();
        _repasses = new RepasseService(new ClinicaRepositorio(_db));
    }

    public void Dispose() { _db.Dispose(); _conn.Dispose(); }

    /// <summary>A Dra. Ana com uma regra geral: 50% da receita, ou o valor fixo informado.</summary>
    private async Task PrepararAsync(decimal? fixo = null)
    {
        var pro = new Profissional { Nome = "Dra. Ana", RegistroConselho = "CRM-RJ 1" };
        _db.Add(pro);
        await _db.SaveChangesAsync();
        _profissional = pro.Id;
        await _repasses.SalvarRegraAsync(fixo is { } valor
            ? new RegraRepasse { ProfissionalId = _profissional, Base = BaseRepasse.ValorPorAtendimento, ValorPorAtendimento = valor, Ativa = true, VigenteDe = Dezembro }
            : new RegraRepasse { ProfissionalId = _profissional, Base = BaseRepasse.PercentualDaReceita, Percentual = 50m, Ativa = true, VigenteDe = Dezembro },
            "teste");
    }

    /// <summary>Uma sessão particular realizada (ficha particular, código não aplicável), sem pagamento.</summary>
    private async Task<Atendimento> SessaoAsync(string nome, DateOnly dia)
    {
        var paciente = new Paciente { Nome = nome, Sexo = Sexo.Feminino, Convenio = Convenio.Personalizado, ConvenioCodigo = ConvenioCadastro.CodigoParticular };
        _db.Pacientes.Add(paciente);
        await _db.SaveChangesAsync();
        var atendimento = new Atendimento
        {
            PacienteId = paciente.Id, Data = dia, Modalidade = ModalidadeAtendimento.AcupunturaSimples,
            RealizadoEm = dia.ToDateTime(new TimeOnly(10, 30))
        };
        _db.Atendimentos.Add(atendimento);
        await _db.SaveChangesAsync();
        _db.Codigos.Add(new CodigoFaturamento
        {
            AtendimentoId = atendimento.Id, Tipo = TipoCodigo.Acupuntura, Ordem = OrdemCodigo.Primeiro,
            DataPrevistaFaturamento = dia, Status = StatusCodigo.NaoAplicavel
        });
        _db.Agendamentos.Add(new Agendamento
        {
            PacienteId = paciente.Id, ProfissionalId = _profissional, AtendimentoId = atendimento.Id,
            DataHora = dia.ToDateTime(new TimeOnly(10, 0)), Status = StatusAgendamento.Realizado,
            ModalidadePrevista = ModalidadeAtendimento.AcupunturaSimples
        });
        await _db.SaveChangesAsync();
        return atendimento;
    }

    /// <summary>O paciente paga a sessão no dia informado (receita realizada ligada ao atendimento).</summary>
    private async Task<LancamentoFinanceiro> PagarAsync(Atendimento sessao, decimal valor, DateOnly dia)
    {
        var l = new LancamentoFinanceiro
        {
            Tipo = TipoLancamento.Entrada, Status = StatusLancamento.Realizado, Valor = valor, Data = dia, DataPagamento = dia,
            Descricao = "Sessão particular", AtendimentoId = sessao.Id, FormaPagamento = FormaPagamento.Pix
        };
        _db.Lancamentos.Add(l);
        await _db.SaveChangesAsync();
        _db.ChangeTracker.Clear();
        return l;
    }

    private async Task<LinhaDoRepasseDoMes?> LinhaAsync(DateOnly mes)
    {
        _db.ChangeTracker.Clear();
        return (await _repasses.DoMesAsync(mes)).SingleOrDefault();
    }

    private async Task<RepasseApurado> ApurarAsync(DateOnly mes)
    {
        var apurado = await _repasses.ApurarDoMesAsync(_profissional, mes, "gerente");
        _db.ChangeTracker.Clear();
        return apurado;
    }

    [Fact]
    public async Task Paga_depois_da_apuracao_entra_no_mes_do_pagamento_com_o_motivo_e_uma_vez_so()
    {
        await PrepararAsync();
        var paga = await SessaoAsync("Ana Pagou", new DateOnly(2026, 12, 3));
        var depois = await SessaoAsync("Bia Paga Depois", new DateOnly(2026, 12, 8));
        await PagarAsync(paga, 200m, new DateOnly(2026, 12, 3));
        await ApurarAsync(Dezembro);

        var lancamento = await PagarAsync(depois, 120m, new DateOnly(2027, 1, 10));

        var dezembro = (await LinhaAsync(Dezembro))!;
        dezembro.Situacao.Should().Be(SituacaoDoRepasseDoMes.Apurado);
        dezembro.Itens.Single(i => i.AtendimentoId == depois.Id).Should().Match<ItemDoRepasseDoMes>(i =>
            i.Valor == 0m && i.Motivo == "Paga depois da apuração: entra no repasse de janeiro de 2027");

        var janeiro = (await LinhaAsync(Janeiro))!;
        var item = janeiro.Itens.Should().ContainSingle().Subject;
        item.AtendimentoId.Should().Be(depois.Id);
        item.Data.Should().Be(new DateOnly(2026, 12, 8), "a data é a da sessão");
        item.Base.Should().Be(120m);
        item.Valor.Should().Be(60m);
        item.Motivo.Should().BeNull("o pagamento conta no valor");
        item.Nota.Should().Be("Paga depois da apuração de dezembro de 2026");
        item.DeOutroMes.Should().BeTrue();
        janeiro.Sessoes.Should().Be(0, "nenhuma sessão foi atendida em janeiro");
        janeiro.SessoesDeMesesApurados.Should().Be(1);
        janeiro.PodeApurar.Should().BeTrue();
        ContaDoRepasseDoMes.LinhasCsv([janeiro])[0][^1].Should().Be("Paga depois da apuração de dezembro de 2026");

        var apuradoJaneiro = await ApurarAsync(Janeiro);
        apuradoJaneiro.Valor.Should().Be(60m);
        var gravado = await _db.ItensRepasseApurado.SingleAsync(i => i.RepasseApuradoId == apuradoJaneiro.Id);
        gravado.Chave.Should().Be($"P:{lancamento.Id}");
        gravado.LancamentoFinanceiroId.Should().Be(lancamento.Id);
        gravado.DataAtendimento.Should().Be(new DateOnly(2026, 12, 8));

        (await LinhaAsync(Fevereiro)).Should().BeNull("o pagamento entra uma vez só");
        (await LinhaAsync(Janeiro))!.Itens.Single().Valor.Should().Be(60m, "janeiro apurado continua mostrando o que pagou");
    }

    /// <summary>
    /// D290: a receita é da sessão. Paga depois da apuração, inteira ou em parte, ela conta na Margem do mês da sessão, com o
    /// repasse que gerou, antes e depois de janeiro ser apurado; em dezembro com janeiro conta uma vez só.
    /// </summary>
    [Theory]
    [InlineData(null, 220, 110)]
    [InlineData(80, 220, 160)]
    public async Task D290_a_margem_do_mes_da_sessao_conta_o_que_foi_pago_depois_da_apuracao(int? fixo, int receita, int repasse)
    {
        await PrepararAsync(fixo);
        var emParte = await SessaoAsync("Ana Pagou em Duas", new DateOnly(2026, 12, 3));
        var depois = await SessaoAsync("Bia Paga Depois", new DateOnly(2026, 12, 8));
        await PagarAsync(emParte, 70m, new DateOnly(2026, 12, 3));
        await ApurarAsync(Dezembro);
        await PagarAsync(emParte, 30m, new DateOnly(2027, 1, 9));
        await PagarAsync(depois, 120m, new DateOnly(2027, 1, 10));

        async Task ConferirAsync(string quando)
        {
            foreach (var fim in new[] { new DateOnly(2026, 12, 31), new DateOnly(2027, 1, 31) })
            {
                _db.ChangeTracker.Clear();
                var repo = new ClinicaRepositorio(_db);
                var m = await new MargemService(repo, new EstoqueService(repo), _repasses).CalcularAsync(Dezembro, fim);
                m.SessoesSemReceita.Should().Be(0, "as duas estão pagas ({0}, até {1})", quando, fim);
                m.Total.Receita.Should().Be(receita, "{0}, até {1}", quando, fim);
                m.Total.Repasse.Should().Be(repasse, "{0}, até {1}", quando, fim);
            }
        }

        // O valor de cada repasse não muda: dezembro segue com o que a apuração dele pagou e janeiro paga só o que chegou
        // depois, uma vez (D94 e D250). O fixo da Ana já saiu em dezembro.
        async Task ConferirRepassesAsync()
        {
            (await LinhaAsync(Dezembro))!.Calculado.Should().Be(fixo ?? 35m);
            (await LinhaAsync(Janeiro))!.Calculado.Should().Be(repasse - (fixo ?? 35m));
            (await LinhaAsync(Fevereiro)).Should().BeNull("cada pagamento entra uma vez só");
        }

        await ConferirAsync("janeiro aberto");
        await ConferirRepassesAsync();
        (await ApurarAsync(Janeiro)).Valor.Should().Be(repasse - (fixo ?? 35m));
        await ConferirAsync("janeiro apurado");
        await ConferirRepassesAsync();
    }

    [Fact]
    public async Task Cancelar_e_refazer_a_apuracao_nao_paga_duas_vezes_o_pagamento_que_outro_mes_ja_pagou()
    {
        await PrepararAsync();
        var sessao = await SessaoAsync("Carla", new DateOnly(2026, 12, 5));
        var outra = await SessaoAsync("Dora", new DateOnly(2026, 12, 6));
        await PagarAsync(outra, 100m, new DateOnly(2026, 12, 6));
        var dezembro = await ApurarAsync(Dezembro);
        await PagarAsync(sessao, 300m, new DateOnly(2027, 1, 4));
        await ApurarAsync(Janeiro);

        await _repasses.CancelarApuracaoAsync(dezembro.Id, "refazer", "gerente");
        var refeito = (await LinhaAsync(Dezembro))!;

        refeito.Situacao.Should().Be(SituacaoDoRepasseDoMes.AApurar);
        refeito.Itens.Single(i => i.AtendimentoId == sessao.Id).Should().Match<ItemDoRepasseDoMes>(i =>
            i.Base == 0m && i.Valor == 0m && i.Motivo == "Paga no repasse de janeiro de 2027");
        refeito.Calculado.Should().Be(50m, "só a sessão paga em dezembro");
        (await ApurarAsync(Dezembro)).Valor.Should().Be(50m);
        (await _db.ItensRepasseApurado.CountAsync(i => i.CanceladoEm == null)).Should().Be(2);
    }

    [Fact]
    public async Task Cancelar_a_apuracao_devolve_os_itens_e_a_nova_apuracao_os_grava_de_novo()
    {
        await PrepararAsync();
        var sessao = await SessaoAsync("Elisa", new DateOnly(2026, 12, 9));
        var pagamento = await PagarAsync(sessao, 150m, new DateOnly(2026, 12, 9));
        var primeira = await ApurarAsync(Dezembro);
        (await _db.ItensRepasseApurado.SingleAsync()).Should().Match<ItemRepasseApurado>(i =>
            i.Chave == $"P:{pagamento.Id}" && i.Base == 150m && i.Valor == 75m && i.CanceladoEm == null);

        await _repasses.CancelarApuracaoAsync(primeira.Id, "lançado errado", "gerente");
        _db.ChangeTracker.Clear();

        var estornado = await _db.ItensRepasseApurado.SingleAsync();
        estornado.CanceladoEm.Should().NotBeNull("o item volta a valer para outra apuração");
        estornado.CanceladoEm.Should().Be((await _db.RepassesApurados.SingleAsync()).CanceladoEm);
        (await LinhaAsync(Dezembro))!.Calculado.Should().Be(75m);
        (await ApurarAsync(Dezembro)).Valor.Should().Be(75m);
        (await _db.ItensRepasseApurado.CountAsync()).Should().Be(2);
        (await _db.ItensRepasseApurado.CountAsync(i => i.CanceladoEm == null)).Should().Be(1);
    }

    [Fact]
    public async Task O_banco_recusa_o_mesmo_pagamento_em_duas_apuracoes_vivas()
    {
        await PrepararAsync();
        var sessao = await SessaoAsync("Fabi", new DateOnly(2026, 12, 10));
        var pagamento = await PagarAsync(sessao, 80m, new DateOnly(2026, 12, 10));
        var apurado = await ApurarAsync(Dezembro);

        _db.ItensRepasseApurado.Add(new ItemRepasseApurado
        {
            RepasseApuradoId = apurado.Id, AtendimentoId = sessao.Id, DataAtendimento = new DateOnly(2026, 12, 10),
            Chave = $"P:{pagamento.Id}", LancamentoFinanceiroId = pagamento.Id, Base = 80m, Valor = 40m
        });
        var gravar = () => _db.SaveChangesAsync();

        await gravar.Should().ThrowAsync<DbUpdateException>();
    }

    [Fact]
    public async Task Pagamento_registrado_com_data_de_um_mes_ja_apurado_entra_no_primeiro_mes_aberto()
    {
        await PrepararAsync();
        var sessao = await SessaoAsync("Gabi", new DateOnly(2026, 12, 11));
        var deDezembro = await SessaoAsync("Ines", new DateOnly(2026, 12, 12));
        await PagarAsync(deDezembro, 100m, new DateOnly(2026, 12, 12));
        var outra = await SessaoAsync("Hugo", new DateOnly(2027, 1, 11));
        await PagarAsync(outra, 100m, new DateOnly(2027, 1, 11));
        await ApurarAsync(Dezembro);
        await ApurarAsync(Janeiro);

        // O pagamento de dezembro foi lançado com a data de 20/01, depois das duas apurações.
        await PagarAsync(sessao, 200m, new DateOnly(2027, 1, 20));

        (await LinhaAsync(Janeiro))!.Itens.Should().NotContain(i => i.AtendimentoId == sessao.Id && i.Valor > 0m);
        var fevereiro = (await LinhaAsync(Fevereiro))!;
        fevereiro.Itens.Single().Should().Match<ItemDoRepasseDoMes>(i =>
            i.AtendimentoId == sessao.Id && i.Valor == 100m && i.Nota == "Paga depois da apuração de dezembro de 2026");
        (await LinhaAsync(Dezembro))!.Itens.Single(i => i.AtendimentoId == sessao.Id).Motivo
            .Should().Be("Paga depois da apuração: entra no repasse de fevereiro de 2027");
    }

    [Fact]
    public async Task O_valor_fixo_entra_uma_vez_so_mesmo_com_dois_pagamentos_em_meses_diferentes()
    {
        await PrepararAsync(fixo: 80m);
        var sessao = await SessaoAsync("Iris", new DateOnly(2026, 12, 12));
        var outra = await SessaoAsync("Julia", new DateOnly(2026, 12, 13));
        await PagarAsync(outra, 100m, new DateOnly(2026, 12, 13));
        await ApurarAsync(Dezembro);

        await PagarAsync(sessao, 100m, new DateOnly(2027, 1, 5));
        var janeiro = (await LinhaAsync(Janeiro))!;
        janeiro.Itens.Single().Valor.Should().Be(80m, "o fixo da sessão entra quando ela é paga");
        await ApurarAsync(Janeiro);

        await PagarAsync(sessao, 50m, new DateOnly(2027, 2, 3));
        var fevereiro = (await LinhaAsync(Fevereiro))!;
        fevereiro.Itens.Single().Should().Match<ItemDoRepasseDoMes>(i => i.Base == 50m && i.Valor == 0m,
            "o valor fixo já entrou em janeiro");
        fevereiro.Calculado.Should().Be(0m);
    }

    /// <summary>
    /// D293 (24/12/2026): a sessão de valor fixo de um mês fechado, paga em partes em dois meses ainda abertos, contava o
    /// fixo nos dois. A previsão conta só no primeiro, que é o que o fechamento em ordem já gravava. Fechando antes o mês
    /// seguinte, ele leva o pagamento com R$ 0,00 e o fixo sai no outro: uma vez só, nas duas ordens.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task D293_com_dois_meses_abertos_o_valor_fixo_conta_so_no_primeiro(bool emOrdem)
    {
        await PrepararAsync(fixo: 80m);
        var sessao = await SessaoAsync("Iris", new DateOnly(2026, 12, 12));
        await PagarAsync(await SessaoAsync("Julia", new DateOnly(2026, 12, 13)), 100m, new DateOnly(2026, 12, 13));
        await ApurarAsync(Dezembro);
        // A segunda parte é lançada antes da primeira: quem decide é o mês do pagamento, não a ordem em que foi lançado.
        await PagarAsync(sessao, 50m, new DateOnly(2027, 2, 3));
        await PagarAsync(sessao, 100m, new DateOnly(2027, 1, 5));
        // Uma sessão de fevereiro, para o mês ter o que fechar mesmo quando o fixo da Iris não é dele.
        await PagarAsync(await SessaoAsync("Lia", new DateOnly(2027, 2, 8)), 100m, new DateOnly(2027, 2, 8));

        async Task ConferirAsync(string quando)
        {
            (await LinhaAsync(Janeiro))!.Itens.Single(i => i.AtendimentoId == sessao.Id)
                .Should().Match<ItemDoRepasseDoMes>(i => i.Base == 100m && i.Valor == 80m, quando);
            (await LinhaAsync(Fevereiro))!.Itens.Single(i => i.AtendimentoId == sessao.Id)
                .Should().Match<ItemDoRepasseDoMes>(i => i.Base == 50m && i.Valor == 0m && i.Motivo == null, quando);
        }

        await ConferirAsync("com os dois abertos");
        (await ApurarAsync(emOrdem ? Janeiro : Fevereiro)).Valor.Should().Be(80m);
        await ConferirAsync("com um fechado");
        (await ApurarAsync(emOrdem ? Fevereiro : Janeiro)).Valor.Should().Be(80m);
        await ConferirAsync("com os dois fechados");
        (await _db.ItensRepasseApurado.Where(i => i.AtendimentoId == sessao.Id && i.CanceladoEm == null).Select(i => i.Valor).ToListAsync())
            .Sum().Should().Be(80m, "o fixo da sessão é pago uma vez só");
    }

    [Fact]
    public async Task Apuracao_antiga_sem_itens_cobre_o_periodo_e_os_pagamentos_ate_o_dia_em_que_foi_gravada()
    {
        await PrepararAsync();
        var antes = await SessaoAsync("Lia Paga Antes", new DateOnly(2026, 12, 14));
        var depois = await SessaoAsync("Mara Paga Depois", new DateOnly(2026, 12, 15));
        // A apuração de dezembro gravada antes da tabela de itens, em 05/01: sem itens.
        _db.RepassesApurados.Add(new RepasseApurado
        {
            ProfissionalId = _profissional, Inicio = Dezembro, Fim = new DateOnly(2026, 12, 31), Atendimentos = 1,
            BaseCalculo = 100m, Valor = 50m, RegraDescricao = "50% da receita", CriadoEm = new DateTime(2027, 1, 5, 18, 0, 0)
        });
        await _db.SaveChangesAsync();
        await PagarAsync(antes, 100m, new DateOnly(2027, 1, 5));
        await PagarAsync(depois, 60m, new DateOnly(2027, 1, 8));

        var dezembro = (await LinhaAsync(Dezembro))!;
        dezembro.Itens.Single(i => i.AtendimentoId == antes.Id).Base.Should().Be(100m, "pago até o dia da apuração: ela pagou");
        dezembro.Itens.Single(i => i.AtendimentoId == depois.Id).Motivo.Should().StartWith("Paga depois da apuração");

        var janeiro = (await LinhaAsync(Janeiro))!;
        janeiro.Itens.Should().ContainSingle(i => i.AtendimentoId == depois.Id && i.Valor == 30m);
        janeiro.Itens.Should().NotContain(i => i.AtendimentoId == antes.Id);
    }

    [Fact]
    public async Task Sessao_de_pacote_entra_pelo_valor_fixo_da_regra_e_na_de_percentual_continua_sem_valor()
    {
        await PrepararAsync(fixo: 70m);
        var sessao = await SessaoAsync("Nina Pacote", new DateOnly(2026, 12, 16));
        var pacote = new PacotePaciente
        {
            PacienteId = sessao.PacienteId, Nome = "Pacote 10 sessões", Tipo = TipoPacote.Sessoes, SessoesContratadas = 10,
            Valor = 1000m, DataCompra = Dezembro
        };
        _db.PacotesPaciente.Add(pacote);
        await _db.SaveChangesAsync();
        _db.ConsumosPacote.Add(new ConsumoPacote { PacotePacienteId = pacote.Id, Data = new DateOnly(2026, 12, 16), AtendimentoId = sessao.Id });
        await _db.SaveChangesAsync();

        var linha = (await LinhaAsync(Dezembro))!;
        linha.Itens.Single().Should().Match<ItemDoRepasseDoMes>(i =>
            i.Valor == 70m && i.Motivo == null && i.Nota == ContaDoRepasseDoMes.NotaSessaoDePacote && !i.SemPreco);
        linha.SessoesDePacoteSemValor.Should().Be(0);
        var apurado = await ApurarAsync(Dezembro);
        apurado.Valor.Should().Be(70m);
        (await _db.ItensRepasseApurado.SingleAsync()).Chave.Should().Be($"S:{sessao.Id}");

        // A mesma sessão com a regra de percentual: sem base, R$ 0,00, e a linha diz que falta o valor por sessão.
        await _repasses.CancelarApuracaoAsync(apurado.Id, "trocar a regra", "gerente");
        var regra = await _db.RegrasRepasse.SingleAsync();
        regra.Ativa = false;
        await _db.SaveChangesAsync();
        await _repasses.SalvarRegraAsync(new RegraRepasse
        {
            ProfissionalId = _profissional, Base = BaseRepasse.PercentualDaReceita, Percentual = 50m, Ativa = true, VigenteDe = Dezembro
        }, "teste");
        var percentual = (await LinhaAsync(Dezembro))!;
        percentual.Itens.Single().Should().Match<ItemDoRepasseDoMes>(i => i.Valor == 0m && i.Motivo == "Sessão de pacote");
        percentual.SessoesDePacoteSemValor.Should().Be(1);
        ContaDoRepasseDoMes.SessoesDePacoteSemValor(1).Should().Be("1 sessão de pacote sem valor por sessão na regra");
    }
}

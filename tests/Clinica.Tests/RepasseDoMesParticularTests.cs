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
/// D94 (homologação do PR 108, 19/12/2026): a sessão particular atendida e ainda não paga sumia do Repasse
/// do mês, e o card contava menos sessões que o relatório "Atendimentos por profissional". Agora ela aparece
/// com base e valor R$ 0,00, a regra que a alcançaria e o motivo "Aguardando pagamento": não é sem regra nem
/// sem preço, e a apuração não a paga. O parceiro do casal continua fora.
/// </summary>
public sealed class RepasseDoMesParticularTests : IDisposable
{
    private static readonly DateOnly Inicio = new(2026, 12, 1);
    private static readonly DateOnly Fim = new(2026, 12, 31);

    private readonly SqliteConnection _conn;
    private readonly ClinicaDbContext _db;
    private readonly RepasseService _repasses;
    private int _profissional;

    public RepasseDoMesParticularTests()
    {
        _conn = new SqliteConnection("DataSource=:memory:");
        _conn.Open();
        _db = new ClinicaDbContext(new DbContextOptionsBuilder<ClinicaDbContext>().UseSqlite(_conn).Options);
        _db.Database.EnsureCreated();
        _repasses = new RepasseService(new ClinicaRepositorio(_db));
    }

    public void Dispose() { _db.Dispose(); _conn.Dispose(); }

    /// <summary>A Dra. Ana com a regra geral de 50% da receita.</summary>
    private async Task PrepararAsync()
    {
        var pro = new Profissional { Nome = "Dra. Ana", RegistroConselho = "CRM-RJ 1" };
        _db.Add(pro);
        await _db.SaveChangesAsync();
        _profissional = pro.Id;
        await _repasses.SalvarRegraAsync(new RegraRepasse
        {
            ProfissionalId = _profissional, Base = BaseRepasse.PercentualDaReceita, Percentual = 50m, Ativa = true, VigenteDe = Inicio
        }, "teste");
    }

    /// <summary>
    /// Uma sessão particular REALIZADA, como o balcão a grava: código não aplicável e, se pedido, o recebimento.
    /// Ficha particular por padrão; <paramref name="fichaAmil"/> faz a particular POR ESCOLHA (a ficha tem plano).
    /// Com <paramref name="convenioSemGuia"/> a sessão é do convênio e o código continua não aplicável (D207).
    /// </summary>
    private async Task<Atendimento> SessaoAsync(string nome, DateOnly dia, decimal? pago = null, bool fichaAmil = false,
        string? casal = null, bool? titular = null, int hora = 10, bool convenioSemGuia = false, StatusCodigo guia = StatusCodigo.NaoAplicavel)
    {
        var paciente = fichaAmil || convenioSemGuia
            ? new Paciente { Nome = nome, Sexo = Sexo.Feminino, Convenio = Convenio.Amil, ConvenioCodigo = "Amil" }
            : new Paciente { Nome = nome, Sexo = Sexo.Feminino, Convenio = Convenio.Personalizado, ConvenioCodigo = ConvenioCadastro.CodigoParticular };
        _db.Pacientes.Add(paciente);
        await _db.SaveChangesAsync();
        var atendimento = new Atendimento
        {
            PacienteId = paciente.Id, Data = dia, Particular = fichaAmil, Modalidade = ModalidadeAtendimento.AcupunturaSimples,
            RealizadoEm = dia.ToDateTime(new TimeOnly(hora, 30))
        };
        _db.Atendimentos.Add(atendimento);
        await _db.SaveChangesAsync();
        _db.Codigos.Add(new CodigoFaturamento
        {
            AtendimentoId = atendimento.Id, Tipo = TipoCodigo.Acupuntura, Ordem = OrdemCodigo.Primeiro,
            DataPrevistaFaturamento = dia, Status = guia
        });
        _db.Agendamentos.Add(new Agendamento
        {
            PacienteId = paciente.Id, ProfissionalId = _profissional, AtendimentoId = atendimento.Id, Particular = fichaAmil,
            DataHora = dia.ToDateTime(new TimeOnly(hora, 0)), Status = StatusAgendamento.Realizado,
            ModalidadePrevista = ModalidadeAtendimento.AcupunturaSimples, CasalId = casal, CasalTitular = titular
        });
        if (pago is { } valor)
            _db.Lancamentos.Add(new LancamentoFinanceiro
            {
                Tipo = TipoLancamento.Entrada, Status = StatusLancamento.Realizado, Valor = valor, Data = dia, DataPagamento = dia,
                Descricao = "Sessão particular", AtendimentoId = atendimento.Id, FormaPagamento = FormaPagamento.Pix
            });
        await _db.SaveChangesAsync();
        return atendimento;
    }

    /// <summary>O marco da virada (D51), como a produção o tem gravado na configuração.</summary>
    private async Task MarcoAsync(DateOnly marco)
        => await new ClinicaRepositorio(_db).SalvarConfiguracaoAsync(RepasseService.ChaveRecebidosDesde, marco.ToString("yyyy-MM-dd"));

    [Fact]
    public async Task D51_sessao_de_antes_do_marco_da_virada_fica_na_lista_fora_do_valor_e_a_apuracao_nao_a_grava()
    {
        await PrepararAsync();
        await MarcoAsync(new DateOnly(2026, 12, 10));
        var antes = await SessaoAsync("Eva Antes", new DateOnly(2026, 12, 3), pago: 200m);
        var depois = await SessaoAsync("Flor Depois", new DateOnly(2026, 12, 15), pago: 300m);

        var linha = (await _repasses.DoMesAsync(Inicio)).Single();

        var item = linha.Itens.Single(i => i.AtendimentoId == antes.Id);
        item.AntesDoMarco.Should().BeTrue();
        item.Valor.Should().Be(0m);
        item.Motivo.Should().Be("Antes de 10/12/2026: repassada fora do sistema");
        linha.SessoesAntesDoMarco.Should().Be(1);
        linha.Sessoes.Should().Be(2, "a sessão continua contada com as outras telas");
        linha.SessoesNoValor.Should().Be(1);
        linha.Base.Should().Be(300m);
        linha.Calculado.Should().Be(150m);

        var apurado = await _repasses.ApurarDoMesAsync(_profissional, Inicio, "teste");
        apurado.Itens.Should().ContainSingle().Which.AtendimentoId.Should().Be(depois.Id);
        apurado.BaseCalculo.Should().Be(300m);
    }

    [Fact]
    public async Task D51_mes_inteiro_antes_do_marco_nao_oferece_apurar_e_diz_por_que()
    {
        await PrepararAsync();
        await MarcoAsync(new DateOnly(2027, 1, 1));
        await SessaoAsync("Gina Antes", new DateOnly(2026, 12, 3), pago: 200m);

        var linha = (await _repasses.DoMesAsync(Inicio)).Single();

        linha.PodeApurar.Should().BeFalse();
        linha.Calculado.Should().Be(0m);
        var apurar = () => _repasses.ApurarDoMesAsync(_profissional, Inicio, "teste");
        await apurar.Should().ThrowAsync<InvalidOperationException>()
            .WithMessage("1 sessão é de antes de 01/01/2027*já foi repassado fora do sistema e não pode ser pago de novo.");
    }

    [Fact]
    public async Task Particular_atendida_e_nao_paga_aparece_aguardando_pagamento_com_a_regra_que_a_alcancaria()
    {
        await PrepararAsync();
        var sessao = await SessaoAsync("Bia Sem Pagar", new DateOnly(2026, 12, 8));

        var linhas = await _repasses.DoMesAsync(Inicio);

        var linha = linhas.Should().ContainSingle().Subject;
        var item = linha.Itens.Should().ContainSingle().Subject;
        item.AtendimentoId.Should().Be(sessao.Id);
        item.Base.Should().Be(0m);
        item.Valor.Should().Be(0m);
        item.Regra.Should().NotBeNull("a regra que a alcançaria aparece");
        item.Motivo.Should().Be("Aguardando pagamento");
        item.AguardandoPagamento.Should().BeTrue();
        item.SemPreco.Should().BeFalse();
        linha.ItensSemRegra.Should().Be(0, "aguardando pagamento não é sem regra");
        linha.SessoesAguardandoPagamento.Should().Be(1);
        linha.Sessoes.Should().Be(1);
        linha.SessoesNoValor.Should().Be(0);
        linha.Situacao.Should().Be(SituacaoDoRepasseDoMes.SemValor);
        linha.PodeApurar.Should().BeFalse();
        SessoesSemRegraNaTela.Agrupar(linhas).Should().BeEmpty();
        ContaDoRepasseDoMes.Resumir(linhas).SemRegra.Should().Be(0);

        var apurar = () => _repasses.ApurarDoMesAsync(_profissional, Inicio, "teste");
        await apurar.Should().ThrowAsync<InvalidOperationException>().WithMessage("*ficou em zero*");
    }

    [Fact]
    public async Task A_paga_no_mes_entra_pelo_recebido_e_a_apuracao_grava_so_as_sessoes_que_paga()
    {
        await PrepararAsync();
        var paga = await SessaoAsync("Carla Pagou", new DateOnly(2026, 12, 3), pago: 200m);
        var naoPaga = await SessaoAsync("Dora Sem Pagar", new DateOnly(2026, 12, 4));

        var linha = (await _repasses.DoMesAsync(Inicio)).Single();

        linha.Itens.Single(i => i.AtendimentoId == paga.Id).Should().Match<ItemDoRepasseDoMes>(i =>
            i.Base == 200m && i.Valor == 100m && i.Motivo == null);
        linha.Itens.Single(i => i.AtendimentoId == naoPaga.Id).AguardandoPagamento.Should().BeTrue();
        linha.Sessoes.Should().Be(2);
        linha.SessoesNoValor.Should().Be(1);
        linha.SessoesAguardandoPagamento.Should().Be(1);
        linha.Base.Should().Be(200m);
        linha.Calculado.Should().Be(100m);
        linha.Situacao.Should().Be(SituacaoDoRepasseDoMes.AApurar);

        var apurado = await _repasses.ApurarDoMesAsync(_profissional, Inicio, "teste");

        apurado.Atendimentos.Should().Be(1, "a apuração grava as sessões que ela paga");
        apurado.BaseCalculo.Should().Be(200m);
        apurado.Valor.Should().Be(100m);
    }

    [Fact]
    public async Task O_parceiro_do_casal_fica_fora_dos_itens_e_o_card_conta_a_sessao_dele_no_titular()
    {
        await PrepararAsync();
        var dia = new DateOnly(2026, 12, 10);
        await SessaoAsync("Elisa Pagou", new DateOnly(2026, 12, 9), pago: 150m);
        await SessaoAsync("Fabi Por Escolha", new DateOnly(2026, 12, 9), fichaAmil: true, hora: 11);
        var titular = await SessaoAsync("Gabi Titular", dia, casal: "casal-d94", titular: true);
        var parceiro = await SessaoAsync("Hugo Parceiro", dia, casal: "casal-d94", titular: false);

        var linhas = await _repasses.DoMesAsync(Inicio);

        var itens = linhas.Single().Itens;
        itens.Select(i => i.AtendimentoId).Should().Contain(titular.Id).And.NotContain(parceiro.Id);
        itens.Count(i => i.AguardandoPagamento).Should().Be(2, "a particular por escolha e o casal, uma vez");

        var relatorio = await new AtendimentosPorProfissionalService(new ClinicaRepositorio(_db), new PrecoConvenioService(new ClinicaRepositorio(_db)))
            .GerarAsync(Inicio, Fim);
        var noRelatorio = relatorio.Profissionais.Single(p => p.ProfissionalId == _profissional).Quantidade;
        noRelatorio.Should().Be(4);
        // D38: o card conta as mesmas sessões do relatório, e diz que a do parceiro vai no repasse do titular.
        var resumo = ContaDoRepasseDoMes.Resumir(linhas);
        resumo.Sessoes.Should().Be(noRelatorio, "o card conta as mesmas sessões realizadas das outras telas");
        resumo.ParceirosDoCasal.Should().Be(1);
        ContaDoRepasseDoMes.SessoesDoCartao(resumo).Should().Contain("1 do parceiro do casal, no repasse do titular");
    }

    [Fact]
    public async Task Sessao_de_pacote_sem_recebimento_diz_sessao_de_pacote_e_o_consumo_cancelado_volta_a_aguardar()
    {
        await PrepararAsync();
        var dia = new DateOnly(2026, 12, 15);
        var sessao = await SessaoAsync("Iris Pacote", dia);
        var pacote = new PacotePaciente
        {
            PacienteId = sessao.PacienteId, Nome = "Pacote 10 sessões", Tipo = TipoPacote.Sessoes, SessoesContratadas = 10,
            Valor = 1000m, DataCompra = Inicio
        };
        _db.PacotesPaciente.Add(pacote);
        await _db.SaveChangesAsync();
        var consumo = new ConsumoPacote { PacotePacienteId = pacote.Id, Data = dia, AtendimentoId = sessao.Id };
        _db.ConsumosPacote.Add(consumo);
        await _db.SaveChangesAsync();

        var item = (await _repasses.DoMesAsync(Inicio)).Single().Itens.Single();
        item.Motivo.Should().Be("Sessão de pacote");
        item.AguardandoPagamento.Should().BeFalse();
        item.Valor.Should().Be(0m);

        consumo.CanceladoEm = new DateTime(2026, 12, 16, 9, 0, 0);
        consumo.MotivoCancelamento = "debitado por engano";
        await _db.SaveChangesAsync();

        (await _repasses.DoMesAsync(Inicio)).Single().Itens.Single().AguardandoPagamento.Should().BeTrue();
    }

    [Fact]
    public async Task A_planilha_mostra_o_motivo_e_a_base_zero_nao_e_sem_preco()
    {
        await PrepararAsync();
        await SessaoAsync("Julia Sem Pagar", new DateOnly(2026, 12, 18));

        var csv = ContaDoRepasseDoMes.LinhasCsv(await _repasses.DoMesAsync(Inicio));

        var linhaDoItem = csv[0];
        linhaDoItem[ContaDoRepasseDoMes.CabecalhoCsv.ToList().IndexOf("Base")].Should().Be(0m.ToString("C", System.Globalization.CultureInfo.GetCultureInfo("pt-BR")));
        linhaDoItem[ContaDoRepasseDoMes.CabecalhoCsv.ToList().IndexOf("Regra")].Should().NotBe("sem regra");
        linhaDoItem[ContaDoRepasseDoMes.CabecalhoCsv.ToList().IndexOf("Situação")].Should().Be("Aguardando pagamento");
    }

    // ---- D207 (22/12/2026): a sessão de convênio sem guia que conte, paga no balcão ----

    private async Task<int> NoRelatorioAsync()
        => (await new AtendimentosPorProfissionalService(new ClinicaRepositorio(_db), new PrecoConvenioService(new ClinicaRepositorio(_db)))
            .GerarAsync(Inicio, Fim)).Profissionais.Single(p => p.ProfissionalId == _profissional).Quantidade;

    [Fact]
    public async Task D207_a_sessao_de_convenio_paga_no_balcao_entra_no_repasse_pelo_recebido()
    {
        await PrepararAsync();
        await SessaoAsync("Lia Particular", new DateOnly(2026, 12, 3), pago: 200m);
        var marta = await SessaoAsync("Marta Convênio", new DateOnly(2026, 12, 4), pago: 350m, convenioSemGuia: true);

        var linhas = await _repasses.DoMesAsync(Inicio);

        var linha = linhas.Single();
        linha.Itens.Single(i => i.AtendimentoId == marta.Id).Should().Match<ItemDoRepasseDoMes>(i =>
            i.Base == 350m && i.Valor == 175m && i.Motivo == null && i.ConvenioSemGuia);
        linha.Calculado.Should().Be(275m);
        linha.SessoesDeConvenioSemGuia.Should().Be(1);
        var resumo = ContaDoRepasseDoMes.Resumir(linhas);
        resumo.Sessoes.Should().Be(linha.Sessoes, "o cartão conta as mesmas sessões das linhas");
        resumo.Sessoes.Should().Be(await NoRelatorioAsync(), "e as mesmas do relatório por profissional");
        ContaDoRepasseDoMes.SessoesDoCartao(resumo).Should().Contain("1 de convênio paga no balcão")
            .And.NotContain("guia", "D254: quem confere o repasse não lê a palavra guia aqui");
        ContaDoRepasseDoMes.SessoesDoCartao(resumo with { ConvenioSemGuia = 18 }).Should().Contain("18 de convênio pagas no balcão")
            .And.NotContain("guia");

        var apurado = await _repasses.ApurarDoMesAsync(_profissional, Inicio, "teste");
        (apurado.Atendimentos, apurado.BaseCalculo, apurado.Valor).Should().Be((2, 550m, 275m));
        apurado.Itens.Select(i => i.AtendimentoId).Should().Contain(marta.Id);
    }

    [Fact]
    public async Task D207_sem_guia_e_sem_recebimento_a_sessao_de_convenio_continua_fora()
    {
        await PrepararAsync();
        await SessaoAsync("Lia Particular", new DateOnly(2026, 12, 3), pago: 200m);
        var semNada = await SessaoAsync("Noel Convênio", new DateOnly(2026, 12, 4), convenioSemGuia: true);

        var linhas = await _repasses.DoMesAsync(Inicio);

        linhas.Single().Itens.Should().NotContain(i => i.AtendimentoId == semNada.Id, "não há guia a cobrar nem dinheiro a repartir (D38)");
        var resumo = ContaDoRepasseDoMes.Resumir(linhas);
        (resumo.Sessoes, resumo.ConvenioSemGuia).Should().Be((1, 0));
        ContaDoRepasseDoMes.SessoesDoCartao(resumo).Should().NotContain("de convênio");
    }

    [Fact]
    public async Task D207_paga_depois_da_apuracao_entra_no_mes_do_pagamento_e_a_coparticipacao_nao()
    {
        await PrepararAsync();
        await SessaoAsync("Lia Particular", new DateOnly(2026, 12, 3), pago: 200m);
        var marta = await SessaoAsync("Marta Convênio", new DateOnly(2026, 12, 4), convenioSemGuia: true);
        var comGuia = await SessaoAsync("Olga Com Guia", new DateOnly(2026, 12, 5), convenioSemGuia: true, guia: StatusCodigo.Aberto);
        _db.PrecosConvenio.Add(new PrecoConvenio { ConvenioCodigo = "Amil", Tipo = TipoCodigo.Acupuntura, Valor = 100m });
        await _db.SaveChangesAsync();
        await _repasses.ApurarDoMesAsync(_profissional, Inicio, "teste");
        var pagoEm = new DateOnly(2027, 1, 11);
        foreach (var (sessao, valor) in new[] { (marta, 350m), (comGuia, 40m) })
            _db.Lancamentos.Add(new LancamentoFinanceiro
            {
                Tipo = TipoLancamento.Entrada, Status = StatusLancamento.Realizado, Valor = valor, Data = pagoEm, DataPagamento = pagoEm,
                Descricao = "Recebido no balcão", AtendimentoId = sessao.Id, FormaPagamento = FormaPagamento.Pix
            });
        await _db.SaveChangesAsync();
        _db.ChangeTracker.Clear();

        var janeiro = (await _repasses.DoMesAsync(new DateOnly(2027, 1, 1))).Single();

        var item = janeiro.Itens.Should().ContainSingle("a coparticipação de quem tem guia não paga a sessão de novo").Subject;
        (item.AtendimentoId, item.Base, item.Valor, item.DeOutroMes).Should().Be((marta.Id, 350m, 175m, true));
        _db.ChangeTracker.Clear();
        (await _repasses.DoMesAsync(Inicio)).Single().Itens.Single(i => i.AtendimentoId == marta.Id)
            .Motivo.Should().Be("Paga depois da apuração: entra no repasse de janeiro de 2027");
    }

    [Theory]
    [InlineData(1, "1 sessão particular aguardando pagamento", "1 sessão particular aguardando pagamento fica de fora.")]
    [InlineData(2, "2 sessões particulares aguardando pagamento", "2 sessões particulares aguardando pagamento ficam de fora.")]
    public void Os_textos_da_linha_e_do_apurar(int sessoes, string linha, string apurar)
    {
        ContaDoRepasseDoMes.AguardandoPagamento(sessoes).Should().Be(linha);
        ContaDoRepasseDoMes.AguardandoPagamentoNoApurar(sessoes).Should().Be(apurar);
    }
}

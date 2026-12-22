using Clinica.Application.Modelos;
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
/// O repasse na nova Gestão (21/12/2026): quem está pronto, a pendência que trava, o vencimento que nunca nasce vencido, o
/// estorno recusado depois de pago, o valor em percentual na grade e a conta "preço → repasse → fica para a clínica".
/// O repasse já calculado NÃO muda: a regra antiga segue como está e o percentual por tipo paga o mesmo que ela.
/// </summary>
public sealed class FechamentoDoRepasseTests : IDisposable
{
    private const string Cod = "UnimedPadrao";
    private static readonly DateOnly Mes = new(2026, 12, 1);
    private static readonly DateOnly Dia = new(2026, 12, 10);
    private static readonly DateOnly Hoje = new(2026, 12, 21);

    private readonly SqliteConnection _conn;
    private readonly ClinicaDbContext _db;
    private readonly RepasseService _repasses;

    public FechamentoDoRepasseTests()
    {
        _conn = new SqliteConnection("DataSource=:memory:");
        _conn.Open();
        _db = new ClinicaDbContext(new DbContextOptionsBuilder<ClinicaDbContext>().UseSqlite(_conn).Options);
        _db.Database.EnsureCreated();
        _repasses = new RepasseService(new ClinicaRepositorio(_db), () => Hoje.ToDateTime(new TimeOnly(10, 0)));
    }

    public void Dispose() { _db.Dispose(); _conn.Dispose(); }

    private static ItemDoRepasseDoMes Item(int id, TipoCodigo? tipo, decimal preco, decimal valor, string? regra, string convenio = "Amil", string? motivo = null, string nome = "Consulta")
        => new(id, Dia, "Paciente", convenio, nome, preco, valor, regra, convenio, tipo, Motivo: motivo);

    private static LinhaDoRepasseDoMes Linha(int id, params ItemDoRepasseDoMes[] itens) => new(id, $"Dr. {id}", itens, null);

    // ==================== O que a tela afirma ====================

    [Fact]
    public void Pronto_e_quem_fecha_sem_deixar_pendencia()
    {
        var pronto = Linha(1, Item(1, TipoCodigo.Consulta, 100m, 40m, "R$ 40,00 por consulta"));
        var semValor = Linha(2, Item(2, TipoCodigo.Consulta, 100m, 40m, "R$ 40,00 por consulta"), Item(3, TipoCodigo.Bsv, 300m, 0m, null));
        var nada = Linha(3, Item(4, TipoCodigo.Bsv, 300m, 0m, null));

        FechamentoDoRepasse.Pronto(pronto).Should().BeTrue();
        FechamentoDoRepasse.TemPendencia(semValor).Should().BeTrue();
        FechamentoDoRepasse.Pronto(semValor).Should().BeFalse("o lote só leva quem não deixa nada para trás");
        FechamentoDoRepasse.PodeFechar(semValor).Should().BeTrue("um de cada vez ainda fecha, e a prévia diz o que fica de fora");
        FechamentoDoRepasse.FicaDeFora(semValor).Should().Equal("1 sessão sem valor definido fica de fora.");
        FechamentoDoRepasse.PodeFechar(nada).Should().BeFalse();

        var cartoes = FechamentoDoRepasse.Cartoes([pronto, semValor, nada]);
        (cartoes.Prontos, cartoes.Pronto, cartoes.ComPendencia, cartoes.Fechados).Should().Be((1, 40m, 2, 0));
    }

    [Fact]
    public void A_pendencia_diz_o_tipo_que_falta_e_o_resumo_por_pagador_soma_o_repasse()
    {
        var linha = Linha(1,
            Item(1, TipoCodigo.Consulta, 100m, 40m, "x"), Item(2, TipoCodigo.Consulta, 100m, 40m, "x", "Petrobras"), Item(3, TipoCodigo.Consulta, 100m, 40m, "x", "Petrobras"),
            Item(4, TipoCodigo.Bsv, 300m, 0m, null), Item(5, TipoCodigo.Bsv, 300m, 0m, null), Item(6, null, 200m, 0m, null, "Particular", nome: "Acupuntura"));

        FechamentoDoRepasse.ValoresQueFaltam(linha).Select(v => (v.Tipo, v.Sessoes)).Should().Equal((TipoCodigo.Bsv, 2), (TipoCodigo.Acupuntura, 1));
        var pagadores = FechamentoDoRepasse.PorPagador(linha);
        pagadores.Select(p => (p.Pagador, p.Sessoes, p.Repasse)).Should().Equal(("Petrobras", 2, 80m), ("Amil", 1, 40m));
        pagadores.Sum(p => p.Repasse).Should().Be(linha.Calculado);
        FechamentoDoRepasse.TextoDosPagadores(linha, quantos: 1).Should().Be("Petrobras 80,00 · +1");
    }

    [Theory]
    [InlineData(2027, 1, 1, 2026, 12)]
    [InlineData(2027, 1, 10, 2026, 12)]
    [InlineData(2027, 1, 11, 2027, 1)]
    [InlineData(2026, 12, 21, 2026, 12)]
    public void Nos_dez_primeiros_dias_a_tela_abre_no_mes_que_acabou(int a, int m, int d, int am, int mm)
        => FechamentoDoRepasse.MesDeAbertura(new DateOnly(a, m, d)).Should().Be(new DateOnly(am, mm, 1));

    [Fact]
    public void Varios_demonstrativos_saem_num_pdf_so()
    {
        var a = DemonstrativoRepassePdf.Montar(Linha(1, Item(1, TipoCodigo.Consulta, 100m, 40m, "x")), Mes, Hoje, "Gerente");
        var b = DemonstrativoRepassePdf.Montar(Linha(2, Item(2, TipoCodigo.Consulta, 100m, 40m, "x")), Mes, Hoje, "Gerente");

        var um = DemonstrativoRepassePdf.Gerar(a, "Clínica");
        var dois = DemonstrativoRepassePdf.Gerar([a, b], "Clínica");

        System.Text.Encoding.ASCII.GetString(dois, 0, 5).Should().Be("%PDF-");
        Paginas(dois).Should().Be(Paginas(um) * 2, "uma página por profissional");
        DemonstrativoRepassePdf.NomeArquivoDoMes(Mes).Should().Be("demonstrativos-repasse-2026-12.pdf");

        static int Paginas(byte[] pdf) => System.Text.RegularExpressions.Regex.Matches(System.Text.Encoding.ASCII.GetString(pdf), @"/Type\s*/Page\b").Count;
    }

    // ==================== O serviço: vencimento e estorno ====================

    [Fact]
    public async Task O_fechamento_usa_o_vencimento_escolhido_e_recusa_o_que_ja_passou()
    {
        var pro = await ProfissionalComSessoesAsync(1);
        await _repasses.DefinirValorAsync(pro, TipoCodigo.Acupuntura, null, 60m, Mes, "gerente");

        var passado = () => _repasses.ApurarDoMesAsync(pro, Mes, "gerente", vencimento: Hoje.AddDays(-1));
        await passado.Should().ThrowAsync<InvalidOperationException>().WithMessage(ContaDoRepasseDoMes.MensagemVencimentoNoPassado);
        (await _db.RepassesApurados.CountAsync()).Should().Be(0);

        var apurado = await _repasses.ApurarDoMesAsync(pro, Mes, "gerente", vencimento: new DateOnly(2027, 1, 5));
        (await _db.Lancamentos.AsNoTracking().SingleAsync(l => l.Id == apurado.LancamentoFinanceiroId)).DataVencimento.Should().Be(new DateOnly(2027, 1, 5));

        var linha = (await _repasses.DoMesAsync(Mes)).Single();
        FechamentoDoRepasse.TextoDaConta(linha).Should().Be("vence 05/01/2027");
        FechamentoDoRepasse.Situacao(linha).Should().Be("Fechado");
    }

    [Fact]
    public async Task O_repasse_ja_pago_nao_se_estorna_e_a_conta_continua_no_caixa()
    {
        var pro = await ProfissionalComSessoesAsync(1);
        await _repasses.DefinirValorAsync(pro, TipoCodigo.Acupuntura, null, 60m, Mes, "gerente");
        var apurado = await _repasses.ApurarDoMesAsync(pro, Mes, "gerente");
        var conta = await _db.Lancamentos.SingleAsync(l => l.Id == apurado.LancamentoFinanceiroId);
        (conta.Status, conta.DataPagamento) = (StatusLancamento.Realizado, Hoje);
        await _db.SaveChangesAsync();

        var estornar = () => _repasses.CancelarApuracaoAsync(apurado.Id, "engano", "gerente");
        await estornar.Should().ThrowAsync<InvalidOperationException>().WithMessage(ContaDoRepasseDoMes.MensagemEstornoJaPago);

        _db.ChangeTracker.Clear();
        (await _db.Lancamentos.SingleAsync(l => l.Id == conta.Id)).Status.Should().Be(StatusLancamento.Realizado);
        (await _db.RepassesApurados.SingleAsync()).CanceladoEm.Should().BeNull();
        FechamentoDoRepasse.Situacao((await _repasses.DoMesAsync(Mes)).Single()).Should().Be("Pago");
    }

    // ==================== Percentual na grade ====================

    [Fact]
    public async Task O_percentual_por_tipo_paga_o_mesmo_que_a_regra_antiga_e_a_antiga_nao_e_convertida()
    {
        var antigo = await ProfissionalComSessoesAsync(3);
        await _repasses.SalvarRegraAsync(new RegraRepasse
        {
            ProfissionalId = antigo, Base = BaseRepasse.PercentualDaReceita, Percentual = 35m, Ativa = true, VigenteDe = Mes
        }, "gerente");
        var novo = await ProfissionalComSessoesAsync(3);
        await _repasses.DefinirPercentualAsync(novo, TipoCodigo.Acupuntura, null, 35m, Mes, "gerente");

        var linhas = await _repasses.DoMesAsync(Mes);
        var esperado = 3 * Math.Round(106.33m * 0.35m, 2, MidpointRounding.AwayFromZero);
        linhas.Single(l => l.ProfissionalId == antigo).Calculado.Should().Be(esperado);
        linhas.Single(l => l.ProfissionalId == novo).Calculado.Should().Be(esperado, "o 35% da grade é a mesma conta do 35% de sempre");

        var regras = await _db.RegrasRepasse.AsNoTracking().ToListAsync();
        ValoresDoRepasseNaTela.Celula(regras.Where(r => r.ProfissionalId == antigo).ToList(), TipoCodigo.Acupuntura).Texto.Should().Be("35%");
        ValoresDoRepasseNaTela.Celula(regras.Where(r => r.ProfissionalId == novo).ToList(), TipoCodigo.Acupuntura).Percentual.Should().Be(35m);
        regras.Single(r => r.ProfissionalId == antigo).TipoGuia.Should().BeNull("a regra antiga fica como estava gravada");
    }

    [Fact]
    public async Task Trocar_reais_por_percentual_encerra_a_regra_no_mes_anterior()
    {
        var pro = await ProfissionalComSessoesAsync(1);
        await _repasses.DefinirValorAsync(pro, TipoCodigo.Acupuntura, null, 80m, Mes.AddMonths(-1), "gerente");
        await _repasses.DefinirValoresAsync(pro, [new ValorDaCelulaNoLote(TipoCodigo.Acupuntura, null, null, null, 40m)], Mes, "gerente");

        var regras = await _db.RegrasRepasse.AsNoTracking().Where(r => r.ProfissionalId == pro).ToListAsync();
        regras.Should().HaveCount(2);
        regras.Single(r => r.Base == BaseRepasse.ValorPorAtendimento).VigenteAte.Should().Be(new DateOnly(2026, 11, 30), "novembro continua em reais");
        var nova = regras.Single(r => r.Base == BaseRepasse.PercentualDaReceita);
        (nova.Percentual, nova.ValorPorAtendimento, nova.VigenteDe).Should().Be(((decimal?)40m, (decimal?)null, (DateOnly?)Mes));

        var acima = () => _repasses.DefinirPercentualAsync(pro, TipoCodigo.Acupuntura, null, 101m, Mes, "gerente");
        await acima.Should().ThrowAsync<InvalidOperationException>();
    }

    [Fact]
    public void A_celula_escreve_a_excecao_por_convenio_em_vez_de_esconder()
    {
        RegraRepasse R(string? convenio, decimal? valor, decimal? pc) => new()
        {
            Id = 1, ProfissionalId = 1, TipoGuia = TipoCodigo.Consulta, ConvenioCodigo = convenio, Ativa = true, VigenteDe = Mes,
            Base = pc is null ? BaseRepasse.ValorPorAtendimento : BaseRepasse.PercentualDaReceita, ValorPorAtendimento = valor, Percentual = pc
        };
        ValoresDoRepasseNaTela.Celula([R(null, 60m, null), R("Amil", 65m, null), R("Petrobras", null, 40m)], TipoCodigo.Consulta)
            .ExcecoesNaGrade.Should().Be("Amil 65,00 · Petrobras 40%");
    }

    // D200 (homologação do PR 112, G9): a 1024 a nota da célula quebrava no meio e a linha de baixo começava pelo ponto.
    [Fact]
    public void A_nota_da_celula_so_quebra_entre_um_convenio_e_outro()
    {
        RegraRepasse R(string? convenio, decimal valor) => new()
        {
            Id = 1, ProfissionalId = 1, TipoGuia = TipoCodigo.Consulta, ConvenioCodigo = convenio, Ativa = true, VigenteDe = Mes,
            Base = BaseRepasse.ValorPorAtendimento, ValorPorAtendimento = valor
        };
        var celula = ValoresDoRepasseNaTela.Celula([R(null, 60m), R("Amil", 65m), R("Petrobras", 80m), R("Unimed Teste", 70m)], TipoCodigo.Consulta);

        celula.NotaDaGrade.Should().Be("Amil\u00A065,00\u00A0· Petrobras\u00A080,00\u00A0· +1\u00A0convênio");
        celula.NotaDaGrade!.Replace('\u00A0', ' ').Should().Be(celula.ExcecoesNaGrade);
        ValoresDoRepasseNaTela.Celula([R(null, 60m)], TipoCodigo.Consulta).NotaDaGrade.Should().BeNull();
    }

    // ==================== Preço → repasse → fica ====================

    [Fact]
    public void A_conta_usa_o_preco_do_balcao_e_a_regra_do_repasse()
    {
        var regras = new List<RegraRepasse>
        {
            new() { Id = 1, ProfissionalId = 1, TipoGuia = TipoCodigo.Consulta, Base = BaseRepasse.ValorPorAtendimento, ValorPorAtendimento = 60m, Ativa = true, VigenteDe = Mes },
            new() { Id = 2, ProfissionalId = 1, TipoGuia = TipoCodigo.Consulta, ConvenioCodigo = "Petrobras", Base = BaseRepasse.PercentualDaReceita, Percentual = 90m, Ativa = true, VigenteDe = Mes }
        };
        var precos = new List<PrecoConvenio>
        {
            new() { ConvenioCodigo = "Amil", Tipo = TipoCodigo.Consulta, Valor = 120m }, new() { ConvenioCodigo = "Petrobras", Tipo = TipoCodigo.Consulta, Valor = 150m }
        };
        var particular = new List<PrecoParticular> { new() { ModalidadeCodigo = nameof(ModalidadeAtendimento.Consulta), Valor = 400m } };

        var conta = ContaDoPrecoERepasse.PorPagador(1, TipoCodigo.Consulta, null, Dia, regras, precos, particular, [("Petrobras", "Petrobras"), ("Amil", "Amil"), ("SemPreco", "Sem preço")]);

        conta.Select(c => (c.Rotulo, c.Preco, c.Repasse, c.Fica)).Should().Equal(
            (RegraDoRepasse.NomeParticular, 400m, 60m, 340m), ("Amil", 120m, 60m, 60m), ("Petrobras", 150m, 135m, 15m));
        conta.Select(c => c.FicaPouco).Should().Equal(false, false, true);
        conta[2].TextoDoRepasse.Should().Be("135,00 (90%)");
    }

    [Fact]
    public void A_conta_acompanha_o_que_se_digita_sem_mexer_nas_regras()
    {
        IReadOnlyList<RegraRepasse> regras =
            [new RegraRepasse { Id = 1, ProfissionalId = 1, TipoGuia = TipoCodigo.Consulta, Base = BaseRepasse.ValorPorAtendimento, ValorPorAtendimento = 60m, Ativa = true, VigenteDe = Mes }];

        var digitadas = ContaDoPrecoERepasse.ComACelula(regras, 1, TipoCodigo.Consulta, null, new NumeroDoRepasse(50m, true), [("Amil", new NumeroDoRepasse(70m, false))]);

        ContaDoPrecoERepasse.Linha("x", "x", 120m, ContaDoPrecoERepasse.Regra("Petrobras", TipoCodigo.Consulta, null, Dia, digitadas, 1)).Repasse.Should().Be(60m);
        ContaDoPrecoERepasse.Linha("x", "x", 120m, ContaDoPrecoERepasse.Regra("Amil", TipoCodigo.Consulta, null, Dia, digitadas, 1)).Repasse.Should().Be(70m);
        regras.Should().ContainSingle().Which.ValorPorAtendimento.Should().Be(60m);
    }

    /// <summary>Um profissional novo com N sessões de acupuntura da Unimed a R$ 106,33 em dezembro.</summary>
    private async Task<int> ProfissionalComSessoesAsync(int sessoes)
    {
        var pac = new Paciente { Nome = $"Paciente {Guid.NewGuid():N}", Convenio = Domain.Convenio.UnimedPadrao, ConvenioCodigo = Cod };
        var pro = new Profissional { Nome = $"Dra. {Guid.NewGuid():N}" };
        _db.AddRange(pac, pro);
        if (!await _db.PrecosConvenio.AnyAsync())
            _db.PrecosConvenio.Add(new PrecoConvenio { ConvenioCodigo = Cod, Tipo = TipoCodigo.Acupuntura, Valor = 106.33m });
        await _db.SaveChangesAsync();
        for (var i = 0; i < sessoes; i++)
        {
            var dia = Dia.AddDays(i);
            var atendimento = new Atendimento { PacienteId = pac.Id, Data = dia, Modalidade = ModalidadeAtendimento.AcupunturaSimples, RealizadoEm = dia.ToDateTime(new TimeOnly(9, 30)) };
            _db.Atendimentos.Add(atendimento);
            await _db.SaveChangesAsync();
            _db.Codigos.Add(new CodigoFaturamento
            {
                AtendimentoId = atendimento.Id, Tipo = TipoCodigo.Acupuntura, Ordem = OrdemCodigo.Primeiro, DataPrevistaFaturamento = dia, Status = StatusCodigo.Baixado, DataBaixa = dia
            });
            _db.Agendamentos.Add(new Agendamento
            {
                PacienteId = pac.Id, ProfissionalId = pro.Id, AtendimentoId = atendimento.Id, DataHora = dia.ToDateTime(new TimeOnly(9, 0)),
                Status = StatusAgendamento.Realizado, ModalidadePrevista = ModalidadeAtendimento.AcupunturaSimples
            });
            await _db.SaveChangesAsync();
        }
        return pro.Id;
    }
}

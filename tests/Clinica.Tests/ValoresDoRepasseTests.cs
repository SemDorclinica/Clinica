using System.Globalization;
using Clinica.Application.Modelos;
using Clinica.Application.Servicos;
using Clinica.Domain;
using Clinica.Domain.Entities;
using FluentAssertions;
using Xunit;

namespace Clinica.Tests;

/// <summary>
/// O que a grade da tela Repasse AFIRMA (dez/2026) e o demonstrativo em PDF. Sob a cultura INVARIANTE de
/// propósito: é a da prévia em Linux, e o pt-BR tem de sair fixo mesmo assim.
/// </summary>
public class ValoresDoRepasseTests
{
    private static readonly DateOnly Mes = new(2026, 12, 1);
    private static int _id;

    private static T SobInvariante<T>(Func<T> f)
    {
        var anterior = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
            return f();
        }
        finally { CultureInfo.CurrentCulture = anterior; }
    }

    private static RegraRepasse Valor(int profissional, TipoCodigo? tipo, decimal valor, string? convenio = null, DateOnly? de = null, DateOnly? ate = null)
        => new()
        {
            Id = ++_id, ProfissionalId = profissional, Base = BaseRepasse.ValorPorAtendimento, ValorPorAtendimento = valor,
            TipoGuia = tipo, ConvenioCodigo = convenio, VigenteDe = de ?? Mes, VigenteAte = ate, Ativa = true
        };

    private static readonly Profissional Lucas = new() { Id = 1, Nome = "Dr. Lucas", Ordem = 1 };
    private static readonly Profissional Ana = new() { Id = 2, Nome = "Dra. Ana", Ordem = 2 };

    [Fact]
    public void A_linha_do_profissional_le_como_o_dono_escreve_150_80_40_30()
    {
        var regras = new List<RegraRepasse>
        {
            Valor(1, TipoCodigo.Bsv, 150m), Valor(1, TipoCodigo.Acupuntura, 80m), Valor(1, TipoCodigo.Consulta, 40m),
            Valor(1, TipoCodigo.Eletroacupuntura, 30m), Valor(1, TipoCodigo.Consulta, 65m, "Amil"), Valor(1, TipoCodigo.Consulta, 80m, "Petrobras")
        };

        var linha = SobInvariante(() => ValoresDoRepasseNaTela.Montar([Lucas], regras, Mes)).Single();

        ValoresDoRepasseNaTela.Colunas(regras).Should().Equal(TipoCodigo.Bsv, TipoCodigo.Acupuntura, TipoCodigo.Consulta, TipoCodigo.Eletroacupuntura);
        SobInvariante(() => linha.Celulas.Select(c => c.Texto).ToList()).Should().Equal("150,00", "80,00", "40,00", "30,00");
        linha.Celulas[2].Selo.Should().Be("+2 convênios");
        linha.RegrasAntigas.Should().BeEmpty();
        SobInvariante(() => ValoresDoRepasseNaTela.NomeDoBotao(linha.Profissional, linha.Celulas[2]))
            .Should().Be("Dr. Lucas · Consulta: 40,00 por atendimento, +2 convênios");
    }

    [Fact]
    public void Regra_antiga_aparece_na_celula_vazia_e_na_nota_da_linha()
    {
        var antiga = new RegraRepasse
        {
            Id = ++_id, ProfissionalId = 2, Base = BaseRepasse.PercentualDaReceita, Percentual = 40m, Ativa = true, VigenteDe = Mes.AddMonths(-6)
        };
        var regras = new List<RegraRepasse> { antiga, Valor(2, TipoCodigo.Acupuntura, 70m) };

        var linha = SobInvariante(() => ValoresDoRepasseNaTela.Montar([Ana], regras, Mes)).Single();

        linha.Celulas.Single(c => c.Tipo == TipoCodigo.Acupuntura).Texto.Should().Be("70,00");
        linha.Celulas.Single(c => c.Tipo == TipoCodigo.Bsv).Texto.Should().Be("40%");
        linha.RegrasAntigas.Should().ContainSingle().Which.Should().BeSameAs(antiga);
        SobInvariante(() => ValoresDoRepasseNaTela.DescricaoDaAntiga(antiga)).Should().Be("40% da receita · todos os convênios");
    }

    [Fact]
    public void Regra_que_nao_vale_no_mes_nao_aparece_e_preventivo_so_com_regra()
    {
        var regras = new List<RegraRepasse> { Valor(1, TipoCodigo.Bsv, 150m, de: Mes.AddMonths(-3), ate: Mes.AddDays(-1)) };
        var linha = ValoresDoRepasseNaTela.Montar([Lucas], regras, Mes).Single();
        linha.Celulas.Single(c => c.Tipo == TipoCodigo.Bsv).Texto.Should().Be("—");
        ValoresDoRepasseNaTela.Colunas(regras).Should().NotContain(TipoCodigo.Preventivo);
        ValoresDoRepasseNaTela.Colunas([Valor(1, TipoCodigo.Preventivo, 20m)]).Should().EndWith(TipoCodigo.Preventivo);
    }

    [Fact]
    public void Sessao_sem_regra_marca_a_celula_e_o_aviso_conta_os_profissionais()
    {
        var doMes = new LinhaDoRepasseDoMes(2, "Dra. Ana",
        [
            new ItemDoRepasseDoMes(10, Mes.AddDays(3), "Paciente", "Amil", "Consulta", 100m, 0m, null, "Amil", TipoCodigo.Consulta)
        ], null);

        var grade = ValoresDoRepasseNaTela.Montar([Lucas, Ana], [], Mes, [doMes]);

        grade.Single(l => l.ProfissionalId == 2).Celulas.Single(c => c.Tipo == TipoCodigo.Consulta).FaltaNoMes.Should().BeTrue();
        grade.Single(l => l.ProfissionalId == 1).FaltaValor.Should().BeFalse();
        // Homologação 21/12/2026: o aviso conta pela linha do repasse, a mesma conta do cartão "Sem valor definido".
        ContaDoRepasseDoMes.AvisoSemValor([doMes]).Should().Be("1 profissional tem sessões sem valor definido neste mês: elas ficam fora do repasse.");
    }

    /// <summary>D197 (homologação 21/12/2026): a célula que falta só se distinguia pela borda vermelha tracejada.</summary>
    [Fact]
    public void O_nome_do_botao_diz_qual_celula_falta_no_mes()
    {
        var doMes = new LinhaDoRepasseDoMes(2, "Dra. Ana",
        [
            new ItemDoRepasseDoMes(10, Mes.AddDays(3), "Paciente", "Amil", "Consulta", 100m, 0m, null, "Amil", TipoCodigo.Consulta)
        ], null);

        var ana = ValoresDoRepasseNaTela.Montar([Ana], [], Mes, [doMes]).Single();
        string Nome(TipoCodigo tipo) => ValoresDoRepasseNaTela.NomeDoBotao(ana.Profissional, ana.Celulas.Single(c => c.Tipo == tipo));

        Nome(TipoCodigo.Consulta).Should().Be("Dra. Ana · Consulta: sem valor, falta no mês");
        Nome(TipoCodigo.Acupuntura).Should().Be("Dra. Ana · Acupuntura: sem valor");
    }

    [Fact]
    public void Profissional_inativo_sem_regra_no_mes_sai_da_grade()
    {
        var inativo = new Profissional { Id = 3, Nome = "Dr. Saiu", Ativo = false };
        ValoresDoRepasseNaTela.Montar([Lucas, inativo], [], Mes).Select(l => l.ProfissionalId).Should().Equal(1);
        ValoresDoRepasseNaTela.Montar([Lucas, inativo], [Valor(3, TipoCodigo.Bsv, 150m)], Mes).Should().HaveCount(2);
    }

    // ==================== Demonstrativo de repasse (PDF) ====================

    private static LinhaDoRepasseDoMes LinhaDeExemplo() => new(1, "Dra. Helena Duarte",
    [
        new ItemDoRepasseDoMes(1, new DateOnly(2026, 12, 2), "Renata Queiroz", "Amil", "Consulta", 120m, 65m, "R$ 65,00 por consulta", "Amil", TipoCodigo.Consulta),
        new ItemDoRepasseDoMes(2, new DateOnly(2026, 12, 3), "Fábio Lins", "Amil", "Consulta", 120m, 65m, "R$ 65,00 por consulta", "Amil", TipoCodigo.Consulta),
        new ItemDoRepasseDoMes(3, new DateOnly(2026, 12, 4), "Caio Tavares", "Amil", "Acupuntura", 90m, 80m, "R$ 80,00 por acupuntura", "Amil", TipoCodigo.Acupuntura),
        new ItemDoRepasseDoMes(4, new DateOnly(2026, 12, 5), "Silvana Prates", "Petrobras", "Consulta", 150m, 80m, "R$ 80,00 por consulta", "Petrobras", TipoCodigo.Consulta),
        // Sem regra e aguardando pagamento: ficam fora do demonstrativo, como ficam fora do Apurar.
        new ItemDoRepasseDoMes(5, new DateOnly(2026, 12, 6), "Sem Regra", "Sul América", "Consulta", 100m, 0m, null, "SulAmerica", TipoCodigo.Consulta),
        new ItemDoRepasseDoMes(6, new DateOnly(2026, 12, 7), "Aguardando", "Particular", "Acupuntura", 0m, 0m, "40% da receita", "PARTICULAR",
            Motivo: ContaDoRepasseDoMes.MotivoAguardandoPagamento)
    ], null);

    [Fact]
    public void Demonstrativo_resume_por_convenio_e_tipo_e_detalha_cada_atendimento_sem_guia()
    {
        var d = SobInvariante(() => DemonstrativoRepassePdf.Montar(LinhaDeExemplo(), new DateOnly(2026, 12, 15), new DateOnly(2026, 12, 21), "Gerente"));

        d.Competencia.Should().Be(new DateOnly(2026, 12, 1));
        // Homologação 21/12/2026: convênio e atendimento em colunas separadas, não "Amil · Consulta · Geriatria".
        d.Resumo.Select(r => (r.Convenio, r.Tipo)).Should().Equal(("Amil", "Acupuntura"), ("Amil", "Consulta"), ("Petrobras", "Consulta"));
        d.Resumo.Single(r => r.Convenio == "Amil" && r.Tipo == "Consulta").Atendimentos.Should().Be(2);
        d.Resumo.Single(r => r.Convenio == "Amil" && r.Tipo == "Consulta").RepassePorAtendimento.Should().Be("R$ 65,00");
        d.Total.Should().Be(290m);
        d.Atendimentos.Should().Be(4);
        d.Observacao.Should().Contain("Petrobras, Consulta: R$ 80,00");
        d.Convenios.Select(c => c.Convenio).Should().Equal("Amil", "Petrobras");
        d.Convenios[0].Atendimentos.Select(a => a.Numero).Should().Equal(1, 2, 3);
        d.Convenios[0].Total.Should().Be(210m);
        string.Join(" ", d.Resumo.Select(r => r.Convenio).Concat([d.Observacao])).Should().NotContainEquivalentOf("guia");
    }

    [Fact]
    public void Demonstrativo_gera_o_pdf_com_paginas()
    {
        var d = DemonstrativoRepassePdf.Montar(LinhaDeExemplo(), new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 21), "Gerente");
        var pdf = DemonstrativoRepassePdf.Gerar(d, "Clínica Teste");

        pdf.Should().NotBeEmpty();
        System.Text.Encoding.ASCII.GetString(pdf, 0, 5).Should().Be("%PDF-");
        System.Text.Encoding.ASCII.GetString(pdf).Should().Contain("/Type /Page");
        DemonstrativoRepassePdf.NomeArquivo("Dra. Helena Duarte", new DateOnly(2026, 12, 1))
            .Should().Be("demonstrativo-repasse-dra-helena-duarte-2026-12.pdf");
    }

    /// <summary>
    /// O mês que já passou fica só para consulta (dez/2026, homologação): clicar num valor de novembro mudava a regra
    /// "a partir de" novembro. O mês atual e os futuros continuam editáveis; a conta é pelo mês, não pelo dia.
    /// </summary>
    [Theory]
    [InlineData("2026-11-01", "2026-12-21", true)]
    [InlineData("2025-12-01", "2026-12-01", true)]
    [InlineData("2026-12-01", "2026-12-21", false)]
    [InlineData("2026-12-01", "2026-12-31", false)]
    [InlineData("2027-01-01", "2026-12-21", false)]
    [InlineData("2026-12-01", "2027-01-01", true)]
    public void Mes_que_ja_passou_e_so_para_consulta(string mesDaTela, string hoje, bool soConsulta)
        => ValoresDoRepasseNaTela.SoConsulta(DateOnly.Parse(mesDaTela, CultureInfo.InvariantCulture),
                DateOnly.Parse(hoje, CultureInfo.InvariantCulture))
            .Should().Be(soConsulta);

    [Fact]
    public void O_aviso_do_mes_so_para_consulta_sai_em_pt_br_mesmo_sob_a_invariante()
        => SobInvariante(() => ValoresDoRepasseNaTela.AvisoSoConsulta(new DateOnly(2026, 11, 1)))
            .Should().Be("Você está vendo novembro de 2026: os valores aparecem só para consulta. Para mudar, volte para o mês atual.");
}

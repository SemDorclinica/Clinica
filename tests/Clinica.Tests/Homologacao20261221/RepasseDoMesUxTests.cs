using Clinica.Application.Modelos;
using Clinica.Application.Servicos;
using Clinica.Domain.Entities;
using FluentAssertions;
using Xunit;

namespace Clinica.Tests.Homologacao20261221;

/// <summary>
/// Teste do Repasse na homologação (21/12/2026): as regras puras por trás dos achados da tela — vencimento da conta,
/// origem no histórico, a mesma conta do "sem valor definido" no aviso e no cartão, a apuração sem conta a pagar, o
/// resumo do demonstrativo em colunas, o nome do atendimento e o plural de verdade.
/// </summary>
public class RepasseDoMesUxTests
{
    private static readonly DateOnly Dia = new(2026, 11, 10);

    private static ItemDoRepasseDoMes Item(int atendimento, string? regra, decimal valor = 0m, string? motivo = null, string tipo = "Consulta")
        => new(atendimento, Dia, "Paciente", "Amil", tipo, 100m, valor, regra, "Amil", Motivo: motivo);

    private static RepasseApurado Apuracao(DateOnly inicio, DateOnly fim)
        => new() { Id = 7, ProfissionalId = 1, Inicio = inicio, Fim = fim, Valor = 60m, RegraDescricao = "R$ 60,00 por consulta" };

    // ==================== 2. Vencimento da conta a pagar ====================

    [Theory]
    [InlineData(2026, 11, 30, 2026, 12, 5, 2026, 12, 10)]   // apurada antes do dia 10: vence no dia 10 do mês seguinte
    [InlineData(2026, 11, 30, 2026, 12, 10, 2026, 12, 10)]  // no próprio dia 10
    [InlineData(2026, 11, 30, 2026, 12, 21, 2026, 12, 21)]  // o caso da homologação: dia 10 já passou, vence hoje
    [InlineData(2026, 12, 31, 2026, 12, 31, 2027, 1, 10)]   // virada do ano
    public void A_conta_do_repasse_vence_no_dia_10_do_mes_seguinte_ou_hoje(int af, int mf, int df, int ah, int mh, int dh, int av, int mv, int dv)
        => ContaDoRepasseDoMes.VencimentoDaConta(new DateOnly(af, mf, df), new DateOnly(ah, mh, dh)).Should().Be(new DateOnly(av, mv, dv));

    // ==================== 3. Origem no histórico ====================

    [Fact]
    public void A_origem_da_conta_diz_de_qual_repasse_ela_nasceu()
    {
        ContaDoRepasseDoMes.OrigemDaConta(Apuracao(new DateOnly(2026, 11, 1), new DateOnly(2026, 11, 30)))
            .Should().Be("Repasse de novembro de 2026");
        ContaDoRepasseDoMes.OrigemDaConta(Apuracao(new DateOnly(2026, 11, 1), new DateOnly(2026, 11, 15)))
            .Should().Be("Repasse de 01/11/2026 a 15/11/2026");
    }

    [Fact]
    public void O_historico_diz_a_origem_de_cada_linha_e_traco_so_quando_nao_ha()
    {
        var comum = new LancamentoFinanceiro { Id = 1, Descricao = "Fornecedor" };
        ContasService.OrigemNoHistorico(comum, Apuracao(new DateOnly(2026, 11, 1), new DateOnly(2026, 11, 30)))
            .Should().Be("Repasse de novembro de 2026");
        ContasService.OrigemNoHistorico(new LancamentoFinanceiro { Id = 2, OrigemDesdobramentoId = 1 }, null).Should().Be("Saldo do #1");
        ContasService.OrigemNoHistorico(new LancamentoFinanceiro { Id = 3, OrigemRecorrencia = "aluguel" }, null).Should().Be("Conta fixa");
        ContasService.OrigemNoHistorico(comum, null).Should().Be("—");
    }

    // ==================== 6. Apuração sem conta a pagar ====================

    [Theory]
    [InlineData(ContaDaApuracao.Cancelada, true)]
    [InlineData(ContaDaApuracao.SemConta, true)]
    [InlineData(ContaDaApuracao.EmAberto, false)]
    [InlineData(ContaDaApuracao.Paga, false)]
    public void A_linha_apurada_sem_conta_a_pagar_diz_e_ensina_o_caminho(ContaDaApuracao conta, bool semConta)
    {
        var linha = new LinhaDoRepasseDoMes(1, "Dr. Gerente 108", [Item(1, "R$ 60,00 por consulta", 60m)],
            Apuracao(new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 31)), Conta: conta);

        linha.ApuradoSemConta.Should().Be(semConta);
        if (semConta) ContaDoRepasseDoMes.AvisoDaConta(conta).Should().Contain("Estorne").And.Contain("feche de novo para lançar a conta");
        else ContaDoRepasseDoMes.AvisoDaConta(conta).Should().BeNull();
        ContaDoRepasseDoMes.Resumir([linha]).ApuradosSemConta.Should().Be(semConta ? 1 : 0);
    }

    [Fact]
    public void Sem_apuracao_nao_ha_aviso_de_conta()
    {
        var linha = new LinhaDoRepasseDoMes(1, "Dra. Ana", [Item(1, "R$ 60,00 por consulta", 60m)], null);
        linha.ApuradoSemConta.Should().BeFalse();
        ContaDoRepasseDoMes.NotaDoApurado(ContaDoRepasseDoMes.Resumir([linha])).Should().Be("já lançado a pagar no caixa");
    }

    // ==================== 7. Uma definição para "sem valor definido" ====================

    [Fact]
    public void O_aviso_e_o_cartao_contam_os_mesmos_profissionais()
    {
        // O caso da homologação: o aviso dizia 3 e o cartão 2, porque o aviso contava o profissional já apurado.
        var linhas = new[]
        {
            new LinhaDoRepasseDoMes(1, "Dra. Ana", [Item(1, null)], null),
            new LinhaDoRepasseDoMes(2, "Dr. Bruno", [Item(2, "R$ 60,00 por consulta", 60m), Item(3, null)], null),
            new LinhaDoRepasseDoMes(3, "Dr. Apurado", [Item(4, "R$ 60,00 por consulta", 60m), Item(5, null)],
                Apuracao(new DateOnly(2026, 11, 1), new DateOnly(2026, 11, 30)), Conta: ContaDaApuracao.EmAberto)
        };

        var resumo = ContaDoRepasseDoMes.Resumir(linhas);
        resumo.SemRegra.Should().Be(2);
        ContaDoRepasseDoMes.AvisoSemValor(linhas).Should().StartWith("2 profissionais têm sessões sem valor definido");
        linhas.Count(l => l.TemSessaoSemRegra).Should().Be(resumo.SemRegra, "o \"Mostrar quem falta\" filtra pela mesma regra");
        ContaDoRepasseDoMes.NotaSemValor(resumo.SemRegra).Should().Be("profissionais com sessão fora do repasse");
        ContaDoRepasseDoMes.AvisoSemValor([linhas[2]]).Should().BeNull();
    }

    [Fact]
    public void A_linha_conta_sessoes_sem_valor_e_nao_itens()
    {
        // Uma sessão com dois códigos sem valor é UMA sessão fora do repasse.
        var linha = new LinhaDoRepasseDoMes(1, "Dra. Ana",
            [Item(1, "R$ 60,00 por consulta", 60m), Item(2, null, tipo: "Acupuntura"), Item(2, null, tipo: "Eletroacupuntura")], null);

        linha.ItensSemRegra.Should().Be(2);
        linha.SessoesSemRegra.Should().Be(1);
        ContaDoRepasseDoMes.SessoesSemValor(linha.SessoesSemRegra).Should().Be("1 sessão sem valor definido, fora do repasse");
        ContaDoRepasseDoMes.SessoesSemValor(3).Should().Be("3 sessões sem valor definido, fora do repasse");
        ContaDoRepasseDoMes.SessoesSemValorNoApurar(1).Should().Be("1 sessão sem valor definido fica de fora.");
        ContaDoRepasseDoMes.SessoesSemValorNoApurar(2).Should().Be("2 sessões sem valor definido ficam de fora.");
    }

    [Fact]
    public void A_coluna_de_valores_conta_tambem_o_da_sessao_aguardando_pagamento()
    {
        // "Prof. Teste": a lista das sessões mostrava três valores e a coluna dizia "2 regras".
        var linha = new LinhaDoRepasseDoMes(1, "Prof. Teste",
        [
            Item(1, "R$ 60,00 por consulta", 60m),
            Item(2, "R$ 80,00 por acupuntura", 80m, tipo: "Acupuntura"),
            Item(3, "40% da receita", motivo: ContaDoRepasseDoMes.MotivoAguardandoPagamento)
        ], null);

        linha.RegraDescricao.Should().Be("3 valores diferentes");
        new LinhaDoRepasseDoMes(1, "Dra. Ana", [Item(1, "R$ 60,00 por consulta", 60m)], null).RegraDescricao.Should().Be("R$ 60,00 por consulta");
    }

    [Fact]
    public void A_situacao_usa_a_palavra_da_grade()
    {
        ContaDoRepasseDoMes.Rotulo(SituacaoDoRepasseDoMes.SemRegra).Should().Be("Sem valor definido");
        ContaDoRepasseDoMes.Rotulo(SituacaoDoRepasseDoMes.SemValor).Should().Be("Nada a pagar");
    }

    // ==================== 9. Demonstrativo ====================

    [Fact]
    public void O_resumo_do_demonstrativo_separa_convenio_e_atendimento()
    {
        var linha = new LinhaDoRepasseDoMes(1, "Dra. Helena",
        [
            new ItemDoRepasseDoMes(1, Dia, "Renata", "Amil", "Consulta · Geriatria", 120m, 65m, "R$ 65,00 por consulta de geriatria", "Amil"),
            new ItemDoRepasseDoMes(2, Dia, "Fábio", "Amil", "Consulta", 120m, 50m, "R$ 50,00 por consulta", "Amil")
        ], null);

        var d = DemonstrativoRepassePdf.Montar(linha, Dia, Dia, "Gerente");

        d.Resumo.Select(r => r.Convenio).Should().OnlyContain(c => c == "Amil");
        d.Resumo.Select(r => r.Tipo).Should().BeEquivalentTo("Consulta", "Consulta · Geriatria");
        DemonstrativoRepassePdf.AssinaturaDoProfissional.Should().Be("Assinatura do profissional");
        DemonstrativoRepassePdf.AssinaturaDaConferencia.Should().Be("Responsável pela conferência");
        System.Text.Encoding.ASCII.GetString(DemonstrativoRepassePdf.Gerar(d, "Clínica"), 0, 4).Should().Be("%PDF");
    }

    // D201 (homologação do PR 112): na coluna de número, o título e o total ficam à direita, como o número; o "Nº" do detalhe
    // é a ordem da linha e fica à esquerda.
    [Fact]
    public void As_colunas_de_numero_do_demonstrativo_tem_o_titulo_a_direita()
    {
        DemonstrativoRepassePdf.ColunasDoResumo.Where(c => c.Direita).Select(c => c.Titulo)
            .Should().Equal("Nº de atendimentos", "Repasse por atendimento", "Total");
        DemonstrativoRepassePdf.ColunasDoDetalhe.Where(c => c.Direita).Select(c => c.Titulo).Should().Equal("Valor");
    }

    // D201: o PDF não lê CSS. As cores dele são as do design system, e o azul é o da ação, nunca o marinho.
    [Fact]
    public void As_cores_do_demonstrativo_sao_as_do_design_system()
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d is not null && !File.Exists(Path.Combine(d.FullName, "Clinica.sln"))) d = d.Parent;
        string Ler(string caminho) => File.ReadAllText(Path.Combine(d!.FullName, caminho));

        Ler("tokens/colors.css").Should()
            .Contain($"--cinza-900:{DemonstrativoRepassePdf.TextoPrimario};").And.Contain($"--cinza-500:{DemonstrativoRepassePdf.TextoSecundario};")
            .And.Contain($"--cinza-200:{DemonstrativoRepassePdf.Borda};").And.Contain($"--cinza-100:{DemonstrativoRepassePdf.FundoCabecalhoTabela};")
            .And.Contain($"--azul-600:{MarcaSemDor.Azul};");
        Ler("src/Clinica.Application/Servicos/DemonstrativoRepassePdf.cs").Should().NotContain("MarcaSemDor.Navy");
    }

    // D201: no papel vai o nome de quem conferiu; o usuário do login só quando o cadastro está sem nome.
    [Theory]
    [InlineData("Marina TESTE", "Marina TESTE")]
    [InlineData("  ", "gerente.teste")]
    public void O_responsavel_pela_conferencia_e_a_pessoa_e_nao_o_login(string nome, string esperado)
    {
        var sessao = SessaoUsuario.Fotografar(new UsuarioSistema { Id = 7, Login = "gerente.teste", Nome = nome });
        DemonstrativoRepassePdf.ResponsavelPelaConferencia(sessao).Should().Be(esperado);
    }

    // ==================== 10. Nome do atendimento e plural ====================

    [Theory]
    [InlineData("Acupuntura (apenas)", "Acupuntura")]
    [InlineData("BSV (apenas)", "BSV")]
    [InlineData("Eletroacupuntura", "Eletroacupuntura")]
    [InlineData("(apenas)", "(apenas)")]
    public void O_nome_do_atendimento_no_repasse_sai_sem_o_apenas(string catalogo, string repasse)
        => ContaDoRepasseDoMes.NomeDoAtendimento(catalogo).Should().Be(repasse);

    [Fact]
    public void Plural_de_verdade_sem_parenteses()
    {
        ContaDoRepasseDoMes.Atendimentos(1).Should().Be("1 atendimento");
        ContaDoRepasseDoMes.Atendimentos(3).Should().Be("3 atendimentos");
        AtendimentosPorProfissionalService.RessalvaSemPreco(1).Should().StartWith("1 atendimento de convênio com parte sem preço").And.NotContain("(s)");
        AtendimentosPorProfissionalService.RessalvaSemPreco(2).Should().StartWith("2 atendimentos de convênio").And.NotContain("(s)");
    }

    [Fact]
    public void As_contagens_do_relatorio_por_profissional_tem_plural_de_verdade()
    {
        static AtendimentoDoProfissional A(int id, int paciente, bool particular)
            => new(new DateTime(2026, 12, 1, 9, 0, 0), id, null, paciente, "Paciente", particular ? "Particular" : "Amil",
                particular, "Consulta", [], null, 0, 0m);

        AtendimentosPorProfissionalService.Contagens(new ProfissionalNoRelatorio(1, "Dra. Ana", [A(1, 1, true)]))
            .Should().Be("1 atendimento · 1 particular · 1 paciente");
        AtendimentosPorProfissionalService.Contagens(new ProfissionalNoRelatorio(1, "Dra. Ana", [A(1, 1, true), A(2, 2, true), A(3, 2, false)]), ", ")
            .Should().Be("3 atendimentos, 2 particulares, 2 pacientes");
    }
}

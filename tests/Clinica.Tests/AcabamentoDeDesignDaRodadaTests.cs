using FluentAssertions;
using Xunit;

namespace Clinica.Tests;

/// <summary>Acabamento de design da rodada Gerente v2 (#63): textos e CSS conferidos na fonte.</summary>
public class AcabamentoDeDesignDaRodadaTests
{
    private static string Ler(string rel) => File.ReadAllText(Path.Combine(Raiz(), rel));

    [Fact]
    public void Guias_mantem_o_nome_das_acoes_a_1024_e_nao_quebra_a_linha_a_1366()
    {
        var css = Ler("src/Clinica.Ui.Blazor/Ativos/css/telas/fat-guias.css");
        css.Should().Contain(".fat-guias .botoes-linha{flex-wrap:nowrap}");
        css.Should().NotContain(".fat-guias .rotulo-largo{display:none}");
    }

    // D147 (homologação do PR 108, F8.2): no campo, o foco era só a borda de 1 px e um halo de 1,29:1; nos botões,
    // o anel de 2 px. Todo controle tem o mesmo anel de 2 px em --foco, fora dele (docs/design-system/acessibilidade.md).
    [Fact]
    public void Campo_com_foco_tem_o_mesmo_anel_de_2px_dos_botoes()
    {
        var css = Ler("src/Clinica.Ui.Blazor/Ativos/css/clinica.css");
        css.Should().Contain(":focus-visible{outline:2px solid var(--foco);outline-offset:2px}");
        css.Should().Contain(".campo:focus{outline:2px solid var(--foco);outline-offset:2px;");
        css.Should().NotContain(".campo:focus{outline:none");
        css.Should().NotContain(".quem-campo .campo:focus{outline:none");
    }

    // D148 (homologação do PR 108, F8.4): no celular a 390, a folha do médico ficava presa na altura da tela e o
    // cartão rolava por dentro com ~130 px à vista. Até 900 px a página rola inteira; acima, a folha fica como era.
    [Fact]
    public void No_celular_a_folha_do_medico_rola_com_a_pagina()
    {
        var tela = Ler("src/Clinica.Ui.Blazor/Ativos/css/telas/tela-paciente.css");
        var folha = Ler("src/Clinica.Ui.Blazor/Ativos/css/telas/atendimento.css");
        tela.Should().Contain("@media (min-width:901px) and (max-width:1100px) and (min-height:500px){\n  .tela-paciente.na-folha{height:100%");
        tela.Should().NotContain("@media (max-width:1100px) and (min-height:500px){");
        folha.Should().Contain("@media (min-width:901px) and (min-height:500px){\n  .na-folha .at-folha-pagina{flex:1 1 auto");
        folha.Should().NotContain("@media (min-height:500px){");
    }

    // Homologação do PR 108 (F11.10, sem número): o .aviso.info usava --azul-700, cor proibida no design system.
    [Fact]
    public void Aviso_de_informacao_usa_o_token_de_acento_e_nao_o_azul_700()
    {
        var css = Ler("src/Clinica.Ui.Blazor/Ativos/css/clinica.css");
        css.Should().Contain(".aviso.info{background:var(--acento-suave);border-color:var(--acento-tint);color:var(--acento)}");
        css.Should().NotContain("--azul-700");
    }

    // D158 (homologação do PR 108, F11.10): no celular a 390 a busca de paciente dividia a linha meio a meio entre
    // o nome e o CPF, e os nomes cortados pareciam iguais. Abaixo de 640 px: uma coluna, o nome inteiro, o documento embaixo.
    [Fact]
    public void No_celular_a_busca_de_paciente_mostra_o_nome_inteiro_e_o_documento_embaixo()
    {
        var css = Ler("src/Clinica.Ui.Blazor/Ativos/css/clinica.css");
        css.Should().Contain("@media (max-width:640px){.quem-cab,.quem-linha{grid-template-columns:minmax(0,1fr);");
        css.Should().Contain(".quem-nome-texto .principal{white-space:normal;");
        css.Should().NotContain(".quem-linha{grid-template-columns:minmax(0,1fr) minmax(0,1fr)}");
    }

    // D169 (homologação do PR 108, F7.4): Contas › Em aberto a 768 deixava a coluna Conta com ~60 px e os botões de
    // ícone com ~28 px. Os botões da linha têm alvo de 48 px (desde 21/12/2026 Adiar, Histórico e Cancelar têm nome e
    // deixaram de ser `.icone`; o alvo vale para todos). D218 (homologação do PR 112): a tabela não rola mais para o lado;
    // em cartão de até 1000 px a linha fica em dois andares, com Baixar e as outras ações à vista.
    [Fact]
    public void Contas_a_768_fica_em_dois_andares_e_os_botoes_da_linha_tem_48px()
    {
        var css = Ler("src/Clinica.Ui.Blazor/Ativos/css/telas/contas.css");
        css.Should().NotContain("min-width:940px");
        css.Should().Contain(".pagina-contas td .botoes-linha .botao{min-width:48px;min-height:48px}");
        Ler("src/Clinica.Ui.Blazor/Telas/Contas.razor").Should().Contain("<div class=\"tabela-rolagem tabela-media\">");
        var comum = Ler("src/Clinica.Ui.Blazor/Ativos/css/clinica.css");
        comum.Should().Contain("{container:tabela / inline-size}");
        comum.Should().Contain("@media (min-width:641px){@container tabela (max-width:1000px){");
    }

    // D6 (homologação do PR 108, F7.2): na Agenda › Dia, a linha com pedido de cancelamento empurrava a coluna Ações
    // para fora do cartão em todas as linhas. Os botões da linha quebram em duas linhas a partir de 320 px.
    [Fact]
    public void Agenda_do_dia_quebra_os_botoes_da_linha_com_pedido_de_cancelamento()
    {
        var css = Ler("src/Clinica.Ui.Blazor/Ativos/css/telas/rec-dia.css");
        css.Should().Contain(".rd-tabela td.rd-col-acoes{white-space:normal}");
        css.Should().Contain(".rd-tabela td.rd-col-acoes .botoes-linha{flex-wrap:wrap;width:max-content;max-width:320px}");
    }

    [Fact]
    public void Barra_da_moldura_fica_numa_linha_a_1024()
    {
        Ler("src/Clinica.Ui.Blazor/Ativos/css/telas/moldura.css").Should().Contain(".moldura-nav > ul{flex-wrap:nowrap}");
    }

    [Fact]
    public void Equipe_tem_botoes_com_nome_visivel_e_alvo_de_48px()
    {
        // O nome aparece em tela larga; a 1280 e abaixo o botão fica só com o ícone (QA #63, rodada 2) e
        // o nome continua no aria-label, então leitor de tela e dica seguem dizendo o que ele faz.
        Ler("src/Clinica.Ui.Blazor/Telas/Recepcao/ProfissionaisESalas.razor").Should()
            .Contain("aria-label=\"Horário de atendimento\"><Icone Nome=\"relogio\" /><span class=\"rotulo-largo\">Horário</span></button>")
            .And.Contain("aria-label=\"Fechar a agenda deste profissional\"><Icone Nome=\"calendario\" /><span class=\"rotulo-largo\">Fechar agenda</span></button>");
        Ler("src/Clinica.Ui.Blazor/Ativos/css/telas/rec-equipe.css").Should().Contain("min-height:48px");
    }

    [Fact]
    public void Grafico_com_tudo_zero_nao_mostra_o_eixo_em_1_real()
    {
        Ler("src/Clinica.Ui.Blazor/Componentes/GraficoLinha.razor").Should().Contain("_soZero");
    }

    [Fact]
    public void Lote_vazio_nao_pode_ser_marcado_como_enviado()
    {
        Ler("src/Clinica.Ui.Blazor/Telas/Faturamento/LotesTiss.razor").Should().Contain("l.Guias == 0)\"");
    }

    [Fact]
    public void Cartao_de_proxima_vaga_vence_a_altura_fixa_do_botao()
    {
        // D41: ".rg-vaga" e ".botao" têm o mesmo peso e o clinica.css vem depois; a altura de 36px
        // cortava a segunda linha do cartão. Só o seletor mais forte deixa a altura automática valer.
        var css = Ler("src/Clinica.Ui.Blazor/Ativos/css/telas/rec-grade.css");
        css.Should().MatchRegex(@"\.botao\.rg-vaga\{[^}]*height:auto");
    }

    [Fact]
    public void Movimento_da_web_fica_nos_tokens_de_ate_150ms()
    {
        // D49: o --duracao-transicao (180 ms) passava do teto do tokens.md e não existia no Tokens.xaml.
        var tokens = Ler("tokens/layout.css");
        foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(tokens, @"--duracao-[a-z-]+:(\d+)ms"))
            int.Parse(m.Groups[1].Value).Should().BeLessThanOrEqualTo(150, m.Value);
        var css = Directory.GetFiles(Path.Combine(Raiz(), "src"), "*.css", SearchOption.AllDirectories)
            .Where(f => !f.Contains(Path.DirectorySeparatorChar + "bin" + Path.DirectorySeparatorChar)
                     && !f.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar));
        css.Where(f => File.ReadAllText(f).Contains("--duracao-transicao")).Should().BeEmpty();
    }

    private static string Raiz()
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d is not null && !File.Exists(Path.Combine(d.FullName, "Clinica.sln"))) d = d.Parent;
        return d?.FullName ?? throw new InvalidOperationException("Clinica.sln não encontrado.");
    }
}

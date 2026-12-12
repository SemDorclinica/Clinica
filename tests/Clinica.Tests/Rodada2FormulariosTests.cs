using System.Text.RegularExpressions;
using Clinica.Application.Servicos;
using Clinica.Domain;
using Clinica.Domain.Entities;
using Clinica.Ui.Blazor.Hospedagem;
using FluentAssertions;

namespace Clinica.Tests;

/// <summary>
/// Homologação 11/12/2026, rodada 2 (Atrapalha e Detalhes) — os formulários da gestão.
/// O comportamento de teclado, de limite de texto e de "voltar com dado não gravado" mora no
/// gestao-web.js e é provado no navegador por tools/responsivo/formularios-da-gestao.mjs (job
/// responsivo, WebKit); aqui ficam as regras em C# e as marcações que o script lê.
/// </summary>
public class Rodada2FormulariosTests
{
    private static string Raiz()
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d is not null && !File.Exists(Path.Combine(d.FullName, "Clinica.sln"))) d = d.Parent;
        return d?.FullName ?? throw new InvalidOperationException("Clinica.sln não encontrado.");
    }

    private static string Ler(string relativo) => File.ReadAllText(Path.Combine(Raiz(), relativo));

    // ───────────── R5-D2: o mesmo aviso não aparece duas vezes ─────────────

    [Fact]
    public void Aviso_repetido_substitui_o_que_ainda_esta_na_tela()
    {
        var n = new Notificacoes();
        n.Sucesso("Usuário salvo.");
        n.Sucesso("Usuário salvo.");
        n.Ativas.Should().ContainSingle(a => a.Texto == "Usuário salvo.");
    }

    [Fact]
    public void Avisos_diferentes_continuam_empilhados()
    {
        var n = new Notificacoes();
        n.Sucesso("Usuário salvo.");
        n.Erro("Usuário salvo.");
        n.Sucesso("Senha provisória definida.");
        n.Ativas.Should().HaveCount(3);
    }

    // ───────────── R5-D1: senha de 8 para quem abre o prontuário ─────────────

    [Fact]
    public void Senha_de_sete_serve_para_a_recepcao_e_nao_para_quem_ve_prontuario()
    {
        HashSenha.Criticar("Kx9#mPq").Should().BeNull();
        HashSenha.Criticar("Kx9#mPq", veProntuario: true).Should().Contain("pelo menos 8");
        HashSenha.Criticar("Kx9#mPqz", veProntuario: true).Should().BeNull();
        HashSenha.Minimo(false).Should().Be(HashSenha.TamanhoMinimoSenha);
        HashSenha.Minimo(true).Should().Be(8);
    }

    [Fact]
    public void Ve_prontuario_segue_a_permissao_efetiva()
    {
        AcessoService.VeProntuario(Permissao.VerProntuario).Should().BeTrue();
        AcessoService.VeProntuario(Permissao.EditarProntuario).Should().BeTrue();
        AcessoService.VeProntuario(Permissao.Nenhuma).Should().BeFalse();
        AcessoService.VeProntuario(Permissao.VerFichaPaciente | Permissao.EditarPaciente).Should().BeFalse();
    }

    [Fact]
    public void A_tela_de_senha_explica_o_minimo_certo()
    {
        AcessosNaTela.AjudaDaSenha(novo: true, veProntuario: true).Should().Contain("8");
        AcessosNaTela.AjudaDaSenha(novo: true, veProntuario: false).Should().Contain(HashSenha.TamanhoMinimoSenha.ToString());
    }

    // ───────────── G1-D1: o número fora da faixa é recusado, não cortado ─────────────

    [Fact]
    public void Numero_grande_demais_e_recusado_com_a_faixa()
    {
        ConfiguracoesDaClinicaNaTela.LerOperacao("100000", "60", null, out var erro).Should().BeNull();
        erro.Should().Contain("1 a 1440");
    }

    [Fact]
    public void Campos_numericos_da_configuracao_nao_cortam_o_que_foi_digitado()
    {
        var razor = Ler("src/Clinica.Ui.Blazor/Telas/Gestao/ConfiguracoesDaClinica.razor");
        Regex.IsMatch(razor, "inputmode=\"numeric\"[^>]*maxlength=\"[34]\"").Should().BeFalse(
            "com maxlength 3 ou 4 o navegador cortava 10000 em 1000 em silêncio, e a faixa nunca era dita");
    }

    // ───────────── marcações que o gestao-web.js lê ─────────────

    [Fact]
    public void Previa_da_importacao_avisa_que_ha_trabalho_nao_gravado()
        => Ler("src/Clinica.Ui.Blazor/Telas/Gestao/ImportacaoDePacientes.razor").Should().Contain("data-nao-salvo=");

    [Theory]
    [InlineData("src/Clinica.Ui.Blazor/Componentes/SeletorDePaciente.razor")]
    [InlineData("src/Clinica.Ui.Blazor/Componentes/BuscaDePacienteNaTela.razor")]
    public void Busca_que_usa_o_enter_fica_fora_do_enter_do_modal(string arquivo)
        => Ler(arquivo).Should().Contain("data-enter-proprio");

    [Fact]
    public void Gestao_web_tem_teclado_limite_e_volta_protegida()
    {
        var js = Ler("src/Clinica.Gestao.Web/wwwroot/gestao-web.js");
        js.Should().Contain("trabalhoPendente");
        js.Should().Contain("limite-de-texto");
        js.Should().Contain("data-enter-proprio");
        js.Should().Contain("Descartar o que foi digitado?");
    }
}

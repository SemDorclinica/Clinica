namespace Clinica.Tests;

/// <summary>
/// Rodada 2 (homologação 11/12/2026), o que é só LEIAUTE e não tem regra na Application: o navegador não roda
/// aqui, então a rede lê a tela e o CSS — como a de <c>SessaoEncerradaNaGestaoTests</c>. A regra do R9-A7 (a mesa
/// da direção) mora em <c>MesaDaDirecaoTests</c>.
/// </summary>
public sealed class Rodada2RecepcaoPainelTests
{
    private static string Ler(params string[] partes)
    {
        var raiz = new DirectoryInfo(AppContext.BaseDirectory);
        while (raiz is not null && !File.Exists(Path.Combine(raiz.FullName, "Clinica.sln"))) raiz = raiz.Parent;
        return File.ReadAllText(Path.Combine([raiz!.FullName, .. partes]));
    }

    [Fact]
    public void G1_D8_Marcar_tem_titulo_tambem_antes_de_escolher_o_paciente()
    {
        var tela = Ler("src", "Clinica.Ui.Blazor", "Componentes", "AtendimentoDoBalcao.razor");
        var cabecalho = tela.IndexOf("<CabecalhoPagina", StringComparison.Ordinal);
        var semPaciente = tela.IndexOf("@if (_paciente is null)", StringComparison.Ordinal);
        Assert.True(cabecalho >= 0 && semPaciente > cabecalho, "o cabeçalho vem ANTES da busca, fora do if");
        Assert.Equal(1, Contar(tela, "<CabecalhoPagina"));
    }

    [Fact]
    public void G1_D11_O_que_ja_saiu_quebra_o_texto_e_os_botoes_na_tela_estreita()
    {
        var css = Ler("src", "Clinica.Ui.Blazor", "Ativos", "css", "telas", "rec-documentos.css");
        var bloco = css[css.IndexOf("@media (max-width:1180px)", StringComparison.Ordinal)..];
        Assert.Contains(".dc-detalhe,.dc-situacao{max-width:none;white-space:normal", bloco);
        Assert.Contains(".dc-tabela .botoes-linha{flex-wrap:wrap}", bloco);
        // Reteste na HML: um nome sem espaço esticava a coluna "Para" (308px além da borda em 1024).
        Assert.Contains(".dc-para{overflow-wrap:anywhere}", css);
        var tela = Ler("src", "Clinica.Ui.Blazor", "Telas", "Recepcao", "DocumentosDaRecepcao.razor");
        Assert.Equal(2, Contar(tela, "<td class=\"dc-para\">"));
    }

    [Fact]
    public void R9_D3_Alvo_de_toque_so_na_tela_de_toque_e_so_com_token()
    {
        var css = Ler("src", "Clinica.Ui.Blazor", "Ativos", "css", "clinica.css");
        var bloco = css[css.IndexOf("@media (pointer:coarse)", StringComparison.Ordinal)..];
        bloco = bloco[..(bloco.IndexOf("\n}", StringComparison.Ordinal) + 2)];
        Assert.Contains(".botao.mini", bloco);
        Assert.Contains("select.campo", bloco);
        Assert.Contains("min-height:calc(var(--space-10) + var(--space-1))", bloco);
        Assert.DoesNotContain("44px", bloco);
    }

    [Fact]
    public void R7_D1_Acesso_vencido_fora_do_login_nao_fala_em_senha()
    {
        var api = Ler("src", "Clinica.Assinaturas.Api", "Program.cs");
        var vencido = api.IndexOf("UnauthorizedAccessException when !ctx.Request.Path.StartsWithSegments(\"/api/entrar\")=>\"Seu acesso expirou ou foi encerrado. Entre de novo.\"", StringComparison.Ordinal);
        var senha = api.IndexOf("UnauthorizedAccessException=>\"Usuário ou senha não conferem", StringComparison.Ordinal);
        Assert.True(vencido >= 0 && senha > vencido, "o caso do acesso vencido vem ANTES do caso geral do switch");
    }

    private static int Contar(string texto, string trecho)
    {
        var n = 0;
        for (var i = texto.IndexOf(trecho, StringComparison.Ordinal); i >= 0; i = texto.IndexOf(trecho, i + 1, StringComparison.Ordinal)) n++;
        return n;
    }
}

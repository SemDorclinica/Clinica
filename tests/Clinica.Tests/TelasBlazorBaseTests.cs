using System.Text.RegularExpressions;
using Clinica.Ui.Blazor.Hospedagem;
using Xunit;

namespace Clinica.Tests;

/// <summary>
/// A base comum das telas Blazor (out/2026, docs/telas-blazor.md): os diálogos em HTML
/// seguem as MESMAS regras do shell — a pessoa não pode aprender duas — e toda tela herda
/// a TelaBase, que é onde moram as duas barreiras e o escopo por operação.
/// </summary>
public class TelasBlazorBaseTests
{
    [Fact]
    public async Task Cancelar_uma_pergunta_de_texto_devolve_null_e_nunca_texto_vazio()
    {
        // Checagem 39: a porta rotulada "desisti" não pode ser a que efetiva o ato.
        var d = new Dialogos();
        var resposta = d.PerguntarTextoAsync("Recibo", "Para quem?", obrigatorio: false);
        d.Responder(d.Atual!, confirmou: false);
        Assert.Null(await resposta);
    }

    [Fact]
    public async Task Pergunta_opcional_aceita_o_vazio_como_resposta()
    {
        var d = new Dialogos();
        var resposta = d.PerguntarTextoAsync("Recibo", "Para quem?", obrigatorio: false);
        d.Responder(d.Atual!, confirmou: true);
        Assert.Equal(string.Empty, await resposta);
    }

    [Fact]
    public async Task Pergunta_obrigatoria_recusa_o_vazio_e_continua_aberta()
    {
        var d = new Dialogos();
        var resposta = d.PerguntarTextoAsync("Cancelar", "Por quê?");
        var aberto = d.Atual!;
        d.Responder(aberto, confirmou: true);
        Assert.False(resposta.IsCompleted);
        Assert.Same(aberto, d.Atual);
        Assert.NotNull(aberto.Erro);

        aberto.Texto = "  pago em duplicidade  ";
        d.Responder(aberto, confirmou: true);
        Assert.Equal("pago em duplicidade", await resposta);
        Assert.Null(d.Atual);
    }

    // D58 (homologação 19/12, F10.3): com o motivo vazio, a recusa dizia "Escreva a resposta para continuar —
    // ou cancele", e "cancele" se lia como cancelar o horário. Agora usa os nomes da pergunta e sai ao escrever.
    [Fact]
    public async Task Motivo_vazio_do_Cancelar_horario_usa_os_nomes_da_pergunta_e_sai_quando_se_escreve()
    {
        var d = new Dialogos();
        var resposta = d.PerguntarTextoAsync(Clinica.Application.Modelos.CancelamentoNaAgenda.Titulo,
            Clinica.Application.Modelos.CancelamentoNaAgenda.Mensagem("Cancelar o horário de Ana Teste (sábado, 19/12/2026, 10:00–10:30)?", null),
            confirmar: Clinica.Application.Modelos.CancelamentoNaAgenda.RotuloConfirmar,
            voltar: Clinica.Application.Modelos.CancelamentoNaAgenda.RotuloVoltar, perigoso: true);
        var aberto = d.Atual!;
        aberto.Texto = "   ";
        d.Responder(aberto, confirmou: true);
        Assert.Equal("Escreva o motivo para continuar, ou clique em “Manter o horário”.", aberto.Erro);

        aberto.Texto = "Paciente pediu";
        aberto.Escreveu();
        Assert.Null(aberto.Erro);
        d.Responder(aberto, confirmou: true);
        Assert.Equal("Paciente pediu", await resposta);
    }

    [Fact]
    public void A_caixa_do_dialogo_avisa_a_cada_letra()
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d is not null && !File.Exists(Path.Combine(d.FullName, "Clinica.sln"))) d = d.Parent;
        Assert.Contains("@bind:after=\"d.Escreveu\"",
            File.ReadAllText(Path.Combine(d!.FullName, "src/Clinica.Ui.Blazor/Componentes/CamadaDeDialogos.razor")));
    }

    // D114 (homologação 19/12, F10.7): as 13 perguntas do motivo de um cancelamento gravavam num
    // "Confirmar" azul ao lado de um "Cancelar" que desiste. Agora o botão que grava tem o nome do ato,
    // em vermelho, e o que desiste diz "Voltar".
    [Theory]
    [InlineData("Cancelar documento")]
    [InlineData("Cancelar prescrição")]
    [InlineData("Cancelar conta")]
    [InlineData("Cancelar apuração")]
    [InlineData("Cancelar pacote")]
    [InlineData("Cancelar lançamento")]
    [InlineData("Cancelar avaliação")]
    [InlineData("Cancelar medida")]
    [InlineData("Cancelar resultado de exame")]
    [InlineData("Cancelar arquivo da ficha")]
    [InlineData("Cancelar infusão ou prescrição")]
    public async Task O_motivo_de_um_cancelamento_grava_no_botao_vermelho_com_o_nome_do_ato_e_desiste_no_Voltar(string titulo)
    {
        var d = new Dialogos();
        var resposta = d.PerguntarTextoAsync(titulo, "Por quê?");
        var aberto = d.Atual!;
        Assert.Equal(titulo, aberto.RotuloConfirmar);
        Assert.True(aberto.Perigoso);
        Assert.Equal("Voltar", aberto.RotuloCancelar);

        d.Responder(aberto, confirmou: true);
        Assert.Contains("“Voltar”", aberto.Erro);
        d.Responder(aberto, confirmou: false);
        Assert.Null(await resposta);
    }

    [Fact]
    public async Task Confirmacao_de_cancelamento_desiste_no_Voltar_e_as_outras_perguntas_nao_mudam()
    {
        var d = new Dialogos();
        var pedido = d.ConfirmarAsync("Cancelar pedido", "Cancelar o pedido?", confirmar: "Cancelar pedido", perigoso: true);
        Assert.Equal("Voltar", d.Atual!.RotuloCancelar);
        d.Responder(d.Atual!, confirmou: false);
        Assert.False(await pedido);

        var recibo = d.PerguntarTextoAsync("Recibo", "Para quem?", obrigatorio: false);
        Assert.Equal(("Confirmar", "Cancelar", false), (d.Atual!.RotuloConfirmar, d.Atual.RotuloCancelar, d.Atual.Perigoso));
        d.Responder(d.Atual!, confirmou: false);
        await recibo;

        var casal = d.PerguntarTextoAsync("Cancelar só Talita", "Por quê?", confirmar: "Cancelar só Talita", voltar: "Manter");
        Assert.Equal("Manter", d.Atual!.RotuloCancelar);
        d.Responder(d.Atual!, confirmou: false);
        await casal;
    }

    [Fact]
    public async Task Um_dialogo_por_vez_o_segundo_espera_o_primeiro()
    {
        var d = new Dialogos();
        var primeiro = d.ConfirmarAsync("A", "a?");
        var segundo = d.ConfirmarAsync("B", "b?");
        Assert.Equal("A", d.Atual!.Titulo);
        d.Responder(d.Atual!, confirmou: true);
        Assert.True(await primeiro);
        Assert.Equal("B", d.Atual!.Titulo);
        d.Responder(d.Atual!, confirmou: false);
        Assert.False(await segundo);
    }

    [Fact]
    public void Notificacao_de_erro_fica_e_a_pilha_nao_passa_de_tres()
    {
        var n = new Notificacoes();
        for (var i = 0; i < 5; i++) n.Info($"aviso {i}");
        Assert.Equal(3, n.Ativas.Count);
        Assert.Equal("aviso 4", n.Ativas[^1].Texto);
    }

    /// <summary>
    /// Toda TELA herda a TelaBase. Uma tela que injetasse serviço da Application direto
    /// guardaria o DbContext da abertura pela vida inteira da aba (checagem 37 pelo outro
    /// lado), e uma que chamasse SessaoUsuario.Exigir solto num evento derrubaria o
    /// circuito ao negar.
    /// </summary>
    [Fact]
    public void Toda_tela_herda_a_TelaBase_e_nao_injeta_servico_da_Application()
    {
        var pasta = Path.Combine(Raiz(), "src", "Clinica.Ui.Blazor", "Telas");
        var telas = Directory.GetFiles(pasta, "*.razor");
        Assert.NotEmpty(telas);
        foreach (var arquivo in telas)
        {
            var nome = Path.GetFileNameWithoutExtension(arquivo);
            var texto = File.ReadAllText(arquivo);
            Assert.True(texto.Contains("@inherits TelaBase"), $"{nome}.razor não herda a TelaBase");
            Assert.False(Regex.IsMatch(texto, @"@inject\s+\w*Service\b"), $"{nome}.razor injeta serviço da Application — abra escopo por operação");
        }
    }

    private static string Raiz()
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d is not null && !File.Exists(Path.Combine(d.FullName, "Clinica.sln"))) d = d.Parent;
        return d?.FullName ?? throw new InvalidOperationException("Clinica.sln não encontrado.");
    }
}

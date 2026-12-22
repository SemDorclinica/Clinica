using Clinica.Application.Abstracoes;
using Clinica.Application.Modelos;
using Clinica.Domain.Entities;
using Xunit;

namespace Clinica.Tests;

/// <summary>
/// Homologação da Recepção R2 — lote "navegação" (dez/2026): o que as telas AFIRMAM depois das
/// correções. As regras moram na Application; a moldura da gestão web (aviso de tela fora do
/// perfil, busca, ordem do menu, Sair) tem os testes dela em Clinica.Gestao.Web.Tests.
/// </summary>
public sealed class HomologacaoRecepcaoR2NavegacaoTests
{
    private static Permissao Recepcao => PerfisAcesso.Padrao(PerfilAcesso.Recepcao);

    // ===== R1-D9 — saudação e jargão do Início =====

    [Theory]
    [InlineData(0, "Boa noite")]
    [InlineData(1, "Boa noite")]
    [InlineData(4, "Boa noite")]
    [InlineData(5, "Bom dia")]
    [InlineData(11, "Bom dia")]
    [InlineData(12, "Boa tarde")]
    [InlineData(17, "Boa tarde")]
    [InlineData(18, "Boa noite")]
    [InlineData(23, "Boa noite")]
    public void R1_D9_a_saudacao_da_madrugada_e_boa_noite(int hora, string esperado)
    {
        Assert.Equal(esperado, SaudacaoPelaHora.Parte(hora));
        Assert.StartsWith(esperado, InicioDoBalcao.Saudacao(new DateTime(2026, 12, 11, hora, 0, 0), "Ana"));
        Assert.Equal(esperado, MesaDaDirecaoNaTela.Saudacao(hora));
    }

    [Fact]
    public void R1_D9_ocupacao_sem_grade_diz_o_que_falta_sem_jargao()
    {
        var frase = InicioRecepcaoTela.DetalheAgendados(null, 0);
        Assert.Equal("0 encaixes · ocupação não medida (faltam os horários de trabalho dos profissionais)", frase);
        Assert.DoesNotContain("cadastrado", frase);
    }

    // ===== R1-D10 / R6-D2 / R6-D3 — a Ajuda do perfil =====

    [Fact]
    public void R1_D10_a_ajuda_da_recepcao_nao_fala_de_baixa_de_guia_glosa_nem_excel()
    {
        var textos = string.Join("\n", AjudaDoSistema.Perguntas(Recepcao).Select(p => p.Pergunta + " " + p.Resposta));
        Assert.DoesNotContain("glosa", textos, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("baixa", textos, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Excel", textos);
        Assert.DoesNotContain("Gerente Geral", textos);
        // A direção continua vendo as perguntas do faturamento.
        var direcao = string.Join("\n", AjudaDoSistema.Perguntas(PerfisAcesso.Padrao(PerfilAcesso.Gerente)).Select(p => p.Resposta));
        Assert.Contains("glosa", direcao, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void R6_D2_fechar_a_agenda_aponta_para_o_botao_que_existe()
    {
        var p = Assert.Single(AjudaDoSistema.Perguntas(Recepcao), x => x.Pergunta == AjudaDoSistema.PerguntaFecharAgenda);
        Assert.Contains("Em Agenda › Grade, clique em “Mais ações” e escolha “Fechar a agenda (férias, feriado, folga)…”", p.Resposta);
        // E "férias" na busca leva à Grade e à Ajuda.
        Assert.True(BuscaDeTelas.CasaPalavra("agenda-recepcao", BuscaDeTelas.Normalizar("ferias")));
        Assert.True(BuscaDeTelas.CasaPalavra("ajuda", BuscaDeTelas.Normalizar("Férias")));
    }

    [Fact]
    public void R6_D3_no_navegador_o_relato_e_hora_e_foto_sem_pasta_de_logs()
    {
        var web = string.Join("\n", AjudaDoSistema.QuandoDerErrado(noNavegador: true));
        Assert.Contains("anote a hora em que aconteceu e o que estava fazendo, tire uma foto da tela (print)", web);
        Assert.DoesNotContain("AppData", web);
        Assert.DoesNotContain("logs", web);
        Assert.DoesNotContain("Gerente Geral", web);
        Assert.DoesNotContain("dar baixa", web);
        // O aplicativo instalado continua dizendo onde está o registro.
        Assert.Contains("erros-ano-mês.txt", string.Join("\n", AjudaDoSistema.QuandoDerErrado(noNavegador: false)));
    }

    // ===== R2-D1 / R2-D2 — a busca =====

    [Theory]
    [InlineData("Convênio", "convenio")]
    [InlineData("  DECLARAÇÃO ", "declaracao")]
    [InlineData("Férias", "ferias")]
    public void R2_D1_a_busca_ignora_acento_e_maiuscula(string digitado, string normalizado)
    {
        Assert.Equal(normalizado, BuscaDeTelas.Normalizar(digitado));
        Assert.True(BuscaDeTelas.Contem("Consultas de convênio", BuscaDeTelas.Normalizar("convenio")));
    }

    [Theory]
    [InlineData("recibo", "documentos")]
    [InlineData("declaracao", "documentos")]
    [InlineData("atestado", "documentos")]
    [InlineData("caixa", "pagamentos-recepcao")]
    [InlineData("ferias", "agenda-recepcao")]
    public void R2_D2_as_palavras_do_balcao_acham_a_tela(string termo, string chave)
        => Assert.True(BuscaDeTelas.CasaPalavra(chave, BuscaDeTelas.Normalizar(termo)));

    // ===== R1-D24 / R9-D1 / R9-D3 — a semana da equipe =====

    [Fact]
    public void R1_D24_a_recepcao_ve_a_semana_da_equipe_sem_aviso_de_vincular()
    {
        Assert.True(MinhaSemanaNaTela.DaEquipe(PerfilAcesso.Recepcao, profissionalId: null));
        Assert.True(MinhaSemanaNaTela.DaEquipe(PerfilAcesso.Financeiro, null));
        // Quem ATENDE sem vínculo continua vendo o aviso: para ele, é cadastro faltando.
        Assert.False(MinhaSemanaNaTela.DaEquipe(PerfilAcesso.Profissional, null));
        Assert.False(MinhaSemanaNaTela.DaEquipe(PerfilAcesso.Enfermagem, null));
        Assert.False(MinhaSemanaNaTela.DaEquipe(PerfilAcesso.Psicologia, null));
        // Com vínculo, é sempre a semana DELE — de qualquer perfil.
        Assert.False(MinhaSemanaNaTela.DaEquipe(PerfilAcesso.Recepcao, profissionalId: 3));
        Assert.False(MinhaSemanaNaTela.DaEquipe(PerfilAcesso.Gerente, profissionalId: 3));
        Assert.Equal("Semana da equipe", MinhaSemanaNaTela.TituloDaEquipe);
        // A mesma tela na Gestão é a aba "Equipe na semana"; na Recepção e fora da v2 o título não muda.
        Assert.Equal("Equipe na semana", MinhaSemanaNaTela.TituloDaEquipeNa("Equipe na semana"));
        Assert.Equal("Semana da equipe", MinhaSemanaNaTela.TituloDaEquipeNa("Semana da equipe"));
        Assert.Equal("Semana da equipe", MinhaSemanaNaTela.TituloDaEquipeNa(null));
    }

    /// <summary>
    /// Decisão da direção de 18/12/2026 ("Fazer a semana da equipe"): a direção/gerência sem vínculo
    /// vê a semana da EQUIPE, com o título "Semana da equipe" e sem o aviso de vincular — mesmo com o
    /// padrão do perfil, que inclui escrever prontuário. Antes, ter EditarProntuario bastava para a
    /// tela virar "Minha semana" com o aviso, e era assim que a aba da Gestão abria para a direção.
    /// </summary>
    [Fact]
    public void Direcao_sem_vinculo_ve_a_semana_da_equipe_decisao_de_18_12_2026()
    {
        Assert.NotEqual(Permissao.Nenhuma, PerfisAcesso.Padrao(PerfilAcesso.Gerente) & Permissao.EditarProntuario);
        Assert.True(MinhaSemanaNaTela.DaEquipe(PerfilAcesso.Gerente, profissionalId: null));
    }

    [Fact]
    public void R9_D3_o_cartao_da_recepcao_abre_o_horario()
    {
        Assert.Equal(AcaoDoCartaoDaSemana.AbrirHorario, MinhaSemanaNaTela.AcaoDoCartao(Recepcao));
        Assert.Equal(AcaoDoCartaoDaSemana.AbrirPaciente, MinhaSemanaNaTela.AcaoDoCartao(PerfisAcesso.Padrao(PerfilAcesso.Profissional)));
        Assert.Equal(AcaoDoCartaoDaSemana.Nenhuma, MinhaSemanaNaTela.AcaoDoCartao(Permissao.Nenhuma));
    }

    // ===== Clínico R6-D10 — o pedido da enfermagem no Início =====

    [Fact]
    public void R6_D10_o_pedido_da_enfermagem_aparece_primeiro_no_inicio()
    {
        var itens = InicioRecepcaoTela.ItensDoBalcao(null, 0, 0, new PedidosNoInicio(new ResumoPedidosEnfermagem(1, 2, 9)));
        Assert.Equal(["pedidos", "consultas", "confirmar", "recall"], itens.Select(i => i.Chave));
        var p = itens[0];
        Assert.Equal("Pedidos da enfermagem", p.Titulo);
        Assert.Equal("2", p.Valor);
        Assert.Equal("1 novo, ainda não aberto pela recepção", p.Detalhe);
        Assert.Equal("perigo", p.Tom);
    }

    [Fact]
    public void R6_D10_sem_pedido_novo_a_frase_muda_e_falha_nao_vira_zero()
    {
        Assert.Equal("3 novos, ainda não abertos pela recepção",
            InicioRecepcaoTela.PedidosDaEnfermagem(new(new ResumoPedidosEnfermagem(3, 3, 1))).Detalhe);
        Assert.Equal("em aberto, já vistos pela recepção",
            InicioRecepcaoTela.PedidosDaEnfermagem(new(new ResumoPedidosEnfermagem(0, 1, 1))).Detalhe);
        Assert.Equal("nenhum pedido em aberto",
            InicioRecepcaoTela.PedidosDaEnfermagem(new(new ResumoPedidosEnfermagem(0, 0, 1))).Detalhe);
        var falhou = InicioRecepcaoTela.PedidosDaEnfermagem(new(null));
        Assert.True(falhou.NaoVerificado);
        Assert.Equal("não foi possível conferir", falhou.Detalhe);
        // Quem não trata pedidos não recebe o contador.
        Assert.DoesNotContain(InicioRecepcaoTela.ItensDoBalcao(null, 0, 0), i => i.Chave == "pedidos");
    }
}

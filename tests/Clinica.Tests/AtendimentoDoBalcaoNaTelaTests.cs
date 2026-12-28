using Clinica.Application.Modelos;
using Clinica.Application.Servicos;
using Clinica.Domain;
using Clinica.Domain.Entities;
using Xunit;

namespace Clinica.Tests;

/// <summary>
/// O que a tela "Lançar e marcar atendimento" (Blazor, out/2026) AFIRMA. As regras saíram do
/// NovoAtendimentoViewModel WPF — onde o <c>dotnet test</c> não alcançava — para
/// <see cref="AtendimentoDoBalcaoNaTela"/>, com as MESMAS frases.
/// </summary>
public sealed class AtendimentoDoBalcaoNaTelaTests
{
    private static readonly DateOnly Hoje = new(2026, 10, 14);

    [Fact]
    public void O_botao_diz_o_que_vai_acontecer_e_nao_conta_guia()
    {
        Assert.Equal("Lançar atendimento", AtendimentoDoBalcaoNaTela.RotuloDoBotao(false, "qua", null));
        Assert.Equal("Lançar atendimento no horário das 09h00", AtendimentoDoBalcaoNaTela.RotuloDoBotao(false, "qua", "09h00"));
        Assert.Equal("Marcar qua às 14:30", AtendimentoDoBalcaoNaTela.RotuloDoBotao(true, "qua às 14:30", null));
    }

    [Fact]
    public void O_atendimento_so_nasce_no_marcar_com_a_chave_ligada()
    {
        Assert.True(AtendimentoDoBalcaoNaTela.NasceAtendimento(marcar: false, chaveLigada: false));
        Assert.False(AtendimentoDoBalcaoNaTela.NasceAtendimento(marcar: true, chaveLigada: false));
        Assert.True(AtendimentoDoBalcaoNaTela.NasceAtendimento(marcar: true, chaveLigada: true));
    }

    [Fact]
    public void O_primeiro_codigo_so_muda_quando_deixa_de_servir()
    {
        Assert.Equal(TipoCodigo.Eletroacupuntura,
            AtendimentoDoBalcaoNaTela.PrimeiroCodigoApos(ModalidadeAtendimento.AcupunturaComEletro, TipoCodigo.Eletroacupuntura));
        Assert.Equal(TipoCodigo.Bsv,
            AtendimentoDoBalcaoNaTela.PrimeiroCodigoApos(ModalidadeAtendimento.BsvComAcupuntura, TipoCodigo.Eletroacupuntura));
        Assert.Null(AtendimentoDoBalcaoNaTela.PrimeiroCodigoApos(ModalidadeAtendimento.Consulta, TipoCodigo.Bsv));
    }

    [Fact]
    public void O_horario_do_dia_tem_tres_estados_e_frase_por_modo()
    {
        var h = new HorarioEmAberto(7, new DateTime(2026, 10, 14, 9, 0, 0), "Consulta", "Consulta", null, "Dra. Ana", false, false, true);
        var lancar = AtendimentoDoBalcaoNaTela.AvisoHorarioDoDia(h, 1, false, marcar: false, Hoje)!;
        Assert.Contains("09h00 · Consulta · Dra. Ana · importado do sistema anterior (e mais 1)", lancar);
        Assert.Contains("Nenhum encaixe é criado", lancar);
        Assert.DoesNotContain("guia", lancar);
        Assert.Contains("SEGUNDO", AtendimentoDoBalcaoNaTela.AvisoHorarioDoDia(h, 0, false, marcar: true, Hoje));
        // Leitura que falhou não vira silêncio — senão a tela cairia no encaixe, a duplicata.
        Assert.Contains("Não foi possível conferir", AtendimentoDoBalcaoNaTela.AvisoHorarioDoDia(null, 0, true, false, Hoje));
        Assert.Null(AtendimentoDoBalcaoNaTela.AvisoHorarioDoDia(null, 0, false, false, Hoje));
    }

    [Fact]
    public void A_capa_do_dia_avisa_e_a_pergunta_e_informada()
    {
        var capas = new[] { new CapaDoDia(1, "2026/0007", "Acupuntura", "lançado por Ana às 09:10", 2, 1) };
        Assert.Null(AtendimentoDoBalcaoNaTela.AvisoJaLancado([], Hoje));
        Assert.Contains("nº 2026/0007 (Acupuntura", AtendimentoDoBalcaoNaTela.AvisoJaLancado(capas, Hoje));
        Assert.DoesNotContain("guia", AtendimentoDoBalcaoNaTela.AvisoJaLancado(capas, Hoje));
        var pergunta = AtendimentoDoBalcaoNaTela.PerguntaDeRepetido("Maria", capas, Hoje, marcar: true);
        Assert.Contains("Maria já tem atendimento em 14/10/2026", pergunta);
        Assert.EndsWith("Marcar mesmo assim?", pergunta);
        Assert.DoesNotContain("guia", pergunta);
    }

    [Fact]
    public void A_capa_da_sessao_que_caiu_diz_isso_sem_falar_de_guia()
    {
        var caiu = new CapaDoDia(1, "2026/0007", "Acupuntura", "lançado por Ana às 09:10", 2, 0, SessaoCaiu: true);
        Assert.Equal("Acupuntura, lançado por Ana às 09:10, sessão cancelada ou falta", caiu.Descricao);
    }

    [Fact]
    public void A_cota_vermelha_ambar_ou_nada()
    {
        var aut = new AutorizacaoSessoes { Numero = "123", QuantidadeAutorizada = 10, DataValidade = Hoje.AddDays(30) };
        Assert.True(AtendimentoDoBalcaoNaTela.AutorizacaoCritica(new SaldoAutorizacao(aut, 10, 0, false)));
        Assert.True(AtendimentoDoBalcaoNaTela.AutorizacaoNaUltima(new SaldoAutorizacao(aut, 9, 1, false)));
        Assert.StartsWith("Senha 123: venceu", AtendimentoDoBalcaoNaTela.SaldoAutorizacao(new SaldoAutorizacao(aut, 1, 9, true)));
        Assert.Null(AtendimentoDoBalcaoNaTela.SaldoAutorizacao(null));
    }

    [Fact]
    public void O_desfecho_nao_fala_de_guia()
    {
        var quando = new DateTime(2026, 10, 14, 9, 0, 0);
        Assert.Equal("Atendimento registrado.", AtendimentoDoBalcaoNaTela.DesfechoSemDecisao);
        Assert.Equal("Horário marcado para 14/10/2026 às 09:00.", AtendimentoDoBalcaoNaTela.DesfechoDaMarcacao(quando, false));
        Assert.Equal("Horário marcado para 14/10/2026 às 09:00. O atendimento já está registrado.", AtendimentoDoBalcaoNaTela.DesfechoDaMarcacao(quando, true));
        Assert.DoesNotContain("guia", AtendimentoDoBalcaoNaTela.SemConvenio);
        Assert.DoesNotContain("guia", AtendimentoDoBalcaoNaTela.RecusaSemConvenio("Maria"));
    }

    [Fact]
    public void Os_alertas_que_a_tela_ja_diz_nao_se_repetem()
    {
        Assert.True(AtendimentoDoBalcaoNaTela.JaDitoPelaTela(ImpedimentoElegibilidade.CarteirinhaVencida));
        Assert.False(AtendimentoDoBalcaoNaTela.JaDitoPelaTela(ImpedimentoElegibilidade.PacienteEmDebito));
    }

    [Fact]
    public void O_nome_do_arquivo_nao_leva_caractere_que_o_windows_recusa()
        => Assert.Equal("comprovante-Ana_Silva-2026.pdf", AtendimentoDoBalcaoNaTela.NomeDoArquivo("comprovante-Ana/Silva-2026.pdf"));

    // ==================== marcar → "Marcar outro" (out/2026) ====================

    [Fact]
    public void No_marcar_o_aviso_e_a_pergunta_falam_de_marcar_e_nao_de_lancar()
    {
        var capas = new[] { new CapaDoDia(1, "2026/0007", "Acupuntura", "lançado por Ana às 09:10", 2, 1) };

        var semChave = AtendimentoDoBalcaoNaTela.AvisoJaLancado(capas, Hoje, marcar: true, criaAtendimento: false)!;
        Assert.DoesNotContain("Lançar", semChave);
        Assert.Contains("SEGUNDO horário", semChave);
        Assert.DoesNotContain("guia", semChave);

        var comChave = AtendimentoDoBalcaoNaTela.AvisoJaLancado(capas, Hoje, marcar: true, criaAtendimento: true)!;
        Assert.EndsWith("Marcar de novo cria OUTRO atendimento.", comChave);

        // O lançar continua com a frase de sempre.
        Assert.Equal(AtendimentoDoBalcaoNaTela.AvisoJaLancado(capas, Hoje),
                     AtendimentoDoBalcaoNaTela.AvisoJaLancado(capas, Hoje, marcar: false, criaAtendimento: true));

        var pergunta = AtendimentoDoBalcaoNaTela.PerguntaDeRepetido("Maria", capas, Hoje, marcar: true, criaAtendimento: false);
        Assert.Contains("SEGUNDO horário", pergunta);
        Assert.DoesNotContain("guia", pergunta);
        Assert.EndsWith("Marcar mesmo assim?", pergunta);
    }

    [Fact]
    public void Depois_de_gravar_o_resumo_fala_no_passado()
    {
        Assert.Equal("O que vai ser marcado", AtendimentoDoBalcaoNaTela.TituloResumo(true, false));
        Assert.Equal("O que foi marcado", AtendimentoDoBalcaoNaTela.TituloResumo(true, true));
        Assert.Equal("O que foi lançado", AtendimentoDoBalcaoNaTela.TituloResumo(false, true));
    }

    [Fact]
    public void Sem_hora_o_marcar_espera_e_diz_onde_escolher()
    {
        Assert.False(AtendimentoDoBalcaoNaTela.HoraValida(""));
        Assert.False(AtendimentoDoBalcaoNaTela.HoraValida("15:"));
        Assert.True(AtendimentoDoBalcaoNaTela.HoraValida("09:30"));
        Assert.Contains("Outro horário", AtendimentoDoBalcaoNaTela.RecusaSemHora(marcar: true));
        Assert.Contains("HH:mm", AtendimentoDoBalcaoNaTela.RecusaSemHora(marcar: false));
    }
}

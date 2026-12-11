using Clinica.Application.Modelos;
using Clinica.Domain.Entities;
using Xunit;

namespace Clinica.Tests;

/// <summary>
/// O que a MINHA SEMANA afirma (out/2026 — a regra do <c>MinhaSemanaViewModel</c> WPF em
/// <see cref="MinhaSemanaNaTela"/>): o cabeçalho de cada dia (o vazio continua tendo coluna), o
/// período, o resumo com o dia mais cheio e a dívida "nesta semana", e o filtro contando a
/// sessão longa UMA vez.
/// </summary>
public class MinhaSemanaNaTelaTests
{
    private static readonly DateOnly Segunda = new(2026, 10, 12);

    private static SessaoDoDia S(int id, DateOnly dia, int hora, int paciente, StatusAgendamento status = StatusAgendamento.Agendado)
        => new(id, dia.ToDateTime(new TimeOnly(hora, 0)), paciente, $"Paciente {paciente}", "Acupuntura", null,
            status, EtapaFila.Aguardando, false, null, null);

    private static SemanaDoProfissional Semana(params SessaoDoDia[] s)
        => new(Segunda, 1, "Dra. Helena", Enumerable.Range(0, 7).Select(i => Segunda.AddDays(i))
            .Select(d => new DiaDoProfissional(d, 1, "Dra. Helena", s.Where(x => DateOnly.FromDateTime(x.DataHora) == d).ToList()))
            .ToList());

    [Fact]
    public void Sete_cabecalhos_o_vazio_com_travessao_e_hoje_marcado()
    {
        var c = MinhaSemanaNaTela.Cabecalhos(Semana(S(1, Segunda, 8, 1), S(2, Segunda, 9, 2)), Segunda.AddDays(2));
        Assert.Equal(7, c.Count);
        Assert.Equal(("Segunda", "12/10", "2 sessão(ões)"), (c[0].Titulo, c[0].Subtitulo, c[0].Resumo));
        Assert.Equal("—", c[1].Resumo);
        Assert.True(c[2].EhHoje);
        Assert.Equal("Domingo", c[6].Titulo);
    }

    [Fact]
    public void O_periodo_vai_de_segunda_a_domingo()
        => Assert.Equal("12/10 a 18/10/2026", MinhaSemanaNaTela.Periodo(Semana()));

    [Fact]
    public void A_semana_que_atravessa_o_ano_leva_o_ano_nas_duas_pontas()
    {
        var segunda = new DateOnly(2026, 12, 28);
        var semana = new SemanaDoProfissional(segunda, 1, "Dra. Helena", Enumerable.Range(0, 7)
            .Select(i => new DiaDoProfissional(segunda.AddDays(i), 1, "Dra. Helena", [])).ToList());
        Assert.Equal("28/12/2026 a 03/01/2027", MinhaSemanaNaTela.Periodo(semana));
    }

    [Fact]
    public void O_resumo_conta_pessoas_e_o_dia_mais_cheio()
    {
        var semana = Semana(S(1, Segunda, 8, 1), S(2, Segunda.AddDays(1), 8, 1), S(3, Segunda.AddDays(1), 9, 2));
        Assert.Equal("3 sessão(ões) · 2 paciente(s) · dia mais cheio: terça (2)", MinhaSemanaNaTela.Resumo(semana));
        Assert.Equal("Nenhum horário marcado nesta semana.", MinhaSemanaNaTela.Resumo(Semana()));
    }

    [Fact]
    public void Os_itens_do_filtro_contam_cada_horario_uma_vez()
    {
        var semana = Semana(S(1, Segunda, 8, 1), S(2, Segunda, 9, 2));
        Assert.Equal(2, MinhaSemanaNaTela.ItensDoFiltro(semana).Count);
    }

    // R9-A1 (homologação 11/12/2026): 31/12/9999 no campo da data estourava o fim da semana.
    private static readonly DateOnly HojeFixo = new(2026, 12, 11);

    [Theory]
    [InlineData(9999, 12, 31, 2031, 12, 11, "a mais de 5 anos daqui")]
    [InlineData(1, 1, 1, 2000, 1, 1, "(01/01/0001) está com o ano errado")]
    [InlineData(1900, 6, 15, 2000, 1, 1, "ano errado")]
    [InlineData(1999, 12, 31, 2000, 1, 1, "ano errado")]
    public void Data_extrema_e_trazida_para_a_ponta_com_frase(int a, int m, int d, int ea, int em, int ed, string trecho)
    {
        var r = MinhaSemanaNaTela.Limitar(new DateOnly(a, m, d), HojeFixo);
        Assert.Equal(new DateOnly(ea, em, ed), r.Dia);
        Assert.NotNull(r.Aviso);
        Assert.Contains(trecho, r.Aviso);
        Assert.Contains("A agenda vai de 01/01/2000 a 11/12/2031", r.Aviso);
        Assert.DoesNotContain("range", r.Aviso);
    }

    [Theory]
    [InlineData(2000, 1, 1)]
    [InlineData(2026, 12, 11)]
    [InlineData(2031, 12, 11)]
    public void Data_dentro_da_agenda_passa_sem_aviso(int a, int m, int d)
    {
        var r = MinhaSemanaNaTela.Limitar(new DateOnly(a, m, d), HojeFixo);
        Assert.Equal(new DateOnly(a, m, d), r.Dia);
        Assert.Null(r.Aviso);
    }

    [Fact]
    public void As_setas_andam_uma_semana_e_apagam_na_ponta()
    {
        Assert.Equal(new DateOnly(2026, 12, 18), MinhaSemanaNaTela.Andar(HojeFixo, 1, HojeFixo));
        Assert.Equal(new DateOnly(2026, 12, 4), MinhaSemanaNaTela.Andar(HojeFixo, -1, HojeFixo));

        // Na semana do último dia (quinta 11/12/2031) não há próxima; na de 01/01/2000, não há anterior.
        Assert.Null(MinhaSemanaNaTela.Andar(new DateOnly(2031, 12, 11), 1, HojeFixo));
        Assert.Null(MinhaSemanaNaTela.Andar(new DateOnly(2000, 1, 1), -1, HojeFixo));
        // Perto da ponta, a seta leva ATÉ a ponta, não além.
        Assert.Equal(new DateOnly(2031, 12, 11), MinhaSemanaNaTela.Andar(new DateOnly(2031, 12, 5), 1, HojeFixo));
        Assert.Equal(new DateOnly(2000, 1, 1), MinhaSemanaNaTela.Andar(new DateOnly(2000, 1, 5), -1, HojeFixo));
        // Mesmo partindo de 31/12/9999 a conta não estoura.
        Assert.Equal(new DateOnly(2031, 12, 4), MinhaSemanaNaTela.Andar(DateOnly.MaxValue, -1, HojeFixo));
        Assert.Null(MinhaSemanaNaTela.Andar(DateOnly.MaxValue, 1, HojeFixo));
    }
}

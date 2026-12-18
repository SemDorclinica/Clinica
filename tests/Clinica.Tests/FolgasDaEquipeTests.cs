using Clinica.Application.Modelos;
using Clinica.Domain.Entities;
using FluentAssertions;

namespace Clinica.Tests;

/// <summary>Folgas e férias (Gerente v2, #108): a ausência é o fechamento de agenda de UM profissional.</summary>
public class FolgasDaEquipeTests
{
    private static readonly Profissional Ana = new() { Id = 1, Nome = "Ana Teste", Ativo = true };
    private static readonly Profissional Caio = new() { Id = 2, Nome = "Caio Teste", Ativo = true };
    private static readonly Profissional Saiu = new() { Id = 3, Nome = "Inativo Teste", Ativo = false };

    private static BloqueioAgenda B(int id, int? prof, DateTime ini, DateTime fim, string motivo)
        => new() { Id = id, ProfissionalId = prof, Inicio = ini, Fim = fim, Motivo = motivo };

    [Theory]
    [InlineData("Férias", NaturezaDaAusencia.Ferias)]
    [InlineData("  ferias de julho", NaturezaDaAusencia.Ferias)]
    [InlineData("Folga compensatória", NaturezaDaAusencia.Folga)]
    [InlineData("Congresso de psiquiatria", NaturezaDaAusencia.Outra)]
    [InlineData("", NaturezaDaAusencia.Outra)]
    public void Natureza_sai_do_motivo(string motivo, NaturezaDaAusencia esperada)
        => FolgasDaEquipe.Natureza(motivo).Should().Be(esperada);

    [Fact]
    public void Dias_contam_o_calendario_com_fim_exclusivo_e_cortam_no_ano()
    {
        // 10 a 19/07, terminando à meia-noite do dia 20: dez dias.
        FolgasDaEquipe.DiasNoAno(new DateTime(2026, 7, 10), new DateTime(2026, 7, 20), 2026).Should().Be(10);
        // Uma manhã só é um dia.
        FolgasDaEquipe.DiasNoAno(new DateTime(2026, 7, 10, 8, 0, 0), new DateTime(2026, 7, 10, 12, 0, 0), 2026).Should().Be(1);
        // A virada do ano: 28/12 a 03/01 (fim exclusivo no dia 4) dá 4 dias em 2026 e 3 em 2027.
        FolgasDaEquipe.DiasNoAno(new DateTime(2026, 12, 28), new DateTime(2027, 1, 4), 2026).Should().Be(4);
        FolgasDaEquipe.DiasNoAno(new DateTime(2026, 12, 28), new DateTime(2027, 1, 4), 2027).Should().Be(3);
        FolgasDaEquipe.DiasNoAno(new DateTime(2026, 12, 28), new DateTime(2027, 1, 4), 2025).Should().Be(0);
    }

    [Fact]
    public void Quadro_le_so_o_fechamento_de_um_profissional_e_soma_por_natureza()
    {
        var agora = new DateTime(2026, 7, 15, 10, 0, 0);
        var bloqueios = new[]
        {
            B(1, 1, new DateTime(2026, 7, 10), new DateTime(2026, 7, 20), "Férias"),           // em curso
            B(2, 1, new DateTime(2026, 3, 2), new DateTime(2026, 3, 3), "Folga"),              // passou
            B(3, 2, new DateTime(2026, 8, 3), new DateTime(2026, 8, 8), "Congresso"),          // futura
            B(4, null, new DateTime(2026, 12, 25), new DateTime(2026, 12, 26), "Natal"),       // clínica inteira: fora
        };
        var marcados = new Dictionary<int, int> { [1] = 2, [3] = 1, [2] = 9 };

        var q = FolgasDaEquipe.Montar(2026, [Ana, Caio, Saiu], bloqueios, marcados, agora);

        q.Periodos.Should().HaveCount(3).And.NotContain(p => p.BloqueioId == 4);
        q.ForaHoje.Should().Be(1);
        q.SessoesARemarcar.Should().Be(3, "o período que já passou não pede remarcação");
        q.ProximosTrintaDias.Should().Be(1);
        var ana = q.PorProfissional.Single(p => p.ProfissionalId == 1);
        ana.DiasDeFerias.Should().Be(10);
        ana.DiasDeFolga.Should().Be(1);
        ana.EmCurso!.BloqueioId.Should().Be(1);
        q.PorProfissional[0].ProfissionalId.Should().Be(1, "quem está fora hoje vem primeiro");
        q.PorProfissional.Should().NotContain(p => p.ProfissionalId == 3, "inativo sem ausência no ano não aparece");
        q.PorProfissional.Single(p => p.ProfissionalId == 2).Proxima!.BloqueioId.Should().Be(3);
    }
}

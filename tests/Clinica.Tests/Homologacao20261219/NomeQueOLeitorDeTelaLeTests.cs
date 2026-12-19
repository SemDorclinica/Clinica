using Clinica.Application.Modelos;
using FluentAssertions;
using Xunit;

namespace Clinica.Tests.Homologacao20261219;

/// <summary>
/// D42 (homologação 19/12/2026, caso F10.1): pela árvore de acessibilidade, a hora ocupada do Marcar dizia
/// só "10:00" (o "ocupado" era o tracejado) e toda vaga da Grade dizia "Disponível · 30 min", sem a hora.
/// </summary>
public class NomeQueOLeitorDeTelaLeTests
{
    [Fact]
    public void Hora_ocupada_do_Marcar_diz_que_esta_ocupada()
    {
        new PilulaDeHorario(new TimeOnly(10, 0), Ocupada: true).NomeAcessivel.Should().Be("10:00, ocupado");
        new PilulaDeHorario(new TimeOnly(10, 30), Ocupada: false).NomeAcessivel.Should().Be("10:30");
    }

    [Fact]
    public void Vaga_da_Grade_diz_a_hora_antes_do_estado()
    {
        var celula = new CelulaDaGrade
        {
            ProfissionalId = 1, Quando = new DateTime(2026, 12, 19, 17, 0, 0),
            Cartoes = [], Continuacao = false, NoPassado = false,
        };
        new BlocoDaGrade(0, 40, "Disponível · 30 min", Celula: celula, Disponivel: true)
            .NomeAcessivel.Should().Be("17:00, Disponível, 30 min");
        new BlocoDaGrade(0, 40, "Fora do expediente", Celula: celula with { ForaDoExpediente = "Fora do expediente" })
            .NomeAcessivel.Should().Be("17:00, Fora do expediente");
    }

    [Fact]
    public void Os_botoes_de_hora_e_os_vaos_usam_o_nome_acessivel()
    {
        Ler("src/Clinica.Ui.Blazor/Componentes/AtendimentoDoBalcao.razor").Should().Contain("aria-label=\"@h.NomeAcessivel\"");
        Ler("src/Clinica.Ui.Blazor/Telas/Recepcao/GradeDaAgenda.razor").Should().Contain("aria-label=\"@b.NomeAcessivel\"");
    }

    private static string Ler(string rel)
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d is not null && !File.Exists(Path.Combine(d.FullName, "Clinica.sln"))) d = d.Parent;
        return File.ReadAllText(Path.Combine(d?.FullName ?? throw new InvalidOperationException("Clinica.sln não encontrado."), rel));
    }
}

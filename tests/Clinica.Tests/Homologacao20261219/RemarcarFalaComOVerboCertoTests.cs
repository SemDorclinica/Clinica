using Clinica.Application.Modelos;
using Clinica.Application.Servicos;
using FluentAssertions;
using Xunit;

namespace Clinica.Tests.Homologacao20261219;

/// <summary>
/// D62 (homologação 19/12/2026, caso F10.2): "Reabrir este horário" abria o formulário "Remarcar horário";
/// o Remarcar pela janela terminava só com "Agenda atualizada."; e o dia passado perguntava "Marcar mesmo
/// assim num dia passado?" também ao remarcar.
/// </summary>
public class RemarcarFalaComOVerboCertoTests
{
    [Fact]
    public void O_Reabrir_abre_o_formulario_com_o_proprio_nome()
    {
        AgendamentoNaTela.Titulo(edicao: true, null, AgendamentoNaTela.TituloReabrir).Should().Be("Reabrir horário");
        Ler("src/Clinica.Ui.Blazor/Formularios/Recepcao/HorarioDaAgendaForm.razor").Should()
            .Contain("@onclick=\"Reabrir\"")
            .And.Contain("TituloDaEdicao=\"@(_reabrindo ? AgendamentoNaTela.TituloReabrir : null)\"")
            .And.Contain("AgendamentoNaTela.AvisoRemarcado(")
            .And.NotContain("\"Agenda atualizada.\"");
    }

    [Fact]
    public void O_aviso_do_fim_diz_de_quem_e_para_quando()
    {
        AgendamentoNaTela.AvisoRemarcado("Ana Teste", new DateTime(2026, 12, 22, 10, 0, 0), [])
            .Should().Be("Horário de Ana Teste remarcado para 22/12/2026 às 10:00.");
        AgendamentoNaTela.AvisoRemarcado("Ana Teste", null, ["As guias foram refeitas."])
            .Should().Be("Horário de Ana Teste atualizado — As guias foram refeitas.");
    }

    [Fact]
    public void O_aviso_do_Reabrir_diz_reaberto_e_nao_remarcado()
    {
        AgendamentoNaTela.AvisoRemarcado("Ana Teste", new DateTime(2026, 12, 22, 10, 0, 0), [], reaberto: true)
            .Should().Be("Horário de Ana Teste reaberto para 22/12/2026 às 10:00.");
        Ler("src/Clinica.Ui.Blazor/Formularios/Recepcao/HorarioDaAgendaForm.razor").Should()
            .Contain("AvisoRemarcado(_cartao?.Paciente, novo, avisos, _reabrindo)");
    }

    [Fact]
    public void O_dia_passado_pergunta_com_o_verbo_do_formulario()
    {
        var agora = new DateTime(2026, 12, 19, 10, 0, 0);
        LimitesDaMarcacao.PerguntaDataPassada(new DateTime(2026, 12, 18, 9, 0, 0), agora, remarcar: true)
            .Should().Contain("Remarcar mesmo assim para dia passado?").And.NotContain("Marcar mesmo assim num");
        LimitesDaMarcacao.PerguntaDataPassada(new DateTime(2026, 12, 18, 9, 0, 0), agora)
            .Should().Contain("Marcar mesmo assim num dia passado?");
        LimitesDaMarcacao.RotuloDataPassada(remarcar: true).Should().Be("Remarcar mesmo assim");
        Ler("src/Clinica.Ui.Blazor/Formularios/Recepcao/AgendamentoForm.razor").Should()
            .Contain("PerguntaDataPassada(dataHora, HoraDaClinica.Agora(), remarcar: Edicao)")
            .And.Contain("confirmar: LimitesDaMarcacao.RotuloDataPassada(Edicao)");
    }

    private static string Ler(string rel)
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d is not null && !File.Exists(Path.Combine(d.FullName, "Clinica.sln"))) d = d.Parent;
        return File.ReadAllText(Path.Combine(d?.FullName ?? throw new InvalidOperationException("Clinica.sln não encontrado."), rel));
    }
}

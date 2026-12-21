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

    // D59 (F10.3): o cartão cancelado da Grade só mudava de cor; o nome lido não dizia o status.
    [Fact]
    public void Cartao_cancelado_da_Grade_diz_o_status_e_sai_riscado()
    {
        GradeDaAgendaNaTela.RotuloDoCartao("Ana Teste", [], Clinica.Domain.Entities.StatusAgendamento.Cancelado)
            .Should().Be("Abrir o horário de Ana Teste, cancelado");
        GradeDaAgendaNaTela.RotuloDoCartao("Ana Teste", [], Clinica.Domain.Entities.StatusAgendamento.Faltou)
            .Should().Be("Abrir o horário de Ana Teste, faltou");
        GradeDaAgendaNaTela.RotuloDoCartao("Ana Teste", [], Clinica.Domain.Entities.StatusAgendamento.Agendado)
            .Should().Be("Abrir o horário de Ana Teste");
        Ler("src/Clinica.Ui.Blazor/Telas/Recepcao/GradeDaAgenda.razor").Should().Contain("RotuloDoCartao(c.Paciente, selosVencido, c.Situacao)");
        Ler("src/Clinica.Ui.Blazor/Ativos/css/telas/rec-grade.css").Should().Contain(".rg-cartao.grupo-cancelado .rg-titulo{text-decoration:line-through}");
    }

    // D92 (F10.6): o <label> do Campo em volta de um grupo de botões dá ao PRIMEIRO botão o nome do rótulo
    // ("Por onde foi Canal do contato"). O grupo leva o nome; cada botão, só o canal.
    [Fact]
    public void Grupo_de_botoes_nao_fica_dentro_do_label_do_Campo()
    {
        var conversa = Ler("src/Clinica.Ui.Blazor/Formularios/Relacionamento/ConversaDoPacienteForm.razor");
        conversa.Should().NotContain("<Campo Rotulo=\"Por onde foi\"");
        conversa.Should().Contain("role=\"group\" aria-label=\"Por onde foi\"");

        // Catraca: o único que sobra é o da Regra de repasse (área do repasse, fora deste lote). Não pode surgir outro.
        var raiz = CaminhoDe("");
        var comGrupo = Directory.GetFiles(Path.Combine(raiz, "src"), "*.razor", SearchOption.AllDirectories)
            .SelectMany(f => System.Text.RegularExpressions.Regex.Matches(File.ReadAllText(f), @"<Campo\b.*?</Campo>", System.Text.RegularExpressions.RegexOptions.Singleline)
                .Where(m => m.Value.Contains("role=\"group\"") || m.Value.Contains("role=\"radiogroup\""))
                .Select(_ => Path.GetFileName(f)))
            .ToList();
        comGrupo.Should().BeEquivalentTo(["RegraRepasseForm.razor"]);
    }

    private static string CaminhoDe(string rel)
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d is not null && !File.Exists(Path.Combine(d.FullName, "Clinica.sln"))) d = d.Parent;
        return Path.Combine(d?.FullName ?? throw new InvalidOperationException("Clinica.sln não encontrado."), rel);
    }

    private static string Ler(string rel)
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d is not null && !File.Exists(Path.Combine(d.FullName, "Clinica.sln"))) d = d.Parent;
        return File.ReadAllText(Path.Combine(d?.FullName ?? throw new InvalidOperationException("Clinica.sln não encontrado."), rel));
    }
}

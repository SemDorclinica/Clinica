using Clinica.Application.Modelos;
using Clinica.Domain;
using Clinica.Domain.Entities;
using Xunit;

namespace Clinica.Tests;

/// <summary>
/// A fila "Guias a receber" da Recepção e o selo "Deve N guias" (dez/2026): um paciente por linha, quem
/// vem hoje primeiro, e o MESMO número na fila, no selo da Agenda do dia e no Início. Dados fictícios.
/// </summary>
public class GuiasAReceberNaTelaTests
{
    private static PendenciaCodigo P(int codigo, int paciente, string nome, int atraso, OrdemCodigo ordem = OrdemCodigo.Segundo,
        string? telefone = null, string? descricao = null, string? anotacao = null)
        => new(codigo, paciente, nome, Convenio.UnimedPadrao, TipoCodigo.Acupuntura, ordem, new DateOnly(2026, 12, 1),
            FormaObtencao.Sistema, atraso, NivelUrgencia.Verde, descricao, telefone, anotacao)
        {
            DataAtendimento = new DateOnly(2026, 11, 30)
        };

    [Fact]
    public void A_fila_junta_por_paciente_e_poe_quem_vem_hoje_primeiro()
    {
        var fila = GuiasAReceberNaTela.Fila(
        [
            P(1, 10, "Ana Exemplo", 20, telefone: " "),
            P(2, 11, "Bruno Exemplo", 1, OrdemCodigo.Primeiro),
            P(3, 10, "Ana Exemplo", 3, telefone: "(21) 99999-0000", anotacao: "  vai mandar na sexta "),
            P(4, 12, "Carla Exemplo", 9)
        ], new HashSet<int> { 11 });

        Assert.Equal([11, 10, 12], fila.Select(p => p.PacienteId));
        Assert.True(fila[0].VemHoje);
        var ana = fila[1];
        Assert.Equal([1, 3], ana.Guias.Select(g => g.CodigoId)); // a mais atrasada em cima
        Assert.Equal(20, ana.MaiorAtraso);
        Assert.Equal("(21) 99999-0000", ana.Telefone);            // o primeiro telefone ÚTIL, não o em branco
        Assert.Equal("vai mandar na sexta", ana.Guias[1].Anotacao);
        Assert.Equal("20 dias em atraso", ana.Guias[0].Atraso);
        Assert.Contains("(", fila[0].Guias[0].Descricao);         // sem descrição: rótulos, nunca o enum cru
        Assert.Equal(new DateOnly(2026, 11, 30), ana.Guias[0].Atendimento);
        Assert.Equal(4, GuiasAReceberNaTela.Guias(fila));
        Assert.Equal("4 guias de 3 pacientes", GuiasAReceberNaTela.Resumo(fila));
    }

    [Fact]
    public void O_filtro_separa_quem_vem_hoje_e_busca_pelo_nome()
    {
        var fila = GuiasAReceberNaTela.Fila([P(1, 10, "Ana Exemplo", 2), P(2, 11, "Bruno Exemplo", 1)], new HashSet<int> { 11 });

        Assert.Equal([11], GuiasAReceberNaTela.Filtrar(fila, soQuemVemHoje: true, busca: null).Select(p => p.PacienteId));
        Assert.Equal([10], GuiasAReceberNaTela.Filtrar(fila, soQuemVemHoje: false, busca: " ana ").Select(p => p.PacienteId));
        Assert.Empty(GuiasAReceberNaTela.Filtrar(fila, soQuemVemHoje: true, busca: "ana"));
        Assert.Equal("Nenhuma guia a receber", GuiasAReceberNaTela.Resumo([]));
    }

    [Fact]
    public void O_selo_diz_quantas_e_a_cobranca_tambem()
    {
        Assert.Equal("Deve 1 guia", GuiasAReceberNaTela.Selo(1));
        Assert.Equal("Deve 3 guias", GuiasAReceberNaTela.Selo(3));
        Assert.Equal("vence hoje", GuiasAReceberNaTela.Atraso(0));
        Assert.Equal("1 dia em atraso", GuiasAReceberNaTela.Atraso(1));
        Assert.Equal(["neutro", "aviso", "perigo"], new[] { 2, 7, 8 }.Select(GuiasAReceberNaTela.TomDoAtraso));

        var fila = GuiasAReceberNaTela.Fila([P(1, 10, "Ana Exemplo", 2), P(2, 10, "Ana Exemplo", 5), P(3, 11, "Bruno Exemplo", 1)], new HashSet<int>());
        Assert.Contains("últimas 2 sessões", GuiasAReceberNaTela.Cobranca(fila[0]));
        Assert.StartsWith("Olá, Ana!", GuiasAReceberNaTela.Cobranca(fila[0]));
        Assert.Equal(InicioRecepcaoTela.CobrancaDeGuia("Bruno Exemplo"), GuiasAReceberNaTela.Cobranca(fila[1]));
        Assert.Equal(new Dictionary<int, int> { [10] = 2, [11] = 1 }, GuiasAReceberNaTela.PorPaciente(
            [P(1, 10, "Ana Exemplo", 2), P(2, 10, "Ana Exemplo", 5), P(3, 11, "Bruno Exemplo", 1)]));
    }

    [Fact]
    public void O_selo_da_agenda_ganha_o_numero_e_sem_contagem_mantem_o_texto_antigo()
    {
        var comNumero = SelosDaFila.Montar(EtapaFila.Aguardando, false, false, guiaPendente: true, null, null, null, null, guiasPendentes: 2);
        var semNumero = SelosDaFila.Montar(EtapaFila.Aguardando, false, false, guiaPendente: true, null, null, null, null);

        Assert.Equal("Deve 2 guias", Assert.Single(comNumero).Texto);
        Assert.Equal("Guia pendente", Assert.Single(semNumero).Texto);
    }

    [Fact]
    public void O_Inicio_leva_o_numero_de_guias_para_a_linha_de_quem_vai_chegar()
    {
        var hoje = DateTime.Today.AddHours(23);
        var a = new Agendamento { Id = 5, PacienteId = 7, DataHora = hoje, Status = StatusAgendamento.Agendado,
            ModalidadePrevista = ModalidadeAtendimento.AcupunturaSimples, Paciente = new Paciente { Id = 7, Nome = "Ana Exemplo" } };

        var com = InicioDoBalcao.Proximos([a], new Dictionary<int, RespostaDeConfirmacao>(), DateTime.Now, new Dictionary<int, int> { [7] = 3 });
        var sem = InicioDoBalcao.Proximos([a], new Dictionary<int, RespostaDeConfirmacao>(), DateTime.Now);

        Assert.Equal(3, Assert.Single(com).GuiasDevidas);
        Assert.Equal(0, Assert.Single(sem).GuiasDevidas);
    }
}

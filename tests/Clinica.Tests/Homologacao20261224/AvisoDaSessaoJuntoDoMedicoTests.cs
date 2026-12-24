using Clinica.Application.Modelos;
using Clinica.Application.Servicos;
using Clinica.Domain.Entities;
using Clinica.Tests.Homologacao20261222;
using FluentAssertions;
using Xunit;

namespace Clinica.Tests.Homologacao20261224;

/// <summary>
/// D279 (homologação do PR 112): em "Registrar infusão realizada", a frase de quando a sessão é de quem registra saía
/// no pé da janela, abaixo da dobra, e continuava lá depois de escolher outra sessão. Ela fala do médico: aparece logo
/// abaixo desse campo e sai com a troca da sessão.
/// </summary>
[Collection(ColecaoDiagnostico.Nome)]
public sealed class AvisoDaSessaoJuntoDoMedicoTests : IDisposable
{
    private static readonly Profissional DraTeste = new() { Id = 20, Nome = "Dra. Teste HML" };

    public AvisoDaSessaoJuntoDoMedicoTests()
        => new SessaoUsuario().Entrar(new UsuarioSistema { Nome = "Dr. Teste", Login = "dr.teste", Perfil = PerfilAcesso.Profissional, ProfissionalId = 10, Ativo = true });

    public void Dispose() => new SessaoUsuario().Entrar(new UsuarioSistema());

    [Fact]
    public void A_frase_sai_quando_a_sessao_escolhida_e_de_outro_profissional()
    {
        var tela = new InfusaoExternaNaTela(null!, 10, "Paciente Teste");
        tela.Medicos.Add(DraTeste);

        tela.EscolherSessao(new(332, 10, "10:00 · sessão #332 · Dr. Teste"));
        tela.AvisoDoMedico.Should().Be(InfusaoExternaNaTela.SessaoDeQuemRegistraSemMedico);
        tela.Mensagem.Should().BeNull("o pé da janela fica para a recusa e para a devolução do médico");

        tela.EscolherSessao(new(333, DraTeste.Id, "11:00 · sessão #333 · Dra. Teste HML"));
        tela.AvisoDoMedico.Should().BeNull();
        tela.Medico.Should().BeSameAs(DraTeste);

        tela.EscolherSessao(new(332, 10, "10:00 · sessão #332 · Dr. Teste"));
        tela.EscolherSessao(new(null, null, "Registro avulso do paciente"));
        tela.AvisoDoMedico.Should().BeNull();
    }

    /// <summary>D285: "O médico escolhido continua" só vale quando há médico; sem ele, a frase pede a escolha.</summary>
    [Fact]
    public void Sem_medico_a_frase_pede_a_escolha_e_com_medico_diz_que_ele_continua()
    {
        var tela = new InfusaoExternaNaTela(null!, 10, "Paciente Teste");
        tela.Medicos.Add(DraTeste);
        OpcaoSessaoInfusao propria = new(332, 10, "10:00 · sessão #332 · Dr. Teste"), avulso = new(null, null, "Registro avulso do paciente");

        tela.EscolherSessao(propria);
        tela.Medico.Should().BeNull();
        tela.AvisoDoMedico.Should().EndWith("não valida o próprio registro. Escolha o médico que orientou.");

        // Escolher o médico depois da sessão atende ao pedido: a frase não fica pedindo o que já foi feito.
        tela.Medico = DraTeste;
        tela.AvisoDoMedico.Should().Be(InfusaoExternaNaTela.SessaoDeQuemRegistra);

        // O médico já estava escolhido quando a pessoa pegou a própria sessão.
        tela.EscolherSessao(avulso);
        tela.AvisoDoMedico.Should().BeNull();
        tela.EscolherSessao(propria);
        tela.Medico.Should().BeSameAs(DraTeste);
        tela.AvisoDoMedico.Should().EndWith("O médico escolhido continua; troque-o se for outro.");

        tela.Medico = null;
        tela.AvisoDoMedico.Should().Be(InfusaoExternaNaTela.SessaoDeQuemRegistraSemMedico);
    }

    [Fact]
    public void A_frase_fica_entre_o_campo_do_medico_e_o_da_orientacao()
    {
        var form = File.ReadAllText(Path.Combine(ClassesSoCompactoTests.Raiz(), "src/Clinica.Ui.Blazor/Formularios/Infusao/InfusaoExternaForm.razor"));
        var (medico, aviso, orientacao) = (form.IndexOf("Rotulo=\"Médico responsável pela orientação\"", StringComparison.Ordinal),
            form.IndexOf("Texto=\"@avisoDoMedico\"", StringComparison.Ordinal), form.IndexOf("Rotulo=\"Orientação recebida fora do sistema\"", StringComparison.Ordinal));
        medico.Should().BePositive();
        aviso.Should().BeInRange(medico, orientacao);
    }
}

using Clinica.Application.Modelos;
using Clinica.Domain;
using Clinica.Domain.Entities;
using FluentAssertions;
using Xunit;

namespace Clinica.Tests.Homologacao20261219;

/// <summary>
/// D103 (F11.6): o posto assinava com o nome da conta ("Gerente Teste Homologação (fictícia)") e a gestão e os PDFs
/// com o do profissional ("TESTE 108 Dr. Médico Gerente"). A folha de execução das telas também saía com o da conta.
/// </summary>
public sealed class MesmoNomeNoPostoENaGestaoTests
{
    [Fact]
    public void Quem_executa_na_folha_aparece_com_o_nome_do_profissional_e_o_conselho()
    {
        var usuario = new UsuarioSistema
        {
            Id = 7, Nome = "Gerente Teste Homologação (fictícia)", Login = "hml.gerente.ficticio", Perfil = PerfilAcesso.Gerente,
            ProfissionalId = 3,
            Profissional = new Profissional { Id = 3, Nome = "TESTE 108 Dr. Médico Gerente", RegistroConselho = "CRM-RJ 108108" }
        };
        var sessao = SessaoUsuario.Fotografar(usuario);
        sessao.NomeDoProfissional.Should().Be("TESTE 108 Dr. Médico Gerente");

        using (SessaoUsuario.UsarNesteFluxo(sessao))
        {
            var executante = FolhaDeExecucaoNaTela.Executante();
            executante.Nome.Should().Be("TESTE 108 Dr. Médico Gerente");
            executante.Conselho.Should().Be("CRM-RJ 108108");
        }
    }
}

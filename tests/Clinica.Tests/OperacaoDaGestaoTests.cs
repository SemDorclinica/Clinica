using Clinica.Application.Modelos;
using Clinica.Domain.Entities;
using Clinica.Ui.Blazor.Hospedagem;
using FluentAssertions;

namespace Clinica.Tests;

/// <summary>A área Operação da nova Gestão (21/12/2026): Registros, Faltas e pendências, Pessoas e acessos e o pedido do Ctrl K.</summary>
public class OperacaoDaGestaoTests
{
    private static readonly DateOnly Hoje = new(2026, 12, 18); // sexta-feira

    // ----- Registros -----

    [Fact]
    public void Registros_mostra_so_os_filtros_que_o_acesso_alcanca()
    {
        RegistrosDaClinica.Visiveis(_ => true).Select(t => t.Tipo).Should()
            .Equal(TipoDeRegistro.Alteracoes, TipoDeRegistro.Documentos, TipoDeRegistro.Prontuarios);
        RegistrosDaClinica.Visiveis(p => p == Permissao.VerDocumentos).Select(t => t.Tipo).Should().Equal(TipoDeRegistro.Documentos);
        RegistrosDaClinica.Visiveis(_ => false).Should().BeEmpty();
        RegistrosDaClinica.UsaPeriodo(TipoDeRegistro.Prontuarios).Should().BeFalse("a guarda responde pela clínica inteira");
        RegistrosDaClinica.UsaPeriodo(TipoDeRegistro.Alteracoes).Should().BeTrue();
    }

    [Fact]
    public void Registros_preenche_e_desvira_o_periodo()
    {
        RegistrosDaClinica.Padrao(Hoje).Should().Be((Hoje.AddDays(-29), Hoje));
        RegistrosDaClinica.Intervalo(null, null, Hoje).Should().Be((Hoje.AddDays(-29), Hoje));
        RegistrosDaClinica.Intervalo(Hoje, Hoje.AddDays(-5), Hoje).Should().Be((Hoje.AddDays(-5), Hoje), "de e até trocados são lidos na ordem certa");
        RegistrosDaClinica.Intervalo(Hoje.AddDays(3), null, Hoje).Should().Be((Hoje.AddDays(3), Hoje.AddDays(3)));
    }

    [Fact]
    public void Registros_ignora_o_ano_ainda_pela_metade()
    {
        RegistrosDaClinica.DataDoFiltro("0002-12-21", Hoje).Should().Be(Hoje, "o ano ainda está sendo digitado");
        RegistrosDaClinica.DataDoFiltro("0202-12-21", null).Should().BeNull();
        RegistrosDaClinica.DataDoFiltro("2025-12-21", Hoje).Should().Be(new DateOnly(2025, 12, 21));
        RegistrosDaClinica.DataDoFiltro("", Hoje).Should().BeNull("apagar a data limpa o filtro");
    }

    // ----- Faltas e pendências -----

    private static Agendamento Horario(int id, DateTime quando, StatusAgendamento status = StatusAgendamento.Agendado) => new()
    {
        Id = id, DataHora = quando, Status = status, Paciente = new Paciente { Nome = $"Paciente {id}" }
    };

    private static ContatoCampanha Contato(int id, int agendamento, StatusContato status, string? comentario = null, bool enviado = true) => new()
    {
        Id = id, AgendamentoId = agendamento, Status = status, Comentario = comentario,
        EnviadoEm = enviado ? new DateTime(2026, 12, 18, 9, 0, 0) : null
    };

    [Fact]
    public void O_proximo_dia_pula_o_fim_de_semana_sem_agenda()
    {
        var segunda = new DateTime(2026, 12, 21, 8, 0, 0);
        PendenciasDaAgenda.ProximoDia([Horario(1, segunda.AddDays(1)), Horario(2, segunda), Horario(3, segunda.AddDays(-2), StatusAgendamento.Cancelado)], Hoje)
            .Should().Be(new DateOnly(2026, 12, 21), "o sábado só tem horário cancelado");
        PendenciasDaAgenda.ProximoDia([], Hoje).Should().Be(Hoje.AddDays(1));
        PendenciasDaAgenda.NomeDoDia(Hoje.AddDays(1), Hoje).Should().Be("amanhã, 19/12");
        PendenciasDaAgenda.NomeDoDia(new DateOnly(2026, 12, 21), Hoje).Should().Be("segunda-feira, 21/12");
    }

    [Fact]
    public void Sem_confirmar_deixa_de_fora_quem_confirmou_e_poe_na_frente_quem_pede_ligacao()
    {
        var dia = new DateTime(2026, 12, 21, 8, 0, 0);
        Agendamento[] agenda =
        [
            Horario(1, dia), Horario(2, dia.AddHours(1)), Horario(3, dia.AddHours(2)), Horario(4, dia.AddHours(3)),
            Horario(5, dia.AddDays(1)), Horario(6, dia, StatusAgendamento.Cancelado)
        ];
        ContatoCampanha[] contatos =
        [
            Contato(1, 1, StatusContato.Respondido),
            Contato(2, 2, StatusContato.Enviado),
            Contato(3, 3, StatusContato.Respondido), Contato(4, 3, StatusContato.Respondido, RodadaDeConfirmacao.RespostaRemarcar)
        ];
        var lista = PendenciasDaAgenda.SemConfirmar(agenda, contatos, DateOnly.FromDateTime(dia));
        lista.Select(l => l.AgendamentoId).Should().Equal(3, 2, 4);
        lista[0].PedeLigacao.Should().BeTrue("vale o contato mais novo do horário");
        lista[0].Situacao.Should().Be("pediu para remarcar");
        lista[1].Situacao.Should().Be("avisado, sem resposta");
        lista[2].Situacao.Should().Be("não avisado");
    }

    [Fact]
    public void As_faltas_do_mes_tem_a_taxa_sobre_o_que_ja_passou()
    {
        var agora = new DateTime(2026, 12, 18, 12, 0, 0);
        var mes = PendenciasDaAgenda.Faltas(
        [
            Horario(1, agora.AddDays(-3), StatusAgendamento.Faltou), Horario(2, agora.AddDays(-2), StatusAgendamento.Cancelado),
            Horario(3, agora.AddDays(-1), StatusAgendamento.Realizado), Horario(4, agora.AddDays(-1), StatusAgendamento.Realizado),
            Horario(5, agora.AddDays(2)), Horario(6, agora.AddDays(-4), StatusAgendamento.Substituido)
        ], agora);
        mes.Faltas.Should().Be(1);
        mes.Cancelamentos.Should().Be(1);
        mes.Horarios.Should().Be(4, "o futuro ainda não faltou e o substituído aconteceu noutro horário");
        mes.Nota.Should().Be("50% dos 4 horários até agora");
        mes.Linhas.Select(l => l.AgendamentoId).Should().Equal(2, 1);
        PendenciasDaAgenda.Faltas([], agora).Nota.Should().Be("nenhum horário no mês até agora");
    }

    // ----- Pessoas e acessos -----

    [Fact]
    public void Pessoas_junta_o_login_e_o_cadastro_pelo_vinculo()
    {
        Profissional ana = new() { Id = 1, Nome = "Ana Teste", Ativo = true }, bia = new() { Id = 2, Nome = "Bia Teste", Ativo = true },
            caio = new() { Id = 3, Nome = "Caio Teste", Ativo = false };
        UsuarioSistema[] logins =
        [
            new() { Id = 10, Nome = "Ana Teste", Login = "ana", Perfil = PerfilAcesso.Profissional, Ativo = true, ProfissionalId = 1 },
            new() { Id = 11, Nome = "Dora Balcão", Login = "dora", Perfil = PerfilAcesso.Recepcao, Ativo = true },
            new() { Id = 12, Nome = "Caio Teste", Login = "caio", Perfil = PerfilAcesso.Profissional, Ativo = false, ProfissionalId = 3 }
        ];
        var pessoas = PessoasDaClinica.Juntar(logins, [ana, bia, caio]);
        pessoas.Select(p => p.Nome).Should().Equal("Ana Teste", "Bia Teste", "Caio Teste", "Dora Balcão");
        pessoas[0].Entra.Should().BeTrue();
        PessoasDaClinica.LoginEmFrase(pessoas[0]).Should().Be("entra como ana");
        PessoasDaClinica.LoginEmFrase(pessoas[1]).Should().Be("sem login");
        PessoasDaClinica.LoginEmFrase(pessoas[2]).Should().Be("login desativado");
        PessoasDaClinica.Contar(pessoas).Should().Be(new ContagemDePessoas(3, 2, 1, 1, 1));
        PessoasDaClinica.Filtrar(pessoas, FiltroDePessoas.Ativas, "caio").Should().ContainSingle("a busca procura também em quem saiu");
        PessoasDaClinica.Filtrar(pessoas, FiltroDePessoas.SemAcesso, null).Single().Nome.Should().Be("Bia Teste");
    }

    // ----- o pedido do Ctrl K -----

    [Fact]
    public void O_pedido_de_acao_e_lido_uma_vez_e_so_pela_tela_dele()
    {
        var pedido = new PedidoDeAcao();
        var avisos = 0;
        pedido.Mudou += () => avisos++;
        pedido.Definir("receber-compra");
        avisos.Should().Be(1);
        pedido.Consumir("nova-pessoa").Should().BeNull("é de outra tela");
        pedido.Consumir().Should().BeNull();
        pedido.Consumir("lancar-movimento", "receber-compra").Should().Be("receber-compra");
        pedido.Consumir("receber-compra").Should().BeNull("ler limpa");
    }
}

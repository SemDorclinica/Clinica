using Clinica.Application.CentroDeComando;
using Clinica.Domain;
using Clinica.Domain.Entities;
using Clinica.Domain.Entities.CentroDeComando;
using Clinica.Infrastructure.CentroDeComando;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Clinica.Tests.CentroDeComando;

/// <summary>
/// Recebimento por convênio (Gerente, dez/2026): o depósito da operadora entra numa tabela
/// NOVA, sem rateio, sem tocar Lançamentos nem repasse; o painel mostra Produzido x Recebido x
/// Descontos e a sobra como "diferença a investigar". Tudo fictício.
/// </summary>
public class RecebimentoConvenioTests : BancoDoCentroDeComando
{
    private RecebimentoConvenioService Servico() => new(Db, Repo);

    private static NovoRecebimentoConvenio Deposito(decimal valor, DateOnly? dia = null, DateOnly? competencia = null,
        decimal descontos = 0m, string? justificativa = null)
        => new("Amil", dia ?? new DateOnly(2026, 12, 10), competencia, valor, descontos, "Extrato fictício 001",
            JustificativaDuplicidade: justificativa);

    private static IDisposable Logado(PerfilAcesso perfil)
        => SessaoUsuario.UsarNesteFluxo(SessaoUsuario.Fotografar(
            new UsuarioSistema { Id = 5, Nome = $"Usuário {perfil}", Login = perfil.ToString().ToLowerInvariant(), Perfil = perfil }));

    [Fact]
    public async Task Painel_compara_produzido_recebido_e_descontos_e_a_sobra_e_diferenca_a_investigar()
    {
        var medica = await ProfissionalAsync("Dra. Ficticia Painel");
        await PrecoConvenioAsync("Amil", 100m);
        var p = await PacienteAsync("Paciente Ficticia P1");
        await SessaoConvenioAsync(p, medica, new DateOnly(2026, 11, 3));
        await SessaoConvenioAsync(p, medica, new DateOnly(2026, 11, 4));
        await SessaoConvenioAsync(p, medica, new DateOnly(2026, 11, 5), StatusCodigo.Baixado, conferido: 120m);

        await Servico().RegistrarAsync(Deposito(250m, competencia: Novembro, descontos: 20m));

        var painel = await Servico().PainelAsync(Novembro);

        var linha = painel.Linhas.Should().ContainSingle().Subject;
        linha.ConvenioCodigo.Should().Be("Amil");
        linha.Guias.Should().Be(3);
        linha.Produzido.Should().Be(320m);
        linha.Recebido.Should().Be(250m);
        linha.Descontos.Should().Be(20m);
        linha.DiferencaAInvestigar.Should().Be(50m);
        painel.DiferencaAInvestigar.Should().Be(50m);
        painel.SemIdentificacao.Should().BeEmpty();
    }

    [Fact]
    public async Task Sem_competencia_vai_para_recebido_sem_identificacao_no_mes_do_deposito()
    {
        await Servico().RegistrarAsync(Deposito(300m, new DateOnly(2026, 12, 8)));

        var dezembro = await Servico().PainelAsync(Dezembro);
        var novembro = await Servico().PainelAsync(Novembro);

        dezembro.SemIdentificacao.Should().ContainSingle().Which.Valor.Should().Be(300m);
        dezembro.RecebidoSemIdentificacao.Should().Be(300m);
        dezembro.Linhas.Should().BeEmpty("depósito sem competência não abate a produção de mês nenhum");
        novembro.SemIdentificacao.Should().BeEmpty();
    }

    [Fact]
    public async Task Registrar_nao_rateia_nem_toca_lancamentos_repasse_ou_guias()
    {
        var medica = await ProfissionalAsync("Dra. Ficticia Rateio");
        var p = await PacienteAsync("Paciente Ficticia P2");
        var guia = await SessaoConvenioAsync(p, medica, new DateOnly(2026, 11, 6));
        var antes = Contagem();

        var r = await Servico().RegistrarAsync(Deposito(180m, competencia: Novembro));

        Contagem().Should().Be(antes);
        Db.ChangeTracker.Clear();
        (await Db.Codigos.SingleAsync(c => c.Id == guia.Id)).Status.Should().Be(StatusCodigo.Aberto);
        (await Db.Set<RecebimentoConvenio>().CountAsync()).Should().Be(1);
        (await Db.Auditoria.CountAsync(a => a.Acao == "RecebimentoConvenioRegistrado")).Should().Be(1);
        r.ConvenioNome.Should().NotBeNullOrWhiteSpace();
    }

    [Fact]
    public async Task Repetido_e_recusado_e_com_justificativa_entra_como_outra_sequencia()
    {
        await Servico().RegistrarAsync(Deposito(400m));

        var deNovo = () => Servico().RegistrarAsync(Deposito(400m, new DateOnly(2026, 12, 11)));
        var erro = (await deNovo.Should().ThrowAsync<DuplicidadeDeRecebimentoException>()).Which;
        erro.Candidatos.Should().ContainSingle(c => c.Origem == OrigemDuplicidade.RecebimentoRegistrado);

        await Servico().RegistrarAsync(Deposito(400m, justificativa: "Dois depósitos iguais no mesmo dia (fictício)"));

        var gravados = await Db.Set<RecebimentoConvenio>().AsNoTracking().OrderBy(x => x.Id).ToListAsync();
        gravados.Should().HaveCount(2);
        gravados.Select(x => x.Sequencia).Should().Equal(0, 1);
        gravados[1].JustificativaDuplicidade.Should().Contain("Dois depósitos");
    }

    [Fact]
    public async Task Lancamento_avulso_do_Financeiro_citando_o_convenio_e_apontado_como_duplicidade()
    {
        await Financeiro.LancarAsync(new DateOnly(2026, 12, 9), TipoLancamento.Entrada, "Depósito Amil (fictício)", 510m,
            StatusLancamento.Realizado, FormaPagamento.Convenio);
        var antes = Contagem();

        var achados = await Servico().ConferirDuplicidadeAsync(Deposito(510m));
        var registrar = () => Servico().RegistrarAsync(Deposito(510m));

        achados.Should().ContainSingle(a => a.Origem == OrigemDuplicidade.LancamentoNoFinanceiro);
        await registrar.Should().ThrowAsync<DuplicidadeDeRecebimentoException>();
        Contagem().Should().Be(antes, "o Financeiro só é LIDO");
    }

    [Fact]
    public async Task Baixas_do_dia_que_somam_o_deposito_sao_apontadas_como_duplicidade()
    {
        var medica = await ProfissionalAsync("Dra. Ficticia Baixas");
        var p = await PacienteAsync("Paciente Ficticia P3");
        var dia = new DateOnly(2026, 12, 10);
        await ReceberAsync(await SessaoConvenioAsync(p, medica, new DateOnly(2026, 11, 7)), p, 100m, dia);
        await ReceberAsync(await SessaoConvenioAsync(p, medica, new DateOnly(2026, 11, 8)), p, 150m, dia);

        var achados = await Servico().ConferirDuplicidadeAsync(Deposito(250m, dia));

        achados.Should().ContainSingle(a => a.Origem == OrigemDuplicidade.BaixasDoDiaNoFinanceiro);
        (await Servico().ConferirDuplicidadeAsync(Deposito(260m, dia))).Should().BeEmpty();
    }

    [Fact]
    public async Task So_o_Gerente_registra_e_cancela()
    {
        int id;
        using (Logado(PerfilAcesso.Gerente))
            id = (await Servico().RegistrarAsync(Deposito(90m))).Id;

        using (Logado(PerfilAcesso.Recepcao))
        {
            var registrar = () => Servico().RegistrarAsync(Deposito(91m));
            var cancelar = () => Servico().CancelarAsync(id, "teste");
            var painel = () => Servico().PainelAsync(Dezembro);
            await registrar.Should().ThrowAsync<InvalidOperationException>();
            await cancelar.Should().ThrowAsync<InvalidOperationException>();
            await painel.Should().ThrowAsync<InvalidOperationException>();
        }
        (await Db.Set<RecebimentoConvenio>().CountAsync()).Should().Be(1);
    }

    [Fact]
    public async Task Cancelar_exige_motivo_e_tira_do_painel_sem_apagar()
    {
        var r = await Servico().RegistrarAsync(Deposito(75m, competencia: Dezembro));

        var semMotivo = () => Servico().CancelarAsync(r.Id, "  ");
        await semMotivo.Should().ThrowAsync<InvalidOperationException>().WithMessage("*por que*");

        await Servico().CancelarAsync(r.Id, "Valor digitado errado (fictício)");

        (await Servico().PainelAsync(Dezembro)).Linhas.Should().BeEmpty();
        var linha = await Db.Set<RecebimentoConvenio>().AsNoTracking().SingleAsync();
        linha.CanceladoEm.Should().NotBeNull();
        linha.MotivoCancelamento.Should().Be("Valor digitado errado (fictício)");
        (await Db.Auditoria.CountAsync(a => a.Acao == "RecebimentoConvenioCancelado")).Should().Be(1);

        // Cancelado não conta como duplicidade.
        (await Servico().ConferirDuplicidadeAsync(Deposito(75m))).Should().BeEmpty();
    }

    [Fact]
    public async Task O_banco_recusa_dois_registros_vivos_identicos()
    {
        Db.Set<RecebimentoConvenio>().Add(Linha());
        await Db.SaveChangesAsync();
        Db.Set<RecebimentoConvenio>().Add(Linha());

        var gravar = () => Db.SaveChangesAsync();

        await gravar.Should().ThrowAsync<DbUpdateException>();

        static RecebimentoConvenio Linha() => new()
        {
            ConvenioCodigo = "Amil", ConvenioNome = "Amil", DataRecebimento = new DateOnly(2026, 12, 10), Valor = 10m,
            RegistradoEm = new DateTime(2026, 12, 10, 9, 0, 0), RegistradoPor = "gerente"
        };
    }

    [Fact]
    public async Task Comprovante_fica_guardado_e_volta_igual()
    {
        var bytes = new byte[] { 1, 2, 3, 4 };
        var r = await Servico().RegistrarAsync(Deposito(60m) with { ComprovanteArquivoNome = "extrato.pdf", ComprovanteArquivo = bytes });

        var lido = await Servico().ComprovanteAsync(r.Id);

        lido.Should().NotBeNull();
        lido!.Value.Nome.Should().Be("extrato.pdf");
        lido.Value.Conteudo.Should().Equal(bytes);
    }

    [Theory]
    [InlineData("PARTICULAR", 10, 0, "*particular*")]
    [InlineData("Amil", 0, 0, "*maior que zero*")]
    [InlineData("Amil", 10, -1, "*negativos*")]
    [InlineData("", 10, 0, "*convênio*")]
    public void Pedido_invalido_e_recusado_com_a_frase_da_tela(string convenio, decimal valor, decimal descontos, string frase)
    {
        var pedir = () => RecebimentoConvenioService.Normalizar(
            new NovoRecebimentoConvenio(convenio, new DateOnly(2026, 12, 1), null, valor, descontos));

        pedir.Should().Throw<InvalidOperationException>().WithMessage(frase);
    }

    [Fact]
    public void Data_no_futuro_e_competencia_depois_do_deposito_sao_recusadas()
    {
        var amanha = DateOnly.FromDateTime(DateTime.Today).AddDays(1);
        var futuro = () => RecebimentoConvenioService.Normalizar(new NovoRecebimentoConvenio("Amil", amanha, null, 10m, 0m));
        var competencia = () => RecebimentoConvenioService.Normalizar(
            new NovoRecebimentoConvenio("Amil", new DateOnly(2026, 11, 20), new DateOnly(2026, 12, 1), 10m, 0m));

        futuro.Should().Throw<InvalidOperationException>().WithMessage("*futuro*");
        competencia.Should().Throw<InvalidOperationException>().WithMessage("*competência*");
    }

    [Fact]
    public void Competencia_vira_o_primeiro_dia_do_mes()
        => RecebimentoConvenioService.Normalizar(
                new NovoRecebimentoConvenio(" Amil ", new DateOnly(2026, 12, 10), new DateOnly(2026, 11, 17), 10m, 0m))
            .Should().Match<NovoRecebimentoConvenio>(p => p.Competencia == Novembro && p.ConvenioCodigo == "Amil");
}

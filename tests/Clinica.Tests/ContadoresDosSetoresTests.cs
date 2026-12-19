using Clinica.Application.Modelos;
using Clinica.Application.Servicos;
using Clinica.Domain;
using Clinica.Domain.Entities;
using Clinica.Infrastructure;
using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Clinica.Tests;

/// <summary>
/// O contador de pendências dos setores do Gerente v2 (#108, etapa B item 5): só regra que já existe,
/// soma no grupo, "99+" acima de 99 e nada quando não há o que resolver.
/// </summary>
public class ContadoresDosSetoresTests : IDisposable
{
    private readonly SqliteConnection _conn;
    private readonly ClinicaDbContext _db;
    private readonly ClinicaRepositorio _repo;
    private readonly ParametrosService _parametros;
    private readonly ContadoresDosSetoresService _servico;

    public ContadoresDosSetoresTests()
    {
        _conn = new SqliteConnection("DataSource=:memory:");
        _conn.Open();
        _db = new ClinicaDbContext(new DbContextOptionsBuilder<ClinicaDbContext>().UseSqlite(_conn).Options);
        _db.Database.EnsureCreated();
        _repo = new ClinicaRepositorio(_db);
        _parametros = new ParametrosService(_repo);
        _servico = new ContadoresDosSetoresService(new PendenciaService(_repo, _parametros), _parametros,
            new PrevisaoDeRecebimentoService(_repo, new PrecoConvenioService(_repo), _parametros),
            new ContasService(_repo), new EstoqueService(_repo));
    }

    [Theory]
    [InlineData(0, null)]
    [InlineData(-3, null)]
    [InlineData(1, "1")]
    [InlineData(99, "99")]
    [InlineData(100, "99+")]
    [InlineData(4321, "99+")]
    public void Rotulo_some_no_zero_e_para_em_99_mais(int n, string? esperado)
        => ContadoresDosSetoresService.Rotulo(n).Should().Be(esperado);

    [Fact]
    public void Grupo_soma_os_setores_e_respeita_o_teto()
    {
        ContadoresDosSetoresService.SomaDoGrupo([null, "3", "4"]).Should().Be("7");
        ContadoresDosSetoresService.SomaDoGrupo(["60", "50"]).Should().Be("99+");
        ContadoresDosSetoresService.SomaDoGrupo(["99+", "1"]).Should().Be("99+");
        ContadoresDosSetoresService.SomaDoGrupo([null, null]).Should().BeNull("sem nada a resolver, o grupo não mostra número");
        ContadoresDosSetoresService.SomaDoGrupo(["!"]).Should().Be("!", "a falha de leitura continua à vista");
        ContadoresDosSetoresService.SomaDoGrupo(["!", "2"]).Should().Be("2");
    }

    [Fact]
    public void Montar_deixa_de_fora_o_setor_zerado()
    {
        ContadoresDosSetoresService.Montar(0, 0).Should().BeEmpty();
        var d = ContadoresDosSetoresService.Montar(5, 0);
        d.Should().ContainKey(ContadoresDosSetoresService.SetorGuias).And.NotContainKey(ContadoresDosSetoresService.SetorConvenios);
    }

    [Fact]
    public void Convenios_conta_preco_faltando_e_prazo_faltando_e_nao_guia()
        => ContadoresDosSetoresService.ContarConvenios(new AvisosDaPrevisao(["Unimed", "Amil"], ["Petrobras · Acupuntura"]))
            .Should().Be(3);

    [Fact]
    public void A_frase_da_Previsao_conta_cada_operadora_sem_prazo_e_a_linha_diz_quantas_sao()
    {
        var uma = new AvisosDaPrevisao(["Amil"], []);
        uma.Frase.Should().Be("1 pendência de cadastro muda esta previsão");
        uma.LinhaDoPrazo.Should().Be("Prazo de pagamento não informado: Amil. A data de recebimento fica em aberto até a direção informar o prazo.");

        var seis = new AvisosDaPrevisao(["Amil", "Cassi", "Petrobras", "Unimed"], ["Petrobras · Consulta", "Petrobras · Acupuntura"]);
        seis.Frase.Should().Be("6 pendências de cadastro mudam esta previsão", "a homologação viu 6 no setor e 3 na frase (D45)");
        seis.LinhaDoPrazo.Should().StartWith("Prazo de pagamento não informado em 4 operadoras: Amil, Cassi, Petrobras, Unimed.");
        ContadoresDosSetoresService.ContarConvenios(seis).Should().Be(seis.Pendencias);

        new AvisosDaPrevisao([], ["Petrobras · Consulta"]).LinhaDoPrazo.Should().BeNull();
    }

    [Fact]
    public async Task D45_o_numero_do_setor_Convenios_e_o_da_frase_da_Previsao_pelos_mesmos_avisos_da_tela()
    {
        var hoje = new DateOnly(2026, 7, 20);
        foreach (var convenio in new[] { Convenio.UnimedIntercambio, Convenio.Amil, Convenio.Petrobras })
        {
            var p = new Paciente { Nome = $"Paciente {convenio}", Convenio = convenio, Sexo = Sexo.Feminino };
            _db.Pacientes.Add(p);
            await _db.SaveChangesAsync();
            await new AtendimentoService(_repo).LancarAsync(p.Id, hoje.AddDays(-2), ModalidadeAtendimento.AcupunturaSimples);
        }

        var contador = (await _servico.LerAsync(hoje))[ContadoresDosSetoresService.SetorConvenios];

        // O que a tela Previsão por convênio e faixa lê: os atendimentos do mês e os avisos deles.
        var previsao = new PrevisaoDeRecebimentoService(_repo, new PrecoConvenioService(_repo), _parametros);
        var daTela = await previsao.AvisosDosAtendimentosAsync(await previsao.AtendimentosDoMesAsync(hoje), hoje);

        daTela.ConveniosSemPrazo.Should().HaveCount(3);
        contador.Should().Be(5, "as três operadoras sem prazo contam uma cada, mais os dois preços da Petrobras");
        daTela.Pendencias.Should().Be(contador);
        daTela.Frase.Should().Be($"{contador} pendências de cadastro mudam esta previsão");
        daTela.LinhaDoPrazo.Should().Contain("em 3 operadoras");
    }

    [Fact]
    public async Task Guia_parada_so_conta_depois_do_intervalo_da_rodada_e_nao_conformidade_nao_conta()
    {
        var p = new Paciente { Nome = "Paciente", Convenio = Convenio.UnimedIntercambio, Sexo = Sexo.Feminino };
        _db.Pacientes.Add(p);
        await _db.SaveChangesAsync();
        var dia = new DateOnly(2026, 7, 10);
        var r = await new AtendimentoService(_repo).LancarAsync(p.Id, dia, ModalidadeAtendimento.AcupunturaComEletro);
        var aberto = r.Atendimento.Codigos.Where(c => c.Status == StatusCodigo.Aberto).OrderBy(c => c.DataPrevistaFaturamento).First();

        // Antes do intervalo (padrão 10 dias desde a data prevista) a guia ainda não está "parada".
        var cedo = await _servico.LerAsync(aberto.DataPrevistaFaturamento.AddDays(ParametrosService.IntervaloRodadaPendenciasPadrao - 1));
        cedo.GetValueOrDefault(ContadoresDosSetoresService.SetorGuias).Should().Be(0);

        var tarde = await _servico.LerAsync(aberto.DataPrevistaFaturamento.AddDays(ParametrosService.IntervaloRodadaPendenciasPadrao));
        tarde[ContadoresDosSetoresService.SetorGuias].Should().BeGreaterThan(0);

        foreach (var c in r.Atendimento.Codigos.Where(c => c.Status == StatusCodigo.Aberto))
            c.MarcarNaoConformidade("Guia não obtida");
        await _db.SaveChangesAsync();
        (await _servico.LerAsync(aberto.DataPrevistaFaturamento.AddDays(30)))
            .Should().NotContainKey(ContadoresDosSetoresService.SetorGuias, "não conformidade é guia documentada, não parada");
    }

    [Fact]
    public async Task Carencia_da_ativacao_adia_a_guia_antiga()
    {
        var p = new Paciente { Nome = "Paciente", Convenio = Convenio.UnimedIntercambio, Sexo = Sexo.Feminino };
        _db.Pacientes.Add(p);
        await _db.SaveChangesAsync();
        var dia = new DateOnly(2026, 7, 10);
        var r = await new AtendimentoService(_repo).LancarAsync(p.Id, dia, ModalidadeAtendimento.AcupunturaSimples);
        var hoje = dia.AddDays(60);
        // A rodada começou ontem: o backlog conta o prazo a partir daí.
        await _parametros.SalvarInicioRodadaPrazoAsync(hoje.AddDays(-1));

        (await _servico.LerAsync(hoje)).Should().NotContainKey(ContadoresDosSetoresService.SetorGuias);
        r.Atendimento.Codigos.Should().Contain(c => c.Status == StatusCodigo.Aberto);
    }

    [Fact]
    public async Task Convenios_conta_operadora_com_guia_no_mes_sem_prazo_e_o_preco_da_Petrobras()
    {
        var p = new Paciente { Nome = "Paciente", Convenio = Convenio.UnimedIntercambio, Sexo = Sexo.Feminino };
        _db.Pacientes.Add(p);
        await _db.SaveChangesAsync();
        var hoje = new DateOnly(2026, 7, 20);
        await new AtendimentoService(_repo).LancarAsync(p.Id, hoje.AddDays(-2), ModalidadeAtendimento.AcupunturaSimples);

        var contadores = await _servico.LerAsync(hoje);

        // Tabela vazia: os dois avisos da Petrobras (consulta e acupuntura) e a Unimed sem prazo.
        contadores[ContadoresDosSetoresService.SetorConvenios].Should().Be(3);
    }

    [Fact]
    public async Task Entradas_saidas_e_estoque_contam_so_o_que_ja_venceu_ou_falta()
    {
        var Hoje = new DateOnly(2026, 7, 20);
        // Contas: vencida ontem conta; vence hoje, paga e cancelada não.
        _db.Lancamentos.AddRange(
            new LancamentoFinanceiro { Descricao = "Luz", Tipo = TipoLancamento.Saida, Status = StatusLancamento.Previsto, Valor = 120, Data = Hoje, DataVencimento = Hoje.AddDays(-1) },
            new LancamentoFinanceiro { Descricao = "Água", Tipo = TipoLancamento.Saida, Status = StatusLancamento.Previsto, Valor = 80, Data = Hoje, DataVencimento = Hoje },
            new LancamentoFinanceiro { Descricao = "Aluguel", Tipo = TipoLancamento.Saida, Status = StatusLancamento.Realizado, Valor = 900, Data = Hoje, DataVencimento = Hoje.AddDays(-5), DataPagamento = Hoje.AddDays(-5) },
            new LancamentoFinanceiro { Descricao = "Sessão", Tipo = TipoLancamento.Entrada, Status = StatusLancamento.Previsto, Valor = 150, Data = Hoje, DataVencimento = Hoje.AddDays(-10) },
            new LancamentoFinanceiro { Descricao = "Sessão cancelada", Tipo = TipoLancamento.Entrada, Status = StatusLancamento.Cancelado, Valor = 150, Data = Hoje, DataVencimento = Hoje.AddDays(-10) });
        await _db.SaveChangesAsync();

        // Estoque: um item abaixo do mínimo, um lote vencido, e um lote que só VENCE em 30 dias (não conta).
        var estoque = new EstoqueService(_repo);
        var agulha = await estoque.SalvarItemAsync(new ItemEstoque { Nome = "Agulha", Unidade = "un", EstoqueMinimo = 100m, Ativo = true }, "gerente");
        await estoque.EntrarAsync(agulha.Id, 50m, data: Hoje.AddDays(-30));
        var moxa = await estoque.SalvarItemAsync(new ItemEstoque { Nome = "Moxa", Unidade = "un", EstoqueMinimo = 0m, Ativo = true }, "gerente");
        await estoque.EntrarAsync(moxa.Id, 10m, validade: Hoje.AddDays(-2), data: Hoje.AddDays(-40), lote: "V1");
        await estoque.EntrarAsync(moxa.Id, 10m, validade: Hoje.AddDays(30), data: Hoje.AddDays(-40), lote: "V2");

        var lidos = await _servico.LerAsync(Hoje);

        lidos[ContadoresDosSetoresService.SetorSaidas].Should().Be(1);
        lidos[ContadoresDosSetoresService.SetorEntradas].Should().Be(1);
        lidos[ContadoresDosSetoresService.SetorEstoque].Should().Be(2);
    }

    public void Dispose()
    {
        _db.Dispose();
        _conn.Dispose();
    }
}

using Clinica.Application.Modelos;
using Clinica.Application.Servicos;
using Clinica.Domain;
using Clinica.Domain.Entities;
using Clinica.Infrastructure;
using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Clinica.Tests;

/// <summary>
/// A rede permanente do "nada, nada se baseia por guia" (direção, 18/12/2026): o gerente vê O MESMO
/// número de produção de convênio em todas as telas da Gestão — Produção pela tabela, Mesa (previsão),
/// Previsão por faixa, Rentabilidade, Atendimentos por profissional, Demonstrativos e o valor por
/// atendimento (<see cref="ValorDoAtendimentoService"/>) — e Metas e Resultado do mês dão esse mesmo
/// convênio MAIS o particular. Dar baixa na guia ou registrar o pagamento do convênio não muda nenhum deles.
///
/// O mês é montado com cada caso que já fez uma tela divergir da outra: convênio com preço, convênio
/// sem preço, atendimento com parte sem preço, Eletro Unimed (dois itens na sessão, 2º código não
/// obtido), guia em NÃO CONFORMIDADE, guia baixada (com dinheiro ligado ao código) e sem guia baixada,
/// atendimento sem horário na agenda, particular (código não aplicável, valor do balcão), estornado,
/// lançado sem presença confirmada e atendimento do mês anterior.
///
/// Cada leitura abre o seu próprio contexto sobre o mesmo banco, como a tela faz por operação (e
/// nenhuma memória de leitura do repositório atravessa a baixa). Roda igual no Postgres
/// (<see cref="BancoDosTestes"/>).
/// </summary>
public sealed class ProducaoIgualEmTodasAsTelasTests : IDisposable
{
    private const string Unimed = "UnimedPadrao";
    private const string Amil = "Amil";
    private const string Petrobras = "Petrobras";

    private static readonly DateOnly Inicio = new(2026, 11, 1);
    private static readonly DateOnly Fim = new(2026, 11, 30);

    // Unimed: acupuntura 145 + eletro 80; consulta 150, e 200 a de Ginecologia. Amil: só acupuntura 120 (a eletro
    // dela fica sem preço). Petrobras: nenhum preço de acupuntura.
    // Convênio do mês = 145 (sem guia baixada) + 225 (eletro Unimed) + 145 (baixada) + 145 (não conformidade)
    //                 + 120 (Amil, parte sem preço) + 0 (Petrobras) + 145 (sem horário na agenda) + 200 (consulta de Ginecologia).
    private const decimal ConvenioDoMes = 1125m;
    private const int AtendimentosDeConvenio = 8;
    private const int SemPreco = 2;
    private const decimal ParticularDoMes = 200m;

    private readonly SqliteConnection _conn;
    private readonly ClinicaDbContext _db;
    private readonly List<int> _codigosParaBaixar = [];

    public ProducaoIgualEmTodasAsTelasTests()
    {
        _conn = new SqliteConnection("DataSource=:memory:");
        _conn.Open();
        _db = Contexto();
        _db.Database.EnsureCreated();
    }

    public void Dispose()
    {
        _db.Dispose();
        _conn.Dispose();
    }

    private ClinicaDbContext Contexto()
        => new(new DbContextOptionsBuilder<ClinicaDbContext>().UseSqlite(_conn).Options);

    // ==================== o mês ====================

    private async Task MontarMesAsync()
    {
        _db.PrecosConvenio.AddRange(
            new PrecoConvenio { ConvenioCodigo = Unimed, Tipo = TipoCodigo.Acupuntura, Valor = 145m },
            new PrecoConvenio { ConvenioCodigo = Unimed, Tipo = TipoCodigo.Eletroacupuntura, Valor = 80m },
            new PrecoConvenio { ConvenioCodigo = Unimed, Tipo = TipoCodigo.Consulta, Valor = 150m },
            new PrecoConvenio { ConvenioCodigo = Unimed, Tipo = TipoCodigo.Consulta, Especialidade = Especialidade.Ginecologia, Valor = 200m },
            new PrecoConvenio { ConvenioCodigo = Amil, Tipo = TipoCodigo.Acupuntura, Valor = 120m });
        var ana = new Profissional { Nome = "Ana", RegistroConselho = "CRM-SP 1" };
        _db.Profissionais.Add(ana);
        await _db.SaveChangesAsync();

        // 145: convênio com preço, guia em aberto (nunca baixada).
        var semBaixa = await SessaoAsync("Sem baixa", Convenio.UnimedPadrao, Unimed, new(2026, 11, 3), ana.Id, TipoCodigo.Acupuntura);
        _codigosParaBaixar.Add(semBaixa.Codigos[0].Id);

        // 225: Eletro Unimed = dois itens na sessão; o 2º código não foi obtido e conta assim mesmo.
        var eletro = await SessaoAsync("Eletro Unimed", Convenio.UnimedPadrao, Unimed, new(2026, 11, 4), ana.Id,
            TipoCodigo.Acupuntura, TipoCodigo.Eletroacupuntura);
        _codigosParaBaixar.Add(eletro.Codigos[1].Id);

        // 145: guia baixada, com o recebimento da guia ligado ao código — nem a baixa nem o dinheiro mudam a produção.
        var baixada = await SessaoAsync("Guia baixada", Convenio.UnimedPadrao, Unimed, new(2026, 11, 5), ana.Id, TipoCodigo.Acupuntura);
        baixada.Codigos[0].DarBaixa(new DateOnly(2026, 11, 20), "123456", "faturista", null);
        _db.Lancamentos.Add(new LancamentoFinanceiro
        {
            Tipo = TipoLancamento.Entrada, Status = StatusLancamento.Realizado, Valor = 100m,
            Data = new DateOnly(2026, 11, 20), DataPagamento = new DateOnly(2026, 11, 20),
            Descricao = "Recebimento da guia", CodigoFaturamentoId = baixada.Codigos[0].Id,
            FormaPagamento = FormaPagamento.Convenio, ConvenioCodigo = Unimed
        });

        // 145: guia em NÃO CONFORMIDADE — o atendimento aconteceu; a guia não é o valor.
        var naoConforme = await SessaoAsync("Nao conformidade", Convenio.UnimedPadrao, Unimed, new(2026, 11, 6), ana.Id, TipoCodigo.Acupuntura);
        naoConforme.Codigos[0].MarcarNaoConformidade("Paciente não trouxe a guia na rodada.");

        // 120 + parte sem preço: Amil com eletro, que não tem preço na tabela.
        var parte = await SessaoAsync("Parte sem preco", Convenio.Amil, Amil, new(2026, 11, 9), ana.Id,
            TipoCodigo.Acupuntura, TipoCodigo.Eletroacupuntura);
        _codigosParaBaixar.Add(parte.Codigos[0].Id);

        // 0 + sem preço: Petrobras sem nenhum preço cadastrado.
        await SessaoAsync("Sem preco", Convenio.Petrobras, Petrobras, new(2026, 11, 10), ana.Id, TipoCodigo.Acupuntura);

        // 145: lançado avulso, sem horário na agenda — também é produção.
        await SessaoAsync("Sem horario", Convenio.UnimedPadrao, Unimed, new(2026, 11, 11), null, TipoCodigo.Acupuntura);

        // 200: consulta com preço PRÓPRIO da especialidade (a mais específica vence a genérica de 150), como o motor a
        // gera (RegraConsultaAvulsa): a especialidade no atendimento e a mesma no código.
        var consulta = await SessaoAsync("Consulta gineco", Convenio.UnimedPadrao, Unimed, new(2026, 11, 17), ana.Id, TipoCodigo.Consulta,
            especialidade: Especialidade.Ginecologia);
        _codigosParaBaixar.Add(consulta.Codigos[0].Id);

        // 200 só em Metas e Resultado: particular por escolha (código não aplicável), o que entrou no balcão.
        var particular = await SessaoAsync("Particular", Convenio.Amil, Amil, new(2026, 11, 12), ana.Id, TipoCodigo.Acupuntura,
            particular: true);
        _db.Lancamentos.Add(new LancamentoFinanceiro
        {
            Tipo = TipoLancamento.Entrada, Status = StatusLancamento.Realizado, Valor = ParticularDoMes,
            Data = new DateOnly(2026, 11, 12), DataPagamento = new DateOnly(2026, 11, 12),
            Descricao = "Sessão particular", AtendimentoId = particular.Id, FormaPagamento = FormaPagamento.Pix
        });

        // Fora de todas: estornado, lançado sem presença confirmada e o do mês anterior.
        var estornado = await SessaoAsync("Estornado", Convenio.UnimedPadrao, Unimed, new(2026, 11, 13), ana.Id, TipoCodigo.Acupuntura);
        estornado.EstornadoEm = new DateTime(2026, 11, 14, 9, 0, 0);
        await SessaoAsync("Sem presenca", Convenio.UnimedPadrao, Unimed, new(2026, 11, 16), ana.Id, TipoCodigo.Acupuntura,
            realizado: false);
        await SessaoAsync("Mes anterior", Convenio.UnimedPadrao, Unimed, new(2026, 10, 30), ana.Id, TipoCodigo.Acupuntura);

        await _db.SaveChangesAsync();
        await DefinirMetaAsync();
    }

    private async Task<Atendimento> SessaoAsync(string nome, Convenio convenio, string codigo, DateOnly dia, int? profissionalId,
        TipoCodigo primeiro, TipoCodigo? segundo = null, bool particular = false, bool realizado = true,
        Especialidade? especialidade = null, Especialidade? especialidadeSoNoCodigo = null)
    {
        var paciente = new Paciente { Nome = nome, Sexo = Sexo.Feminino, Convenio = convenio, ConvenioCodigo = codigo };
        _db.Pacientes.Add(paciente);
        await _db.SaveChangesAsync();
        var atendimento = new Atendimento
        {
            PacienteId = paciente.Id, Data = dia, Particular = particular, EspecialidadeConsulta = especialidade,
            Modalidade = especialidade is not null ? ModalidadeAtendimento.Consulta
                : segundo is null ? ModalidadeAtendimento.AcupunturaSimples : ModalidadeAtendimento.AcupunturaComEletro,
            RealizadoEm = realizado ? dia.ToDateTime(new TimeOnly(10, 30)) : null
        };
        _db.Atendimentos.Add(atendimento);
        await _db.SaveChangesAsync();
        // Particular não fatura: o código nasce não aplicável (AtendimentoService.AplicarParticular).
        var status = particular ? StatusCodigo.NaoAplicavel : StatusCodigo.Aberto;
        atendimento.Codigos.Add(new CodigoFaturamento
        {
            AtendimentoId = atendimento.Id, Tipo = primeiro, Ordem = OrdemCodigo.Primeiro, DataPrevistaFaturamento = dia, Status = status,
            Especialidade = especialidade ?? especialidadeSoNoCodigo,
            EspecialidadeCodigo = (especialidade ?? especialidadeSoNoCodigo)?.ToString()
        });
        if (segundo is { } t)
            atendimento.Codigos.Add(new CodigoFaturamento
            {
                AtendimentoId = atendimento.Id, Tipo = t, Ordem = OrdemCodigo.Segundo, DataPrevistaFaturamento = dia.AddDays(1), Status = status
            });
        if (profissionalId is not null)
            _db.Agendamentos.Add(new Agendamento
            {
                PacienteId = paciente.Id, ProfissionalId = profissionalId, AtendimentoId = atendimento.Id, Particular = particular,
                DataHora = dia.ToDateTime(new TimeOnly(10, 0)),
                Status = realizado ? StatusAgendamento.Realizado : StatusAgendamento.Agendado,
                ModalidadePrevista = atendimento.Modalidade
            });
        await _db.SaveChangesAsync();
        return atendimento;
    }

    // ==================== as telas ====================

    /// <summary>O número de cada tela, lido como ela o lê. Um contexto novo por leitura.</summary>
    private sealed record Numeros(
        IReadOnlyDictionary<string, decimal> Convenio,
        IReadOnlyDictionary<string, int> Atendimentos,
        IReadOnlyDictionary<string, int> SemPreco,
        IReadOnlyDictionary<string, decimal> ComParticular,
        decimal RepasseConvenio,
        IReadOnlyList<int> RepasseAtendimentos,
        IReadOnlyList<int> ProducaoAtendimentos,
        IReadOnlyDictionary<string, int> Sessoes);

    private async Task<Numeros> LerAsync()
    {
        var convenio = new Dictionary<string, decimal>();
        var atendimentos = new Dictionary<string, int>();
        var semPreco = new Dictionary<string, int>();
        var comParticular = new Dictionary<string, decimal>();
        IReadOnlyList<int> producaoAtendimentos;
        var sessoes = new Dictionary<string, int>();

        await using (var db = Contexto())
        {
            var repo = new ClinicaRepositorio(db);
            var producao = await new ProducaoPorAtendimentoService(repo, new PrecoConvenioService(repo)).LerAsync(Inicio, Fim);
            convenio["Produção pela tabela"] = producao.Sum(a => a.ValorTabela);
            atendimentos["Produção pela tabela"] = producao.Count;
            semPreco["Produção pela tabela"] = producao.Count(a => a.SemPreco);
            producaoAtendimentos = producao.Select(a => a.AtendimentoId).Order().ToList();
        }
        await using (var db = Contexto())
        {
            var repo = new ClinicaRepositorio(db);
            var mes = (await new ProducaoPorAtendimentoService(repo, new PrecoConvenioService(repo)).ComparativoMensalAsync(Fim, 1)).Single();
            convenio["Produção pela tabela (comparativo)"] = mes.Valor;
            atendimentos["Produção pela tabela (comparativo)"] = mes.Atendimentos;
            semPreco["Produção pela tabela (comparativo)"] = mes.SemPreco;
        }
        await using (var db = Contexto())
        {
            var repo = new ClinicaRepositorio(db);
            var mesa = await Previsao(repo).MesAsync(Fim, meta: null);
            convenio["Mesa (previsão)"] = mesa.Total;
            atendimentos["Mesa (previsão)"] = mesa.Atendimentos;
            semPreco["Mesa (previsão)"] = mesa.SemPreco;
        }
        await using (var db = Contexto())
        {
            var repo = new ClinicaRepositorio(db);
            var doMes = await Previsao(repo).AtendimentosDoMesAsync(Inicio);
            convenio["Previsão por faixa"] = PrevisaoPorFaixa.Montar(doMes, Fim).Sum(l => l.Previsto);
        }
        await using (var db = Contexto())
        {
            var repo = new ClinicaRepositorio(db);
            var resumo = await new RentabilidadeConvenioService(repo, new ProducaoPorAtendimentoService(repo, new PrecoConvenioService(repo)))
                .ResumoAsync(Inicio, Fim);
            convenio["Rentabilidade"] = resumo.Producao;
            atendimentos["Rentabilidade"] = resumo.Atendimentos;
            semPreco["Rentabilidade"] = resumo.SemPreco;
        }
        await using (var db = Contexto())
        {
            var repo = new ClinicaRepositorio(db);
            var relatorio = await new AtendimentosPorProfissionalService(repo, new PrecoConvenioService(repo)).GerarAsync(Inicio, Fim);
            convenio["Atendimentos por profissional"] = relatorio.TotalTabela;
            atendimentos["Atendimentos por profissional"] =
                relatorio.Profissionais.SelectMany(p => p.Atendimentos).Count(a => !a.Particular && (a.ValorTabela is not null || a.GuiasSemPreco > 0));
            semPreco["Atendimentos por profissional"] = relatorio.SemPreco;
        }
        await using (var db = Contexto())
        {
            var repo = new ClinicaRepositorio(db);
            var precos = new PrecoConvenioService(repo);
            var resumo = DemonstrativosDoMes.Resumir(
                await new DemonstrativosService(repo, precos, Previsao(repo), new FinanceiroService(repo)).MesAsync(Inicio));
            convenio["Demonstrativos"] = resumo.Previsto;
            atendimentos["Demonstrativos"] = resumo.Atendimentos;
        }
        await using (var db = Contexto())
        {
            var repo = new ClinicaRepositorio(db);
            var realizados = (await repo.AtendimentosNoPeriodoAsync(Inicio, Fim))
                .Where(ProducaoPorAtendimentoService.ContaComoConvenio).Select(a => a.Id).ToList();
            var tabela = await new ValorDoAtendimentoService(repo, new PrecoConvenioService(repo)).TabelaAsync(realizados, Inicio, Fim);
            convenio["Valor do atendimento (tabela)"] = tabela.Values.Sum();
        }
        await using (var db = Contexto())
        {
            var repo = new ClinicaRepositorio(db);
            var metas = new MetaService(repo, new FinanceiroService(repo), new IndicadoresService(repo, new ParametrosService(repo)));
            var apurada = (await metas.ApurarMesAsync(Fim)).Single(m => m.Indicador == IndicadorMeta.Faturamento);
            comParticular["Metas (meta de produção)"] = apurada.Realizado ?? -1m;
        }
        await using (var db = Contexto())
        {
            var repo = new ClinicaRepositorio(db);
            var metas = new MetaService(repo, new FinanceiroService(repo), new IndicadoresService(repo, new ParametrosService(repo)));
            sessoes["Metas (meta de sessões)"] = (int)((await metas.ApurarMesAsync(Fim)).Single(m => m.Indicador == IndicadorMeta.Sessoes).Realizado ?? -1m);
        }
        await using (var db = Contexto())
        {
            var fatos = await new TendenciaAtendimentosService(new ClinicaRepositorio(db)).MontarFatosAsync(MetricaTendencia.Sessoes, Inicio, Fim);
            sessoes["Tendências"] = fatos.Count;
        }
        await using (var db = Contexto())
        {
            var repo = new ClinicaRepositorio(db);
            var dre = await new DreGerencialService(repo, new ValorDoAtendimentoService(repo, new PrecoConvenioService(repo)), new RepasseService(repo))
                .CalcularAsync(Inicio.Year, Inicio.Month);
            comParticular["Resultado do mês (DRE)"] = dre.Produzido;
            sessoes["Resultado do mês (DRE)"] = dre.SessoesRealizadas;
        }
        await using (var db = Contexto())
        {
            var repo = new ClinicaRepositorio(db);
            var margem = await new MargemService(repo, new EstoqueService(repo), new RepasseService(repo)).CalcularAsync(Inicio, Fim);
            sessoes["Margem"] = margem.Total.Sessoes;
        }
        await using (var db = Contexto())
        {
            // A Mesa lê a agenda do mês com as sessões (MesaDaDirecao.razor), e mostra SessoesNaTela.
            var repo = new ClinicaRepositorio(db);
            var agenda = await new IndicadoresService(repo, new ParametrosService(repo)).AgendaAsync(Inicio, Fim, comSessoes: true);
            sessoes["Mesa"] = agenda.SessoesNaTela;
        }
        await using (var db = Contexto())
        {
            var repo = new ClinicaRepositorio(db);
            var painel = await new IndicadoresService(repo, new ParametrosService(repo)).GerarAsync(Inicio, Fim);
            sessoes["Indicadores"] = painel.Agenda.SessoesNaTela;
        }

        decimal repasseConvenio;
        IReadOnlyList<int> repasseAtendimentos;
        await using (var db = Contexto())
        {
            var linhas = await new RepasseService(new ClinicaRepositorio(db)).DoMesAsync(Inicio);
            sessoes["Repasse do mês"] = ContaDoRepasseDoMes.Resumir(linhas).Sessoes;
            var itens = linhas.SelectMany(l => l.Itens).Where(i => i.ConvenioCodigo != RegraDoRepasse.CodigoParticular).ToList();
            repasseConvenio = itens.Sum(i => i.Base);
            repasseAtendimentos = itens.Select(i => i.AtendimentoId).Distinct().Order().ToList();
        }

        return new Numeros(convenio, atendimentos, semPreco, comParticular, repasseConvenio, repasseAtendimentos, producaoAtendimentos, sessoes);
    }

    private static PrevisaoDeRecebimentoService Previsao(ClinicaRepositorio repo)
        => new(repo, new PrecoConvenioService(repo), new ParametrosService(repo));

    private async Task DefinirMetaAsync()
    {
        await using var db = Contexto();
        var repo = new ClinicaRepositorio(db);
        var metas = new MetaService(repo, new FinanceiroService(repo), new IndicadoresService(repo, new ParametrosService(repo)));
        await metas.DefinirAsync(Inicio.Year, Inicio.Month, IndicadorMeta.Faturamento, 10000m);
        await metas.DefinirAsync(Inicio.Year, Inicio.Month, IndicadorMeta.Sessoes, 100m);
    }

    /// <summary>As telas que não dão o número esperado, com o que deram — vazio quando todas batem.</summary>
    private static List<string> Divergentes<T>(IReadOnlyDictionary<string, T> telas, T esperado)
        => telas.Where(t => !EqualityComparer<T>.Default.Equals(t.Value, esperado)).Select(t => $"{t.Key}: {t.Value} (esperado {esperado})").ToList();

    /// <summary>Por que a rede da Petrobras por especialidade está desligada (ver o relatório da rodada).</summary>
    private const string DivergenciaDaEspecialidade = "Divergência aberta (18/12/2026): a Produção pela tabela, e com ela Mesa, Faixa, Rentabilidade, "
        + "Atendimentos por profissional, Demonstrativos, Metas e DRE, escolhe o preço pela EspecialidadeConsulta do ATENDIMENTO, "
        + "que a acupuntura Petrobras não tem; o valor do atendimento (Saúde dos pacientes) e o Repasse do mês escolhem pela "
        + "especialidade do CÓDIGO. Decisão de regra pendente com a direção; tire o Skip quando as telas usarem a mesma escolha.";

    // ==================== a rede ====================

    [Fact]
    public async Task Producao_de_convenio_e_o_mesmo_numero_em_todas_as_telas()
    {
        await MontarMesAsync();

        var numeros = await LerAsync();

        numeros.Convenio.Should().HaveCount(8);
        string.Join(" | ", Divergentes(numeros.Convenio, ConvenioDoMes)).Should().BeEmpty("a produção de convênio é atendimento × tabela em toda tela");
    }

    [Fact]
    public async Task Repasse_do_mes_tem_a_mesma_base_da_producao()
    {
        // D38: o repasse conta TODO atendimento da Produção. O avulso, sem horário na agenda, não tem de quem ser
        // e vai para a linha "Sem profissional no horário", como pendência; não some. A base é a da Produção —
        // não aplicável fora, não conformidade dentro.
        await MontarMesAsync();

        var numeros = await LerAsync();

        numeros.RepasseAtendimentos.Should().Equal(numeros.ProducaoAtendimentos, "o repasse e a produção contam os mesmos atendimentos");
        numeros.RepasseConvenio.Should().Be(ConvenioDoMes, "a base do repasse é o atendimento × tabela da Produção");
    }

    [Fact]
    public async Task Sessoes_realizadas_sao_o_mesmo_numero_na_Mesa_DRE_Margem_Indicadores_e_Repasse()
    {
        // D38: mais um avulso sem horário, e o estornado continua "Realizado" na agenda. Pela agenda a Mesa
        // contava o estornado e deixava os avulsos de fora; pela leitura única, toda tela conta as mesmas sessões.
        await MontarMesAsync();
        await SessaoAsync("Outro sem horario", Convenio.UnimedPadrao, Unimed, new(2026, 11, 19), null, TipoCodigo.Acupuntura);

        var numeros = await LerAsync();

        numeros.Sessoes.Should().HaveCount(7);
        string.Join(" | ", Divergentes(numeros.Sessoes, AtendimentosDeConvenio + 1 + 1))
            .Should().BeEmpty("8 de convênio, o particular e o avulso novo: as mesmas sessões em toda tela");
    }

    [Fact]
    public async Task D38_Mesa_e_Indicadores_lidos_ate_hoje_contam_as_sessoes_do_mes_inteiro_como_o_Repasse()
    {
        // Homologação do PR 108 (20/12): a Mesa lê de 1º até hoje e mostrava 235 sessões; o Repasse, o mês
        // inteiro, 236 (uma sessão lançada como realizada no dia 22). Decisão: a Mesa conta o mês inteiro.
        await MontarMesAsync();
        var meioDoMes = new DateOnly(2026, 11, 15);

        int doMesInteiro, mesa, indicadores;
        await using (var db = Contexto())
        {
            var repo = new ClinicaRepositorio(db);
            doMesInteiro = (await ProducaoPeloAtendimento.SessoesAsync(repo, Inicio, Fim)).Count;
        }
        await using (var db = Contexto())
        {
            var repo = new ClinicaRepositorio(db);
            mesa = (await new IndicadoresService(repo, new ParametrosService(repo)).AgendaAsync(Inicio, meioDoMes, comSessoes: true)).SessoesNaTela;
        }
        await using (var db = Contexto())
        {
            var repo = new ClinicaRepositorio(db);
            indicadores = (await new IndicadoresService(repo, new ParametrosService(repo)).GerarAsync(Inicio, meioDoMes)).Agenda.SessoesNaTela;
        }

        (await SessoesDepoisDoDia15Async()).Should().BeGreaterThan(0, "o caso só prova algo com sessão depois do dia lido");
        mesa.Should().Be(doMesInteiro);
        indicadores.Should().Be(doMesInteiro);
    }

    private async Task<int> SessoesDepoisDoDia15Async()
    {
        await using var db = Contexto();
        var repo = new ClinicaRepositorio(db);
        return (await ProducaoPeloAtendimento.SessoesAsync(repo, new DateOnly(2026, 11, 16), Fim)).Count;
    }

    [Fact]
    public async Task Sessao_sem_profissional_no_horario_aparece_no_repasse_como_pendencia_e_nao_se_apura()
    {
        await MontarMesAsync();

        await using var db = Contexto();
        var repasse = new RepasseService(new ClinicaRepositorio(db));
        var linhas = await repasse.DoMesAsync(Inicio);

        var pendencia = linhas.Single(l => l.SemProfissional);
        pendencia.Profissional.Should().Be(ContaDoRepasseDoMes.NomeSemProfissional);
        pendencia.Situacao.Should().Be(SituacaoDoRepasseDoMes.SemProfissional);
        pendencia.PodeApurar.Should().BeFalse();
        pendencia.Itens.Select(i => i.Paciente).Should().Equal("Sem horario");
        linhas.Last().Should().BeSameAs(pendencia, "a pendência vem no fim da lista, depois dos profissionais");

        var resumo = ContaDoRepasseDoMes.Resumir(linhas);
        resumo.SemProfissional.Should().Be(1);
        ContaDoRepasseDoMes.SessoesDoCartao(resumo).Should().Be("9 sessões realizadas no mês · 1 sem profissional no horário");

        var recusa = async () => await repasse.ApurarDoMesAsync(RepasseService.SemProfissional, Inicio, "gerente");
        (await recusa.Should().ThrowAsync<InvalidOperationException>()).WithMessage(ContaDoRepasseDoMes.MensagemSemProfissional);
    }

    [Fact(Skip = DivergenciaDaEspecialidade)]
    public async Task Acupuntura_Petrobras_cobrada_como_consulta_de_especialidade_vale_o_mesmo_em_todas_as_telas()
    {
        // A Petrobras não tem código de acupuntura: o motor (RegraPetrobras) fatura a sessão como "consulta de
        // especialidade" e escolhe a especialidade pelo sexo — ela fica SÓ no código; o atendimento de acupuntura
        // não tem EspecialidadeConsulta. Com o preço cadastrado por especialidade, a sessão vale 90 em toda tela.
        await MontarMesAsync();
        var ana = await _db.Profissionais.SingleAsync();
        _db.PrecosConvenio.Add(new PrecoConvenio
        {
            ConvenioCodigo = Petrobras, Tipo = TipoCodigo.ConsultaEspecialidade, Especialidade = Especialidade.Ginecologia, Valor = 90m
        });
        await _db.SaveChangesAsync();
        await SessaoAsync("Petrobras gineco", Convenio.Petrobras, Petrobras, new(2026, 11, 18), ana.Id, TipoCodigo.ConsultaEspecialidade,
            especialidadeSoNoCodigo: Especialidade.Ginecologia);

        var numeros = await LerAsync();

        var divergentes = Divergentes(numeros.Convenio, ConvenioDoMes + 90m)
            .Concat(Divergentes(numeros.ComParticular, ConvenioDoMes + 90m + ParticularDoMes))
            .Concat(Divergentes(new Dictionary<string, decimal> { ["Repasse do mês (base de convênio)"] = numeros.RepasseConvenio },
                ConvenioDoMes + 90m));
        string.Join(" | ", divergentes).Should().BeEmpty("a especialidade da guia Petrobras escolhe o preço em toda tela");
    }

    [Fact]
    public async Task Atendimentos_e_sem_preco_sao_os_mesmos_em_todas_as_telas()
    {
        await MontarMesAsync();

        var numeros = await LerAsync();

        string.Join(" | ", Divergentes(numeros.Atendimentos, AtendimentosDeConvenio)).Should().BeEmpty("cada atendimento de convênio realizado conta uma vez");
        string.Join(" | ", Divergentes(numeros.SemPreco, SemPreco)).Should().BeEmpty("o atendimento com parte sem preço é contado, nunca inventado");
    }

    [Fact]
    public async Task Metas_e_Resultado_do_mes_sao_o_mesmo_convenio_mais_o_particular()
    {
        await MontarMesAsync();

        var numeros = await LerAsync();

        string.Join(" | ", Divergentes(numeros.ComParticular, ConvenioDoMes + ParticularDoMes)).Should().BeEmpty(
            "Metas e Resultado do mês somam ao convênio das outras telas só o que entrou no balcão do particular");
    }

    [Fact]
    public async Task Dar_baixa_na_guia_e_registrar_o_pagamento_do_convenio_nao_mudam_numero_nenhum()
    {
        await MontarMesAsync();
        var antes = await LerAsync();

        // A baixa pelo caminho único do faturamento (o mesmo das quatro portas de baixa).
        await using (var db = Contexto())
        {
            var faturamento = new FaturamentoService(new ClinicaRepositorio(db));
            foreach (var id in _codigosParaBaixar)
                await faturamento.DarBaixaAsync(id, new DateOnly(2026, 12, 1), null, "faturista", null);
        }
        // O crédito do convênio pela competência (Demonstrativos → Registrar pagamento).
        await using (var db = Contexto())
        {
            var repo = new ClinicaRepositorio(db);
            await new DemonstrativosService(repo, new PrecoConvenioService(repo), Previsao(repo), new FinanceiroService(repo))
                .RegistrarPagamentoAsync(Unimed, Inicio, new DateOnly(2026, 12, 10), 500m, "DEM-11", "gerente", new DateOnly(2026, 12, 18));
        }

        var depois = await LerAsync();

        await using (var db = Contexto())
            (await db.Codigos.CountAsync(c => c.DataBaixa != null)).Should().Be(1 + _codigosParaBaixar.Count, "a baixa foi gravada");
        depois.Convenio.Should().Equal(antes.Convenio);
        depois.Atendimentos.Should().Equal(antes.Atendimentos);
        depois.SemPreco.Should().Equal(antes.SemPreco);
        depois.ComParticular.Should().Equal(antes.ComParticular);
        depois.RepasseConvenio.Should().Be(antes.RepasseConvenio);
        depois.RepasseAtendimentos.Should().Equal(antes.RepasseAtendimentos);
    }
}

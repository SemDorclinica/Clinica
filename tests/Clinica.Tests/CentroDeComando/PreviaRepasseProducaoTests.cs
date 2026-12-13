using Clinica.Application.CentroDeComando;
using Clinica.Application.Modelos;
using Clinica.Domain;
using Clinica.Domain.Entities;
using Clinica.Infrastructure;
using Clinica.Infrastructure.CentroDeComando;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Clinica.Tests.CentroDeComando;

/// <summary>
/// Prévia de repasse pelo PRODUZIDO (Gerente, dez/2026): os doze casos de aceitação de
/// Shared/Clinica/gerente-1312/repasse.md, um teste cada. A prévia lê agenda e atendimentos,
/// NUNCA a baixa, e compara com o que o Financeiro já fechou pelo recebido sem escrever nada.
/// Tudo fictício.
/// </summary>
public class PreviaRepasseProducaoTests : BancoDoCentroDeComando
{
    private PreviaRepasseProducaoService Servico(ClinicaDbContext? db = null)
    {
        var d = db ?? Db;
        return new PreviaRepasseProducaoService(d, db is null ? Repo : new ClinicaRepositorio(d));
    }

    private Task<ResultadoPreviaProducao> PreviaAsync(DateOnly competencia) => Servico().PreviaAsync(competencia);

    // 1
    [Fact]
    public async Task Caso01_guia_aberta_tabela_200_a_30_por_cento_estima_60_e_a_baixa_depois_nao_duplica()
    {
        var medica = await ProfissionalAsync("Dra. Ficticia Um");
        await RegraPercentualAsync(medica, 30m, "Amil");
        await PrecoConvenioAsync("Amil", 200m);
        var p = await PacienteAsync("Paciente Ficticia A");
        var guia = await SessaoConvenioAsync(p, medica, new DateOnly(2026, 12, 2));
        var antes = Contagem();

        var previa = await PreviaAsync(Dezembro);

        var item = previa.Itens.Should().ContainSingle().Subject;
        item.Situacao.Should().Be(SituacaoNaPrevia.Calculado);
        item.Sessao.OrigemBase.Should().Be(OrigemBaseProducao.TabelaConvenio);
        item.Repasse.Should().Be(60m);
        item.Fechado.Should().BeNull();
        item.Diferencas.Should().ContainSingle(d => d.Contains("Ainda não fechado"));
        Contagem().Should().Be(antes, "a prévia não cria crédito nem lançamento");

        // A baixa e o recebimento chegam depois, pelo MESMO valor, e o Financeiro fecha.
        await ReceberAsync(guia, p, 200m, new DateOnly(2026, 12, 10));
        await Fechamento.FecharAsync(medica, Dezembro, "gerente");

        var depois = await PreviaAsync(Dezembro);
        var mesmo = depois.Itens.Should().ContainSingle("a baixa não cria uma segunda produção").Subject;
        mesmo.Repasse.Should().Be(60m);
        mesmo.Fechado.Should().Be(60m);
        mesmo.Diferenca.Should().Be(0m);
        mesmo.Diferencas.Should().BeEmpty();
        depois.TotalCalculado.Should().Be(60m);
    }

    // 2
    [Fact]
    public async Task Caso02_fechado_no_mes_seguinte_com_base_160_mostra_12_de_diferenca_e_o_atraso_sem_complemento()
    {
        var medica = await ProfissionalAsync("Dra. Ficticia Dois");
        await RegraPercentualAsync(medica, 30m, "Amil");
        await PrecoConvenioAsync("Amil", 200m);
        var p = await PacienteAsync("Paciente Ficticia B");
        var guia = await SessaoConvenioAsync(p, medica, new DateOnly(2026, 11, 5));
        await FechadoAsync(medica, Dezembro, $"G:{guia.Id}", guia.AtendimentoId, 48m, 160m, guia.Id);
        var antes = Contagem();

        var item = (await PreviaAsync(Novembro)).Itens.Should().ContainSingle().Subject;

        item.Repasse.Should().Be(60m);
        item.Fechado.Should().Be(48m);
        item.Diferenca.Should().Be(12m);
        item.CompetenciaDoFechamento.Should().Be(Dezembro);
        item.Diferencas.Should().Contain(d => d.Contains("competência 12/2026"));
        item.Diferencas.Should().Contain(d => d.StartsWith("Valor diferente"));
        Contagem().Should().Be(antes, "diferença não vira complemento");
    }

    // 3
    [Fact]
    public async Task Caso03_duas_guias_com_fixo_de_40_mostram_por_guia_80_e_por_sessao_40_sem_somar_alternativas()
    {
        var medica = await ProfissionalAsync("Dra. Ficticia Tres");
        await RegraFixaAsync(medica, 40m, "Amil");
        var p = await PacienteAsync("Paciente Ficticia C");
        var a = await AtendimentoAsync(p, new DateOnly(2026, 12, 3));
        await CodigoAsync(a, TipoCodigo.Consulta);
        await CodigoAsync(a, TipoCodigo.Acupuntura);
        await HorarioAsync(a.Id, p.Id, medica, a.Data);

        var previa = await PreviaAsync(Dezembro);

        previa.Itens.Should().HaveCount(2).And.OnlyContain(i => i.Repasse == 40m && i.Sessao.AtendimentoId == a.Id);
        previa.Itens.Should().OnlyContain(i => i.Motivos.Any(m => m.StartsWith("Decisão pendente")));
        var decisao = previa.Decisoes.Should().ContainSingle().Subject;
        decisao.Guias.Should().Be(2);
        decisao.PorGuia.Should().Be(80m);
        decisao.PorSessao.Should().Be(40m);
        previa.TotalCalculado.Should().Be(80m, "o total segue a leitura de hoje (por guia) e não soma 80 + 40");
    }

    // 4
    [Fact]
    public async Task Caso04_particular_com_preco_do_profissional_180_a_25_por_cento_estima_45_e_bate_com_o_fechado()
    {
        var medica = await ProfissionalAsync("Dra. Ficticia Quatro");
        await RegraPercentualAsync(medica, 25m);
        await PrecoParticularAsync(200m);
        await PrecoParticularAsync(180m, medica);
        var p = await PacienteAsync("Paciente Ficticia D");
        var a = await SessaoParticularAsync(p, medica, new DateOnly(2026, 12, 3));

        var item = (await PreviaAsync(Dezembro)).Itens.Should().ContainSingle().Subject;
        item.Sessao.Chave.Should().Be($"P:{a.Id}");
        item.Sessao.OrigemBase.Should().Be(OrigemBaseProducao.TabelaParticular);
        item.Sessao.Base.Should().Be(180m);
        item.Repasse.Should().Be(45m);

        await EntradaParticularAsync(a, p, 90m, a.Data);
        await EntradaParticularAsync(a, p, 90m, a.Data);
        await Fechamento.FecharAsync(medica, Dezembro, "gerente");

        var fechado = (await PreviaAsync(Dezembro)).Itens.Should().ContainSingle().Subject;
        fechado.Fechado.Should().Be(45m);
        fechado.Diferenca.Should().Be(0m);
    }

    [Fact]
    public async Task Caso04_particular_com_so_a_primeira_entrada_antes_do_fechamento_aponta_22_50()
    {
        var medica = await ProfissionalAsync("Dra. Ficticia Quatro B");
        await RegraPercentualAsync(medica, 25m);
        await PrecoParticularAsync(200m);
        await PrecoParticularAsync(180m, medica);
        var p = await PacienteAsync("Paciente Ficticia D2");
        var a = await SessaoParticularAsync(p, medica, new DateOnly(2026, 12, 3));
        await EntradaParticularAsync(a, p, 90m, a.Data);
        await Fechamento.FecharAsync(medica, Dezembro, "gerente");

        var item = (await PreviaAsync(Dezembro)).Itens.Should().ContainSingle().Subject;

        item.Repasse.Should().Be(45m);
        item.Fechado.Should().Be(22.50m);
        item.Diferenca.Should().Be(22.50m);
    }

    // 5
    [Fact]
    public async Task Caso05_casal_conta_uma_vez_pacote_fica_pendente_e_adiantamento_sem_presenca_nao_produz()
    {
        var medica = await ProfissionalAsync("Dra. Ficticia Cinco");
        await RegraFixaAsync(medica, 50m);
        var titular = await PacienteAsync("Paciente Ficticia Titular");
        var parceiro = await PacienteAsync("Paciente Ficticio Parceiro");
        var dia = new DateOnly(2026, 12, 4);
        var t = await SessaoParticularAsync(titular, medica, dia);
        var c = await SessaoParticularAsync(parceiro, medica, dia);
        c.CasalTitularAtendimentoId = t.Id;
        await Db.SaveChangesAsync();

        var dePacote = await PacienteAsync("Paciente Ficticia Pacote");
        var sp = await SessaoParticularAsync(dePacote, medica, dia);
        var pacote = new PacotePaciente { PacienteId = dePacote.Id, Nome = "Pacote fictício", Valor = 500m, DataCompra = dia.AddDays(-10) };
        Db.PacotesPaciente.Add(pacote);
        await Db.SaveChangesAsync();
        Db.ConsumosPacote.Add(new ConsumoPacote { PacotePacienteId = pacote.Id, Data = dia, AtendimentoId = sp.Id });
        await Db.SaveChangesAsync();

        var adiantou = await PacienteAsync("Paciente Ficticia Adiantou");
        var semPresenca = await AtendimentoAsync(adiantou, dia, particular: true, realizado: false);
        await EntradaParticularAsync(semPresenca, adiantou, 150m, dia);

        var previa = await PreviaAsync(Dezembro);

        previa.Itens.Should().HaveCount(2);
        previa.Itens.Should().ContainSingle(i => i.Sessao.AtendimentoId == t.Id && i.Repasse == 50m);
        previa.Itens.Should().NotContain(i => i.Sessao.AtendimentoId == c.Id);
        var pendente = previa.Itens.Single(i => i.Sessao.AtendimentoId == sp.Id);
        pendente.Situacao.Should().Be(SituacaoNaPrevia.Pendente);
        pendente.Repasse.Should().BeNull();
        previa.Itens.Should().NotContain(i => i.Sessao.AtendimentoId == semPresenca.Id);
        previa.TotalCalculado.Should().Be(50m);
        previa.Pendentes.Should().Be(1);
    }

    // 6
    [Fact]
    public async Task Caso06_substituto_atribui_a_B_conflito_vai_para_revisao_e_credito_com_A_e_comparado_na_mesma_chave()
    {
        var a = await ProfissionalAsync("Dra. Ficticia A");
        var b = await ProfissionalAsync("Dr. Ficticio B");
        await RegraFixaAsync(a, 30m);
        await RegraFixaAsync(b, 35m);
        var p = await PacienteAsync("Paciente Ficticia E");

        var sessao = await AtendimentoAsync(p, new DateOnly(2026, 12, 7));
        var guia = await CodigoAsync(sessao);
        await HorarioAsync(sessao.Id, p.Id, null, sessao.Data);
        await HorarioAsync(sessao.Id, p.Id, b, sessao.Data, substituido: true);

        var conflito = await AtendimentoAsync(p, new DateOnly(2026, 12, 8));
        await CodigoAsync(conflito);
        await HorarioAsync(conflito.Id, p.Id, a, conflito.Data);
        await HorarioAsync(conflito.Id, p.Id, b, conflito.Data);

        await FechadoAsync(a, Dezembro, $"G:{guia.Id}", sessao.Id, 30m, 120m, guia.Id);
        var antes = Contagem();

        var previa = await PreviaAsync(Dezembro);

        var doB = previa.Itens.Single(i => i.Sessao.AtendimentoId == sessao.Id);
        doB.Quem.Should().Be(QuemAtendeuNaPrevia.Substituto);
        doB.ProfissionalId.Should().Be(b);
        doB.Repasse.Should().Be(35m);
        doB.ProfissionalDoFechamento.Should().Be(a);
        doB.Diferencas.Should().Contain(d => d.StartsWith("Fechado para Dra. Ficticia A"));

        var revisar = previa.Itens.Single(i => i.Sessao.AtendimentoId == conflito.Id);
        revisar.Quem.Should().Be(QuemAtendeuNaPrevia.Conflito);
        revisar.Situacao.Should().Be(SituacaoNaPrevia.Revisar);
        revisar.Repasse.Should().BeNull();
        revisar.Motivos[0].Should().StartWith("Dois profissionais diferentes");

        Contagem().Should().Be(antes, "nenhum crédito novo para B");
    }

    // 7
    [Fact]
    public async Task Caso07_sem_regra_regra_vencida_sem_preco_e_tabela_contra_guia_dao_quatro_motivos_e_nenhum_zero()
    {
        var semRegra = await ProfissionalAsync("Dra. Ficticia Sem Regra");
        var vencida = await ProfissionalAsync("Dra. Ficticia Vencida");
        var semPreco = await ProfissionalAsync("Dra. Ficticia Sem Preco");
        var divergente = await ProfissionalAsync("Dra. Ficticia Divergente");
        await RegraPercentualAsync(vencida, 30m, ate: new DateOnly(2026, 10, 31));
        await RegraPercentualAsync(semPreco, 30m);
        await RegraPercentualAsync(divergente, 50m);
        await PrecoConvenioAsync("Amil", 100m);

        var amil = await PacienteAsync("Paciente Ficticia F");
        var petro = await PacienteAsync("Paciente Ficticia G", Convenio.Petrobras, "Petrobras");
        var dia = new DateOnly(2026, 12, 9);
        await SessaoConvenioAsync(amil, semRegra, dia);
        await SessaoConvenioAsync(amil, vencida, dia);
        await SessaoConvenioAsync(petro, semPreco, dia);
        await SessaoConvenioAsync(amil, divergente, dia, StatusCodigo.Baixado, conferido: 120m);

        var previa = await PreviaAsync(Dezembro);

        var motivos = new[] { semRegra, vencida, semPreco }
            .Select(id => previa.Itens.Single(i => i.ProfissionalId == id))
            .Select(i =>
            {
                i.Situacao.Should().Be(SituacaoNaPrevia.Revisar);
                i.Repasse.Should().BeNull("sem regra ou sem base não é zero");
                return i.Motivos[0];
            })
            .ToList();
        motivos[2].Should().StartWith("Sem valor de base");

        var guia = previa.Itens.Single(i => i.ProfissionalId == divergente);
        guia.Sessao.OrigemBase.Should().Be(OrigemBaseProducao.GuiaConferida);
        guia.Repasse.Should().Be(60m);
        var nota = guia.Motivos.Should().ContainSingle(m => m.StartsWith("Tabela do dia")).Subject;
        nota.Should().Contain("100,00").And.Contain("120,00");

        motivos.Append(nota).Should().OnlyHaveUniqueItems().And.HaveCount(4);
    }

    // 8
    [Fact]
    public async Task Caso08_reajuste_no_dia_seguinte_usa_o_preco_do_dia_e_dois_itens_de_10_05_a_10_por_cento_somam_2_02()
    {
        var medica = await ProfissionalAsync("Dra. Ficticia Oito");
        await RegraPercentualAsync(medica, 10m, "Amil");
        await PrecoConvenioAsync("Amil", 10.05m, ate: new DateOnly(2026, 12, 4));
        await PrecoConvenioAsync("Amil", 20m, de: new DateOnly(2026, 12, 5));
        var p = await PacienteAsync("Paciente Ficticia H");
        await SessaoConvenioAsync(p, medica, new DateOnly(2026, 12, 4));
        await SessaoConvenioAsync(p, medica, new DateOnly(2026, 12, 4));
        await SessaoConvenioAsync(p, medica, new DateOnly(2026, 12, 5));

        var previa = await PreviaAsync(Dezembro);

        var doDia4 = previa.Itens.Where(i => i.Sessao.Data.Day == 4).ToList();
        doDia4.Should().HaveCount(2).And.OnlyContain(i => i.Sessao.Base == 10.05m && i.Repasse == 1.01m);
        doDia4.Sum(i => i.Repasse).Should().Be(2.02m);
        previa.Itens.Single(i => i.Sessao.Data.Day == 5).Repasse.Should().Be(2m);
    }

    // 9
    [Fact]
    public async Task Caso09_glosa_e_reapresentacao_sao_uma_producao_e_cancelar_a_entrada_gera_um_E_na_previa_do_Financeiro()
    {
        var medica = await ProfissionalAsync("Dra. Ficticia Nove");
        await RegraFixaAsync(medica, 60m, "Amil");
        var p = await PacienteAsync("Paciente Ficticia I");
        var guia = await SessaoConvenioAsync(p, medica, new DateOnly(2026, 12, 1), StatusCodigo.Baixado);
        guia.Glosa = StatusGlosa.Glosada;
        guia.DataGlosa = new DateOnly(2026, 12, 2);
        guia.DataReapresentacao = new DateOnly(2026, 12, 3);
        await Db.SaveChangesAsync();

        var entrada = await ReceberAsync(guia, p, 120m, new DateOnly(2026, 12, 5));
        await Fechamento.FecharAsync(medica, Dezembro, "gerente");
        (await PreviaAsync(Dezembro)).Itens.Should().ContainSingle("glosa e reapresentação não duplicam a produção");

        await Financeiro.CancelarAsync(entrada.Id, "lançada em duplicidade (fictício)", "financeiro");

        var financeiro = (await Fechamento.PreviaAsync(Dezembro)).Single(x => x.ProfissionalId == medica);
        financeiro.Itens.Should().ContainSingle(i => i.Natureza == NaturezaItemRepasse.Estorno);
        var producao = await PreviaAsync(Dezembro);
        producao.Itens.Should().ContainSingle().Which.Repasse.Should().Be(60m, "a produção não muda porque o dinheiro saiu");
    }

    // 10
    [Fact]
    public async Task Caso10_sessao_estornada_apos_credito_de_60_sai_da_producao_e_vira_E_de_menos_60_sem_movimento()
    {
        var medica = await ProfissionalAsync("Dra. Ficticia Dez");
        await RegraFixaAsync(medica, 60m);
        var p = await PacienteAsync("Paciente Ficticia J");
        var guia = await SessaoConvenioAsync(p, medica, new DateOnly(2026, 11, 10));
        await FechadoAsync(medica, Novembro, $"G:{guia.Id}", guia.AtendimentoId, 60m, 120m, guia.Id);
        var at = await Db.Atendimentos.SingleAsync(x => x.Id == guia.AtendimentoId);
        at.EstornadoEm = new DateTime(2026, 12, 1, 9, 0, 0);
        at.EstornadoPor = "recepção";
        at.MotivoEstorno = "lançado no paciente errado (fictício)";
        await Db.SaveChangesAsync();
        var antes = Contagem();

        var primeira = await PreviaAsync(Novembro);
        var segunda = await PreviaAsync(Novembro);

        foreach (var previa in new[] { primeira, segunda })
        {
            previa.Itens.Should().BeEmpty();
            var e = previa.Estornos.Should().ContainSingle().Subject;
            e.Valor.Should().Be(-60m);
            e.Credito.AtendimentoId.Should().Be(guia.AtendimentoId);
        }
        Contagem().Should().Be(antes, "repetir a leitura não cria movimento");
    }

    // 11
    [Fact]
    public async Task Caso11_legado_sinalizado_fechamento_cancelado_fora_e_no_maximo_um_credito_vivo_por_chave()
    {
        var antiga = await ProfissionalAsync("Dra. Ficticia Legado");
        var atual = await ProfissionalAsync("Dra. Ficticia Onze");
        await RegraFixaAsync(antiga, 40m);
        await RegraFixaAsync(atual, 40m);
        Db.RepassesApurados.Add(new RepasseApurado
        {
            ProfissionalId = antiga, Inicio = Novembro, Fim = new DateOnly(2026, 11, 30), Atendimentos = 1, BaseCalculo = 40m, Valor = 40m
        });
        await Db.SaveChangesAsync();
        var p = await PacienteAsync("Paciente Ficticia K");
        await SessaoConvenioAsync(p, antiga, new DateOnly(2026, 11, 11));
        var guia = await SessaoConvenioAsync(p, atual, new DateOnly(2026, 11, 12));
        await FechadoAsync(atual, Novembro, $"G:{guia.Id}", guia.AtendimentoId, 40m, 100m, guia.Id, fechamentoCancelado: true);

        var previa = await PreviaAsync(Novembro);

        var legado = previa.Itens.Single(i => i.ProfissionalId == antiga);
        legado.Situacao.Should().Be(SituacaoNaPrevia.Revisar);
        legado.Motivos[0].Should().Contain("legado");
        var cancelado = previa.Itens.Single(i => i.ProfissionalId == atual);
        cancelado.Fechado.Should().BeNull("fechamento cancelado é só histórico");
        cancelado.Diferencas.Should().Contain(d => d.Contains("Ainda não fechado"));

        // O banco do motor atual guarda no máximo UM crédito vivo por chave.
        await FechadoAsync(atual, Novembro, $"G:{guia.Id}", guia.AtendimentoId, 40m, 100m, guia.Id);
        var segundo = () => FechadoAsync(atual, Dezembro, $"G:{guia.Id}", guia.AtendimentoId, 40m, 100m, guia.Id);
        await segundo.Should().ThrowAsync<DbUpdateException>();
    }

    // 12
    [Fact]
    public void Caso12_sem_os_fechamentos_a_producao_continua_e_nenhuma_diferenca_e_inventada()
    {
        var sessao = new SessaoProduzida("G:1", OrigemItemRepasse.Convenio, 1, 1, 1, "Paciente Ficticia", new DateOnly(2026, 12, 2),
            "Amil", "Amil", ["Amil"], TipoCodigo.Consulta, "Consulta", null, null, ModalidadeAtendimento.Consulta,
            200m, OrigemBaseProducao.TabelaConvenio, null, false, 1);
        var horarios = new[] { new HorarioDoAtendimento(1, 1, 7, null, false) }.ToLookup(h => h.AtendimentoId);
        var regra = new RegraRepasse { Id = 1, ProfissionalId = 7, Base = BaseRepasse.PercentualDaReceita, Percentual = 30m, Ativa = true };

        var r = PreviaRepasseProducao.Calcular(new EntradaPreviaProducao(Dezembro, [sessao], horarios, [regra], [],
            new Dictionary<int, string> { [7] = "Dra. Ficticia" }, null, new HashSet<int>(), "Financeiro fora do ar (teste)."));

        r.ComparacaoDisponivel.Should().BeFalse();
        r.MotivoSemComparacao.Should().Be("Financeiro fora do ar (teste).");
        var item = r.Itens.Should().ContainSingle().Subject;
        item.Repasse.Should().Be(60m);
        item.Diferenca.Should().BeNull();
        item.Diferencas.Should().BeEmpty();
        r.Profissionais.Single().JaFechado.Should().BeNull();
    }

    [Fact]
    public async Task Caso12_duas_consultas_ao_mesmo_tempo_dao_a_mesma_producao_e_nao_escrevem_nada()
    {
        var medica = await ProfissionalAsync("Dra. Ficticia Doze");
        await RegraPercentualAsync(medica, 30m, "Amil");
        await PrecoConvenioAsync("Amil", 200m);
        var p = await PacienteAsync("Paciente Ficticia L");
        for (var d = 1; d <= 5; d++)
            await SessaoConvenioAsync(p, medica, new DateOnly(2026, 12, d));
        var antes = (Contagem(), Db.Auditoria.Count());

        var (db1, fim1) = OutroContexto();
        var (db2, fim2) = OutroContexto();
        using (fim1)
        using (fim2)
        {
            var resultados = await Task.WhenAll(Servico(db1).PreviaAsync(Dezembro), Servico(db2).PreviaAsync(Dezembro));
            string Assinatura(ResultadoPreviaProducao x)
                => string.Join("|", x.Itens.Select(i => $"{i.Sessao.Chave}:{i.ProfissionalId}:{i.Repasse}:{i.Situacao}"));
            Assinatura(resultados[0]).Should().Be(Assinatura(resultados[1]));
            resultados[0].Itens.Should().HaveCount(5);
            resultados[0].TotalCalculado.Should().Be(300m);
        }
        (Contagem(), Db.Auditoria.Count()).Should().Be(antes);
    }

    [Fact]
    public async Task Caso12_perfil_sem_permissao_e_recusado()
    {
        using var _ = SessaoUsuario.UsarNesteFluxo(SessaoUsuario.Fotografar(
            new UsuarioSistema { Id = 9, Nome = "Recepção Fictícia", Login = "recepcao", Perfil = PerfilAcesso.Recepcao }));

        var ver = () => PreviaAsync(Dezembro);

        await ver.Should().ThrowAsync<InvalidOperationException>();
    }
}

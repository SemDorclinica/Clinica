using System.Text;
using Clinica.Application.Grd;
using Clinica.Application.Servicos;
using Clinica.Domain;
using Clinica.Domain.Entities;
using Clinica.Infrastructure;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Clinica.Tests;

/// <summary>
/// "Conferir GRD" de ponta a ponta no banco (dez/2026): importar, dar baixa nas prontas, corrigir a senha
/// divergente e lançar a cobrada sem atendimento. Dados FICTÍCIOS (nomes, carteirinhas e senhas inventados
/// no formato da Amil). O convênio Amil NÃO tem linha na tabela de propósito: o embutido vale pelo catálogo.
/// </summary>
public sealed class ConferenciaGrdServiceTests : IDisposable
{
    private readonly SqliteConnection connection = new("Data Source=:memory:");
    private readonly ClinicaDbContext db;
    private readonly ClinicaRepositorio repo;
    private readonly ConferenciaGrdService svc;
    private static readonly DateOnly Dia1 = new(2026, 9, 1), Dia2 = new(2026, 9, 2);
    private static readonly DateOnly Hoje = new(2026, 10, 1);

    private sealed class SemPdf : IExtratorTextoPdf
    {
        public IReadOnlyList<string> Paginas(byte[] pdf) => [];
    }

    private static byte[] Csv(string senhaAna = "CO1111111111111") => Encoding.Latin1.GetBytes($"""
        Número da guia;Número da carteirinha;Nome do beneficiário;Data de atendimento;Senha;Tipo;Qtd itens;Valor informado da guia
        900001;11112222;ANA FICTICIA DE SOUZA;01/09/2026;{senhaAna};Consulta;1;R$ 100,00
        900002;33334444;BRUNO EXEMPLO LIMA;02/09/2026;TR2222222222222;SADT;1;R$ 51,00
        Total;;;;;;;R$ 151,00
        """);

    public ConferenciaGrdServiceTests()
    {
        connection.Open();
        db = new(new DbContextOptionsBuilder<ClinicaDbContext>().UseSqlite(connection).Options);
        db.Database.EnsureCreated();
        repo = new ClinicaRepositorio(db);
        var faturamento = new FaturamentoService(repo);
        svc = new(db, repo, faturamento, new SemPdf(),
            new RegularizacaoGrdService(db, repo, new AtendimentoService(repo), new PacienteService(repo), faturamento));
    }

    public void Dispose() { db.Dispose(); connection.Dispose(); }

    private async Task<Paciente> PacienteAsync(string nome, string carteira)
    {
        var p = new Paciente { Nome = nome, Carteirinha = carteira, Convenio = Convenio.Amil, ConvenioCodigo = "Amil" };
        db.Pacientes.Add(p);
        await db.SaveChangesAsync();
        return p;
    }

    /// <summary>Ana: consulta de 01/09 lançada e em aberto (pronta). Bruno: só uma evolução em 02/09 (sem atendimento).</summary>
    private async Task<(int AnaCodigo, int Bruno)> CenarioAsync()
    {
        var ana = await PacienteAsync("Ana Fictícia de Souza", "11112222");
        var bruno = await PacienteAsync("Bruno Exemplo Lima", "33334444");
        var codigo = (await new AtendimentoService(repo).LancarAsync(ana.Id, Dia1, ModalidadeAtendimento.Consulta, operador: "Teste"))
            .Atendimento.Codigos.First(c => c.Status == StatusCodigo.Aberto).Id;
        db.Evolucoes.Add(new Evolucao { PacienteId = bruno.Id, Data = Dia2, TextoEvolucao = "Evolução fictícia",
            CriadoEm = Dia2.ToDateTime(new(10, 0)), CriadoPor = "Médica Fictícia" });
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        return (codigo, bruno.Id);
    }

    [Fact]
    public void Toda_situacao_da_regra_cai_em_exatamente_uma_secao_da_tela()
    {
        foreach (var g in Enum.GetValues<GrupoGrd>())
            Assert.Single(ConferenciaGrdNaTela.Secoes, s => s.Grupos.Contains(g));
        Assert.Equal(ConferenciaGrdNaTela.Secoes.Count, ConferenciaGrdNaTela.Secoes.Select(s => s.Chave).Distinct().Count());
        Assert.False(ConferenciaGrdNaTela.SecaoDe(GrupoGrd.Ok).AbertaPorPadrao);
    }

    [Fact]
    public void O_resumo_da_secao_nao_mostra_zero_quando_a_GRD_nao_traz_valor()
    {
        LinhaGrd L(decimal? v) => new(GrupoGrd.NaoCobrada, null, 1, 1, "Paciente Ficticio", new DateOnly(2026, 9, 1), "Acupuntura", v, "", null, null);
        Assert.Equal("1 guia · sem valor na GRD", ConferenciaGrdNaTela.Resumo(new[] { L(null) }));
        Assert.Equal("2 guias · R$ 150,00", ConferenciaGrdNaTela.Resumo(new[] { L(150m), L(null) }));
    }

    [Fact]
    public async Task Importa_com_trilha_e_o_mesmo_arquivo_nao_entra_duas_vezes()
    {
        var previa = await svc.PreverAsync("SETEMBRO AMIL.csv", Csv());
        Assert.Equal("Amil", previa.ConvenioSugerido);
        Assert.Null(previa.JaImportadaId);

        await Assert.ThrowsAsync<InvalidOperationException>(() => svc.ImportarAsync("SETEMBRO AMIL.csv", Csv(), "Amil", " "));
        await Assert.ThrowsAsync<InvalidOperationException>(() => svc.ImportarAsync("SETEMBRO AMIL.csv", Csv(), "NaoExiste", "Faturista"));

        var id = await svc.ImportarAsync("SETEMBRO AMIL.csv", Csv(), "Amil", "Faturista");
        Assert.Equal(id, await svc.ImportarAsync("copia.csv", Csv(), "Amil", "Faturista"));
        Assert.Equal(1, await db.GrdsImportadas.CountAsync());
        Assert.Equal(2, await db.GuiasDaGrd.CountAsync());
        Assert.Equal(1, await db.Auditoria.CountAsync(a => a.Acao == "GrdImportada" && a.Operador == "Faturista"));
        Assert.Equal(id, (await svc.PreverAsync("outra.csv", Csv())).JaImportadaId);
    }

    [Fact]
    public async Task Da_baixa_so_nas_prontas_com_a_senha_da_grd_e_liga_a_guia_ao_codigo()
    {
        var (codigoAna, _) = await CenarioAsync();
        var id = await svc.ImportarAsync("SETEMBRO AMIL.csv", Csv(), "Amil", "Faturista");

        var antes = await svc.ConferirAsync(id);
        Assert.Equal(GrupoGrd.ProntaParaBaixa, antes.Conferencia.Linhas.Single(l => l.Paciente.StartsWith("Ana")).Grupo);
        Assert.Equal(GrupoGrd.SemNadaNoDia, antes.Conferencia.Linhas.Single(l => l.Paciente.StartsWith("Bruno")).Grupo);

        var r = await svc.DarBaixaNasProntasAsync(id, "Faturista", Hoje);
        Assert.Equal(1, r.Baixadas);
        Assert.Empty(r.Falhas);
        var codigo = await db.Codigos.AsNoTracking().SingleAsync(c => c.Id == codigoAna);
        Assert.Equal(StatusCodigo.Baixado, codigo.Status);
        Assert.Equal("CO1111111111111", codigo.NumeroGuiaReal);
        Assert.Equal(codigoAna, (await db.GuiasDaGrd.AsNoTracking().SingleAsync(g => g.NumeroGuia == "900001")).CodigoId);
        // A cobrada sem atendimento NÃO foi tocada: nada é lançado sem o clique.
        Assert.Equal(1, await db.Atendimentos.CountAsync());

        var depois = await svc.ConferirAsync(id);
        Assert.Equal(GrupoGrd.Ok, depois.Conferencia.Linhas.Single(l => l.Paciente.StartsWith("Ana")).Grupo);
        Assert.Equal(0, (await svc.DarBaixaNasProntasAsync(id, "Faturista", Hoje)).Baixadas);
    }

    [Fact]
    public async Task Corrige_a_senha_divergente_com_trilha_de_quem_e_de_que_para_que()
    {
        var (codigoAna, _) = await CenarioAsync();
        await new FaturamentoService(repo).DarBaixaAsync(codigoAna, Hoje, "CO1111111111199", "Recepção", null);
        db.ChangeTracker.Clear();
        var id = await svc.ImportarAsync("SETEMBRO AMIL.csv", Csv(), "Amil", "Faturista");
        var linha = (await svc.ConferirAsync(id)).Conferencia.Linhas.Single(l => l.Paciente.StartsWith("Ana"));
        Assert.Equal(GrupoGrd.BaixadaComOutraSenha, linha.Grupo);
        Assert.True(ConferenciaGrdNaTela.PodeCorrigirSenha(linha));

        await svc.CorrigirSenhaAsync(id, linha.Guia!.Id, "Faturista");

        Assert.Equal("CO1111111111111", (await db.Codigos.AsNoTracking().SingleAsync(c => c.Id == codigoAna)).NumeroGuiaReal);
        var trilha = await db.Auditoria.AsNoTracking().SingleAsync(a => a.Acao == "CorrecaoNumeroGuia");
        Assert.Equal("Faturista", trilha.Operador);
        Assert.Contains("CO1111111111199", trilha.Detalhe);
        Assert.Contains("CO1111111111111", trilha.Detalhe);
        Assert.Equal(codigoAna, (await db.GuiasDaGrd.AsNoTracking().SingleAsync(g => g.Id == linha.Guia.Id)).CodigoId);
        // A linha já não é divergente: corrigir de novo é recusado, não regravado.
        await Assert.ThrowsAsync<InvalidOperationException>(() => svc.CorrigirSenhaAsync(id, linha.Guia.Id, "Faturista"));
    }

    [Fact]
    public async Task Corrigir_numero_exige_guia_baixada_e_login()
    {
        var (codigoAna, _) = await CenarioAsync();
        var fat = new FaturamentoService(repo);
        await Assert.ThrowsAsync<InvalidOperationException>(() => fat.CorrigirNumeroGuiaAsync(codigoAna, "CO1111111111111", "Faturista", null));
        await fat.DarBaixaAsync(codigoAna, Hoje, "CO1111111111199", "Recepção", null);
        await Assert.ThrowsAsync<InvalidOperationException>(() => fat.CorrigirNumeroGuiaAsync(codigoAna, "CO1111111111111", " ", null));
        await fat.CorrigirNumeroGuiaAsync(codigoAna, "CO1111111111199", "Faturista", null); // o mesmo número: nada a corrigir
        Assert.Equal(0, await db.Auditoria.CountAsync(a => a.Acao == "CorrecaoNumeroGuia"));
    }

    [Fact]
    public async Task Lanca_a_cobrada_sem_atendimento_com_a_evolucao_como_prova_e_liga_a_guia()
    {
        var (_, bruno) = await CenarioAsync();
        var id = await svc.ImportarAsync("SETEMBRO AMIL.csv", Csv(), "Amil", "Faturista");
        var conferida = await svc.ConferirAsync(id);
        var linha = conferida.Conferencia.Linhas.Single(l => l.Paciente.StartsWith("Bruno"));
        Assert.True(ConferenciaGrdNaTela.PodeLancar(linha));
        Assert.Equal(ProvaGrd.Evolucao, conferida.Provas[linha.Guia!.Id].Prova);
        Assert.Equal(nameof(ModalidadeAtendimento.AcupunturaSimples), ConferenciaGrdNaTela.ModalidadeSugerida(linha));

        var previa = await svc.PreverLancamentoAsync(id, linha.Guia.Id, nameof(ModalidadeAtendimento.AcupunturaSimples), null, ProvaGrd.Evolucao);
        Assert.True(previa.Pode, previa.Recusa);
        Assert.Equal(0, await db.Atendimentos.CountAsync(a => a.PacienteId == bruno)); // prever não grava

        await Assert.ThrowsAsync<InvalidOperationException>(() => svc.LancarEDarBaixaAsync(id, linha.Guia.Id,
            nameof(ModalidadeAtendimento.AcupunturaSimples), null, ProvaGrd.Evolucao, " ", Hoje));
        var r = await svc.LancarEDarBaixaAsync(id, linha.Guia.Id, nameof(ModalidadeAtendimento.AcupunturaSimples), null,
            ProvaGrd.Evolucao, "Faturista", Hoje);
        Assert.True(r.Sucesso, r.Mensagem);

        var codigo = await db.Codigos.AsNoTracking().SingleAsync(c => c.Id == r.CodigoId);
        Assert.Equal("TR2222222222222", codigo.NumeroGuiaReal);
        Assert.Equal(StatusCodigo.Baixado, codigo.Status);
        Assert.Equal(r.CodigoId, (await db.GuiasDaGrd.AsNoTracking().SingleAsync(g => g.Id == linha.Guia.Id)).CodigoId);
        Assert.NotNull((await db.Evolucoes.AsNoTracking().SingleAsync(e => e.PacienteId == bruno)).AtendimentoId);
        // Já lançada: a guia saiu de "sem atendimento" e não se lança duas vezes.
        await Assert.ThrowsAsync<InvalidOperationException>(() => svc.PreverLancamentoAsync(id, linha.Guia.Id,
            nameof(ModalidadeAtendimento.AcupunturaSimples), null, ProvaGrd.Evolucao));
    }
}

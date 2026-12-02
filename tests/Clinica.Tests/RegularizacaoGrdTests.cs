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
/// Regularização de guia cobrada na GRD sem atendimento (dez/2026). Todos os dados são FICTÍCIOS:
/// nomes, senhas e números inventados no formato das operadoras.
/// </summary>
public sealed class RegularizacaoGrdTests : IDisposable
{
    private readonly SqliteConnection connection = new("Data Source=:memory:");
    private readonly ClinicaDbContext db;
    private readonly RegularizacaoGrdService svc;
    private readonly DateOnly dia = new(2026, 9, 1);
    private const string Senha = "CO1234567890123";

    public RegularizacaoGrdTests()
    {
        connection.Open();
        db = new(new DbContextOptionsBuilder<ClinicaDbContext>().UseSqlite(connection).Options);
        db.Database.EnsureCreated();
        var repo = new ClinicaRepositorio(db);
        svc = new(db, repo, new AtendimentoService(repo), new PacienteService(repo), new FaturamentoService(repo));
        if (!db.Convenios.Any(c => c.Codigo == "Amil"))
            db.Convenios.Add(new ConvenioCadastro { Codigo = "Amil", Nome = "Amil", Familia = Convenio.Amil, Ativo = true });
        db.SaveChanges();
    }

    public void Dispose() { db.Dispose(); connection.Dispose(); }

    private async Task<Paciente> Paciente(string convenio = "Amil", bool evolucao = true, string nome = "Paciente Fictício Um")
    {
        var p = new Paciente { Nome = nome, ConvenioCodigo = convenio,
            Convenio = convenio == ConvenioCadastro.CodigoADefinir ? Convenio.Personalizado : Convenio.Amil };
        db.Pacientes.Add(p);
        await db.SaveChangesAsync();
        if (evolucao)
        {
            db.Evolucoes.Add(new Evolucao { PacienteId = p.Id, Data = dia, TextoEvolucao = "Evolução fictícia",
                CriadoEm = dia.ToDateTime(new(10, 0)), CriadoPor = "Médica Fictícia (CRM 0000/RJ)" });
            await db.SaveChangesAsync();
        }
        db.ChangeTracker.Clear();
        return p;
    }

    private PedidoRegularizacaoGrd Pedido(int pacienteId, ProvaGrd prova = ProvaGrd.Evolucao, string numero = Senha)
        => new(2, "Amil", pacienteId, dia, nameof(ModalidadeAtendimento.Consulta), null, numero, prova);

    [Fact]
    public void Le_o_csv_com_modalidades_datas_e_provas_e_aponta_a_linha_errada()
    {
        var lote = LeitorLoteRegularizacaoGrd.Ler("""
            convenio;paciente_id;data;modalidade;senha;prova
            Amil;10;01/09/2026;consulta:Psiquiatria;CO1234567890123;evolucao
            SulAmerica;11;2026-08-17;acupuntura+eletro;5012345678;agenda
            SulAmerica;12;03/08;bsv;5012345679;portal
            """);
        Assert.Equal(2, lote.Pedidos.Count);
        Assert.Equal(nameof(ModalidadeAtendimento.Consulta), lote.Pedidos[0].Modalidade);
        Assert.Equal("Psiquiatria", lote.Pedidos[0].Especialidade);
        Assert.Equal(nameof(ModalidadeAtendimento.AcupunturaComEletro), lote.Pedidos[1].Modalidade);
        Assert.Equal(new DateOnly(2026, 8, 17), lote.Pedidos[1].Data);
        Assert.Equal(ProvaGrd.Agenda, lote.Pedidos[1].Prova);
        var erro = Assert.Single(lote.Erros);
        Assert.Contains("Linha 4", erro);
        Assert.Contains("data inválida", erro);
    }

    [Fact]
    public void Csv_sem_coluna_obrigatoria_e_recusado_inteiro()
    {
        var lote = LeitorLoteRegularizacaoGrd.Ler("convenio;paciente_id;data;senha\nAmil;1;01/09/2026;CO1");
        Assert.Empty(lote.Pedidos);
        Assert.Contains(lote.Erros, e => e.Contains("modalidade"));
    }

    [Fact]
    public async Task Simular_mostra_a_guia_que_recebe_a_baixa_e_nao_grava_nada()
    {
        var p = await Paciente(ConvenioCadastro.CodigoADefinir);
        var a = await svc.AnalisarAsync(Pedido(p.Id));
        Assert.True(a.Pode, a.Recusa);
        Assert.True(a.DefineConvenio);
        Assert.Contains("evolução #", a.Prova);
        Assert.Single(a.Codigos, c => c.RecebeABaixa && c.Tipo == TipoCodigo.Consulta);
        Assert.Empty(await db.Atendimentos.ToListAsync());
        Assert.Equal(ConvenioCadastro.CodigoADefinir, (await db.Pacientes.AsNoTracking().SingleAsync()).ConvenioCodigo);
    }

    [Fact]
    public async Task Aplicar_define_o_convenio_lanca_pela_regra_liga_a_evolucao_e_baixa_com_a_senha()
    {
        var p = await Paciente(ConvenioCadastro.CodigoADefinir);
        var r = await svc.AplicarAsync(Pedido(p.Id), RegularizacaoGrdService.OperadorDoServidor, new DateOnly(2026, 12, 2));
        Assert.True(r.Sucesso, r.Mensagem);

        db.ChangeTracker.Clear();
        Assert.Equal("Amil", (await db.Pacientes.SingleAsync()).ConvenioCodigo);
        var at = await db.Atendimentos.Include(x => x.Codigos).SingleAsync();
        Assert.Equal(dia, at.Data);
        Assert.Equal(RegularizacaoGrdService.OperadorDoServidor, at.LancadoPor);
        var baixada = Assert.Single(at.Codigos, c => c.Status == StatusCodigo.Baixado);
        Assert.Equal(Senha, baixada.NumeroGuiaReal);
        Assert.Equal(at.Id, (await db.Evolucoes.SingleAsync()).AtendimentoId);
        var acoes = await db.Auditoria.Select(x => x.Acao).ToListAsync();
        Assert.Contains("ConvenioDefinido", acoes);
        Assert.Contains("AtendimentoRegularizadoPelaGrd", acoes);
        Assert.Contains("BaixaGuia", acoes);

        // Rodar de novo não lança outro: a linha já está regularizada.
        var de_novo = await svc.AnalisarAsync(Pedido(p.Id));
        Assert.False(de_novo.Pode);
        Assert.Contains("Já regularizada", de_novo.Recusa);
        Assert.False((await svc.AplicarAsync(Pedido(p.Id), RegularizacaoGrdService.OperadorDoServidor, dia)).Sucesso);
        Assert.Single(await db.Atendimentos.ToListAsync());
    }

    [Fact]
    public async Task Sem_prova_so_lista()
    {
        var p = await Paciente(evolucao: false);
        var a = await svc.AnalisarAsync(Pedido(p.Id));
        Assert.False(a.Pode);
        Assert.Contains("Sem evolução", a.Recusa);
        Assert.False((await svc.AplicarAsync(Pedido(p.Id), "Servidor (GRD)", dia)).Sucesso);
        Assert.Empty(await db.Atendimentos.ToListAsync());
    }

    [Fact]
    public async Task Portal_e_prova_declarada_e_fica_na_trilha()
    {
        var p = await Paciente(evolucao: false);
        var r = await svc.AplicarAsync(Pedido(p.Id, ProvaGrd.Portal), "Servidor (GRD)", dia);
        Assert.True(r.Sucesso, r.Mensagem);
        Assert.Contains(await db.Auditoria.Select(x => x.Detalhe).ToListAsync(), d => d.Contains("portal da operadora"));
    }

    [Fact]
    public async Task Senha_ja_usada_por_outro_paciente_e_cobranca_dupla_e_so_lista()
    {
        var um = await Paciente();
        Assert.True((await svc.AplicarAsync(Pedido(um.Id), "Servidor (GRD)", dia)).Sucesso);
        var dois = await Paciente(nome: "Paciente Fictício Dois");
        var a = await svc.AnalisarAsync(Pedido(dois.Id));
        Assert.False(a.Pode);
        Assert.Contains("cobrada duas vezes", a.Recusa);
    }

    [Fact]
    public async Task Paciente_de_outro_convenio_e_atendimento_existente_sao_recusados()
    {
        var outro = await Paciente("OutraOperadora");
        Assert.Contains("outro convênio", (await svc.AnalisarAsync(Pedido(outro.Id))).Recusa);

        var p = await Paciente(nome: "Paciente Fictício Três");
        await new AtendimentoService(new ClinicaRepositorio(db)).LancarAsync(p.Id, dia, ModalidadeAtendimento.Consulta);
        db.ChangeTracker.Clear();
        var a = await svc.AnalisarAsync(Pedido(p.Id, numero: "CO9999999999999"));
        Assert.False(a.Pode);
        Assert.Contains("Já há atendimento", a.Recusa);
    }
}

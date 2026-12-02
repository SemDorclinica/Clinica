// Dados FICTÍCIOS da prévia — nenhuma pessoa, senha ou guia real.
using Clinica.Application.Servicos;
using Clinica.Domain;
using Clinica.Domain.Entities;
using Clinica.Infrastructure;

namespace PreviaBlazor.Sementes;

/// <summary>
/// "Conferir GRD" (dez/2026): uma GRD da Amil já importada, com uma guia em cada situação que a tela
/// separa — pronta, OK, baixada com outra senha, cobrada 2 vezes, cobrada sem atendimento COM prova
/// (evolução do dia, para o "Lançar e dar baixa"), cobrada sem atendimento sem nada, convênio diferente
/// e uma atendida e não cobrada. Os atendimentos nascem pelo motor de regras, como no app.
/// </summary>
public sealed class SementeConferirGrd : ISemente
{
    public int Ordem => 106;

    public void Semear(ClinicaDbContext db)
    {
        var repo = new ClinicaRepositorio(db);
        new ConvenioCatalogoService(repo).RecarregarCacheAsync().GetAwaiter().GetResult();
        var atendimentos = new AtendimentoService(repo);
        var faturamento = new FaturamentoService(repo);
        var hoje = DateOnly.FromDateTime(DateTime.Today);
        var d = hoje.AddDays(-20);

        Paciente P(string nome, string carteira, Convenio familia = Convenio.Amil, string codigo = "Amil") => db.Add(new Paciente
        {
            Nome = nome, Convenio = familia, ConvenioCodigo = codigo, Carteirinha = carteira, Telefone = "(22) 98888-0000", Sexo = Sexo.Feminino
        }).Entity;
        var pronta = P("Helena Prévia Duarte", "70000001");
        var ok = P("Igor Exemplo Matos", "70000002");
        var outra = P("Joana Fictícia Prado", "70000003");
        var dupla = P("Kátia Modelo Freitas", "70000004");
        var comProva = P("Luís Demonstração Rocha", "70000005");
        var outroConv = P("Marta Ilustrativa Lima", "70000006", Convenio.UnimedPadrao, "UnimedPadrao");
        var naoCobrada = P("Nilo Amostra Pires", "70000007");
        db.SaveChanges();

        CodigoFaturamento Lancar(Paciente p, DateOnly dia, ModalidadeAtendimento m)
            => atendimentos.LancarAsync(p.Id, dia, m, operador: "Prévia").GetAwaiter().GetResult()
                .Atendimento.Codigos.First(c => c.Status == StatusCodigo.Aberto);
        Lancar(pronta, d, ModalidadeAtendimento.Consulta);
        var cOk = Lancar(ok, d, ModalidadeAtendimento.AcupunturaSimples);
        faturamento.DarBaixaAsync(cOk.Id, hoje, "TR9000000000002", "Prévia", null).GetAwaiter().GetResult();
        var cOutra = Lancar(outra, d.AddDays(1), ModalidadeAtendimento.Consulta);
        faturamento.DarBaixaAsync(cOutra.Id, hoje, "CO9000000000099", "Prévia", null).GetAwaiter().GetResult();
        Lancar(dupla, d.AddDays(2), ModalidadeAtendimento.Consulta);
        Lancar(outroConv, d.AddDays(2), ModalidadeAtendimento.AcupunturaSimples);
        Lancar(naoCobrada, d.AddDays(3), ModalidadeAtendimento.Consulta);
        db.Add(new Evolucao { PacienteId = comProva.Id, Data = d.AddDays(4), TextoEvolucao = "Evolução fictícia da prévia",
            CriadoEm = d.AddDays(4).ToDateTime(new(10, 0)), CriadoPor = "Prévia" });
        db.SaveChanges();

        GuiaDaGrd G(string numero, Paciente p, DateOnly dia, TipoGuiaGrd tipo, string senha) => new()
        {
            NumeroGuia = numero, Senha = senha, Carteirinha = p.Carteirinha, NomeBeneficiario = p.Nome.ToUpperInvariant(),
            DataAtendimento = dia, Tipo = tipo, Valor = tipo == TipoGuiaGrd.Consulta ? 100m : 51m
        };
        var guias = new List<GuiaDaGrd>
        {
            G("880001", pronta, d, TipoGuiaGrd.Consulta, "CO9000000000001"),
            G("880002", ok, d, TipoGuiaGrd.Tratamento, "TR9000000000002"),
            G("880003", outra, d.AddDays(1), TipoGuiaGrd.Consulta, "CO9000000000003"),
            G("880004", dupla, d.AddDays(2), TipoGuiaGrd.Consulta, "CO9000000000004"),
            G("880005", dupla, d.AddDays(5), TipoGuiaGrd.Consulta, "CO9000000000004"),
            G("880006", comProva, d.AddDays(4), TipoGuiaGrd.Consulta, "CO9000000000006"),
            G("880007", comProva, d.AddDays(6), TipoGuiaGrd.Tratamento, "TR9000000000007"),
            G("880008", outroConv, d.AddDays(2), TipoGuiaGrd.Tratamento, "TR9000000000008")
        };
        db.Add(new GrdImportada
        {
            ConvenioCodigo = "Amil", Formato = "AmilCsv", NomeArquivo = "GRD AMIL PREVIA.csv", HashArquivo = new string('a', 64),
            ValorTotal = guias.Sum(g => g.Valor), ImportadaEm = DateTime.Now.AddHours(-2), ImportadaPor = "Prévia", Guias = guias
        });
        db.SaveChanges();
        db.ChangeTracker.Clear();
    }
}

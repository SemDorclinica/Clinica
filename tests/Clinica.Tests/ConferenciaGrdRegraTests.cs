using System.Text;
using Clinica.Application.Grd;
using Clinica.Domain;
using Clinica.Domain.Entities;
using Xunit;

namespace Clinica.Tests;

/// <summary>
/// Leitores de GRD e a regra da conferência (dez/2026). Os arquivos são FICTÍCIOS, no mesmo leiaute
/// do portal da Amil (CSV) e do "Protocolo de Remessa de Contas" da SulAmérica (texto das páginas).
/// </summary>
public sealed class ConferenciaGrdRegraTests
{
    private sealed class SemPdf : IExtratorTextoPdf
    {
        public IReadOnlyList<string> Paginas(byte[] pdf) => [];
    }

    private const string CsvAmil = """
        Número da guia;Número da carteirinha;Nome do beneficiário;Data de atendimento;Senha;Tipo;Qtd itens;Valor informado da guia
        900001;11112222;ANA FICTICIA DE SOUZA;01/09/2026;CO1111111111111;Consulta;1;R$ 100,00
        900002;33334444;BRUNO EXEMPLO LIMA;02/09/2026;TR2222222222222;SADT;1;R$ 51,00
        Total;;;;;;;R$ 151,00
        """;

    private static string PaginaSadt(string numero, string senha, string data, string nome, string carteira, string total) => $"""
        Página 1 de 2
        GUIA DE SERVIÇO PROFISSIONAL / SERVIÇO AUXILIAR DE
        DIAGNÓSTICO E TERAPIA - SP/SADT
        2 - Nº Guia no Prestador {numero}
        1 - Registro ANS
        000000
        3 - Número da Guia Principal
        {senha}
        4 - Data da Autorização
        {data}
        5 - Senha
        {senha}
        Dados do Beneficiário
        8 - Número da Carteira
        {carteira}
        10 - Nome
        {nome}
        Dados da Execução / Procedimentos e Exames Realizados
        36 - Data 37-Hora Inicial 38-Hora Final 39-Tabela 40-Código do Procedimento 41-Descrição 42-Qtde.
        1 {data}  22 00000000 ACUPUNTURA POR SESSAO 1  1 {total} {total}
        58 - Observação / Justificativa
        59 - Total de Procedimentos (R$)
        {total}
        65 - Total Geral (R$)
        {total}
        """;

    private static string PaginaConsulta(string numero, string data, string nome, string carteira) => $"""
        Página 3 de 4
        GUIA DE CONSULTA
        2 - Nº Guia no Prestador {numero}
        Dados do Beneficiário
        4 - Número da Carteira
        {carteira}
        7 - Nome
        {nome}
        18 - Data do Atendimento
        {data}
        22 - Valor do Procedimento
        R$ 120,00
        23 - Observação / Justificativa
        Guia fictícia em recorrência
        Guia fictícia em recorrência
        """;

    private static readonly string[] PdfSulAmerica =
    [
        """
         Protocolo de Remessa de Contas
        Lote/GRD: 1234567890 Data Fechamento: 30/09/2026
        Qtde. Contas: 2 Código de Origem: 000000
        Tipo de GRD: 2 Valor Total: R$ 222,00
        """,
        PaginaSadt("5000000001", "5011111111", "15/09/2026", "CARLA FICTICIA ROCHA", "00000000000000012345", "51,00"),
        "Página 2 de 2\n2 - Nº Guia no Prestador 5000000001\nassinaturas",
        PaginaConsulta("7700000001", "16/09/2026", "DANIEL EXEMPLO NUNES", "00000000000000067890"),
        "Página 4 de 4\n2 - Nº Guia no Prestador 7700000001\nassinaturas"
    ];

    [Fact]
    public void Amil_csv_le_guias_tipo_e_o_total_declarado()
    {
        var (leitor, grd) = LeitoresDeGrd.Ler("SETEMBRO AMIL.csv", Encoding.Latin1.GetBytes(CsvAmil), new SemPdf());
        Assert.Equal("AmilCsv", leitor.Formato);
        Assert.Equal(2, grd.Guias.Count);
        Assert.Equal(151m, grd.ValorTotal);
        Assert.Equal(TipoGuiaGrd.Consulta, grd.Guias[0].Tipo);
        Assert.Equal(TipoGuiaGrd.Tratamento, grd.Guias[1].Tipo);
        Assert.Equal(51m, grd.Guias[1].Valor);
        Assert.Equal("CO1111111111111", grd.Guias[0].NumeroParaBaixa);
        Assert.Equal(64, grd.HashArquivo.Length);
    }

    [Theory]
    [InlineData("CO1", 51, TipoGuiaGrd.Tratamento)]
    [InlineData("TR1", 100, TipoGuiaGrd.Consulta)]
    [InlineData("CO1", 87, TipoGuiaGrd.Consulta)]
    [InlineData("TR1", 87, TipoGuiaGrd.Tratamento)]
    public void Amil_tipo_pelo_valor_da_tabela_e_pela_senha_fora_dela(string senha, int valor, TipoGuiaGrd esperado)
        => Assert.Equal(esperado, LeitorGrdAmilCsv.Tipo(senha, valor));

    [Fact]
    public void Arquivo_desconhecido_e_recusado_com_frase()
    {
        var ex = Assert.Throws<InvalidOperationException>(() => LeitoresDeGrd.Ler("x.csv", "a;b\n1;2"u8.ToArray(), new SemPdf()));
        Assert.Equal(LeitoresDeGrd.NaoReconhecido, ex.Message);
    }

    [Fact]
    public void SulAmerica_le_sadt_com_senha_e_consulta_sem_senha_pelo_numero_da_guia()
    {
        var grd = LeitorGrdSulAmericaPdf.Ler(PdfSulAmerica);
        Assert.Equal("1234567890", grd.Lote);
        Assert.Equal(new DateOnly(2026, 9, 30), grd.DataFechamento);
        Assert.Equal(222m, grd.ValorTotal);
        Assert.Equal(2, grd.Guias.Count);

        var sadt = grd.Guias[0];
        Assert.Equal(TipoGuiaGrd.Tratamento, sadt.Tipo);
        Assert.Equal("5011111111", sadt.NumeroParaBaixa);
        Assert.Equal(new DateOnly(2026, 9, 15), sadt.DataAtendimento);
        Assert.Equal(51m, sadt.Valor);
        Assert.Equal("CARLA FICTICIA ROCHA", sadt.NomeBeneficiario);

        var consulta = grd.Guias[1];
        Assert.Equal(TipoGuiaGrd.Consulta, consulta.Tipo);
        Assert.Null(consulta.Senha);
        Assert.Equal("7700000001", consulta.NumeroParaBaixa);
        Assert.Equal(120m, consulta.Valor);
        Assert.Equal("Guia fictícia em recorrência", consulta.Observacoes);
    }

    // ===== A conciliação =====

    private static GuiaDaGrd Guia(int id, string nome, DateOnly data, TipoGuiaGrd tipo, string? senha, string numero = "1", string? carteira = null)
        => new() { Id = id, NumeroGuia = numero, Senha = senha, NomeBeneficiario = nome, DataAtendimento = data, Tipo = tipo, Valor = 10m, Carteirinha = carteira };

    private static readonly DateOnly D = new(2026, 9, 10);

    private static DadosDoSistemaParaGrd Dados(IEnumerable<AtendimentoParaGrd> atendimentos, IEnumerable<AgendaParaGrd>? agenda = null,
        IReadOnlyDictionary<string, string>? outras = null)
        => new([
                new PacienteParaGrd(1, "Ana Fictícia de Souza", "11112222", "Amil"),
                new PacienteParaGrd(2, "Bruno Exemplo Lima", null, "Amil"),
                new PacienteParaGrd(3, "Carla Fictícia Rocha", null, "Outro")
            ], atendimentos.ToList(), (agenda ?? []).ToList(), outras ?? new Dictionary<string, string>(), new DateOnly(2026, 1, 1));

    private static AtendimentoParaGrd At(int id, int paciente, params CodigoParaGrd[] codigos) => new(id, paciente, D, false, false, codigos);

    private static CodigoParaGrd C(int id, TipoCodigo t, StatusCodigo s, string? n) => new(id, t, s, n);

    private static GrdImportada Grd(params GuiaDaGrd[] guias) => new() { ConvenioCodigo = "Amil", Guias = guias.ToList() };

    [Fact]
    public void Codigo_em_aberto_do_mesmo_dia_e_tipo_fica_pronto_e_o_baixado_com_o_numero_fica_ok()
    {
        var c = ConciliacaoGrd.Conferir(
            Grd(Guia(1, "ANA FICTICIA DE SOUZA", D, TipoGuiaGrd.Consulta, "CO1"),
                Guia(2, "BRUNO EXEMPLO LIMA", D, TipoGuiaGrd.Tratamento, "TR2")),
            Dados([At(10, 1, C(100, TipoCodigo.Consulta, StatusCodigo.Aberto, null)),
                   At(11, 2, C(101, TipoCodigo.Acupuntura, StatusCodigo.Baixado, "TR2"))]));
        Assert.Equal(GrupoGrd.ProntaParaBaixa, c.Linhas.Single(l => l.Guia?.Id == 1).Grupo);
        Assert.Equal(GrupoGrd.Ok, c.Linhas.Single(l => l.Guia?.Id == 2).Grupo);
        Assert.Equal(1, c.Prontas);
    }

    [Fact]
    public void O_numero_casado_vence_o_tipo_e_nao_e_roubado_por_outra_guia_do_dia()
    {
        // A operadora mandou senha CO… numa sessão de acupuntura; a outra guia (TR) do mesmo dia não a leva.
        var c = ConciliacaoGrd.Conferir(
            Grd(Guia(1, "ANA FICTICIA DE SOUZA", D, TipoGuiaGrd.Tratamento, "TR9", numero: "a"),
                Guia(2, "ANA FICTICIA DE SOUZA", D, TipoGuiaGrd.Consulta, "CO5", numero: "b")),
            Dados([At(10, 1, C(100, TipoCodigo.Acupuntura, StatusCodigo.Baixado, "CO5"),
                              C(101, TipoCodigo.Eletroacupuntura, StatusCodigo.Aberto, null))]));
        var consulta = c.Linhas.Single(l => l.Guia?.Id == 2);
        Assert.Equal(GrupoGrd.Ok, consulta.Grupo);
        Assert.Equal(100, consulta.CodigoId);
        Assert.Equal(101, c.Linhas.Single(l => l.Guia?.Id == 1).CodigoId);
    }

    [Fact]
    public void Baixada_com_outra_senha_cobrada_duas_vezes_e_outro_convenio_nunca_ficam_prontas()
    {
        var c = ConciliacaoGrd.Conferir(
            Grd(Guia(1, "ANA FICTICIA DE SOUZA", D, TipoGuiaGrd.Consulta, "CO1"),
                Guia(2, "BRUNO EXEMPLO LIMA", D, TipoGuiaGrd.Consulta, "CO7"),
                Guia(3, "BRUNO EXEMPLO LIMA", D.AddDays(1), TipoGuiaGrd.Consulta, "CO7"),
                Guia(4, "CARLA FICTICIA ROCHA", D, TipoGuiaGrd.Tratamento, "TR4")),
            Dados([At(10, 1, C(100, TipoCodigo.Consulta, StatusCodigo.Baixado, "CO-ERRADA")),
                   At(11, 2, C(101, TipoCodigo.Consulta, StatusCodigo.Aberto, null)),
                   At(12, 3, C(102, TipoCodigo.Acupuntura, StatusCodigo.Aberto, null))]));
        Assert.Equal(GrupoGrd.BaixadaComOutraSenha, c.Linhas.Single(l => l.Guia?.Id == 1).Grupo);
        Assert.Equal(GrupoGrd.CobradaDuasVezes, c.Linhas.Single(l => l.Guia?.Id == 2).Grupo);
        Assert.Equal(GrupoGrd.CobradaDuasVezes, c.Linhas.Single(l => l.Guia?.Id == 3).Grupo);
        Assert.Equal(GrupoGrd.OutroConvenio, c.Linhas.Single(l => l.Guia?.Id == 4).Grupo);
        Assert.Equal(0, c.Prontas);
    }

    [Fact]
    public void Senha_que_ja_veio_noutra_grd_e_cobranca_dupla()
    {
        var c = ConciliacaoGrd.Conferir(Grd(Guia(1, "ANA FICTICIA DE SOUZA", D, TipoGuiaGrd.Consulta, "CO1")),
            Dados([At(10, 1, C(100, TipoCodigo.Consulta, StatusCodigo.Aberto, null))],
                outras: new Dictionary<string, string> { ["CO1"] = "lote 1 (guia 9)" }));
        Assert.Equal(GrupoGrd.CobradaDuasVezes, c.Linhas.Single().Grupo);
    }

    [Fact]
    public void Dois_atendimentos_no_dia_e_duplicado_e_so_lista()
    {
        var c = ConciliacaoGrd.Conferir(Grd(Guia(1, "ANA FICTICIA DE SOUZA", D, TipoGuiaGrd.Consulta, "CO1")),
            Dados([At(10, 1, C(100, TipoCodigo.Consulta, StatusCodigo.Aberto, null)),
                   At(11, 1, C(101, TipoCodigo.Consulta, StatusCodigo.Aberto, null))]));
        Assert.Equal(GrupoGrd.AtendimentoDuplicado, c.Linhas.First(l => l.Guia is not null).Grupo);
    }

    [Fact]
    public void Sem_codigo_no_dia_separa_agenda_cancelada_agendado_sem_atendimento_e_sem_nada()
    {
        var c = ConciliacaoGrd.Conferir(
            Grd(Guia(1, "ANA FICTICIA DE SOUZA", D, TipoGuiaGrd.Consulta, "CO1"),
                Guia(2, "BRUNO EXEMPLO LIMA", D, TipoGuiaGrd.Consulta, "CO2"),
                Guia(3, "BRUNO EXEMPLO LIMA", D.AddDays(5), TipoGuiaGrd.Consulta, "CO3"),
                Guia(4, "PESSOA QUE NAO EXISTE", D, TipoGuiaGrd.Consulta, "CO4")),
            Dados([], [new AgendaParaGrd(1, D, StatusAgendamento.Cancelado), new AgendaParaGrd(2, D, StatusAgendamento.Agendado)]));
        Assert.Equal(GrupoGrd.AgendaCancelada, c.Linhas.Single(l => l.Guia?.Id == 1).Grupo);
        Assert.Equal(GrupoGrd.AgendadoSemAtendimento, c.Linhas.Single(l => l.Guia?.Id == 2).Grupo);
        Assert.Equal(GrupoGrd.SemNadaNoDia, c.Linhas.Single(l => l.Guia?.Id == 3).Grupo);
        Assert.Equal(GrupoGrd.PacienteNaoCadastrado, c.Linhas.Single(l => l.Guia?.Id == 4).Grupo);
    }

    [Fact]
    public void Codigo_aberto_do_convenio_no_periodo_e_fora_da_grd_e_nao_cobrado()
    {
        var c = ConciliacaoGrd.Conferir(
            Grd(Guia(1, "ANA FICTICIA DE SOUZA", D, TipoGuiaGrd.Consulta, "CO1"),
                Guia(2, "ANA FICTICIA DE SOUZA", D.AddDays(2), TipoGuiaGrd.Consulta, "CO2")),
            Dados([At(10, 1, C(100, TipoCodigo.Consulta, StatusCodigo.Baixado, "CO1")),
                   new AtendimentoParaGrd(11, 2, D.AddDays(1), false, false, [C(101, TipoCodigo.Consulta, StatusCodigo.Aberto, null)]),
                   new AtendimentoParaGrd(12, 2, D.AddDays(1), false, false, [C(102, TipoCodigo.Acupuntura, StatusCodigo.Aberto, null)])]));
        var nao = Assert.Single(c.Do(GrupoGrd.NaoCobrada));
        Assert.Equal(101, nao.CodigoId);
    }

    [Fact]
    public void Paciente_casa_por_carteirinha_que_termina_com_a_outra_ou_pelo_nome()
    {
        var p = new PacienteParaGrd(1, "Ana Maria Fictícia de Souza", "0011112222", "Amil");
        Assert.True(ConciliacaoGrd.MesmoPaciente("99911112222", "OUTRO NOME", p));
        Assert.True(ConciliacaoGrd.MesmoPaciente(null, "ANA FICTICIA DE SOUZA", p));
        Assert.False(ConciliacaoGrd.MesmoPaciente(null, "ANA PAULA LIMA", new PacienteParaGrd(2, "Ana Paula Souza", null, "Amil")));
        Assert.False(ConciliacaoGrd.MesmoPaciente("123", "BRUNO LIMA", new PacienteParaGrd(3, "Bruno Costa", "999123", "Amil")));
    }
}

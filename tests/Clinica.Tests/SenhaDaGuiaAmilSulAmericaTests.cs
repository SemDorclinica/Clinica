using Clinica.Application.Servicos;
using Clinica.Domain;
using Clinica.Domain.Entities;
using Clinica.Domain.Regras;
using Clinica.Infrastructure;
using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Clinica.Tests;

/// <summary>
/// A senha da Amil e a da SulAmérica conferidas por inteiro na baixa (dez/2026).
///
/// Nasceu da conferência das GRDs com o banco: senha com zero no lugar do O ("C0…"), com um
/// dígito a menos, com um a mais, CO onde cabia TR e a mesma senha em dois atendimentos. Todas
/// tinham passado pelo "letras e números". Os números daqui são FICTÍCIOS — só a forma é a real.
///
/// Como na parcela 45, a cobertura anda nas duas direções: recusar o errado e NÃO recusar o certo.
/// </summary>
public class SenhaDaGuiaAmilSulAmericaTests : IDisposable
{
    private const string TrValida = "TR1111111111111";   // TR + 13
    private const string CoValida = "CO2222222222222";   // CO + 13

    private readonly SqliteConnection _conn;
    private readonly ClinicaDbContext _db;
    private readonly ClinicaRepositorio _repo;

    public SenhaDaGuiaAmilSulAmericaTests()
    {
        _conn = new SqliteConnection("DataSource=:memory:");
        _conn.Open();
        _db = new ClinicaDbContext(new DbContextOptionsBuilder<ClinicaDbContext>().UseSqlite(_conn).Options);
        _db.Database.EnsureCreated();
        _repo = new ClinicaRepositorio(_db);
    }

    // ------------------------------------------------------------------ Amil, a regra pura

    [Theory]
    [InlineData(TrValida)]
    [InlineData(CoValida)]
    [InlineData("tr1111111111111")]        // minúscula é cópia, não outra senha
    [InlineData("TR 1111111111111")]       // espaço copiado do papel
    [InlineData("C01111111111111")]        // C-zero: a baixa corrige, não recusa
    public void Senha_da_Amil_que_serve(string senha)
        => RegraNumeroGuia.Criticar(senha, FormatoNumeroGuia.SenhaAmil).Should().BeNull();

    [Theory]
    [InlineData("TR111111111111", "Falta 1 número")]      // um dígito a menos
    [InlineData("TR11111111111111", "Sobra 1 número")]    // um a mais
    [InlineData("C0111111111111", "Falta 1 número")]      // C-zero E dígito faltando: não se corrige o que não serve
    [InlineData("TR11111O1111111", "letra O")]            // O no meio dos números
    [InlineData("XY1111111111111", "começa com CO")]
    [InlineData("1111111111111", "começa com CO")]        // esqueceu o prefixo
    public void Senha_da_Amil_errada_diz_o_que_esta_errado(string senha, string trecho)
        => RegraNumeroGuia.Criticar(senha, FormatoNumeroGuia.SenhaAmil).Should().Contain(trecho);

    [Fact]
    public void C_zero_vira_CO_com_aviso_e_o_resto_so_se_limpa()
    {
        var corrigida = RegraNumeroGuia.Normalizar("C01111111111111", FormatoNumeroGuia.SenhaAmil);
        corrigida.Valor.Should().Be("CO1111111111111");
        corrigida.Aviso.Should().Contain("corrigida para CO");

        var limpa = RegraNumeroGuia.Normalizar(" tr 1111111111111 ", FormatoNumeroGuia.SenhaAmil);
        limpa.Valor.Should().Be(TrValida);
        limpa.Aviso.Should().BeNull("caixa e espaço não são correção que mereça aviso");

        // Fora da Amil nada se corrige: o C0 pode ser legítimo noutra operadora.
        RegraNumeroGuia.Normalizar("C01111111111111", FormatoNumeroGuia.Alfanumerico).Valor.Should().Be("C01111111111111");
    }

    [Theory]
    [InlineData(TipoCodigo.Acupuntura, CoValida, true)]   // CO numa terapia: o erro real da GRD
    [InlineData(TipoCodigo.Consulta, TrValida, true)]
    [InlineData(TipoCodigo.Acupuntura, TrValida, false)]
    [InlineData(TipoCodigo.Consulta, CoValida, false)]
    [InlineData(TipoCodigo.Preventivo, CoValida, false)] // sem par conhecido: não se palpita
    public void Prefixo_trocado_avisa_sem_recusar(TipoCodigo tipo, string senha, bool avisa)
    {
        RegraNumeroGuia.Criticar(senha, FormatoNumeroGuia.SenhaAmil, tipo).Should().BeNull();
        var aviso = RegraNumeroGuia.Avisar(senha, FormatoNumeroGuia.SenhaAmil, tipo);
        if (avisa) aviso.Should().Contain("Confira"); else aviso.Should().BeNull();
    }

    // ------------------------------------------------------------------ SulAmérica

    [Theory]
    [InlineData(TipoCodigo.Acupuntura, "5012345678", null)]
    [InlineData(TipoCodigo.Eletroacupuntura, "5012345678", null)]
    [InlineData(TipoCodigo.Acupuntura, "4012345678", "começa com 50")]
    [InlineData(TipoCodigo.Acupuntura, "501234567", "Falta 1 número")]
    [InlineData(TipoCodigo.Acupuntura, "50123456789", "Sobra 1 número")]
    [InlineData(TipoCodigo.Acupuntura, "50123O5678", "letra O")]
    [InlineData(TipoCodigo.Consulta, "987654321", null)]        // consulta: o número da guia, sem a forma da senha
    [InlineData(TipoCodigo.Consulta, "9876-54321", "pontuação")]
    [InlineData(TipoCodigo.Bsv, "123", null)]                   // BSV ainda sem GRD conferida: critério leve
    public void SulAmerica_confere_a_senha_so_na_acupuntura(TipoCodigo tipo, string numero, string? trecho)
    {
        var critica = RegraNumeroGuia.Criticar(numero, FormatoNumeroGuia.SulAmerica, tipo);
        if (trecho is null) critica.Should().BeNull(); else critica.Should().Contain(trecho);
    }

    [Fact]
    public void A_dica_diz_o_formato_de_cada_tipo()
    {
        RegraNumeroGuia.Dica(FormatoNumeroGuia.SenhaAmil).Should().Contain("13 números");
        RegraNumeroGuia.Dica(FormatoNumeroGuia.SulAmerica, TipoCodigo.Acupuntura).Should().Contain("começando com 50");
        RegraNumeroGuia.Dica(FormatoNumeroGuia.SulAmerica, TipoCodigo.Consulta).Should().Contain("número da guia");
    }

    // ------------------------------------------------------------------ de onde o formato vem

    [Theory]
    [InlineData(FormatoNumeroGuia.Alfanumerico, Convenio.Amil, "Amil", "Amil", FormatoNumeroGuia.SenhaAmil)]
    [InlineData(FormatoNumeroGuia.SemValidacao, Convenio.Amil, "Amil", "Amil", FormatoNumeroGuia.SemValidacao)] // a válvula
    // A mesma válvula na SulAmérica: "Sem validação" desliga (antes não havia como desligar).
    [InlineData(FormatoNumeroGuia.SemValidacao, Convenio.Personalizado, "SulAmerica", "Sul América", FormatoNumeroGuia.SemValidacao)]
    [InlineData(FormatoNumeroGuia.Alfanumerico, Convenio.Personalizado, "conv7", "SULAMÉRICA SAÚDE", FormatoNumeroGuia.SulAmerica)]
    [InlineData(FormatoNumeroGuia.SomenteNumeros, Convenio.Personalizado, "SulAmerica", "Sul América", FormatoNumeroGuia.SomenteNumeros)]
    [InlineData(FormatoNumeroGuia.Alfanumerico, Convenio.Petrobras, "Petrobras", "Petrobras", FormatoNumeroGuia.Alfanumerico)]
    [InlineData(FormatoNumeroGuia.SemValidacao, Convenio.Personalizado, "Bradesco", "Bradesco", FormatoNumeroGuia.SemValidacao)]
    public void Formato_efetivo_deduz_Amil_e_SulAmerica_do_cadastro(
        FormatoNumeroGuia gravado, Convenio familia, string codigo, string nome, FormatoNumeroGuia esperado)
        => RegraNumeroGuia.FormatoEfetivo(gravado, familia, codigo, nome).Should().Be(esperado);

    [Fact]
    public void Catalogo_entrega_o_formato_efetivo()
    {
        try
        {
            CatalogoConvenios.Atualizar(
            [
                new EntradaConvenio("Amil", "Amil", Convenio.Amil, true, FormatoNumeroGuia: FormatoNumeroGuia.Alfanumerico),
                new EntradaConvenio("SulAmerica", "Sul América", Convenio.Personalizado, true, FormatoNumeroGuia: FormatoNumeroGuia.Alfanumerico),
                new EntradaConvenio("SulSemConferir", "Sul América Saúde", Convenio.Personalizado, true)
            ]);
            CatalogoConvenios.FormatoDoNumeroDaGuia("Amil").Should().Be(FormatoNumeroGuia.SenhaAmil);
            CatalogoConvenios.FormatoDoNumeroDaGuia("SulAmerica").Should().Be(FormatoNumeroGuia.SulAmerica);
            CatalogoConvenios.FormatoDoNumeroDaGuia("SulSemConferir").Should().Be(FormatoNumeroGuia.SemValidacao,
                "\"Sem validação\" é a válvula: desliga a conferência também na SulAmérica");
        }
        finally
        {
            CatalogoConvenios.Atualizar([]);
        }
    }

    /// <summary>
    /// O valor derivado NUNCA vai ao banco: o app de versão anterior leria "SenhaAmil" com
    /// HasConversion&lt;string&gt;() e derrubaria a leitura do catálogo inteiro na abertura.
    /// </summary>
    [Fact]
    public async Task Formato_derivado_grava_como_letras_e_numeros()
    {
        _db.Convenios.Add(new ConvenioCadastro
        {
            Codigo = "AmilTeste", Nome = "Amil teste", Familia = Convenio.Amil, FormatoNumeroGuia = FormatoNumeroGuia.SenhaAmil
        });
        await _db.SaveChangesAsync();

        // Pelo contexto, não pela conexão SQLite: com CLINICA_TESTES_POSTGRES o banco é outro, e a leitura
        // crua na conexão em memória respondia "no such table" justamente na rede que confere a gravação.
        var gravado = await _db.Database
            .SqlQueryRaw<string>("SELECT \"FormatoNumeroGuia\" AS \"Value\" FROM \"Convenios\" WHERE \"Codigo\" = 'AmilTeste'")
            .SingleAsync();
        gravado.Should().Be("Alfanumerico");

        RegraNumeroGuia.Gravavel(FormatoNumeroGuia.SenhaAmil).Should().BeFalse();
        RegraNumeroGuia.Gravavel(FormatoNumeroGuia.SulAmerica).Should().BeFalse();
        Enum.GetValues<FormatoNumeroGuia>().Where(RegraNumeroGuia.Gravavel)
            .Should().Equal(FormatoNumeroGuia.SemValidacao, FormatoNumeroGuia.SomenteNumeros, FormatoNumeroGuia.Alfanumerico);
    }

    [Fact]
    public void Cadastro_diz_como_a_baixa_le_o_formato()
    {
        RegraNumeroGuia.DicaDoCadastro(FormatoNumeroGuia.Alfanumerico, Convenio.Amil, "Amil", "Amil")
            .Should().Contain("Sem validação");
        RegraNumeroGuia.DicaDoCadastro(FormatoNumeroGuia.Alfanumerico, Convenio.Petrobras, "Petrobras", "Petrobras")
            .Should().BeNull();
        // A SulAmérica diz a MESMA saída da Amil, e a saída existe: "Sem validação" não tem dica (vale o escrito).
        RegraNumeroGuia.DicaDoCadastro(FormatoNumeroGuia.Alfanumerico, Convenio.Personalizado, "conv7", "Sul América")
            .Should().Contain("Sem validação");
        RegraNumeroGuia.DicaDoCadastro(FormatoNumeroGuia.SemValidacao, Convenio.Personalizado, "conv7", "Sul América")
            .Should().BeNull();
    }

    // ------------------------------------------------------------------ a baixa de verdade

    [Fact]
    public async Task Baixa_da_Amil_recusa_digito_faltando_e_deixa_a_guia_aberta()
    {
        var codigoId = await SemearGuiaAsync("Paciente Um");

        var acao = () => new FaturamentoService(_repo).DarBaixaAsync(
            codigoId, new DateOnly(2026, 10, 6), "TR111111111111", "sec", null);

        await acao.Should().ThrowAsync<InvalidOperationException>().WithMessage("*Falta 1 número*");
        (await _db.Codigos.FindAsync(codigoId))!.DataBaixa.Should().BeNull();
    }

    [Fact]
    public async Task Baixa_da_Amil_grava_o_C_zero_corrigido_e_deixa_na_trilha()
    {
        var codigoId = await SemearGuiaAsync("Paciente Um");

        await new FaturamentoService(_repo).DarBaixaAsync(
            codigoId, new DateOnly(2026, 10, 6), "C01111111111111", "sec", null);

        (await _db.Codigos.FindAsync(codigoId))!.NumeroGuiaReal.Should().Be("CO1111111111111");
        (await _db.Auditoria.SingleAsync(e => e.Acao == "BaixaGuia")).Detalhe.Should().Contain("corrigida para CO");
    }

    [Fact]
    public async Task Senha_ja_usada_noutra_guia_e_avisada_antes_da_baixa()
    {
        var primeira = await SemearGuiaAsync("Paciente Um");
        var segunda = await SemearGuiaAsync("Paciente Um", new DateOnly(2026, 10, 29));
        var faturamento = new FaturamentoService(_repo);
        await faturamento.DarBaixaAsync(primeira, new DateOnly(2026, 10, 3), TrValida, "sec", null);

        var aviso = await faturamento.AvisoDeNumeroRepetidoAsync(segunda, TrValida.ToLowerInvariant());
        aviso.Should().Contain(TrValida).And.Contain("Paciente Um").And.Contain("02/10/2026");

        // A própria guia não é "outra guia", e número novo não avisa.
        (await faturamento.AvisoDeNumeroRepetidoAsync(primeira, TrValida)).Should().BeNull();
        (await faturamento.AvisoDeNumeroRepetidoAsync(segunda, CoValida)).Should().BeNull();

        // Estornada, a guia devolve o número: não conta mais como uso.
        await faturamento.EstornarBaixaAsync(primeira, "engano", "sec");
        (await faturamento.AvisoDeNumeroRepetidoAsync(segunda, TrValida)).Should().BeNull();
    }

    [Fact]
    public async Task Lote_avisa_o_mesmo_numero_em_duas_linhas_e_o_ja_usado_no_banco()
    {
        var antiga = await SemearGuiaAsync("Paciente Antigo");
        var a = await SemearGuiaAsync("Paciente A");
        var b = await SemearGuiaAsync("Paciente B");
        var c = await SemearGuiaAsync("Paciente C");
        var faturamento = new FaturamentoService(_repo);
        await faturamento.DarBaixaAsync(antiga, new DateOnly(2026, 10, 3), CoValida, "sec", null);

        var linhas = new List<LinhaDaRodada>
        {
            Linha(a, "A", TrValida),
            Linha(b, "B", " tr1111111111111"),   // a mesma senha, digitada de outro jeito
            Linha(c, "C", "C02222222222222")     // C-zero: corrigida, e já usada na guia antiga
        };

        var locais = DecisoesDaRodada.AvisosDasLinhas(linhas);
        locais.Should().Contain($"O número {TrValida} está em 2 linhas").And.Contain("corrigida para CO");

        var tudo = await DecisoesDaRodada.AvisosAntesDeAplicarAsync(linhas, faturamento);
        tudo.Should().Contain("Paciente Antigo").And.Contain(CoValida);

        // Linha recusada pela crítica não entra nos avisos: ela já é impedimento.
        DecisoesDaRodada.AvisosDasLinhas([Linha(a, "A", "TR1")]).Should().BeNull();
    }

    private static LinhaDaRodada Linha(int codigoId, string descricao, string numero) => new()
    {
        CodigoId = codigoId, Descricao = descricao, Situacao = "", NumeroGuia = numero,
        Formato = FormatoNumeroGuia.SenhaAmil, Tipo = TipoCodigo.Acupuntura
    };

    private async Task<int> SemearGuiaAsync(string nome, DateOnly? dia = null)
    {
        var paciente = new Paciente { Nome = nome, Convenio = Convenio.Amil, Sexo = Sexo.Feminino };
        _db.Add(paciente);
        await _db.SaveChangesAsync();
        var resultado = await new AtendimentoService(_repo).LancarAsync(
            paciente.Id, dia ?? new DateOnly(2026, 10, 2), ModalidadeAtendimento.AcupunturaSimples);
        return resultado.Atendimento.Codigos.First().Id;
    }

    public void Dispose()
    {
        _db.Dispose();
        _conn.Dispose();
    }
}

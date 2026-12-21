using Clinica.Application.Modelos;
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
/// A homologação da Recepção, 2ª rodada, lote MARCAR (dez/2026): cada teste começa pelo ID do achado. Os
/// "já estava" provam que a main já corrige; os outros, a correção — a frase que a tela mostra mora em
/// <see cref="MarcacaoDoBalcaoNaTela"/> e é conferida aqui, palavra por palavra quando é ela que a pessoa lê.
/// Só dados fictícios.
/// </summary>
public class HomologacaoRecepcaoR2MarcarTests : IDisposable
{
    private readonly SqliteConnection _conn;
    private readonly ClinicaDbContext _db;
    private readonly ClinicaRepositorio _repo;
    private readonly AgendaService _agenda;
    private readonly int _prof;

    private static DateTime Hoje(int hora, int minuto = 0) => HoraDaClinica.Agora().Date.AddHours(hora).AddMinutes(minuto);

    // 14/12/2026 é segunda-feira; 13/12/2026, domingo.
    private static readonly DateOnly Segunda = new(2026, 12, 14);
    private static readonly DateOnly Domingo = new(2026, 12, 13);

    public HomologacaoRecepcaoR2MarcarTests()
    {
        _conn = new SqliteConnection("DataSource=:memory:");
        _conn.Open();
        _db = new ClinicaDbContext(new DbContextOptionsBuilder<ClinicaDbContext>().UseSqlite(_conn).Options);
        _db.Database.EnsureCreated();
        var a = new Profissional { Nome = "Dra. Teste" };
        _db.Profissionais.Add(a);
        _db.SaveChanges();
        _prof = a.Id;
        _repo = new ClinicaRepositorio(_db);
        _agenda = new AgendaService(_repo, new AtendimentoService(_repo));
    }

    public void Dispose()
    {
        _db.Dispose();
        _conn.Dispose();
    }

    private async Task<int> PacienteAsync(string nome = "Fictícia Um")
    {
        var p = new Paciente { Nome = nome, Convenio = Convenio.UnimedIntercambio, Sexo = Sexo.Feminino };
        _db.Pacientes.Add(p);
        await _db.SaveChangesAsync();
        return p.Id;
    }

    private async Task<Agendamento> MarcarAsync(DateTime quando, int? paciente = null)
        => await _agenda.AgendarAsync(paciente ?? await PacienteAsync(), quando, ModalidadeAtendimento.AcupunturaSimples,
            null, profissionalId: _prof, duracaoMinutos: 30, particular: true);

    private static string Raiz()
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d is not null && !File.Exists(Path.Combine(d.FullName, "Clinica.sln"))) d = d.Parent;
        return d?.FullName ?? throw new InvalidOperationException("Clinica.sln não encontrado.");
    }

    private static string Ler(string relativo) => File.ReadAllText(Path.Combine(Raiz(), relativo));

    private const string Balcao = "src/Clinica.Ui.Blazor/Componentes/AtendimentoDoBalcao.razor";
    private const string GestaoJs = "src/Clinica.Gestao.Web/wwwroot/gestao-web.js";

    // ───────────── R1-D1 (já estava): o ano aparece e 2099 é recusado ao gravar ─────────────

    [Fact]
    public async Task R1_D1_ja_estava_o_ano_aparece_no_resumo_e_2099_e_recusado()
    {
        AtendimentoDoBalcaoNaTela.QuandoPorExtenso(new DateOnly(2099, 3, 2), "10:00").Should().Contain("2099");

        var marcar = () => MarcarAsync(new DateTime(2099, 3, 2, 10, 0, 0));
        (await marcar.Should().ThrowAsync<InvalidOperationException>()).Which.Message.Should().Contain("Confira o ano");
    }

    // ───────────── R1-D2 / R8-D3 / Clínico R8-A8: duração e hora ─────────────

    [Fact]
    public void R1_D2_ja_estava_duracao_invalida_e_recusada_e_9_vira_09_00()
    {
        foreach (var d in new[] { "abc", "0", "-30" })
            AtendimentoDoBalcaoNaTela.DuracaoInvalida(d).Should().BeTrue(d);
        AtendimentoDoBalcaoNaTela.DuracaoInvalida("45").Should().BeFalse();
        AtendimentoDoBalcaoNaTela.NormalizarHora("9").Should().Be("09:00");
    }

    [Fact]
    public void R8_D3_hora_inexistente_tem_erro_no_campo_e_o_botao_diz_hora_invalida()
    {
        MarcacaoDoBalcaoNaTela.ErroDaHora("25:99").Should().Be("Hora inválida — use o formato 14:00 (de 00:00 a 23:59).");
        MarcacaoDoBalcaoNaTela.ErroDaHora("abc").Should().Be(MarcacaoDoBalcaoNaTela.HoraInvalida);
        MarcacaoDoBalcaoNaTela.ErroDaHora("").Should().BeNull("em branco não é erro: as pílulas são o caminho normal");
        MarcacaoDoBalcaoNaTela.ErroDaHora("14:30").Should().BeNull();

        var falta = new PendenciaDoBalcao(OndeFalta.Hora, "Falta: escolha o horário", "Escolha um horário livre.");
        var corrigida = MarcacaoDoBalcaoNaTela.ComAHoraDigitada(falta, "25:99")!;
        corrigida.Botao.Should().Be("Falta: hora inválida");
        corrigida.Mensagem.Should().Be(MarcacaoDoBalcaoNaTela.HoraInvalida);
        MarcacaoDoBalcaoNaTela.ComAHoraDigitada(falta, "").Should().Be(falta);

        Ler(Balcao).Should().Contain("Erro=\"@MarcacaoDoBalcaoNaTela.ErroDaHora(_hora)\"");
    }

    [Fact]
    public void R2_D5_e_Clinico_R8_A8_madrugada_e_fora_da_jornada_ganham_aviso_sem_recusa()
    {
        var semJornada = new Profissional { Nome = "Dra. Teste" };
        MarcacaoDoBalcaoNaTela.AvisoForaDoExpediente(semJornada, Segunda, new TimeOnly(4, 30)).Should().Be(
            "04:30 fica fora do horário da agenda (07:00–20:00). A agenda aceita — confira a hora antes de marcar.");
        MarcacaoDoBalcaoNaTela.AvisoForaDoExpediente(semJornada, Segunda, new TimeOnly(9, 0)).Should().BeNull();

        var comJornada = new Profissional { Nome = "Dra. Teste", HorariosAtendimento = "1=08:00-12:00" };
        MarcacaoDoBalcaoNaTela.AvisoForaDoExpediente(comJornada, Segunda, new TimeOnly(13, 0)).Should().Be(
            "13:00 fica fora do horário de atendimento de Dra. Teste na segunda-feira (08:00–12:00). "
            + "A agenda aceita — confira a hora antes de marcar.");
        MarcacaoDoBalcaoNaTela.AvisoForaDoExpediente(comJornada, Segunda, new TimeOnly(10, 0)).Should().BeNull();
        MarcacaoDoBalcaoNaTela.AvisoForaDoExpediente(comJornada, Domingo, new TimeOnly(10, 0)).Should().Be(
            "Dra. Teste não atende no domingo pelo horário cadastrado. A agenda aceita — confira o dia antes de marcar.");
    }

    // ───────────── R1-D11 / Clínico R8-D2 / R8-A3: a ficha ─────────────

    [Fact]
    public void R1_D11_e_Clinico_R8_D2_particular_nao_mostra_carteirinha_e_o_de_sempre_segue_o_sexo()
    {
        MarcacaoDoBalcaoNaTela.MostraDadosDoPlano(particular: true).Should().BeFalse();
        MarcacaoDoBalcaoNaTela.MostraDadosDoPlano(particular: false).Should().BeTrue();
        MarcacaoDoBalcaoNaTela.ODeSempre(Sexo.Feminino).Should().Be("o de sempre dela");
        MarcacaoDoBalcaoNaTela.ODeSempre(Sexo.Masculino).Should().Be("o de sempre dele");

        var razor = Ler(Balcao);
        razor.Should().Contain("MarcacaoDoBalcaoNaTela.MostraDadosDoPlano(TitularParticular)");
        razor.Should().Contain("MarcacaoDoBalcaoNaTela.ODeSempre(_paciente.Sexo)");
    }

    [Fact]
    public void Clinico_R8_A3_ficha_de_convenio_sem_carteirinha_avisa_antes_de_marcar()
    {
        var p = new Paciente { Nome = "Fictícia Dois", Convenio = Convenio.UnimedIntercambio, Sexo = Sexo.Feminino };
        MarcacaoDoBalcaoNaTela.AvisoSemCarteirinha(p, particular: false).Should().Be(
            "Fictícia Dois está sem número de carteirinha na ficha; o convênio recusa o atendimento sem ele. "
            + "Peça a carteirinha e complete o cadastro antes da sessão.");
        MarcacaoDoBalcaoNaTela.AvisoSemCarteirinha(p, particular: true).Should().BeNull();

        p.Carteirinha = "0000000000000000";
        MarcacaoDoBalcaoNaTela.AvisoSemCarteirinha(p, particular: false).Should().BeNull();
    }

    // ───────────── R1-D17: a caixa do preventivo ─────────────

    [Fact]
    public void R1_D17_preventivo_some_no_casal_na_infertilidade_e_para_homem()
    {
        MarcacaoDoBalcaoNaTela.OferecePreventivo(true, false, false, false, Sexo.Feminino).Should().BeTrue();
        MarcacaoDoBalcaoNaTela.OferecePreventivo(true, false, false, false, null).Should().BeTrue("ficha antiga sem sexo");
        MarcacaoDoBalcaoNaTela.OferecePreventivo(true, false, emCasal: true, false, Sexo.Feminino).Should().BeFalse();
        MarcacaoDoBalcaoNaTela.OferecePreventivo(true, false, false, ehInfertilidade: true, Sexo.Feminino).Should().BeFalse();
        MarcacaoDoBalcaoNaTela.OferecePreventivo(true, false, false, false, Sexo.Masculino).Should().BeFalse();
        MarcacaoDoBalcaoNaTela.OferecePreventivo(false, false, false, false, Sexo.Feminino).Should().BeFalse("só na consulta");
        MarcacaoDoBalcaoNaTela.OferecePreventivo(true, horarioJaTemColeta: true, true, true, Sexo.Masculino)
            .Should().BeTrue("o horário que já tem a coleta precisa poder desmarcá-la");

        Ler(Balcao).Should().Contain("@if (OferecePreventivo)");
    }

    // ───────────── Clínico R6-A6: enfermagem numa consulta ─────────────

    [Fact]
    public void Clinico_R6_A6_consulta_com_COREN_ganha_aviso()
    {
        var enfermeira = new Profissional { Nome = "Enf. Fictícia", ConselhoProfissional = "02" };
        MarcacaoDoBalcaoNaTela.AvisoEnfermagemNaConsulta(enfermeira, ehConsulta: true).Should().Be(
            "Enf. Fictícia tem registro no COREN (enfermagem) — consulta médica é com quem tem CRM. "
            + "Confira quem atende; as modalidades de cada um ficam em Profissionais e salas.");
        MarcacaoDoBalcaoNaTela.AvisoEnfermagemNaConsulta(enfermeira, ehConsulta: false).Should().BeNull();

        var pelaSigla = new Profissional { Nome = "Enf. Outra", RegistroConselho = "coren-df 000000" };
        MarcacaoDoBalcaoNaTela.AvisoEnfermagemNaConsulta(pelaSigla, true).Should().NotBeNull();

        var medica = new Profissional { Nome = "Dra. Teste", ConselhoProfissional = "06", RegistroConselho = "CRM-DF 000000" };
        MarcacaoDoBalcaoNaTela.AvisoEnfermagemNaConsulta(medica, true).Should().BeNull();
    }

    // ───────────── R2-D4 / R10-D1 / R10-D2: sair sem marcar ─────────────

    [Fact]
    public void R10_D1_e_R2_D4_o_F5_pergunta_antes_de_perder_o_que_foi_escolhido()
    {
        MarcacaoDoBalcaoNaTela.TemRascunho(temPaciente: true, null, gravado: false).Should().BeTrue();
        MarcacaoDoBalcaoNaTela.TemRascunho(false, "observação fictícia", false).Should().BeTrue();
        MarcacaoDoBalcaoNaTela.TemRascunho(true, "x", gravado: true).Should().BeFalse("gravado não tem o que perder");
        MarcacaoDoBalcaoNaTela.TemRascunho(false, "  ", false).Should().BeFalse();

        Ler(Balcao).Should().Contain("data-perde-no-f5=");
        Ler(GestaoJs).Should().Contain("[data-perde-no-f5=\"sim\"]");
    }

    [Fact]
    public void R10_D2_ja_estava_o_Voltar_pergunta_com_o_cadastro_alterado()
    {
        var js = Ler(GestaoJs);
        js.Should().Contain("Descartar o que foi digitado?");
        js.Should().Contain("trabalhoPendente");
        Ler("src/Clinica.Ui.Blazor/Formularios/Paciente/CadastroPacienteForm.razor").Should().Contain("<Modal");
    }

    // ───────────── R2-D6 / R8-D4: o texto que supõe o paciente presente ─────────────

    [Fact]
    public async Task R2_D6_ja_estava_a_conta_vencida_nao_supoe_o_paciente_no_balcao()
    {
        var financeiro = new FinanceiroService(_repo);
        var elegibilidade = new ElegibilidadeService(_repo, new AutorizacaoService(_repo), new ConsentimentoService(_repo),
            new ConsultaService(_repo), new InadimplenciaService(_repo, financeiro), new PacoteService(_repo));
        var hoje = DateOnly.FromDateTime(HoraDaClinica.Agora());
        var devedor = await PacienteAsync("Fictício Devedor");
        await new ContasService(_repo).LancarContaAsync(TipoLancamento.Entrada, "Sessão fictícia", 100m,
            vencimento: hoje.AddDays(-20), pacienteId: devedor);

        (await elegibilidade.ConferirAsync(devedor, hoje.AddDays(10))).Alertas
            .Should().ContainSingle(a => a.Motivo == ImpedimentoElegibilidade.PacienteEmDebito)
            .Which.Descricao.Should().Contain("ao telefone").And.NotContain("O paciente está aqui");
    }

    [Fact]
    public void R8_D4_subtitulo_do_marcar_nao_diz_que_o_paciente_nao_esta_aqui()
    {
        var sub = AtendimentoDoBalcaoNaTela.Subtitulo(true);
        sub.Should().StartWith("Marcar para depois");
        sub.Should().NotContain("não está aqui");
    }

    // ───────────── R8-D5 / Clínico R8-A6: pacote e caixa ─────────────

    [Fact]
    public void R8_D5_e_Clinico_R8_A6_a_nota_do_pacote_nao_fala_de_caixa_e_aponta_a_escolha_no_Finalizar()
    {
        var nota = MarcacaoDoBalcaoNaTela.NotaSobOBotao(particular: true, debitaDoPacote: true, guiaNaMarcacao: false);
        nota.Should().Be("Atendimento particular com pacote: nada é debitado agora. Depois da sessão, no “Debitar pacote” da Agenda, "
                         + "“Debitar 1 sessão do pacote” vem marcado — desmarque para cobrar avulso.");
        nota.Should().NotContain("caixa");
        MarcacaoDoBalcaoNaTela.NotaSobOBotao(true, false, false).Should().Be(AtendimentoDoBalcaoNaTela.NotaDoParticular);
        MarcacaoDoBalcaoNaTela.NotaSobOBotao(false, false, true).Should().Be(AtendimentoDoBalcaoNaTela.NotaDoRegistroNaMarcacao(true));

        // O texto da nota aponta para uma caixa que existe de fato no Finalizar.
        Ler("src/Clinica.Ui.Blazor/Formularios/Recepcao/FechamentoSessaoForm.razor").Should().Contain("Debitar 1 sessão do pacote");
    }

    // ───────────── R14-D1: o resumo congelado ─────────────

    [Fact]
    public void R14_D1_o_que_foi_marcado_fica_como_foi_gravado()
    {
        var gravado = new ResumoDoBalcao("Fictícia Um", "Acupuntura", "seg, 14/12/2026 às 10:00", "Dra. Teste");
        var mexidoDepois = gravado with { Quando = "ter, 15/12/2026 às 10:00" };
        MarcacaoDoBalcaoNaTela.Mostrado(mexidoDepois, gravado).Should().Be(gravado);
        MarcacaoDoBalcaoNaTela.Mostrado(mexidoDepois, null).Should().Be(mexidoDepois, "antes de gravar acompanha o formulário");

        Ler(Balcao).Should().Contain("_resumoGravado = ResumoAoVivo");
    }

    // ───────────── R19-D1: a reabertura ─────────────

    [Fact]
    public void R19_D1_a_reabertura_comeca_do_zero_e_a_data_mantida_ganha_dica()
    {
        var hoje = new DateOnly(2026, 12, 12);
        MarcacaoDoBalcaoNaTela.DicaDaDataMantida(true, Segunda, hoje)
            .Should().Be("Mantida da marcação anterior (seg, 14/12/2026) — confira o dia.");
        MarcacaoDoBalcaoNaTela.DicaDaDataMantida(true, hoje, hoje).Should().BeNull();
        MarcacaoDoBalcaoNaTela.DicaDaDataMantida(false, Segunda, hoje).Should().BeNull();

        var razor = Ler(Balcao);
        razor.Should().Contain("ComecarDoZero();");
        razor.Should().Contain("MarcacaoDoBalcaoNaTela.DicaDaDataMantida(");
    }

    // ───────────── Clínico R8-A7 / R6-A7: o comprovante ─────────────

    [Fact]
    public async Task Clinico_R8_A7_e_R6_A7_comprovante_diz_o_atendimento_e_o_pacote()
    {
        var ag = await MarcarAsync(Hoje(10).AddDays(3));
        var nome = CatalogoModalidades.NomeDoHorario(ag);
        nome.Should().NotBeNullOrWhiteSpace();

        AgendaPdfService.AtendimentoDoComprovante(ag, null).Should().Be(nome);
        AgendaPdfService.AtendimentoDoComprovante(ag, "Pacote fictício 10 sessões")
            .Should().Be($"{nome} — sessão do pacote “Pacote fictício 10 sessões”");
        ag.Particular = false;
        AgendaPdfService.AtendimentoDoComprovante(ag, "Pacote fictício").Should().Be(nome, "convênio não sai de pacote");
        ag.Particular = true;

        // O comprovante inteiro continua saindo (a leitura do pacote roda de verdade).
        (await new AgendaPdfService(_repo, _agenda).ComprovanteAsync(ag.Id)).Length.Should().BeGreaterThan(0);
        Ler("src/Clinica.Application/Servicos/AgendaPdfService.cs").Should().Contain("\"ATENDIMENTO\"");
    }

    // ───────────── R15-D2 / Clínico R8-D3: baixar o comprovante ─────────────

    [Fact]
    public void R15_D2_os_dois_caminhos_usam_o_mesmo_nome_e_confirmam_o_download()
    {
        MarcacaoDoBalcaoNaTela.ComprovanteGerado("comprovante-ficticia-2026-12-14-1000.pdf")
            .Should().Be("Comprovante gerado: comprovante-ficticia-2026-12-14-1000.pdf.");

        foreach (var arquivo in new[] { Balcao, "src/Clinica.Ui.Blazor/Formularios/Recepcao/HorarioDaAgendaForm.razor" })
        {
            var fonte = Ler(arquivo);
            fonte.Should().Contain("AtendimentoDoBalcaoNaTela.NomeDoComprovante(", arquivo);
            fonte.Should().Contain("Notificacoes.Sucesso(MarcacaoDoBalcaoNaTela.ComprovanteGerado(nome))", arquivo);
        }
    }

    [Fact]
    public void Clinico_R8_D3_a_pergunta_do_comprovante_tem_Baixar_e_Fechar()
    {
        MarcacaoDoBalcaoNaTela.BotaoBaixarComprovante.Should().Be("Baixar");
        MarcacaoDoBalcaoNaTela.BotaoFecharComprovante.Should().Be("Fechar");
        var razor = Ler(Balcao);
        razor.Should().Contain("confirmar: MarcacaoDoBalcaoNaTela.BotaoBaixarComprovante");
        razor.Should().Contain("voltar: MarcacaoDoBalcaoNaTela.BotaoFecharComprovante");
    }
}

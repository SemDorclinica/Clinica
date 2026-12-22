using Bunit;
using Clinica.Application.Formatacao;
using Clinica.Application.Modelos;
using Clinica.Application.Servicos;
using Clinica.Domain;
using Clinica.Domain.Entities;
using Clinica.Domain.Regras;
using Clinica.Infrastructure;
using Clinica.Ui.Blazor.Componentes;
using Clinica.Ui.Blazor.Hospedagem;
using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Clinica.Tests;

/// <summary>
/// Homologação da Recepção, 2ª rodada (dez/2026), lote PACIENTES: Novo paciente, Editar cadastro, ficha e a busca
/// do Pagamentos — e, do Clínico, o nome gravado em minúsculas (R8-D1) e o Salvar sem retorno (R9-D4). Cada teste
/// começa pelo ID do achado.
/// </summary>
[Collection(ColecaoDiagnostico.Nome)]
public sealed class HomologacaoRecepcaoR2PacientesTests : IDisposable
{
    private const string CpfValido = "111.444.777-35";
    private static readonly TimeSpan Prazo = TimeSpan.FromSeconds(20);

    private readonly SqliteConnection _conexao = new("Data Source=:memory:");
    private readonly TestContext _ctx = new();

    public HomologacaoRecepcaoR2PacientesTests()
    {
        var ptBr = new System.Globalization.CultureInfo("pt-BR");
        System.Globalization.CultureInfo.CurrentCulture = ptBr;
        System.Globalization.CultureInfo.CurrentUICulture = ptBr;

        _conexao.Open();
        using (var db = Db())
        {
            db.Database.EnsureCreated();
            var gerente = new UsuarioSistema
            {
                Nome = "Direção (teste)", Login = "direcao", Perfil = PerfilAcesso.Gerente,
                SenhaHash = "-", SenhaSalt = "-", Ativo = true
            };
            db.Add(gerente);
            db.SaveChanges();
            new SessaoUsuario().Entrar(gerente);
        }

        CatalogoConvenios.Atualizar(
        [
            new EntradaConvenio("UnimedPadrao", "Unimed", Convenio.UnimedPadrao, true),
            new EntradaConvenio(ConvenioCadastro.CodigoParticular, "Particular", Convenio.Personalizado, true, GeraGuia: false),
        ]);

        _ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        _ctx.Services.AddClinica("Host=teste;Database=teste");
        foreach (var d in _ctx.Services.Where(d =>
                     d.ServiceType == typeof(DbContextOptions<ClinicaDbContext>) ||
                     d.ServiceType == typeof(DbContextOptions) ||
                     d.ServiceType == typeof(ClinicaDbContext)).ToList())
            _ctx.Services.Remove(d);
        _ctx.Services.AddDbContext<ClinicaDbContext>(o => o.UseSqlite(_conexao));
        _ctx.Services.AddTelasBlazor();
        _ctx.Services.AddSingleton<IHostDaTela>(new HostMudo());
    }

    public void Dispose()
    {
        CatalogoConvenios.Atualizar([]);
        new SessaoUsuario().Entrar(new UsuarioSistema());
        _ctx.Dispose();
        _conexao.Dispose();
    }

    private FormulariosDoPaciente Formularios => _ctx.Services.GetRequiredService<FormulariosDoPaciente>();

    // ==================== R1-D4 / R2-D7 / R12-D1: nascimento antes de 1900 ====================

    [Theory]
    [InlineData(1800, 1, 1)]
    [InlineData(1899, 12, 31)]
    [InlineData(1, 1, 1)]
    public void R1_D4_R2_D7_R12_D1_nascimento_antes_de_1900_e_recusado(int ano, int mes, int dia)
    {
        var d = Valido();
        d.DataNascimento = new DateOnly(ano, mes, dia);

        CadastroPacienteNaTela.Conferir(d, new DateOnly(2026, 12, 11)).Mensagem
            .Should().Be(CadastroPacienteNaTela.NascimentoAntesDe1900);
    }

    [Fact]
    public void R1_D4_nascimento_em_1900_e_aceito()
    {
        var d = Valido();
        d.DataNascimento = new DateOnly(1900, 1, 1);
        CadastroPacienteNaTela.Conferir(d, new DateOnly(2026, 12, 11)).Mensagem.Should().BeNull();
    }

    [Fact]
    public async Task R1_D4_o_campo_de_nascimento_tem_piso_em_1900()
    {
        var camada = _ctx.RenderComponent<CamadaDoPaciente>();
        _ = Formularios.CadastrarAsync();
        camada.WaitForAssertion(() => camada.Markup.Should().Contain("Novo paciente"), Prazo);

        camada.Find("input[aria-label='Data de nascimento']").GetAttribute("min").Should().Be("1900-01-01");
        await Task.CompletedTask;
    }

    // ==================== R1-D5: sexo começa vazio ====================

    [Fact]
    public void R1_D5_sexo_comeca_vazio_e_e_obrigatorio()
    {
        var novo = CadastroPacienteNaTela.Novo([]);
        novo.Sexo.Should().BeNull("ninguém perguntou ainda");

        var d = Valido();
        d.Sexo = null;
        CadastroPacienteNaTela.Conferir(d, new DateOnly(2026, 12, 11)).Mensagem
            .Should().Be(CadastroPacienteNaTela.EscolhaOSexo);
    }

    // ==================== R1-D6: CPF repetido abre a ficha que já existe ====================

    [Fact]
    public async Task R1_D6_CPF_repetido_mostra_o_botao_para_abrir_a_ficha_do_dono()
    {
        await PacienteAsync("Maria Dona do CPF", CpfValido);
        var camada = _ctx.RenderComponent<CamadaDoPaciente>();
        var cadastro = Formularios.CadastrarAsync();
        camada.WaitForAssertion(() => camada.Markup.Should().Contain("Novo paciente"), Prazo);

        PreencherNovo(camada, "Outra Pessoa", CpfValido);
        Botao(camada, "Salvar cadastro").Click();

        camada.WaitForAssertion(() =>
            camada.Markup.Should().Contain("já está cadastrado para Maria Dona do CPF"), Prazo);
        camada.Find("button[data-abrir-ficha-do-cpf]").TextContent.Trim()
            .Should().Be("Abrir a ficha de Maria Dona do CPF");
        cadastro.IsCompleted.Should().BeFalse("nada foi gravado e o formulário continua aberto");
    }

    /// <summary>
    /// D30 e D31 (PR 108, F10.5): corrigido o CPF depois da recusa do repetido, o aviso e o botão "Abrir a ficha
    /// de …" do CPF antigo saem; e o botão fica dentro de .acoes, do tamanho dos do rodapé, sem esticar.
    /// </summary>
    [Fact]
    public async Task D30_D31_mudar_o_CPF_apaga_a_recusa_do_repetido_e_o_botao_tem_o_tamanho_dos_outros()
    {
        await PacienteAsync("Maria Dona do CPF", CpfValido);
        var camada = _ctx.RenderComponent<CamadaDoPaciente>();
        _ = Formularios.CadastrarAsync();
        camada.WaitForAssertion(() => camada.Markup.Should().Contain("Novo paciente"), Prazo);

        PreencherNovo(camada, "Outra Pessoa", CpfValido);
        Botao(camada, "Salvar cadastro").Click();
        camada.WaitForAssertion(() => camada.FindAll("button[data-abrir-ficha-do-cpf]").Should().ContainSingle(), Prazo);
        camada.Find("button[data-abrir-ficha-do-cpf]").ParentElement!.ClassList.Should().Contain("acoes");

        camada.Find("input[aria-label='CPF obrigatório']").Input("529.982.247-25");

        camada.WaitForAssertion(() =>
        {
            camada.FindAll("button[data-abrir-ficha-do-cpf]").Should().BeEmpty();
            camada.Markup.Should().NotContain("já está cadastrado para Maria Dona do CPF");
        }, Prazo);
    }

    /// <summary>D35 (PR 108, F10.5): CPF e telefone pedem teclado numérico e ganham a máscara ao sair do campo.</summary>
    [Fact]
    public void D35_CPF_e_telefone_com_teclado_numerico_e_mascara()
    {
        var camada = _ctx.RenderComponent<CamadaDoPaciente>();
        _ = Formularios.CadastrarAsync();
        camada.WaitForAssertion(() => camada.Markup.Should().Contain("Novo paciente"), Prazo);

        var cpf = camada.Find("input[aria-label='CPF obrigatório']");
        cpf.GetAttribute("inputmode").Should().Be("numeric");
        cpf.Input("52998224725");
        camada.Find("input[aria-label='CPF obrigatório']").FocusOut();
        camada.WaitForAssertion(() =>
            camada.Find("input[aria-label='CPF obrigatório']").GetAttribute("value").Should().Be("529.982.247-25"), Prazo);

        var fone = camada.Find("input[aria-label='Telefone / WhatsApp']");
        fone.GetAttribute("type").Should().Be("tel");
        fone.Change("22998887766");
        camada.WaitForAssertion(() =>
            camada.Find("input[aria-label='Telefone / WhatsApp']").GetAttribute("value").Should().Be("(22) 99888-7766"), Prazo);
    }

    /// <summary>
    /// D32 (PR 108, F10.5): o "Pode ser atendido hoje?" confere carteirinha e cota; o consentimento LGPD saiu da
    /// conferência em out/2026. Nenhum dos textos diz mais que conferiu o consentimento.
    /// </summary>
    [Fact]
    public void D32_o_pode_ser_atendido_hoje_nao_diz_que_conferiu_o_consentimento()
    {
        foreach (var frase in new[]
                 {
                     FichaAdministrativaNaTela.ExplicacaoDaConferencia, FichaAdministrativaNaTela.SemPendencias,
                     FichaAdministrativaNaTela.ConferenciaFalhouNoBalcao
                 })
            frase.Should().NotContainEquivalentOf("consentimento");
        var raiz = new DirectoryInfo(AppContext.BaseDirectory);
        while (raiz is not null && !File.Exists(Path.Combine(raiz.FullName, "Clinica.sln"))) raiz = raiz.Parent;
        foreach (var arquivo in new[]
                 {
                     "src/Clinica.Ui.Blazor/Componentes/SecoesDoPaciente/FichaAdministrativa.razor",
                     "src/Clinica.Ui.Blazor/Telas/Recepcao/FichaDoBalcao.razor"
                 })
            File.ReadAllText(Path.Combine(raiz!.FullName, arquivo)).Should()
                .NotContain("cota e consentimento").And.NotContain("convênio e consentimento LGPD");
    }

    [Fact]
    public async Task R1_D6_o_servico_diz_quem_e_o_dono_do_CPF()
    {
        var donoId = await PacienteAsync("Maria Dona do CPF", CpfValido);
        using var db = Db();
        var servico = new PacienteService(new ClinicaRepositorio(db));

        var acao = () => servico.SalvarNovoAsync(new Paciente
        {
            Nome = "Outra Pessoa", Documento = CpfValido, Sexo = Sexo.Feminino,
            ConvenioCodigo = ConvenioCadastro.CodigoParticular, Convenio = Convenio.Personalizado
        });

        var erro = (await acao.Should().ThrowAsync<CpfJaCadastradoException>()).Which;
        erro.PacienteId.Should().Be(donoId);
        erro.Nome.Should().Be("Maria Dona do CPF");
    }

    // ==================== R1-D7: iniciais ====================

    // Já estava: a regra única IniciaisDoNome entrou pela casca da gestão (#65) e todas as telas de paciente a usam.
    [Theory]
    [InlineData("HML Importado Teste Dois (ficticio)", "HD")]
    [InlineData("Maria da Silva", "MS")]
    [InlineData("  ana  ", "A")]
    [InlineData("", "?")]
    public void R1_D7_ja_estava_iniciais_nao_pegam_parentese(string nome, string esperado)
    {
        IniciaisDoNome.De(nome).Should().Be(esperado);
        AgendaDoDiaNaTela.Iniciais(nome).Should().Be(esperado, "a lista de pacientes e a agenda usam a mesma regra");
    }

    // ==================== R2-D9: CPF com pontos no Editar ====================

    [Fact]
    public void R2_D9_editar_mostra_o_CPF_formatado()
    {
        var p = new Paciente { Nome = "Ana", Documento = "11144477735", Sexo = Sexo.Feminino };
        CadastroPacienteNaTela.Da(p, [], []).Documento.Should().Be(CpfValido);
    }

    [Fact]
    public async Task R2_D9_o_formulario_de_edicao_mostra_o_CPF_com_pontos()
    {
        var id = await PacienteAsync("Ana Editada", "11144477735");
        var camada = _ctx.RenderComponent<CamadaDoPaciente>();
        _ = Formularios.EditarCadastroAsync(id);

        camada.WaitForAssertion(() =>
            camada.Find("input[aria-label='CPF obrigatório']").GetAttribute("value").Should().Be(CpfValido), Prazo);
    }

    // ==================== R3-D1: duas abas ====================

    [Fact]
    public void R3_D1_ja_estava_quem_salva_por_cima_de_outro_e_recusado()
    {
        var p = new Paciente { Nome = "Fictício 4", Observacoes = "velha", Sexo = Sexo.Feminino };
        var aoAbrir = RetratoDoCadastro.De(p);
        p.Observacoes = "nova (aba A)";

        RetratoDoCadastro.RecusaPorMudancaDeOutro(aoAbrir, p)
            .Should().StartWith("Outra pessoa mudou este cadastro").And.Contain("observações");
    }

    [Fact]
    public void R3_D1_a_modalidade_habitual_tambem_entra_no_retrato()
    {
        var p = new Paciente { Nome = "Fictício 4", Sexo = Sexo.Feminino };
        var aoAbrir = RetratoDoCadastro.De(p);
        p.ModalidadePreferidaCodigo = "AcupunturaSimples";

        RetratoDoCadastro.RecusaPorMudancaDeOutro(aoAbrir, p).Should().Contain("modalidade habitual");
    }

    // ==================== R3-D2: "Cadastrar «termo»" pré-preenche ====================

    [Theory]
    [InlineData("Beto Fictício", "Beto Fictício", null, null)]
    [InlineData("11144477735", null, null, CpfValido)]
    [InlineData("22999990002", null, "22999990002", null)]
    [InlineData("123", null, null, null)]
    [InlineData("  ", null, null, null)]
    public void R3_D2_o_termo_da_busca_vai_para_o_campo_certo(string termo, string? nome, string? telefone, string? documento)
    {
        var p = CadastroPacienteNaTela.PreenchimentoDaBusca(termo);
        p.Nome.Should().Be(nome);
        p.Telefone.Should().Be(telefone);
        p.Documento.Should().Be(documento);
    }

    [Fact]
    public void R3_D2_cadastro_aberto_com_CPF_ja_vem_com_o_CPF()
    {
        var camada = _ctx.RenderComponent<CamadaDoPaciente>();
        _ = Formularios.CadastrarAsync(documento: CpfValido);

        camada.WaitForAssertion(() =>
            camada.Find("input[aria-label='CPF obrigatório']").GetAttribute("value").Should().Be(CpfValido), Prazo);
    }

    // ==================== R3-D4: aba Termos ====================

    [Fact]
    public void R3_D4_ja_estava_a_aba_termos_nao_diz_que_o_paciente_esta_aqui()
    {
        static FichaAdministrativaNaTela.Termo T(bool pendente, bool aConferir) =>
            new(1, null, "Termo", "Acupuntura", pendente, aConferir, "-", pendente, null, null);

        var textos = new[]
        {
            FichaAdministrativaNaTela.ResumoTermos([], false),
            FichaAdministrativaNaTela.ResumoTermos([], true),
            FichaAdministrativaNaTela.ResumoTermos([T(true, false)], false),
            FichaAdministrativaNaTela.ResumoTermos([T(true, true)], false),
            FichaAdministrativaNaTela.ResumoTermos([T(false, false)], false),
        };
        textos.Should().AllSatisfy(t => t.Should().NotContain("está aqui"));
        textos[0].Should().StartWith("Nenhum procedimento marcado para hoje exige termo assinado.");
    }

    // ==================== R4-D1: Receber sem dívida ====================

    [Fact]
    public void R4_D1_receber_sem_divida_nao_fala_de_alerta_que_nao_existe()
    {
        CobrancaDoPacienteNaTela.Resumo(null).Should().Be("Nada a receber. Nenhuma conta vencida deste paciente.");
        CobrancaDoPacienteNaTela.Resumo(null, recebeuAgora: true).Should().Contain("alerta de cobrança some");
    }

    // ==================== R4-D2: Esc, × e Cancelar perguntam ====================

    [Fact]
    public async Task R4_D2_cancelar_com_dados_digitados_pergunta_antes_de_descartar()
    {
        var dialogos = _ctx.Services.GetRequiredService<Dialogos>();
        var camada = _ctx.RenderComponent<CamadaDoPaciente>();
        var cadastro = Formularios.CadastrarAsync();
        camada.WaitForAssertion(() => camada.Markup.Should().Contain("Novo paciente"), Prazo);

        camada.Find("input.campo").Input("Alguém Digitado");
        Botao(camada, "Cancelar").Click();

        camada.WaitForAssertion(() => dialogos.Atual.Should().NotBeNull("havia dados digitados"), Prazo);
        dialogos.Atual!.Titulo.Should().Contain("Descartar");
        dialogos.Responder(dialogos.Atual, false);
        cadastro.IsCompleted.Should().BeFalse("quem desistiu de descartar continua no formulário");

        // A primeira pergunta termina de fechar fora da linha do teste; até lá o Cancelar é ignorado de propósito.
        var limite = DateTime.UtcNow + Prazo;
        while (dialogos.Atual is null && DateTime.UtcNow < limite)
        {
            await camada.InvokeAsync(() => Botao(camada, "Cancelar").Click());
            if (dialogos.Atual is null) await Task.Delay(20);
        }
        dialogos.Atual.Should().NotBeNull("o segundo Cancelar pergunta de novo");
        dialogos.Responder(dialogos.Atual!, true);
        (await cadastro.WaitAsync(Prazo)).Should().BeNull();
    }

    // ==================== R4-D3: modalidade habitual começa vazia ====================

    [Fact]
    public void R4_D3_modalidade_habitual_comeca_vazia()
    {
        var modalidades = new[] { new EntradaModalidade("AcupunturaSimples", "Acupuntura", ModalidadeAtendimento.AcupunturaSimples, true) };
        CadastroPacienteNaTela.Novo(modalidades).ModalidadePreferida.Should().BeNull();
        CadastroPacienteNaTela.Da(new Paciente { Nome = "Ana" }, [], modalidades).ModalidadePreferida
            .Should().BeNull("sem código gravado, a ficha não inventa um \"de sempre\"");
    }

    // ==================== R12-D2: telefone "123" ====================

    [Theory]
    [InlineData("123")]
    [InlineData("12")]
    public void R12_D2_ja_estava_telefone_curto_e_recusado(string telefone)
    {
        ValidacaoCadastroPaciente.ErroTelefone(telefone).Should().StartWith("Telefone inválido.");
        var d = Valido();
        d.Telefone = telefone;
        CadastroPacienteNaTela.Conferir(d, new DateOnly(2026, 12, 11)).Mensagem.Should().StartWith("Telefone inválido.");
    }

    // ==================== R5-D2: busca do Pagamentos ====================

    [Fact]
    public async Task R5_D2_busca_exige_todas_as_palavras_e_poe_o_mais_parecido_primeiro()
    {
        foreach (var nome in new[] { "HML Fictício 50", "Casal Ana Fictícia", "HML Fictício 15", "HML Fictício 5", "Pedro 5 Silva" })
            await PacienteAsync(nome, null);

        using var db = Db();
        var achados = await new ClinicaRepositorio(db).BuscarPacientesAsync("fictício 5");
        var nomes = achados.Select(p => p.Nome).ToList();

        nomes.Should().NotContain("Casal Ana Fictícia", "falta a palavra 5");
        nomes.Should().NotContain("Pedro 5 Silva", "falta a palavra fictício");
        nomes.First().Should().Be("HML Fictício 5");
        nomes.IndexOf("HML Fictício 5").Should().BeLessThan(nomes.IndexOf("HML Fictício 50"));
    }

    [Fact]
    public async Task R5_D2_sem_acento_tambem_acha()
    {
        await PacienteAsync("HML Fictício 5", null);
        using var db = Db();
        (await new ClinicaRepositorio(db).BuscarPacientesAsync("FICTICIO 5")).Should().ContainSingle();
    }

    // ==================== R8-D1 (Clínico): nome limpo e capitalizado ====================

    [Theory]
    [InlineData("hml   r8 fluxo um   fictício", "Hml R8 Fluxo Um Fictício")]
    [InlineData("maria da silva e souza", "Maria da Silva e Souza")]
    [InlineData("  joão dos santos  ", "João dos Santos")]
    [InlineData("ana-clara de souza", "Ana-Clara de Souza")]
    [InlineData("HML Importado Teste", "HML Importado Teste")]
    [InlineData("McDonald da Silva", "McDonald da Silva")]
    [InlineData("de souza", "De Souza")]
    public void R8_D1_nome_e_limpo_e_capitalizado(string digitado, string gravado)
        => CadastroPacienteNaTela.NormalizarNome(digitado).Should().Be(gravado);

    [Fact]
    public async Task R8_D1_o_nome_gravado_pelo_formulario_sai_normalizado()
    {
        var camada = _ctx.RenderComponent<CamadaDoPaciente>();
        var cadastro = Formularios.CadastrarAsync();
        camada.WaitForAssertion(() => camada.Markup.Should().Contain("Novo paciente"), Prazo);

        PreencherNovo(camada, "hml   r8 fluxo um   fictício", CpfValido);
        Botao(camada, "Salvar cadastro").Click();

        var novo = await cadastro.WaitAsync(Prazo);
        novo!.Nome.Should().Be("Hml R8 Fluxo Um Fictício");
        using var db = Db();
        (await db.Pacientes.SingleAsync(x => x.Id == novo.Id)).Nome.Should().Be("Hml R8 Fluxo Um Fictício");
    }

    // ==================== R9-D4 (Clínico): o Salvar sempre responde ====================

    [Fact]
    public void R9_D4_falha_ao_salvar_diz_o_que_fazer()
    {
        CadastroPacienteNaTela.FalhaAoSalvar("timeout").Should()
            .Be("O cadastro não foi salvo. Confira a internet e clique em Salvar cadastro de novo. (timeout)");
    }

    [Fact]
    public async Task R9_D4_falha_na_gravacao_aparece_no_formulario_e_ele_fica_aberto()
    {
        var id = await PacienteAsync("Ana Que Sumiu", CpfValido);
        var camada = _ctx.RenderComponent<CamadaDoPaciente>();
        var edicao = Formularios.EditarCadastroAsync(id);
        camada.WaitForAssertion(() => camada.Find("input.campo").GetAttribute("value").Should().Be("Ana Que Sumiu"), Prazo);

        // A ficha some entre abrir e salvar: a gravação falha, e a falha tem de aparecer.
        using (var db = Db())
        {
            db.Pacientes.Remove(await db.Pacientes.SingleAsync(x => x.Id == id));
            await db.SaveChangesAsync();
        }
        Botao(camada, "Salvar cadastro").Click();

        camada.WaitForAssertion(() => camada.Markup.Should().Contain("Paciente não encontrado."), Prazo);
        camada.Markup.Should().NotContain(CadastroPacienteNaTela.Gravando, "o \"Gravando…\" dá lugar à resposta");
        edicao.IsCompleted.Should().BeFalse("não salvou: o formulário continua aberto");
    }

    // ==================== apoio ====================

    private static DadosDoCadastro Valido() => new()
    {
        Nome = "Ana Teste",
        Documento = CpfValido,
        Sexo = Sexo.Feminino,
        Convenio = new OpcaoDeConvenio(ConvenioCadastro.CodigoParticular, "Particular", Convenio.Personalizado,
            "Sem guia: o paciente paga a sessão.", false, false)
    };

    private static void PreencherNovo<T>(IRenderedComponent<T> camada, string nome, string cpf)
        where T : Microsoft.AspNetCore.Components.IComponent
    {
        camada.Find("input.campo").Input(nome);
        camada.Find("input[aria-label='CPF obrigatório']").Input(cpf);
        camada.FindAll("select").First(s => s.GetAttribute("aria-label") != "Sexo"
                                            && s.QuerySelectorAll("option").Any(o => o.TextContent.Contains("escolha")))
            .Change(ConvenioCadastro.CodigoParticular);
        camada.Find("select[aria-label='Sexo']").Change(nameof(Sexo.Feminino));
    }

    private ClinicaDbContext Db() => new(new DbContextOptionsBuilder<ClinicaDbContext>().UseSqlite(_conexao).Options);

    private async Task<int> PacienteAsync(string nome, string? cpf)
    {
        using var db = Db();
        var p = new Paciente
        {
            Nome = nome, Documento = cpf is null ? null : Cpf.Normalizar(cpf), Sexo = Sexo.Feminino,
            ConvenioCodigo = ConvenioCadastro.CodigoParticular, Convenio = Convenio.Personalizado
        };
        db.Pacientes.Add(p);
        await db.SaveChangesAsync();
        return p.Id;
    }

    private static AngleSharp.Dom.IElement Botao<T>(IRenderedComponent<T> c, string rotulo) where T : Microsoft.AspNetCore.Components.IComponent
        => c.FindAll("button").First(b => b.TextContent.Trim() == rotulo);

    private sealed class HostMudo : IHostDaTela
    {
        public Task<string?> ExportarCsvAsync(IReadOnlyList<string> c, IReadOnlyList<IReadOnlyList<string>> l, string n) => Task.FromResult<string?>(null);
        public Task<string?> SalvarEAbrirAsync(byte[] c, string n, string f, string e) => Task.FromResult<string?>(null);
        public Task<ArquivoEscolhido?> EscolherArquivoAsync(string f, string t) => Task.FromResult<ArquivoEscolhido?>(null);
        public Task<bool> CopiarAsync(string texto) => Task.FromResult(true);
        public Task<bool> NavegarAsync(string chave) => Task.FromResult(false);
        public Task<bool> AbrirEnderecoAsync(string url) => Task.FromResult(false);
        public Task<bool> AbrirFichaDoPacienteAsync(int pacienteId) => Task.FromResult(false);
        public Task<string?> PerguntarOndeSalvarAsync(string n, string f, string e) => Task.FromResult<string?>(null);
        public Task<string?> PerguntarPastaAsync(string t) => Task.FromResult<string?>(null);
        public Task<string?> GravarArquivoAsync(string c, byte[] b) => Task.FromResult<string?>(null);
    }
}

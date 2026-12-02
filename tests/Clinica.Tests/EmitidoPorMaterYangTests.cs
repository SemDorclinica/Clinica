using System.Formats.Asn1;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using Clinica.Application.Assinatura;
using Clinica.Application.Modelos;
using Clinica.Application.Servicos;
using Clinica.Domain;
using Clinica.Domain.Entities;
using Clinica.Infrastructure;
using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using PdfSharp.Pdf;
using PdfSharp.Pdf.Advanced;
using PdfSharp.Pdf.Content;
using PdfSharp.Pdf.Content.Objects;
using PdfSharp.Pdf.IO;
using Xunit;

namespace Clinica.Tests;

/// <summary>
/// "Emitido por: SemDor | Mater Yang" (dez/2026, pedido da cliente). A Mater Yang é o setor de
/// gestante, acupuntura e fertilidade da própria SemDor, e o pedido é estreito de propósito: SÓ
/// a logo do cabeçalho muda. O que estes testes provam é exatamente isso — a logo certa, o
/// resto do papel igual (mesmas páginas, mesmo texto, na mesma ordem, o mesmo QR) e a
/// assinatura e a conferência valendo como sempre. Dados fictícios.
/// </summary>
public class EmitidoPorMaterYangTests : IDisposable
{
    private readonly SqliteConnection _conn;
    private readonly ClinicaDbContext _db;
    private readonly ClinicaRepositorio _repo;
    private readonly DocumentoClinicoService _documentos;
    private readonly DocumentosClinicosPdfService _pdfs;
    private readonly AssinaturaDeDocumentoClinicoService _assinaturas;

    private const string CpfDaMedica = "12345678909";
    private static readonly DateOnly Dia = new(2026, 12, 2);

    // As duas logos, reconhecidas pela PROPORÇÃO: o QuestPDF reamostra a imagem para a
    // resolução de impressão (a SemDor sai 520×161), e o PdfSharp do
    // receituário a embute como veio. A da SemDor é horizontal (≈3,2); a da Mater Yang, quase
    // redonda (≈1,23); o QR é quadrado.
    private const string LogoSemDor = "logo SemDor";
    private const string LogoMaterYang = "logo Mater Yang";

    private static string Classificar((int L, int A) img)
    {
        var proporcao = (double)img.L / img.A;
        return proporcao switch
        {
            > 3.0 and < 3.4 => LogoSemDor,
            > 1.15 and < 1.32 => LogoMaterYang,
            _ => $"imagem {img.L}×{img.A}"
        };
    }

    public EmitidoPorMaterYangTests()
    {
        _conn = new SqliteConnection("DataSource=:memory:");
        _conn.Open();
        _db = new ClinicaDbContext(new DbContextOptionsBuilder<ClinicaDbContext>().UseSqlite(_conn).Options);
        _db.Database.EnsureCreated();
        _repo = new ClinicaRepositorio(_db);
        _documentos = new DocumentoClinicoService(_repo, new ProntuarioService(_repo), new ConsentimentoService(_repo));
        _pdfs = new DocumentosClinicosPdfService(_repo);
        _assinaturas = new AssinaturaDeDocumentoClinicoService(
            _repo, _pdfs, new AssinaturaDigitalService(exigirCadeiaConfiavel: false), new ParametrosService(_repo));
    }

    // ==================== A marca e o que se grava ====================

    [Fact]
    public void A_logo_da_Mater_Yang_esta_embutida_e_bem_visivel()
    {
        MarcaSemDor.LogoMaterYang.Should().NotBeNull("sem o recurso o papel sairia sem logo");
        MarcaSemDor.LogoDe(EmissorDocumento.MaterYang).Should().BeSameAs(MarcaSemDor.LogoMaterYang);
        MarcaSemDor.LogoDe(null).Should().BeSameAs(MarcaSemDor.Logo);
        MarcaSemDor.LogoDe(EmissorDocumento.SemDor).Should().BeSameAs(MarcaSemDor.Logo);
        // O sentinela de versão mais nova sai com a da SemDor, a dona do CNPJ impresso.
        MarcaSemDor.LogoDe(EmissorDocumento.Desconhecido).Should().BeSameAs(MarcaSemDor.Logo);

        // A geometria do dono (A4, em pt): a faixa é a da SemDor (130×≈40,4); a Mater Yang tem
        // 72 de altura, a largura da proporção e a base em y 88 (42,5 da margem − 26,5 + 72).
        MarcaSemDor.AlturaDaFaixa.Should().BeApproximately(40.39f, 0.05f);
        MarcaSemDor.AlturaMaterYang.Should().Be(72);
        MarcaSemDor.LarguraMaterYang.Should().BeApproximately(88.6f, 0.5f);
        (42.5f - MarcaSemDor.SubidaMaterYang).Should().Be(16, "o topo sobe para a margem de cima");
        (42.5f - MarcaSemDor.SubidaMaterYang + MarcaSemDor.AlturaMaterYang).Should().Be(88, "a base");
    }

    [Fact]
    public void O_rotulo_e_Mater_Yang_e_SemDor_se_grava_como_nulo()
    {
        EmissorDocumentoInfo.Todos.Should().Equal(EmissorDocumento.SemDor, EmissorDocumento.MaterYang);
        EmissorDocumentoInfo.Rotular(EmissorDocumento.MaterYang).Should().Be("Mater Yang");
        EmissorDocumentoInfo.Rotular(null).Should().Be("SemDor");
        EmissorDocumentoInfo.ParaGravar(EmissorDocumento.SemDor).Should().BeNull();
        EmissorDocumentoInfo.ParaGravar(EmissorDocumento.Desconhecido).Should().BeNull();
        EmissorDocumentoInfo.ParaGravar(EmissorDocumento.MaterYang).Should().Be(EmissorDocumento.MaterYang);
    }

    [Fact]
    public async Task A_escolha_fica_gravada_no_documento_emitido()
    {
        var mater = await ReceitaAsync(EmissorDocumento.MaterYang);
        var semDor = await ReceitaAsync(EmissorDocumento.SemDor);
        _db.ChangeTracker.Clear();

        (await _repo.ObterDocumentoAsync(mater.Id))!.EmitidoPor.Should().Be(EmissorDocumento.MaterYang);
        (await _repo.ObterDocumentoAsync(semDor.Id))!.EmitidoPor.Should().BeNull("nulo é SemDor, como todo documento anterior");
    }

    // ==================== O papel ====================

    [Fact]
    public async Task A_receita_da_Mater_Yang_tem_a_logo_nova_e_o_resto_igual()
    {
        var (semDor, mater) = await DuasVersoesAsync(TipoDocumentoClinico.Receita);
        Despejar("receita-semdor.pdf", semDor);
        Despejar("receita-mater-yang.pdf", mater);

        Imagens(semDor).Should().Contain(LogoSemDor).And.NotContain(LogoMaterYang);
        Imagens(mater).Should().Contain(LogoMaterYang).And.NotContain(LogoSemDor);
        var papel = PapelSemALogo(semDor);
        papel.Count.Should().BeGreaterThan(20, "a comparação tem de ler o texto do papel, não uma lista vazia");
        PapelSemALogo(mater).Should().BeEquivalentTo(papel, o => o.WithStrictOrdering());
    }

    [Theory]
    [InlineData(TipoDocumentoClinico.Atestado)]
    [InlineData(TipoDocumentoClinico.Comparecimento)]
    [InlineData(TipoDocumentoClinico.PedidoExame)]
    [InlineData(TipoDocumentoClinico.LaudoMedico)]
    public async Task Os_outros_documentos_escritos_tambem_so_trocam_a_logo(TipoDocumentoClinico tipo)
    {
        var (semDor, mater) = await DuasVersoesAsync(tipo);
        Despejar($"{tipo}-semdor.pdf".ToLowerInvariant(), semDor);
        Despejar($"{tipo}-mater-yang.pdf".ToLowerInvariant(), mater);

        Imagens(mater).Should().Contain(LogoMaterYang).And.NotContain(LogoSemDor);
        PapelSemALogo(mater).Should().BeEquivalentTo(PapelSemALogo(semDor), o => o.WithStrictOrdering());
    }

    [Fact]
    public void O_receituario_de_controle_especial_troca_a_logo_dentro_da_mesma_caixa()
    {
        var documento = new DocumentoClinico
        {
            Tipo = TipoDocumentoClinico.ReceituarioControleEspecial,
            Numero = "2026/0900", CodigoVerificacao = "ABCD-1234", Data = Dia,
            Paciente = new Paciente { Nome = "Maria Silva", Endereco = "Rua das Acácias, 120", DataNascimento = new DateOnly(1980, 5, 20) },
            Profissional = new Profissional { Nome = "Dra. Ana Souza", RegistroConselho = "CRM-RJ 123456", Cpf = CpfDaMedica },
            Itens = [new ItemDocumento { Ordem = 1, Descricao = "Clonazepam 2mg", Detalhe = "1 comprimido à noite", Quantidade = "30 (trinta)" }]
        };
        var semDor = ReceituarioControleEspecialPdf.Gerar(documento, Prestador, null, false, DocumentosClinicosPdfService.ValidadorFarmaceutico);
        documento.EmitidoPor = EmissorDocumento.MaterYang;
        var mater = ReceituarioControleEspecialPdf.Gerar(documento, Prestador, null, false, DocumentosClinicosPdfService.ValidadorFarmaceutico);
        Despejar("rce-semdor.pdf", semDor);
        Despejar("rce-mater-yang.pdf", mater);

        Imagens(semDor).Should().Contain(LogoSemDor);
        Imagens(mater).Should().Contain(LogoMaterYang).And.NotContain(LogoSemDor);
        PapelSemALogo(mater).Should().BeEquivalentTo(PapelSemALogo(semDor), o => o.WithStrictOrdering());
    }

    [Fact]
    public async Task A_receita_da_Mater_Yang_assina_confere_e_reimprime_os_mesmos_bytes()
    {
        var receita = await ReceitaAsync(EmissorDocumento.MaterYang);

        var assinado = await _assinaturas.AssinarAsync(receita.Id, Certificado(), operador: "ana");

        assinado.Conferencia.Conferida.Should().BeTrue();
        assinado.Conferencia.Integra.Should().BeTrue();
        Imagens(assinado.Pdf).Should().Contain(LogoMaterYang);
        // A folha para assinar, nas duas marcas: o mesmo texto e as mesmas imagens além da logo (o QR).
        var documento = (await _repo.ObterDocumentoAsync(receita.Id))!;
        var paraAssinarMater = _pdfs.Gerar(documento, paraAssinaturaEletronica: true);
        documento.EmitidoPor = null;
        var paraAssinarSemDor = _pdfs.Gerar(documento, paraAssinaturaEletronica: true);
        PapelSemALogo(paraAssinarMater).Should().BeEquivalentTo(PapelSemALogo(paraAssinarSemDor), o => o.WithStrictOrdering());
        (await _pdfs.GerarAsync(receita.Id)).Should().Equal(assinado.Pdf, "a 2ª via é a guardada, com a mesma logo");
        Despejar("receita-mater-yang-assinada.pdf", assinado.Pdf);
    }

    [Fact]
    public async Task A_reimpressao_sem_assinatura_sai_com_a_logo_gravada()
    {
        var receita = await ReceitaAsync(EmissorDocumento.MaterYang);
        _db.ChangeTracker.Clear();

        Imagens(await _pdfs.GerarAsync(receita.Id)).Should().Contain(LogoMaterYang);
    }

    [Fact]
    public async Task A_previa_sai_com_a_logo_escolhida()
    {
        var (pacienteId, profissionalId) = await CadastroAsync();
        var previa = await _documentos.PreverAsync(new DocumentoClinico
        {
            Tipo = TipoDocumentoClinico.Receita, PacienteId = pacienteId, ProfissionalId = profissionalId, Data = Dia,
            EmitidoPor = EmissorDocumento.MaterYang,
            Itens = [new ItemDocumento { Descricao = "Dipirona 500mg", Detalhe = "1 comprimido a cada 8 horas" }]
        });

        previa.EmitidoPor.Should().Be(EmissorDocumento.MaterYang);
        Imagens(_pdfs.Gerar(previa, previa: true)).Should().Contain(LogoMaterYang);
    }

    // ==================== A folha de emissão ====================

    [Fact]
    public void A_folha_abre_em_SemDor_e_grava_a_escolha()
    {
        var r = new RascunhoDeDocumento(1, TipoDocumentoClinico.Receita, hoje: Dia);
        r.EmitidoPor.Should().Be(EmissorDocumento.SemDor);
        r.MontarDocumento().EmitidoPor.Should().BeNull();

        r.EscolherEmissor(EmissorDocumento.MaterYang);
        r.MontarDocumento().EmitidoPor.Should().Be(EmissorDocumento.MaterYang);
    }

    [Fact]
    public void O_padrao_lembra_a_ultima_escolha_mas_nao_desfaz_a_da_folha()
    {
        var r = new RascunhoDeDocumento(1, TipoDocumentoClinico.Atestado, hoje: Dia);
        r.LembrarEmissor(EmissorDocumento.MaterYang);
        r.EmitidoPor.Should().Be(EmissorDocumento.MaterYang);

        r.EscolherEmissor(EmissorDocumento.SemDor);
        r.LembrarEmissor(EmissorDocumento.MaterYang); // a lembrança de outro emitente chegou depois
        r.EmitidoPor.Should().Be(EmissorDocumento.SemDor);
    }

    [Fact]
    public void A_nova_versao_do_laudo_herda_a_logo_do_que_ela_substitui()
    {
        var anterior = new DocumentoClinico
        {
            Id = 7, PacienteId = 1, Tipo = TipoDocumentoClinico.LaudoMedico, Numero = "2026/0100",
            EmitidoPor = EmissorDocumento.MaterYang, Corpo = "Laudo"
        };
        var r = new RascunhoDeDocumento(1, TipoDocumentoClinico.LaudoMedico, versaoDe: anterior, hoje: Dia);
        r.EmitidoPor.Should().Be(EmissorDocumento.MaterYang);

        r.LembrarEmissor(null); // a lembrança não vale para a nova versão
        r.EmitidoPor.Should().Be(EmissorDocumento.MaterYang);
    }

    [Fact]
    public async Task A_lembranca_e_a_do_ultimo_documento_escrito_do_profissional()
    {
        var (pacienteId, profissionalId) = await CadastroAsync();
        (await _documentos.UltimoEmissorAsync(profissionalId)).Should().BeNull("sem documento, SemDor");

        await EmitirAsync(pacienteId, profissionalId, TipoDocumentoClinico.Receita, EmissorDocumento.MaterYang);
        (await _documentos.UltimoEmissorAsync(profissionalId)).Should().Be(EmissorDocumento.MaterYang);

        // Um termo colhido depois (nasce sem escolha) não apaga a lembrança.
        _db.DocumentosClinicos.Add(new DocumentoClinico
        {
            Tipo = TipoDocumentoClinico.TermoProcedimento, PacienteId = pacienteId, ProfissionalId = profissionalId,
            Numero = "2026/9999", CodigoVerificacao = "TERM-0001", Data = Dia
        });
        await _db.SaveChangesAsync();
        (await _documentos.UltimoEmissorAsync(profissionalId)).Should().Be(EmissorDocumento.MaterYang);

        await EmitirAsync(pacienteId, profissionalId, TipoDocumentoClinico.Atestado, EmissorDocumento.SemDor);
        (await _documentos.UltimoEmissorAsync(profissionalId)).Should().BeNull();
    }

    // ==================== Apoio ====================

    /// <summary>O prestador do cabeçalho — FICTÍCIO (CNPJ de exemplo), o mesmo nas duas versões.</summary>
    private static readonly DadosPrestador Prestador = new()
    {
        NomeFantasia = "Clínica SemDor", RazaoSocial = "Clínica SemDor (exemplo)", Cnpj = "00000000000191",
        Endereco = "Rua de Exemplo, 100 — Centro, Macaé/RJ", Cidade = "Macaé", Uf = "RJ", Telefone = "(22) 3000-0000"
    };

    private async Task<(byte[] SemDor, byte[] Mater)> DuasVersoesAsync(TipoDocumentoClinico tipo)
    {
        var (pacienteId, profissionalId) = await CadastroAsync();
        var doc = await EmitirAsync(pacienteId, profissionalId, tipo, null);
        _db.ChangeTracker.Clear();
        var lido = (await _repo.ObterDocumentoAsync(doc.Id))!;

        // O MESMO documento (número, código, data), só com a escolha trocada: tudo o que muda
        // entre os dois papéis vem dela.
        var semDor = _pdfs.Gerar(lido, Prestador);
        lido.EmitidoPor = EmissorDocumento.MaterYang;
        var mater = _pdfs.Gerar(lido, Prestador);
        return (semDor, mater);
    }

    private async Task<DocumentoClinico> ReceitaAsync(EmissorDocumento? emissor)
    {
        var (pacienteId, profissionalId) = await CadastroAsync();
        return await EmitirAsync(pacienteId, profissionalId, TipoDocumentoClinico.Receita, emissor);
    }

    private Task<DocumentoClinico> EmitirAsync(int pacienteId, int profissionalId, TipoDocumentoClinico tipo, EmissorDocumento? emissor)
    {
        var dados = new DocumentoClinico
        {
            Tipo = tipo, PacienteId = pacienteId, ProfissionalId = profissionalId, Data = Dia, EmitidoPor = emissor
        };
        switch (tipo)
        {
            case TipoDocumentoClinico.Receita or TipoDocumentoClinico.PedidoExame:
                dados.Itens = [new ItemDocumento { Descricao = tipo == TipoDocumentoClinico.Receita ? "Dipirona 500mg" : "Hemograma completo",
                    Detalhe = "1 comprimido a cada 8 horas por 5 dias" }];
                break;
            case TipoDocumentoClinico.Atestado:
                dados.DiasAfastamento = 2;
                dados.PeriodoInicio = Dia;
                break;
            case TipoDocumentoClinico.Comparecimento:
                dados.PeriodoInicio = Dia;
                dados.HoraChegada = new TimeOnly(9, 0);
                dados.HoraSaida = new TimeOnly(10, 0);
                break;
            case TipoDocumentoClinico.LaudoMedico:
                dados.Corpo = "Paciente em acompanhamento de acupuntura para fertilidade. Sem intercorrências.";
                break;
        }
        return _documentos.EmitirAsync(dados, "ana");
    }

    private async Task<(int PacienteId, int ProfissionalId)> CadastroAsync()
    {
        var paciente = new Paciente
        {
            Nome = "Maria Silva", Endereco = "Rua das Acácias, 120 — Macaé/RJ",
            Convenio = Convenio.UnimedIntercambio, Sexo = Sexo.Feminino, DataNascimento = new DateOnly(1990, 5, 20)
        };
        var profissional = new Profissional { Nome = "Dra. Ana Souza", RegistroConselho = "CRM-RJ 123456", Cpf = CpfDaMedica };
        _db.Pacientes.Add(paciente);
        _db.Profissionais.Add(profissional);
        await _db.SaveChangesAsync();
        return (paciente.Id, profissional.Id);
    }

    /// <summary>As imagens do PDF (as logos pelo nome; as outras, como o QR, pelo tamanho), em todas as páginas.</summary>
    private static List<string> Imagens(byte[] pdf)
    {
        using var doc = PdfReader.Open(new MemoryStream(pdf), PdfDocumentOpenMode.Import);
        var achadas = new List<(int, int)>();
        foreach (var pagina in doc.Pages)
            Coletar(pagina.Elements.GetDictionary("/Resources"), achadas, 0);
        return achadas.Select(Classificar).ToList();
    }

    private static void Coletar(PdfDictionary? recursos, List<(int, int)> achadas, int nivel)
    {
        if (recursos?.Elements.GetDictionary("/XObject") is not { } objetos || nivel > 4) return;
        foreach (var chave in objetos.Elements.Keys)
        {
            if ((objetos.Elements[chave] as PdfReference)?.Value is not PdfDictionary x) continue;
            var subtipo = x.Elements.GetName("/Subtype");
            if (subtipo == "/Image")
                achadas.Add((x.Elements.GetInteger("/Width"), x.Elements.GetInteger("/Height")));
            else if (subtipo == "/Form")
                Coletar(x.Elements.GetDictionary("/Resources"), achadas, nivel + 1);
        }
    }

    /// <summary>
    /// O papel sem a logo, OPERADOR A OPERADOR: por página, todo o conteúdo desenhado (texto,
    /// posições, fios, fundos, o QR), tirando só o bloco <c>q … Q</c> que desenha a logo. Igual
    /// nas duas versões = nenhum outro elemento do papel se mexeu — nem um ponto.
    /// </summary>
    private static List<string> PapelSemALogo(byte[] pdf)
    {
        var linhas = new List<string>();
        using var doc = PdfReader.Open(new MemoryStream(pdf), PdfDocumentOpenMode.Import);
        linhas.Add($"páginas:{doc.PageCount}");
        foreach (var pagina in doc.Pages)
        {
            var nomes = NomesDasImagens(pagina.Elements.GetDictionary("/Resources"));
            var ops = new List<COperator>();
            Achatar(ContentReader.ReadContent(pagina), ops);

            // Os pares q…Q, e o maior bloco em volta de cada logo que não tem texto nem outra imagem.
            var par = new Dictionary<int, int>();
            var pilha = new Stack<int>();
            for (var k = 0; k < ops.Count; k++)
                if (ops[k].OpCode.Name == "q") pilha.Push(k);
                else if (ops[k].OpCode.Name == "Q" && pilha.Count > 0) par[pilha.Pop()] = k;
            var fora = new HashSet<int>();
            for (var k = 0; k < ops.Count; k++)
            {
                if (ops[k].OpCode.Name != "Do" || !EhLogo(nomes, ops[k])) continue;
                var (ini, fim) = (k, k);
                foreach (var (a, b) in par.Where(p => p.Key < k && p.Value > k).OrderByDescending(p => p.Key))
                {
                    var bloco = ops.Skip(a).Take(b - a + 1).ToList();
                    if (bloco.Any(o => o.OpCode.Name == "BT") || bloco.Count(o => o.OpCode.Name == "Do") > 1) break;
                    (ini, fim) = (a, b);
                }
                for (var x = ini; x <= fim; x++) fora.Add(x);
            }
            for (var k = 0; k < ops.Count; k++)
            {
                if (fora.Contains(k)) continue;
                var op = ops[k];
                linhas.Add(op.OpCode.Name == "Do"
                    ? "Do " + (nomes.TryGetValue(op.Operands[0].ToString()!, out var c) ? c : "?")
                    : op.OpCode.Name + " " + string.Join(" ", op.Operands.Select(o => o.ToString())));
            }
        }
        return linhas;
    }

    private static bool EhLogo(Dictionary<string, string> nomes, COperator op)
        => nomes.TryGetValue(op.Operands[0].ToString()!, out var c) && c is LogoSemDor or LogoMaterYang;

    private static Dictionary<string, string> NomesDasImagens(PdfDictionary? recursos)
    {
        var nomes = new Dictionary<string, string>();
        if (recursos?.Elements.GetDictionary("/XObject") is not { } objetos) return nomes;
        foreach (var chave in objetos.Elements.Keys)
            if ((objetos.Elements[chave] as PdfReference)?.Value is PdfDictionary x && x.Elements.GetName("/Subtype") == "/Image")
                nomes[chave] = Classificar((x.Elements.GetInteger("/Width"), x.Elements.GetInteger("/Height")));
        return nomes;
    }

    private static void Achatar(CSequence sequencia, List<COperator> ops)
    {
        foreach (var item in sequencia)
            switch (item)
            {
                case COperator op: ops.Add(op); break;
                case CSequence filha: Achatar(filha, ops); break;
            }
    }

    private static void Despejar(string nome, byte[] pdf)
    {
        var pasta = Environment.GetEnvironmentVariable("CLINICA_DUMP_PDF");
        if (!string.IsNullOrWhiteSpace(pasta) && Directory.Exists(pasta))
            File.WriteAllBytes(Path.Combine(pasta, nome), pdf);
    }

    private static CertificadoAssinatura Certificado()
    {
        using var rsa = RSA.Create(2048);
        var pedido = new CertificateRequest("CN=Dra. Ana Souza, OU=Teste, C=BR", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        pedido.CertificateExtensions.Add(new X509KeyUsageExtension(
            X509KeyUsageFlags.DigitalSignature | X509KeyUsageFlags.NonRepudiation, critical: true));
        var conteudo = Encoding.ASCII.GetBytes("14031978" + CpfDaMedica + "12345678901" + "123456".PadLeft(15, '0') + "SSPSP ");
        var escritor = new AsnWriter(AsnEncodingRules.DER);
        using (escritor.PushSequence())
        using (escritor.PushSequence(new Asn1Tag(TagClass.ContextSpecific, 0)))
        {
            escritor.WriteObjectIdentifier(CertificadoIcpBrasil.OidPessoaFisica);
            using (escritor.PushSequence(new Asn1Tag(TagClass.ContextSpecific, 0)))
                escritor.WriteOctetString(conteudo);
        }
        pedido.CertificateExtensions.Add(new X509Extension("2.5.29.17", escritor.Encode(), critical: false));
        var certificado = pedido.CreateSelfSigned(DateTimeOffset.Now.AddDays(-1), DateTimeOffset.Now.AddYears(1));
        var comChave = new X509Certificate2(certificado.Export(X509ContentType.Pfx, "teste"), "teste", X509KeyStorageFlags.Exportable);
        return CertificadoIcpBrasil.Ler(comChave);
    }

    public void Dispose()
    {
        _db.Dispose();
        _conn.Dispose();
        GC.SuppressFinalize(this);
    }
}

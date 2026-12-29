using Clinica.Application.Modelos;
using Clinica.Domain;
using Clinica.Domain.Entities;
using Clinica.Domain.Regras;

namespace Clinica.Application.Servicos;

/// <summary>
/// O que a tela de "Regras e catálogos TISS" (Configurações do faturamento) decide, fora do
/// Razor (out/2026, migração para Blazor). Era tudo do <c>ParametrosViewModel</c> e das
/// <c>*Edicao</c> do WPF — onde o <c>dotnet test</c> não alcança. Aqui mora: os rótulos da
/// tela, o nome único do item novo, a recusa de nomes repetidos, a cópia campo a campo do
/// convênio (lugar 3: o que não estiver na cópia é apagado na primeira edição), a leitura
/// dos prazos e — o ponto que a verificação do Windows prova — o Salvar que RELÊ o
/// prestador e só troca o que a tela edita.
/// </summary>
public static class ConfiguracoesFaturamentoNaTela
{
    // ===================== Rótulos (o EnumDescricaoConverter do faturamento) =====================

    /// <summary>
    /// A FAMÍLIA de regra pelo nome do catálogo — a mesma resposta do WPF. Esta tela é das
    /// poucas em que a família é a resposta certa (a tabela "Números das regras" é por família).
    /// </summary>
    public static string Familia(Convenio familia) => ConvenioInfo.NomeExibicao(familia);

    /// <summary>As famílias oferecidas no seletor do convênio (embutidas + Personalizado).</summary>
    public static IReadOnlyList<Convenio> Familias { get; } = Enum.GetValues<Convenio>();

    /// <summary>As formas de obter o 2º código oferecidas na regra personalizada (sem "não aplica").</summary>
    public static IReadOnlyList<FormaObtencao> FormasObtencao { get; } =
        [FormaObtencao.Sistema, FormaObtencao.App, FormaObtencao.Ligacao];

    public static string Forma(FormaObtencao forma) => forma switch
    {
        FormaObtencao.NaoAplica => "—",
        FormaObtencao.App => "Pelo app (QR Code)",
        FormaObtencao.Sistema => "Pelo sistema",
        FormaObtencao.Ligacao => "Ligar para o paciente",
        _ => RotulosEnum.De(forma)
    };

    public static string Modalidade(ModalidadeAtendimento modalidade) => ModalidadeInfo.NomeExibicao(modalidade);

    public static string Categoria(Categoria categoria) => RotulosEnum.De(categoria);

    /// <summary>
    /// A nota da coluna "Validade da consulta" nas regras da família (nov/2026). Em branco sempre quis
    /// dizer "não lembra a renovação"; até aqui desligava também, calada, a trava de consulta — e a
    /// Petrobras glosou a consulta marcada 15 dias depois da anterior. Agora a trava fica com o prazo
    /// do convênio (<see cref="ParametrosSnapshot.PrazoDaTravaDeConsulta"/>), e a tela diz isso.
    /// </summary>
    public const string NotaDaValidadeDaConsulta =
        "Validade da consulta em branco: a família não exige renovar a consulta. A trava de consulta (Configurações) "
        + "continua com o prazo do convênio, mostrado na linha; para desligá-la só nesta família, escreva 0.";

    /// <summary>
    /// O prazo que a trava usa quando a validade está EM BRANCO, para a linha dizer: "Trava: 30 dias".
    /// Nulo quando há número (é ele que vale) ou quando o convênio não tem prazo no código.
    /// </summary>
    public static string? TravaComValidadeEmBranco(Convenio familia, int? validadeConsultaDias)
        => validadeConsultaDias is null && ConvenioInfo.ValidadeConsultaDias(familia) is { } dias and > 0
            ? $"Trava: {dias} dias" : null;

    public static string Formato(FormatoNumeroGuia formato) => RotulosEnum.De(formato);

    /// <summary>
    /// Coluna "Guias" da lista (parcela 69): escrever só "Não" faria a linha do particular
    /// parecer convênio mal configurado; o que ela é tem nome.
    /// </summary>
    public static string ResumoGuia(bool geraGuia) => geraGuia ? "Gera guia" : "Particular (sem guia)";

    /// <summary>Embutido: a regra vive no código; não muda de família nem se exclui.</summary>
    public static bool ConvenioEmbutido(ConvenioCadastro c) => ConvenioCatalogoService.EhEmbutido(c.Codigo);
    /// <summary>
    /// Excluir só a variante cadastrada pela clínica. O PARTICULAR e o "A DEFINIR" também
    /// ficam de fora (desvio deliberado do WPF): o catálogo os GARANTE na leitura, então
    /// excluí-los não os tira de lugar nenhum — eles voltariam na próxima abertura com os
    /// padrões de fábrica, apagando em silêncio o nome ou o formato que a clínica deu a eles.
    /// </summary>
    public static bool ConvenioPodeSerExcluido(ConvenioCadastro c)
        => !ConvenioEmbutido(c)
           && !string.Equals(c.Codigo, ConvenioCadastro.CodigoParticular, StringComparison.OrdinalIgnoreCase)
           && !string.Equals(c.Codigo, ConvenioCadastro.CodigoADefinir, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Pode SAIR numa junção (nov/2026): qualquer convênio da clínica, inclusive o particular
    /// garantido — o embutido não sai (a regra dele vive no código; junte o outro nele) e o
    /// "a definir" não se junta a nada (é a pergunta que a recepção responde ficha a ficha).
    /// </summary>
    public static bool ConvenioPodeSerJuntado(ConvenioCadastro c)
        => !ConvenioEmbutido(c)
           && !string.Equals(c.Codigo, ConvenioCadastro.CodigoADefinir, StringComparison.OrdinalIgnoreCase);

    /// <summary>Para onde a origem pode ir: os outros convênios ATIVOS, menos o "a definir", por nome.</summary>
    public static IReadOnlyList<ConvenioCadastro> DestinosDaJuncao(ConvenioCadastro origem, IEnumerable<ConvenioCadastro> catalogo)
        => catalogo
            .Where(c => c.Ativo
                        && !string.Equals(c.Codigo, origem.Codigo, StringComparison.OrdinalIgnoreCase)
                        && !string.Equals(c.Codigo, ConvenioCadastro.CodigoADefinir, StringComparison.OrdinalIgnoreCase))
            .OrderBy(c => c.Nome, StringComparer.OrdinalIgnoreCase)
            .ToList();

    /// <summary>O destino que já vem escolhido: o homônimo (o outro "Particular"), se houver.</summary>
    public static ConvenioCadastro? DestinoSugerido(ConvenioCadastro origem, IEnumerable<ConvenioCadastro> catalogo)
        => DestinosDaJuncao(origem, catalogo).FirstOrDefault(c =>
            string.Equals(c.Nome?.Trim(), origem.Nome?.Trim(), StringComparison.OrdinalIgnoreCase));

    public static bool ModalidadeEmbutida(ModalidadeCadastro m) => ModalidadeCatalogoService.EhEmbutida(m.Codigo);
    public static bool EspecialidadeEmbutida(EspecialidadeCadastro e) => EspecialidadeCatalogoService.EhEmbutida(e.Codigo);

    // ===================== Itens novos =====================

    /// <summary>"Base", "Base 2", … — o primeiro nome que ainda não existe (sem diferenciar caixa).</summary>
    public static string NomeUnico(string baseNome, IEnumerable<string> existentes)
    {
        var usados = existentes.ToList();
        var nome = baseNome;
        for (var n = 2; usados.Any(x => string.Equals(x, nome, StringComparison.OrdinalIgnoreCase)); n++)
            nome = $"{baseNome} {n}";
        return nome;
    }

    /// <summary>
    /// Convênio novo: nasce PERSONALIZADO (a regra configurável pela clínica), ativo e com
    /// nome provisório único — senão criar dois seguidos esbarraria na recusa de duplicados.
    /// </summary>
    public static ConvenioCadastro NovoConvenio(IEnumerable<string> nomesExistentes) => new()
    {
        Codigo = "CV" + Guid.NewGuid().ToString("N")[..8],
        Nome = NomeUnico("Novo convênio", nomesExistentes),
        Familia = Convenio.Personalizado,
        Ativo = true
    };

    public static ModalidadeCadastro NovaModalidade(IEnumerable<string> nomesExistentes) => new()
    {
        Codigo = "MD" + Guid.NewGuid().ToString("N")[..8],
        Nome = NomeUnico("Nova modalidade", nomesExistentes),
        Base = ModalidadeAtendimento.AcupunturaSimples,
        Ativo = true
    };

    public static EspecialidadeCadastro NovaEspecialidade(IEnumerable<string> nomesExistentes) => new()
    {
        Codigo = "ES" + Guid.NewGuid().ToString("N")[..8],
        Nome = NomeUnico("Nova especialidade", nomesExistentes),
        Ativo = true
    };

    // ===================== Guia interna do tipo de atendimento (dez/2026) =====================

    public const string DicaPedeGuiaInterna =
        "Marcado: ao agendar este tipo de atendimento, a recepção diz em qual guia ele é lançado (controle interno, relatório e repasse).";
    public const string DicaGuiaInternaPadrao =
        "A guia que já vem escolhida para paciente mulher. Para homem, a recepção escolhe.";

    /// <summary>As guias internas que o tipo de atendimento pode ter como padrão (as mesmas do agendamento).</summary>
    public static IReadOnlyList<(string Codigo, string Nome)> GuiasInternas => Modelos.InfertilidadeNaTela.Opcoes;

    /// <summary>
    /// Liga ou desliga a guia interna do tipo de atendimento. Desligar limpa o padrão — guia
    /// padrão sem guia interna seria dado que nenhuma tela lê.
    /// </summary>
    public static void MarcarPedeGuiaInterna(EspecialidadeCadastro e, bool pede)
    {
        e.PedeGuiaInterna = pede;
        if (!pede) e.GuiaInternaPadrao = null;
    }

    // ===================== Antes de salvar =====================

    /// <summary>Os nomes repetidos (sem diferenciar caixa nem espaço nas pontas), ou null.</summary>
    public static string? NomesDuplicados(IEnumerable<string?> nomes)
    {
        var dup = nomes
            .GroupBy(n => (n ?? string.Empty).Trim(), StringComparer.OrdinalIgnoreCase)
            .Where(g => !string.IsNullOrWhiteSpace(g.Key) && g.Count() > 1)
            .Select(g => g.Key)
            .ToList();
        return dup.Count > 0 ? string.Join(", ", dup) : null;
    }

    /// <summary>
    /// A recusa do "Salvar configurações": nomes repetidos confundem os cadastros e os
    /// lançamentos. Null = pode gravar.
    /// </summary>
    public static string? ConferirAntesDeSalvar(
        IEnumerable<ConvenioCadastro> convenios,
        IEnumerable<ModalidadeCadastro> modalidades,
        IEnumerable<EspecialidadeCadastro> especialidades,
        IReadOnlyDictionary<TipoCodigo, string?>? codigosTuss = null)
    {
        // A17 (homologação 11/12/2026): o nome em branco é gravado como o da família
        // (NomeGravado) — e virava um segundo "Personalizado" nas listas. Compara o que GRAVA.
        if (NomesDuplicados(convenios.Select(ConvenioCatalogoService.NomeGravado)) is { } c)
            return $"Há convênios com o mesmo nome: {c}. Dê nomes diferentes para não confundir os cadastros.";
        if (NomesDuplicados(modalidades.Select(m => m.Nome)) is { } m)
            return $"Há modalidades com o mesmo nome: {m}. Dê nomes diferentes para não confundir os lançamentos.";
        if (NomesDuplicados(especialidades.Select(e => e.Nome)) is { } e)
            return $"Há especialidades com o mesmo nome: {e}. Dê nomes diferentes para não confundir os lançamentos.";
        if (codigosTuss is not null && CriticaDosTuss(codigosTuss) is { } tuss)
            return tuss;
        return null;
    }

    /// <summary>
    /// A28 (homologação 11/12/2026): "abc" era gravado e 40 dígitos eram cortados em silêncio,
    /// e o lote só conferia se o código estava VAZIO — o "abc" iria em toda guia. O código de
    /// procedimento da TUSS tem 8 números. Em branco continua valendo (o lote avisa).
    /// </summary>
    public static string? CriticaDosTuss(IReadOnlyDictionary<TipoCodigo, string?> codigos)
    {
        var errados = codigos
            .Where(kv => !string.IsNullOrWhiteSpace(kv.Value) && !CodigoTussServe(kv.Value))
            .Select(kv => $"{RotuloTuss(kv.Key)} (\"{kv.Value!.Trim()}\")")
            .ToList();
        return errados.Count == 0
            ? null
            : $"O código TUSS tem 8 números. Corrija: {string.Join(", ", errados)}. Nada foi gravado.";
    }

    public static bool CodigoTussServe(string? codigo)
        => codigo is not null && codigo.Trim() is { Length: 8 } t && t.All(char.IsAsciiDigit);

    private static string RotuloTuss(TipoCodigo tipo)
        => CodigosTussDaTela.FirstOrDefault(t => t.Tipo == tipo).Rotulo ?? tipo.ToString();

    /// <summary>
    /// A cópia campo a campo do convênio (o <c>ParaCadastro</c> do WPF). Serve às duas pontas:
    /// a tela edita uma CÓPIA (não o objeto que o serviço devolveu) e grava outra, com o
    /// registro ANS em branco virando nulo — em branco o lote usa o registro da clínica.
    /// ⚠️ Campo novo em <see cref="ConvenioCadastro"/> entra AQUI (há teste por reflexão).
    /// </summary>
    public static ConvenioCadastro Copia(ConvenioCadastro c) => new()
    {
        Codigo = c.Codigo,
        Nome = c.Nome,
        Familia = c.Familia,
        Ativo = c.Ativo,
        FormatoNumeroGuia = c.FormatoNumeroGuia,
        RegistroAnsOperadora = string.IsNullOrWhiteSpace(c.RegistroAnsOperadora) ? null : c.RegistroAnsOperadora.Trim(),
        GeraGuia = c.GeraGuia,
        FazEletro = c.FazEletro,
        TemSegundoCodigo = c.TemSegundoCodigo,
        FormaSegundoCodigo = c.FormaSegundoCodigo,
        SegundoCodigoDependeApp = c.SegundoCodigoDependeApp,
        DiasSegundoCodigo = c.DiasSegundoCodigo,
        FaturaBsv = c.FaturaBsv,
        InverteDatasBsv = c.InverteDatasBsv,
        EletroNoMesmoDia = c.EletroNoMesmoDia,
        IntervaloAcupunturaDias = c.IntervaloAcupunturaDias,
        IntervaloEletroDias = c.IntervaloEletroDias,
        ValidadeConsultaDias = c.ValidadeConsultaDias,
        CategoriaComApp = c.CategoriaComApp,
        CategoriaSemApp = c.CategoriaSemApp
    };

    public static ModalidadeCadastro Copia(ModalidadeCadastro m) => new()
    {
        Codigo = m.Codigo, Nome = m.Nome, Base = m.Base, Ativo = m.Ativo
    };

    public static EspecialidadeCadastro Copia(EspecialidadeCadastro e) => new()
    {
        Codigo = e.Codigo, Nome = e.Nome, Ativo = e.Ativo,
        PedeGuiaInterna = e.PedeGuiaInterna,
        // Sem guia interna, o padrão não vale; em branco vira nulo ("Escolha a guia").
        GuiaInternaPadrao = e.PedeGuiaInterna && !string.IsNullOrWhiteSpace(e.GuiaInternaPadrao) ? e.GuiaInternaPadrao.Trim() : null,
        AceitaCasal = e.AceitaCasal
    };

    public static ParametroConvenio Copia(ParametroConvenio p) => new()
    {
        Convenio = p.Convenio,
        Nome = p.Nome,
        Ativo = p.Ativo,
        ValidadeConsultaDias = p.ValidadeConsultaDias,
        DiasSegundoCodigo = p.DiasSegundoCodigo,
        CategoriaComApp = p.CategoriaComApp,
        CategoriaSemApp = p.CategoriaSemApp
    };

    // ===================== Prazos (o RegrasFaturamentoViewModel do shell) =====================

    /// <summary>
    /// Lê os três prazos como a tela os digitou. Antecedência do alerta de 0 a 365; recurso de
    /// glosa e prazo de decisão de 1 a 365. Null + erro = recusa. A frase nomeia o PRIMEIRO campo
    /// errado com o rótulo da tela (homologação 11/12/2026, D59: a frase genérica não dizia qual).
    /// </summary>
    public static PrazosDoFaturamento? LerPrazos(string? janela, string? glosa, string? rodada, out string? erro)
    {
        var erroJanela = Faixa(janela, "Alerta de consulta", 0, out var j);
        var erroGlosa = Faixa(glosa, "Recurso de glosa", 1, out var g);
        var erroRodada = Faixa(rodada, "Prazo de decisão", 1, out var r);
        erro = erroJanela ?? erroGlosa ?? erroRodada;
        return erro is null ? new PrazosDoFaturamento(j, g, r) : null;

        static string? Faixa(string? texto, string rotulo, int minimo, out int dias)
            => int.TryParse(texto?.Trim(), out dias) && dias >= minimo && dias <= 365
                ? null
                : $"{rotulo}: informe de {minimo} a 365 dias.";
    }

    // ===================== Prestador: relê e mescla =====================

    /// <summary>
    /// Troca SÓ os códigos TUSS que a tela edita, sobre o prestador que está no banco AGORA.
    /// Os outros campos (Pix, nome fantasia, endereço…) podem ter sido gravados por outra
    /// tela desde que esta abriu, e a tela de TUSS não os conhece: regravá-los com o que ela
    /// leu na abertura apagaria a mudança da outra pessoa.
    /// </summary>
    public static DadosPrestador MesclarTuss(DadosPrestador atual, IReadOnlyDictionary<TipoCodigo, string?> tuss)
    {
        var codigos = new Dictionary<TipoCodigo, string>(atual.CodigosTuss);
        // O da eletro tem o bloco dele (parâmetro próprio): regravá-lo daqui traria de volta um código já apagado.
        foreach (var (tipo, codigo) in tuss.Where(t => t.Key != TipoCodigo.Eletroacupuntura))
            codigos[tipo] = codigo?.Trim() ?? string.Empty;
        atual.CodigosTuss = codigos;
        return atual;
    }

    /// <summary>
    /// Troca SÓ os dados de identificação da clínica (o <c>DadosClinicaViewModel</c>), sobre o
    /// prestador do banco — os códigos TUSS que outra tela gravou ficam intactos.
    /// </summary>
    public static DadosPrestador MesclarDadosDaClinica(DadosPrestador atual, DadosDaClinica d)
    {
        static string? Limpo(string? v) => string.IsNullOrWhiteSpace(v) ? null : v.Trim();
        atual.RazaoSocial = Limpo(d.RazaoSocial);
        atual.NomeFantasia = Limpo(d.NomeFantasia);
        atual.Cnpj = Limpo(d.Cnpj);
        atual.Cnes = Limpo(d.Cnes);
        atual.Endereco = Limpo(d.Endereco);
        atual.Telefone = Limpo(d.Telefone);
        atual.Email = Limpo(d.Email);
        atual.ChavePix = Limpo(d.ChavePix);
        atual.Cidade = Limpo(d.Cidade);
        atual.CodigoNaOperadora = Limpo(d.CodigoNaOperadora);
        atual.RegistroAnsOperadora = Limpo(d.RegistroAnsOperadora);
        return atual;
    }

    /// <summary>
    /// O Salvar dos códigos TUSS: RELÊ o prestador e mescla (<see cref="MesclarTuss"/>). É o
    /// caminho que a verificação do Windows prova ("Salvar catálogo TISS preserva Pix
    /// atualizado em outro acesso").
    /// </summary>
    public static async Task SalvarCodigosTussAsync(this ParametrosService parametros,
        IReadOnlyDictionary<TipoCodigo, string?> tuss, CancellationToken ct = default)
    {
        var atual = await parametros.ObterPrestadorAsync(ct);
        await parametros.SalvarPrestadorAsync(MesclarTuss(atual, tuss), ct);
    }

    /// <summary>
    /// A crítica do CNPJ da clínica (dez/2026, homologação: "abc" era aceito e salvo). Ele sai
    /// no XML TISS (<c>cnpjContratado</c>, 14 dígitos no XSD), nas guias, nos recibos e nos
    /// documentos. Vale com ou sem máscara (00.000.000/0000-00); em branco não é criticado aqui —
    /// a falta é apontada na geração do lote. Nulo = serve.
    /// </summary>
    public static string? CriticarCnpj(string? cnpj)
    {
        if (string.IsNullOrWhiteSpace(cnpj)) return null;
        var semMascara = new string(cnpj.Where(c => c is not ('.' or '/' or '-' or ' ')).ToArray());
        if (semMascara.Length != 14 || !semMascara.All(char.IsAsciiDigit))
            return "O CNPJ precisa ter 14 números (com ou sem pontos, barra e traço).";
        // D22 (homologação 11/12/2026): "00000000000000" passava — só o tamanho era conferido.
        // Os dois últimos números são dígitos verificadores; 14 números iguais nunca são CNPJ.
        return semMascara.Distinct().Count() > 1 && DigitosDoCnpjConferem(semMascara)
            ? null
            : "O CNPJ não confere: os dois últimos números (dígitos verificadores) não batem com os outros. Confira no cartão do CNPJ.";
    }

    /// <summary>O cálculo oficial dos dois dígitos verificadores do CNPJ (módulo 11, pesos 5..2 e 9..2).</summary>
    private static bool DigitosDoCnpjConferem(string cnpj14)
    {
        static int Digito(string numeros, int quantos)
        {
            var soma = 0;
            var peso = quantos - 7; // 12 → 5, 13 → 6
            for (var i = 0; i < quantos; i++)
            {
                soma += (numeros[i] - '0') * peso;
                peso = peso == 2 ? 9 : peso - 1;
            }
            var resto = soma % 11;
            return resto < 2 ? 0 : 11 - resto;
        }
        return Digito(cnpj14, 12) == cnpj14[12] - '0' && Digito(cnpj14, 13) == cnpj14[13] - '0';
    }

    /// <summary>
    /// O e-mail da clínica (D22, homologação 11/12/2026: "nao-e-email" era salvo). Sai nos recibos
    /// e documentos. Em branco serve; preenchido, precisa de algo@dominio.algo, sem espaços.
    /// </summary>
    public static string? CriticarEmail(string? email)
    {
        if (string.IsNullOrWhiteSpace(email)) return null;
        var e = email.Trim();
        var arroba = e.IndexOf('@');
        var ponto = e.LastIndexOf('.');
        return arroba > 0 && arroba == e.LastIndexOf('@') && ponto > arroba + 1 && ponto < e.Length - 1 && !e.Any(char.IsWhiteSpace)
            ? null
            : "O e-mail da clínica não parece um e-mail (exemplo: contato@clinica.com.br).";
    }

    /// <summary>O Salvar dos dados da clínica: relê o prestador e mescla, preservando os TUSS.</summary>
    public static async Task SalvarDadosDaClinicaAsync(this ParametrosService parametros,
        DadosDaClinica dados, CancellationToken ct = default, DadosDaClinica? comoAbriu = null)
    {
        var atual = await parametros.ObterPrestadorAsync(ct);
        var banco = DadosDaClinica.De(atual);
        if (comoAbriu is not null)
            dados = SoOQueEstaAbaMudou(dados, comoAbriu, banco);
        if (CriticarAoSalvar(dados, banco) is { } recusa)
            throw new InvalidOperationException(recusa);
        await parametros.SalvarPrestadorAsync(MesclarDadosDaClinica(atual, dados), ct);
    }

    public const string DadosMudaramEmOutraAba =
        "Outra aba (ou outra pessoa) mudou {0} depois que você abriu esta tela. Nada foi gravado. "
        + "Recarregue a página para ver o valor atual e refaça a sua mudança.";

    /// <summary>
    /// Dez/2026 (G4-A1): a aba aberta antes gravava o formulário INTEIRO e apagava o e-mail que
    /// a outra tinha acabado de salvar. Agora cada campo que ESTA aba não mexeu fica com o
    /// valor do banco; campo mexido aqui E lá, com valores diferentes, é recusado.
    /// </summary>
    public static DadosDaClinica SoOQueEstaAbaMudou(DadosDaClinica tela, DadosDaClinica comoAbriu, DadosDaClinica banco)
    {
        var conflitos = new List<string>();
        string? Um(string? t, string? a, string? b, string rotulo)
        {
            static string N(string? v) => string.IsNullOrWhiteSpace(v) ? string.Empty : v.Trim();
            if (N(t) == N(a)) return b;                       // esta aba não mexeu: fica o do banco
            if (N(b) != N(a) && N(b) != N(t)) conflitos.Add(rotulo);
            return t;
        }
        var r = new DadosDaClinica(
            Um(tela.RazaoSocial, comoAbriu.RazaoSocial, banco.RazaoSocial, "a razão social"),
            Um(tela.NomeFantasia, comoAbriu.NomeFantasia, banco.NomeFantasia, "o nome fantasia"),
            Um(tela.Cnpj, comoAbriu.Cnpj, banco.Cnpj, "o CNPJ"),
            Um(tela.Cnes, comoAbriu.Cnes, banco.Cnes, "o CNES"),
            Um(tela.Endereco, comoAbriu.Endereco, banco.Endereco, "o endereço"),
            Um(tela.Telefone, comoAbriu.Telefone, banco.Telefone, "o telefone"),
            Um(tela.Email, comoAbriu.Email, banco.Email, "o e-mail"),
            Um(tela.ChavePix, comoAbriu.ChavePix, banco.ChavePix, "a chave Pix"),
            Um(tela.Cidade, comoAbriu.Cidade, banco.Cidade, "a cidade"),
            Um(tela.CodigoNaOperadora, comoAbriu.CodigoNaOperadora, banco.CodigoNaOperadora, "o código na operadora"),
            Um(tela.RegistroAnsOperadora, comoAbriu.RegistroAnsOperadora, banco.RegistroAnsOperadora, "o registro ANS"));
        if (conflitos.Count > 0)
            throw new InvalidOperationException(string.Format(DadosMudaramEmOutraAba, string.Join(", ", conflitos)));
        return r;
    }

    /// <summary>
    /// Dez/2026 (G1-A3/G1-A4): razão social não se apaga (vai nos documentos e recibos) e o
    /// telefone, quando muda, tem DDD + número. Só o que MUDOU é conferido: dado antigo fora do
    /// padrão não impede a clínica de salvar outro campo.
    /// </summary>
    /// <summary>
    /// Reteste da Rodada 2 (HML, 12/12/2026): a crítica do CNPJ rodava ANTES de tudo e sobre o
    /// valor inteiro, então um CNPJ antigo fora do padrão (gravado antes do D22) travava o Salvar
    /// de qualquer outro campo e escondia o aviso da razão social em branco (G1-A3). Agora vale a
    /// mesma regra de <see cref="CriticarObrigatorios"/>: primeiro o obrigatório, depois CNPJ e
    /// e-mail só quando MUDARAM. Quem digita um CNPJ novo errado continua recusado.
    /// </summary>
    public static string? CriticarAoSalvar(DadosDaClinica novo, DadosDaClinica banco)
    {
        static string N(string? v) => v?.Trim() ?? string.Empty;
        return CriticarObrigatorios(novo, banco)
            ?? (N(novo.Cnpj) != N(banco.Cnpj) ? CriticarCnpj(novo.Cnpj) : null)
            ?? (N(novo.Email) != N(banco.Email) ? CriticarEmail(novo.Email) : null);
    }

    public static string? CriticarObrigatorios(DadosDaClinica novo, DadosDaClinica banco)
    {
        if (string.IsNullOrWhiteSpace(novo.RazaoSocial) && !string.IsNullOrWhiteSpace(banco.RazaoSocial))
            return "Informe a razão social: ela vai nos documentos, recibos e na guia TISS.";
        var tel = novo.Telefone?.Trim() ?? string.Empty;
        if (tel.Length > 0 && tel != (banco.Telefone?.Trim() ?? string.Empty))
        {
            var digitos = new string(tel.Where(char.IsAsciiDigit).ToArray());
            if (digitos.StartsWith("55") && digitos.Length is 12 or 13) digitos = digitos[2..];
            if (digitos.Length is not (10 or 11) || tel.Any(char.IsLetter))
                return "Telefone com DDD e número, só dígitos (ex.: 22 2772-0000 ou 22 99999-0000). Corrija ou deixe em branco.";
        }
        return null;
    }

    /// <summary>Os códigos TUSS que a tela mostra, na ordem dela — um por <see cref="TipoCodigo"/>.</summary>
    public static IReadOnlyList<(TipoCodigo Tipo, string Rotulo)> CodigosTussDaTela { get; } =
    [
        (TipoCodigo.Acupuntura, "Acupuntura"),
        (TipoCodigo.Eletroacupuntura, "Eletroacupuntura"),
        (TipoCodigo.Bsv, "BSV"),
        (TipoCodigo.Consulta, "Consulta"),
        (TipoCodigo.ConsultaEspecialidade, "Consulta especialidade"),
        (TipoCodigo.Preventivo, "Preventivo (coleta)")
    ];
}

/// <summary>Os três prazos globais do faturamento, já validados.</summary>
public sealed record PrazosDoFaturamento(int JanelaAlertaConsultaDias, int PrazoRecursoGlosaDias, int IntervaloRodadaPendenciasDias);

/// <summary>Os campos de identificação da clínica que a aba "Clínica / prestador" edita.</summary>
public sealed record DadosDaClinica(
    string? RazaoSocial, string? NomeFantasia, string? Cnpj, string? Cnes, string? Endereco,
    string? Telefone, string? Email, string? ChavePix, string? Cidade,
    string? CodigoNaOperadora, string? RegistroAnsOperadora)
{
    public static DadosDaClinica De(DadosPrestador d) => new(
        d.RazaoSocial, d.NomeFantasia, d.Cnpj, d.Cnes, d.Endereco, d.Telefone, d.Email,
        d.ChavePix, d.Cidade, d.CodigoNaOperadora, d.RegistroAnsOperadora);
}

using Clinica.Application.Modelos;
using Clinica.Domain.Entities;
using Clinica.Application.Formatacao;

namespace Clinica.Application.Servicos;

/// <summary>Qual dos três arquivos a pessoa escolheu — cada um mostra blocos diferentes.</summary>
public enum ModoDaImportacao
{
    /// <summary>Nenhum arquivo escolhido ainda.</summary>
    Nenhum,
    /// <summary>Um CSV avulso de pacientes, de qualquer sistema: o passo 2 pergunta cada coluna.</summary>
    Csv,
    /// <summary>O ZIP do Smart Clinic: colunas do formato conhecido, só os convênios a decidir.</summary>
    Pacote,
    /// <summary>O ZIP DE ARQUIVOS (receitas, laudos): sem coluna nem convênio — o passo 2 some.</summary>
    Anexos
}

/// <summary>Um convênio cadastrado aqui, como opção da lista (o primeiro é "definir depois").</summary>
public sealed record OpcaoDeConvenioImportado(string Rotulo, ConvenioCadastro Cadastro);

/// <summary>Um nome de convênio COMO ESTÁ NO ARQUIVO e quantas linhas o trazem.</summary>
public sealed record ConvenioDoArquivo(string Texto, int Linhas)
{
    public string LinhasTexto => Linhas == 1 ? "1 linha" : $"{Linhas} linhas";
}

/// <summary>Uma linha da conferência, já com o sinal (✓/✗) ou o recuo do motivo.</summary>
public sealed record LinhaDeConferencia(string Texto, bool Completo, bool EhMotivo);

/// <summary>A conferência depois de importar: o título que diz se fechou, e as linhas.</summary>
public sealed record ConferenciaNaTela(string Titulo, bool Fechou, IReadOnlyList<LinhaDeConferencia> Linhas);

/// <summary>O que a prévia do ZIP de arquivos mostra: o resumo em linhas, a frase, os avisos e o botão.</summary>
public sealed record PreviaDosAnexosNaTela(
    IReadOnlyList<string> Resumo, string ResumoPrevia, string? Avisos, string RotuloImportar, bool TemTrabalho);

/// <summary>
/// O que a tela "Importar pacientes" do Gerente AFIRMA (out/2026, etapa 6 — a tela saiu do WPF
/// para o Blazor). Era o <c>ImportacaoPacientesViewModel</c>: os rótulos únicos das colunas, a
/// sugestão do mapeamento e dos convênios, a ordem da prévia, as frases do resumo, do botão,
/// da confirmação e do resultado, e a conferência. Nada aqui lê o banco nem o disco — a tela
/// lê o arquivo pelo hospedeiro e chama os MESMOS serviços da importação
/// (<see cref="ImportacaoPacientesService"/>, <see cref="ImportacaoSmartClinicService"/>,
/// <see cref="ImportacaoAnexosSmartClinicService"/>).
///
/// A regra que a tela realiza é a dos serviços: ficha que já existe é COMPLETADA, nunca
/// sobrescrita; o mesmo arquivo importado duas vezes não duplica ninguém; e nada é gravado
/// antes de a direção ler a prévia linha a linha.
/// </summary>
public static class ImportacaoDePacientesNaTela
{
    /// <summary>A opção "esta coluna não entra" da lista de colunas.</summary>
    public const string NaoImportar = "(não importar)";

    /// <summary>
    /// A primeira opção de convênio: o padrão de quem não sabe. A ficha entra "a definir" e o
    /// sistema acusa no próximo agendamento/atendimento — a decisão acontece com o paciente na
    /// frente, ficha a ficha, e não 2.021 vezes antes de importar.
    /// </summary>
    public const string DefinirDepois = "(definir depois — o sistema avisa no próximo atendimento)";

    /// <summary>Teto das linhas "Não entra" listadas no resumo do ZIP de arquivos: trezentas
    /// linhas iguais escondem as três que importam.</summary>
    public const int TetoDeLinhasDeFora = 60;

    // ============================================================ passo 1 — o arquivo

    /// <summary>
    /// Um rótulo ÚNICO por coluna, na ordem dela: coluna sem nome vira "(coluna N)" — o Excel
    /// exporta cabeçalho vazio no fim — e nome repetido ganha " (2)", " (3)"… Sem isso, duas
    /// colunas "Telefone" virariam uma só na lista, e a segunda ficaria inalcançável.
    /// </summary>
    public static IReadOnlyList<string> RotulosUnicos(IReadOnlyList<string> colunas)
    {
        var vistos = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var saida = new string[colunas.Count];
        for (var i = 0; i < colunas.Count; i++)
        {
            var nome = string.IsNullOrWhiteSpace(colunas[i]) ? $"(coluna {i + 1})" : colunas[i];
            var vezes = vistos.TryGetValue(nome, out var n) ? n + 1 : 1;
            vistos[nome] = vezes;
            saida[i] = vezes == 1 ? nome : $"{nome} ({vezes})";
        }
        return saida;
    }

    /// <summary>A frase de um ZIP que não abre (dez/2026, G8-A1): era a do .NET, em inglês.</summary>
    public const string ZipInvalido =
        "Este arquivo não é um ZIP válido (pode estar corrompido ou incompleto). Baixe de novo do Smart Clinic.";

    /// <summary>
    /// O que dizer quando o arquivo escolhido não se lê. As recusas da casa (<see cref="ArgumentException"/>
    /// do pacote: "Falta o arquivo pacientes.csv") já são frases em português e passam; o ZIP quebrado
    /// vira <see cref="ZipInvalido"/>; qualquer outra coisa, uma frase sem o texto técnico.
    /// </summary>
    public static string FraseDoArquivoIlegivel(string fraseDoErro, Exception ex) => ex switch
    {
        System.IO.InvalidDataException => ZipInvalido,
        ArgumentException => $"{fraseDoErro}: {ex.Message}",
        _ => $"{fraseDoErro}. Confira se escolheu o arquivo certo e tente de novo."
    };

    /// <summary>
    /// O botão do CSV recusa o que claramente não é texto (dez/2026, G8-D1/G6-D2): um ZIP (começa
    /// com "PK") ou bytes nulos. Antes ele lia como texto e mostrava colunas de lixo. Nulo = pode ler.
    /// </summary>
    /// <summary>
    /// G6-D1 (rodada 2, dez/2026): arquivo de 0 bytes, em QUALQUER dos três botões, é recusado com
    /// o nome dele — antes não acontecia nada na tela, e a pessoa não sabia se tinha escolhido.
    /// </summary>
    public static string? RecusaDoArquivoVazio(string? nome, byte[] conteudo)
        => conteudo.Length == 0
            ? $"O arquivo \"{(string.IsNullOrWhiteSpace(nome) ? "escolhido" : nome)}\" está vazio (0 bytes). Escolha outro arquivo."
            : null;

    public static string? RecusaDoCsv(byte[] conteudo)
    {
        if (conteudo.Length == 0) return "O arquivo está vazio.";
        if (conteudo.Length >= 4 && conteudo[0] == (byte)'P' && conteudo[1] == (byte)'K' && conteudo[2] == 3 && conteudo[3] == 4)
            return "Isto é um ZIP, não um CSV: use o botão \"Escolher o pacote (ZIP) do Smart Clinic…\".";
        var olhar = Math.Min(conteudo.Length, 4096);
        for (var i = 0; i < olhar; i++)
            if (conteudo[i] == 0) return "Isto não parece um CSV (é um arquivo binário). Salve a planilha como CSV e escolha de novo.";
        return null;
    }

    /// <summary>A linha que descreve o CSV lido: linhas, colunas, separador e codificação.</summary>
    public static string InfoDoCsv(TabelaImportada tabela)
        => $"{Plural.Contar(tabela.Linhas.Count, "linha", "linhas")} · {Plural.Contar(tabela.Colunas.Count, "coluna", "colunas")} · "
           + $"separador: {tabela.SeparadorRotulo} · codificação: {tabela.Codificacao}";

    /// <summary>A linha que descreve o ZIP do Smart Clinic: arquivos, pacientes, prontuário e agenda.</summary>
    public static string InfoDoPacote(PacoteSmartClinic pacote)
    {
        var pacientes = pacote.Tabela(PacoteSmartClinic.Pacientes)?.Linhas.Count ?? 0;
        var prontuario = PacoteSmartClinic.ArquivosDeProntuario.Where(pacote.Tem)
            .Sum(a => pacote.Tabela(a)!.Linhas.Count);
        return $"{Plural.Contar(pacote.Arquivos.Count, "arquivo", "arquivos")} · {Plural.Contar(pacientes, "paciente", "pacientes")} · "
               + $"{Plural.Contar(prontuario, "registro", "registros")} de prontuário · "
               + $"{Plural.Contar(pacote.Tabela(PacoteSmartClinic.Agenda)?.Linhas.Count ?? 0, "horário", "horários")} na agenda antiga"
               + (pacote.Ignorados.Count > 0 ? $" · {Plural.Contar(pacote.Ignorados.Count, "arquivo ignorado", "arquivos ignorados")}" : "");
    }

    /// <summary>A linha que descreve o ZIP de arquivos: quantos, o índice, o tamanho e os órfãos.</summary>
    public static string InfoDosAnexos(PacoteAnexosSmartClinic pacote)
        => $"{Plural.Contar(pacote.Arquivos, "arquivo", "arquivos")} · {Plural.Contar(pacote.Relacao.Linhas.Count, "linha", "linhas")} no índice · "
           + $"{pacote.BytesTotais / (1024 * 1024)} MB"
           + (pacote.SemLinhaNoIndice.Count > 0 ? $" · {pacote.SemLinhaNoIndice.Count} sem linha no índice" : "");

    // ============================================================ passo 2 — colunas

    /// <summary>
    /// A sugestão inicial: para cada campo da ficha, o rótulo da coluna que o
    /// <see cref="SugestorDeMapeamento"/> achou — ou <see cref="NaoImportar"/>.
    /// </summary>
    public static IReadOnlyDictionary<CampoImportacao, string> SugestaoDeColunas(
        TabelaImportada tabela, IReadOnlyList<string> rotulos)
    {
        var sugestao = SugestorDeMapeamento.Sugerir(tabela.Colunas);
        var saida = new Dictionary<CampoImportacao, string>();
        foreach (var campo in CamposImportacao.Todos)
            saida[campo] = sugestao.ColunaDe(campo) is { } i && i < rotulos.Count ? rotulos[i] : NaoImportar;
        return saida;
    }

    /// <summary>O mapeamento a partir do que a pessoa escolheu em cada campo (rótulo da coluna).</summary>
    public static MapeamentoImportacao Mapeamento(
        IReadOnlyDictionary<CampoImportacao, string> escolhas, IReadOnlyList<string> rotulos)
    {
        var mapa = new MapeamentoImportacao();
        foreach (var (campo, coluna) in escolhas)
        {
            if (coluna == NaoImportar) continue;
            var i = IndiceDe(rotulos, coluna);
            if (i >= 0) mapa.Definir(campo, i);
        }
        return mapa;
    }

    private static int IndiceDe(IReadOnlyList<string> rotulos, string rotulo)
    {
        for (var i = 0; i < rotulos.Count; i++)
            if (rotulos[i] == rotulo) return i;
        return -1;
    }

    /// <summary>O campo que tem de estar mapeado (linha sem nome não entra).</summary>
    public static bool Obrigatorio(CampoImportacao campo) => campo == CampoImportacao.Nome;

    // ============================================================ passo 2 — convênios

    /// <summary>O catálogo que vira opção: só os ATIVOS, por nome.</summary>
    public static IReadOnlyList<ConvenioCadastro> CatalogoAtivo(IEnumerable<ConvenioCadastro> catalogo)
        => catalogo.Where(c => c.Ativo).OrderBy(c => c.Nome, StringComparer.CurrentCultureIgnoreCase).ToList();

    /// <summary>
    /// As opções da lista de convênio: "definir depois" PRIMEIRO (o padrão de quem não sabe) e
    /// depois o catálogo ativo — sem a linha "a definir" do catálogo, que é a mesma coisa da
    /// primeira opção e apareceria duas vezes.
    /// </summary>
    public static IReadOnlyList<OpcaoDeConvenioImportado> OpcoesDeConvenio(IReadOnlyList<ConvenioCadastro> catalogoAtivo)
    {
        var opcoes = new List<OpcaoDeConvenioImportado> { new(DefinirDepois, ConvenioCadastro.ADefinir()) };
        foreach (var c in catalogoAtivo.Where(c =>
                     !string.Equals(c.Codigo, ConvenioCadastro.CodigoADefinir, StringComparison.OrdinalIgnoreCase)))
            opcoes.Add(new OpcaoDeConvenioImportado(c.Nome, c));
        return opcoes;
    }

    /// <summary>
    /// Os textos de convênio do arquivo, cada um com quantas linhas o trazem. Sem a coluna de
    /// convênio mapeada, a lista é UMA linha — "(em branco)", com todas as linhas — para a
    /// direção ainda decidir para onde vai quem não tem convênio no arquivo.
    /// </summary>
    public static IReadOnlyList<ConvenioDoArquivo> ConveniosAMapear(TabelaImportada tabela, MapeamentoImportacao mapa)
    {
        var col = mapa.ColunaDe(CampoImportacao.Convenio);
        if (col is null) return [new ConvenioDoArquivo(ImportacaoPacientesService.ConvenioEmBranco, tabela.Linhas.Count)];

        var textos = ImportacaoPacientesService.ConveniosDoArquivo(tabela, mapa);
        var contagem = tabela.Linhas
            .GroupBy(l => ImportacaoPacientesService.ChaveConvenio(col.Value < l.Length ? l[col.Value] : null),
                StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.Count(), StringComparer.OrdinalIgnoreCase);
        return textos.Select(t => new ConvenioDoArquivo(t, contagem.TryGetValue(t, out var n) ? n : 0)).ToList();
    }

    /// <summary>
    /// A sugestão pelo NOME: o índice da opção cujo nome normalizado é igual ao texto, contém
    /// ou está contido nele; sem nada parecido, a primeira ("definir depois"). Nunca um
    /// índice numa lista vazia.
    /// </summary>
    public static int SugerirConvenio(string texto, IReadOnlyList<OpcaoDeConvenioImportado> opcoes)
    {
        if (opcoes.Count == 0) return 0;
        var alvo = SugestorDeMapeamento.Normalizar(texto);
        if (alvo.Length == 0) return 0;
        for (var i = 1; i < opcoes.Count; i++)
        {
            var n = SugestorDeMapeamento.Normalizar(opcoes[i].Rotulo);
            if (n.Length == 0) continue;
            if (n == alvo || n.Contains(alvo) || alvo.Contains(n)) return i;
        }
        return 0;
    }

    /// <summary>Texto do arquivo → convênio daqui, pelo índice escolhido em cada linha.</summary>
    public static Dictionary<string, ConvenioCadastro> ConveniosEscolhidos(
        IEnumerable<(string Texto, int Indice)> escolhas, IReadOnlyList<OpcaoDeConvenioImportado> opcoes)
    {
        var saida = new Dictionary<string, ConvenioCadastro>(StringComparer.OrdinalIgnoreCase);
        foreach (var (texto, indice) in escolhas)
            if (indice >= 0 && indice < opcoes.Count) saida[texto] = opcoes[indice].Cadastro;
        return saida;
    }

    // ============================================================ passo 3 — prévia

    /// <summary>Quem pede ação sobe: problema e aviso primeiro, depois o que entra liso.</summary>
    public static IReadOnlyList<LinhaPrevia> LinhasEmOrdem(PreviaImportacao previa)
        => previa.Linhas
            .OrderByDescending(l => l.EhProblema)
            .ThenByDescending(l => l.TemAvisos)
            .ThenBy(l => l.Numero)
            .ToList();

    /// <summary>
    /// Teto de linhas DESENHADAS na tabela da prévia (dez/2026, G6-B1). Com 5.000 linhas a tela
    /// desenhava 5.000 linhas de tabela de uma vez e a conexão com a gestão caía antes de
    /// terminar. O resumo de cima continua contando TODAS; a tabela mostra primeiro as que não
    /// entram e as com aviso (a ordem de <see cref="LinhasEmOrdem"/>), que são as que pedem olho.
    /// </summary>
    public const int TetoDaTabelaDaPrevia = 300;

    /// <summary>As linhas que a tabela desenha e, quando cortou, a frase que diz quantas ficaram de fora.</summary>
    public static (IReadOnlyList<LinhaPrevia> Linhas, string? Nota) LinhasParaMostrar(
        PreviaImportacao previa, int teto = TetoDaTabelaDaPrevia)
    {
        var todas = LinhasEmOrdem(previa);
        if (todas.Count <= teto) return (todas, null);
        var mostradas = todas.Take(teto).ToList();
        var pt = System.Globalization.CultureInfo.GetCultureInfo("pt-BR");
        return (mostradas,
            $"Arquivo grande: a tabela mostra {teto.ToString("N0", pt)} de {todas.Count.ToString("N0", pt)} linhas "
            + "(primeiro as que não entram e as com aviso). O resumo acima conta todas, e Importar leva todas.");
    }

    /// <summary>O tom do selo de cada destino (a cor diz o que acontece com a linha).</summary>
    public static string TomDoDestino(DestinoLinha destino) => destino switch
    {
        DestinoLinha.Criar => "sucesso",
        DestinoLinha.Completar => "info",
        DestinoLinha.JaImportada => "aviso",
        _ => "perigo"
    };

    /// <summary>A frase de cima da prévia: quantas novas, a completar, já importadas, de fora e com aviso.</summary>
    public static string ResumoDaPrevia(PreviaImportacao previa)
        => $"{Plural.Contar(previa.Criar, "ficha nova", "fichas novas")} · {Plural.Contar(previa.Completar, "já cadastrada", "já cadastradas")} a completar · "
           + $"{Plural.Contar(previa.JaImportadas, "já importada", "já importadas")} · {Plural.Contar(previa.Problemas, "linha que não entra", "linhas que não entram")}"
           + (previa.ComAviso > 0 ? $" · {previa.ComAviso} com aviso" : "");

    /// <summary>Os avisos gerais (da carteira e do pacote), um por linha; nulo quando não há.</summary>
    public static string? AvisosGerais(PreviaImportacao previa, PreviaSmartClinic? pacote)
    {
        var avisos = previa.AvisosGerais.Concat(pacote?.Avisos ?? []).ToList();
        return avisos.Count == 0 ? null : string.Join("\n", avisos);
    }

    /// <summary>Há o que gravar? No modo pacote, o prontuário e a agenda contam também.</summary>
    public static bool TemTrabalho(PreviaImportacao previa, PreviaSmartClinic? pacote)
        => pacote?.TemTrabalho ?? previa.TemTrabalho;

    /// <summary>O botão diz o tamanho do lote ANTES do clique (parcela 69).</summary>
    public static string RotuloImportar(PreviaImportacao previa, PreviaSmartClinic? pacote)
    {
        if (!TemTrabalho(previa, pacote)) return "Nada a importar";
        var fichas = previa.Criar + previa.Completar;
        return pacote is null
            ? $"Importar {Plural.Contar(fichas, "ficha", "fichas")}"
            : $"Importar o pacote ({Plural.Contar(fichas, "ficha", "fichas")} · {Plural.Contar(pacote.EvolucoesNovas, "registro", "registros")} · {Plural.Contar(pacote.Agenda.FuturosNovos, "horário", "horários")})";
    }

    /// <summary>O resumo do pacote em linhas legíveis — uma por assunto, com os números.</summary>
    public static IReadOnlyList<string> ResumoDoPacote(PreviaSmartClinic p)
    {
        var linhas = new List<string>();
        foreach (var a in p.Prontuario)
            linhas.Add($"{a.Rotulo}: {Plural.Contar(a.Registros, "registro", "registros")} de {Plural.Contar(a.Pacientes, "paciente", "pacientes")} — {Plural.Contar(a.Novos, "entra", "entram")}"
                       + (a.JaImportados > 0 ? $", {Plural.Contar(a.JaImportados, "já importado", "já importados")}" : "")
                       + (a.SemPaciente > 0 ? $", {a.SemPaciente} de paciente que não está no pacote" : "")
                       + (a.Vazios > 0 ? $", {Plural.Contar(a.Vazios, "vazio", "vazios")}" : "") + ".");
        linhas.Add($"Agenda antiga: {Plural.Contar(p.Agenda.Futuros, "horário de hoje em diante vira", "horários de hoje em diante viram")} horário aqui ({Plural.Contar(p.Agenda.FuturosNovos, "novo", "novos")}"
                   + (p.Agenda.FuturosJaImportados > 0 ? $", {Plural.Contar(p.Agenda.FuturosJaImportados, "já importado", "já importados")}" : "") + "); "
                   + $"{Plural.Contar(p.Agenda.Passados, "visita passada", "visitas passadas")} de {Plural.Contar(p.Agenda.PacientesComHistorico, "paciente", "pacientes")} {Plural.Palavra(p.Agenda.Passados, "fica", "ficam")} como histórico nas observações da ficha.");
        if (p.AutoresReconhecidos.Count > 0)
            linhas.Add($"Autores do prontuário reconhecidos na Equipe: {string.Join(", ", p.AutoresReconhecidos)}.");
        if (p.Agenda.ProfissionaisReconhecidos.Count > 0)
            linhas.Add($"Profissionais da agenda reconhecidos na Equipe: {string.Join(", ", p.Agenda.ProfissionaisReconhecidos)}.");
        linhas.Add("Dados sem campo aqui (e-mail, RG, profissão, nome dos pais…) vão para as observações de cada ficha, com rótulo. "
                   + "Login e senha do sistema antigo não entram.");
        return linhas;
    }

    /// <summary>
    /// A prévia do ZIP de arquivos: uma linha por assunto, e as linhas de fora uma a uma (até
    /// <see cref="TetoDeLinhasDeFora"/>), com a frase, os avisos e o rótulo do botão.
    /// </summary>
    public static PreviaDosAnexosNaTela PreviaDosAnexos(PreviaAnexosSmartClinic previa)
    {
        var resumo = new List<string>
        {
            $"Arquivos da ficha: {Plural.Contar(previa.Novos, "entra", "entram")} em {Plural.Contar(previa.PacientesQueRecebem, "ficha", "fichas")} "
            + $"({previa.BytesNovos / (1024 * 1024)} MB)"
            + (previa.JaImportados > 0 ? $" · {Plural.Contar(previa.JaImportados, "já importado", "já importados")}" : "")
            + (previa.SemPaciente > 0 ? $" · {previa.SemPaciente} sem ficha" : "")
            + (previa.SemArquivo > 0 ? $" · {previa.SemArquivo} sem o arquivo no ZIP" : "")
            + (previa.Invalidos > 0 ? $" · {Plural.Contar(previa.Invalidos, "inválido", "inválidos")}" : "") + "."
        };
        foreach (var l in previa.Linhas.Where(l => l.EhProblema).Take(TetoDeLinhasDeFora))
            resumo.Add($"  • Não entra — linha {l.Numero}, {l.Paciente}, {l.Titulo}: {l.Detalhe}");
        if (previa.Problemas > TetoDeLinhasDeFora)
            resumo.Add($"  • … e mais {Plural.Contar(previa.Problemas - TetoDeLinhasDeFora, "linha", "linhas")} de fora.");
        resumo.Add("Cada arquivo entra em \"Exames e anexos\" da ficha do paciente, com a data do documento e a procedência escrita.");

        return new PreviaDosAnexosNaTela(
            resumo,
            $"{Plural.Contar(previa.Novos, "arquivo entra", "arquivos entram")} · {Plural.Contar(previa.JaImportados, "já importado", "já importados")} · {Plural.Contar(previa.Problemas, "linha que não entra", "linhas que não entram")}",
            previa.Avisos.Count == 0 ? null : string.Join("\n", previa.Avisos),
            previa.TemTrabalho ? $"Importar {Plural.Contar(previa.Novos, "arquivo", "arquivos")}" : "Nada a importar",
            previa.TemTrabalho);
    }

    // ============================================================ importar

    /// <summary>A pergunta antes de gravar a carteira (e o pacote): o tamanho do lote e o que não se desfaz.</summary>
    public static string ConfirmacaoDaImportacao(PreviaImportacao previa, PreviaSmartClinic? pacote)
    {
        var extra = pacote is null
            ? ""
            : $" Do prontuário antigo {Plural.Palavra(pacote.EvolucoesNovas, "entra", "entram")} {Plural.Contar(pacote.EvolucoesNovas, "registro", "registros")}, e "
              + $"{Plural.Contar(pacote.Agenda.FuturosNovos, "horário futuro", "horários futuros")} da agenda antiga.";
        return $"A importação cria {Plural.Contar(previa.Criar, "ficha nova", "fichas novas")} e completa "
               + $"{Plural.Contar(previa.Completar, "já cadastrada", "já cadastradas")}. "
               + $"{Plural.Contar(previa.Problemas, "linha com problema fica", "linhas com problema ficam")} de fora.{extra}\n\n"
               + "Não há desfazer em lote: ficha importada por engano se remove uma a uma, pela ficha; registro "
               + "clínico importado não se apaga (cancela-se com motivo, como qualquer outro). Continuar?";
    }

    /// <summary>A pergunta antes de gravar o ZIP de arquivos.</summary>
    public static string ConfirmacaoDosAnexos(PreviaAnexosSmartClinic previa)
        => $"{Plural.Palavra(previa.Novos, "Vai entrar", "Vão entrar")} {Plural.Contar(previa.Novos, "arquivo", "arquivos")} em {Plural.Contar(previa.PacientesQueRecebem, "ficha", "fichas")}, como arquivos da ficha "
           + $"(registro clínico). {Plural.Contar(previa.Problemas, "linha com problema fica", "linhas com problema ficam")} de fora.\n\n"
           + "Não há desfazer em lote: arquivo importado por engano se cancela um a um, com motivo, "
           + "pela ficha. Continuar?";

    /// <summary>
    /// A mensagem depois de gravar o CSV avulso. Meio sucesso não é sucesso (parcela 68): com
    /// erro, <c>TeveErro</c> é verdadeiro e a tela pinta com a cor de aviso.
    /// </summary>
    public static (string Texto, bool TeveErro) ResultadoDoCsv(ResultadoImportacao r)
    {
        var texto = $"Importação concluída: {Plural.Contar(r.Criados, "ficha nova", "fichas novas")}, "
                    + $"{Plural.Contar(r.Completados, "completada", "completadas")}, {Plural.Contar(r.Pulados, "já existente", "já existentes")}.";
        if (r.TeveErro)
            texto += $"\n{Plural.Contar(r.Erros.Count, "linha não gravou", "linhas não gravaram")}:\n" + string.Join("\n", r.Erros.Take(20))
                     + (r.Erros.Count > 20 ? "\n…" : "");
        return (texto, r.TeveErro);
    }

    /// <summary>A mensagem depois de gravar o pacote: fichas, prontuário, agenda, erros e revínculos.</summary>
    public static (string Texto, bool TeveErro) ResultadoDoPacote(ResultadoSmartClinic r)
    {
        var texto = $"Importação concluída: {Plural.Contar(r.Pacientes.Criados, "ficha nova", "fichas novas")}, "
                    + $"{Plural.Contar(r.Pacientes.Completados, "completada", "completadas")}, {Plural.Contar(r.Pacientes.Pulados, "já existente", "já existentes")} · {Plural.Contar(r.EvolucoesCriadas, "registro", "registros")} de "
                    + $"prontuário ({Plural.Contar(r.EvolucoesPuladas, "já importado", "já importados")}, {r.EvolucoesSemPaciente} sem ficha) · "
                    + $"{Plural.Contar(r.AgendamentosCriados, "horário futuro", "horários futuros")} ({Plural.Contar(r.AgendamentosPulados, "já importado", "já importados")}).";
        var erros = r.Pacientes.Erros.Concat(r.Erros).ToList();
        if (erros.Count > 0)
            texto += $"\n{Plural.Contar(erros.Count, "erro", "erros")}:\n" + string.Join("\n", erros.Take(20)) + (erros.Count > 20 ? "\n…" : "");
        if (r.Revinculados > 0)
            texto += $"\n{Plural.Contar(r.Revinculados, "registro de rodadas anteriores ganhou", "registros de rodadas anteriores ganharam")} o vínculo com a Equipe.";
        return (texto, r.TeveErro);
    }

    /// <summary>A mensagem depois de gravar o ZIP de arquivos.</summary>
    public static (string Texto, bool TeveErro) ResultadoDosAnexos(ResultadoAnexosSmartClinic r)
    {
        var texto = $"Importação concluída: {Plural.Contar(r.Criados, "arquivo gravado", "arquivos gravados")} na ficha, "
                    + $"{Plural.Contar(r.Pulados, "já importado", "já importados")}, {r.SemPaciente} sem ficha.";
        if (r.TeveErro)
            texto += $"\n{Plural.Contar(r.Erros.Count, "erro", "erros")}:\n" + string.Join("\n", r.Erros.Take(20));
        return (texto, r.TeveErro);
    }

    // ============================================================ conferência

    /// <summary>
    /// A CONFERÊNCIA do pacote: o ZIP relido contra o banco. É a prova de que tudo entrou — a
    /// mensagem do resultado diz o que se gravou; esta diz o que FALTA.
    /// </summary>
    public static ConferenciaNaTela ConferenciaDoPacote(IReadOnlyList<ItemConferencia> itens)
    {
        var fechou = ConferenciaSmartClinic.Fechou(itens);
        return new ConferenciaNaTela(
            fechou
                ? "CONFERÊNCIA: fechou — tudo o que tinha de entrar está no sistema; o que ficou de fora está listado com o motivo."
                : "CONFERÊNCIA: NÃO fechou — há registro que ainda não entrou. Leia os motivos e importe de novo.",
            fechou, Linhas(itens));
    }

    /// <summary>A conferência do ZIP de arquivos — a mesma prova do pacote.</summary>
    public static ConferenciaNaTela ConferenciaDosAnexos(IReadOnlyList<ItemConferencia> itens)
    {
        var fechou = ConferenciaAnexosSmartClinic.Fechou(itens);
        return new ConferenciaNaTela(
            fechou
                ? "CONFERÊNCIA: fechou — todo arquivo do índice está no sistema; o que ficou de fora está listado com o motivo."
                : "CONFERÊNCIA: NÃO fechou — há arquivo que ainda não entrou. Leia os motivos e importe de novo.",
            fechou, Linhas(itens));
    }

    private static IReadOnlyList<LinhaDeConferencia> Linhas(IReadOnlyList<ItemConferencia> itens)
    {
        var linhas = new List<LinhaDeConferencia>();
        foreach (var i in itens)
        {
            linhas.Add(new LinhaDeConferencia((i.Completo ? "✓ " : "✗ ") + i.Resumo, i.Completo, false));
            foreach (var m in i.ForaComMotivo) linhas.Add(new LinhaDeConferencia("– " + m, i.Completo, true));
        }
        return linhas;
    }
}

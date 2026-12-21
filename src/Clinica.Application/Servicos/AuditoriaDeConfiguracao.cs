using System.Text.Json;

namespace Clinica.Application.Servicos;

/// <summary>
/// O que a trilha diz quando alguém muda uma CONFIGURAÇÃO da clínica (dez/2026, G5-A1 da
/// homologação de 11/12). Antes, nenhuma das gravações de Configurações deixava rastro: quem
/// trocava a chave Pix, a razão social ou desligava o backup não aparecia na Auditoria.
///
/// A regra mora aqui; quem a aplica é o repositório, em <c>SalvarConfiguracaoAsync</c>, que é a
/// porta única de toda configuração — assim a linha entra no MESMO <c>SaveChanges</c> da
/// mudança (regra 7 do compromisso de conformidade) e nenhuma tela nova escapa dela.
///
/// Fica de fora o que o SISTEMA grava sozinho (último backup, número do próximo lote, leitura
/// do sino) e o que já tem trilha própria (credenciais TISS, política de conclusão, política
/// de materiais, pauta da direção) — senão a Auditoria repetiria cada linha.
/// </summary>
public static class AuditoriaDeConfiguracao
{
    public const string Acao = "ConfiguracaoAlterada";

    private const int TetoDoValor = 80;

    /// <summary>Chaves gravadas pelo próprio sistema ou com trilha própria.</summary>
    private static readonly HashSet<string> Silenciosas = new(StringComparer.Ordinal)
    {
        ParametrosService.ChaveUltimoBackup,
        ParametrosService.ChaveInicioRodadaPrazo,
        ParametrosService.ChaveProximoLoteTiss,
        PoliticaConclusaoService.Chave,
        PoliticaMateriaisService.Chave,
        PautaDaDirecaoService.Chave,
        // A glosa do convênio escreve o evento dela, com convênio, mês, valor e motivo por extenso.
        ConveniosAReceberService.ChaveDasDiferencas,
    };

    private static readonly string[] PrefixosSilenciosos = ["SinoLeitura:", "Tiss"];

    /// <summary>Partes do nome que indicam segredo: o valor nunca vai para a trilha.</summary>
    private static readonly string[] Sigilosas = ["Senha", "Secret", "Segredo", "AccessKey", "Token"];

    private static readonly Dictionary<string, string> Rotulos = new(StringComparer.Ordinal)
    {
        [ParametrosService.ChavePrestador] = "Dados da clínica",
        [ParametrosService.ChaveJanelaAlertaConsulta] = "Aviso de consulta a renovar (dias)",
        [ParametrosService.ChavePrazoRecursoGlosa] = "Prazo de recurso de glosa (dias)",
        [ParametrosService.ChaveIntervaloRodadaPendencias] = "Intervalo da rodada de pendências (dias)",
        [ParametrosService.ChaveDiasGuiaVencida] = "Guia vencida na agenda (dias)",
        [ParametrosService.ChaveGuiaNoAgendamento] = "Registro na marcação",
        [ParametrosService.ChaveTravaDeConsulta] = "Trava de consulta",
        [ParametrosService.ChaveCoberturaDosConvenios] = "Cobertura dos convênios",
        [ParametrosService.ChaveEnderecoDoCrm] = "Endereço do CRM",
        [ParametrosService.ChaveUrlPublicacao] = "Endereço de publicação",
        [ParametrosService.ChaveDiasPublicacao] = "Dias de publicação no ar",
        [ParametrosService.ChaveArmazenamentoEndpoint] = "Armazenamento: endereço",
        [ParametrosService.ChaveArmazenamentoRegiao] = "Armazenamento: região",
        [ParametrosService.ChaveArmazenamentoBucket] = "Armazenamento: bucket",
        [ParametrosService.ChaveArmazenamentoChave] = "Armazenamento: chave de acesso",
        [ParametrosService.ChaveArmazenamentoSegredo] = "Armazenamento: segredo",
        [ParametrosService.ChavePastaBackup] = "Pasta do backup",
        [ParametrosService.ChaveIntervaloBackup] = "Intervalo do backup (dias)",
        [ParametrosService.ChaveCopiasBackup] = "Cópias de backup guardadas",
        [ParametrosService.ChaveRodadaAplicaConsultas] = "Rodada aplica às consultas",
        [ParametrosService.ChaveRodadaAplicaCarteirinhas] = "Rodada aplica às carteirinhas",
        [ParametrosService.ChaveAliquotaImposto] = "Alíquota de imposto retido",
        [ParametrosService.ChaveJornadaDiariaMinutos] = "Jornada diária (minutos)",
        [ParametrosService.ChaveDiasInatividadeRecall] = "Dias sem vir para o recall",
        [ParametrosService.ChaveCarimbadoraDeTempo] = "Carimbo de tempo da assinatura",
    };

    /// <summary>
    /// O detalhe da linha da trilha, ou <c>null</c> quando a mudança não se audita (valor
    /// igual, chave do sistema, chave com trilha própria).
    /// </summary>
    public static string? Descrever(string chave, string? antes, string? depois)
    {
        antes ??= string.Empty;
        depois ??= string.Empty;
        if (string.Equals(antes, depois, StringComparison.Ordinal)) return null;
        if (Silenciosas.Contains(chave)) return null;
        if (PrefixosSilenciosos.Any(p => chave.StartsWith(p, StringComparison.Ordinal))) return null;

        var rotulo = Rotulos.TryGetValue(chave, out var r) ? r : chave;
        if (Sigilosas.Any(s => chave.Contains(s, StringComparison.OrdinalIgnoreCase)))
            return depois.Length == 0 ? $"{rotulo}: apagado" : $"{rotulo}: trocado (valor sigiloso, não registrado)";

        if (DiferencaDeJson(antes, depois) is { } campos)
            return campos.Count == 0 ? null : $"{rotulo}: " + string.Join("; ", campos);

        return $"{rotulo}: {Valor(antes)} → {Valor(depois)}";
    }

    /// <summary>
    /// Campo a campo quando os dois lados são objetos JSON (os dados da clínica são um JSON
    /// só: sem isto a linha diria o cadastro inteiro duas vezes). <c>null</c> = não é JSON.
    /// </summary>
    private static List<string>? DiferencaDeJson(string antes, string depois)
    {
        if (!depois.TrimStart().StartsWith('{')) return null;
        try
        {
            var novo = Campos(depois);
            if (novo is null) return null;
            var velho = antes.Length == 0 ? new Dictionary<string, string>() : Campos(antes) ?? new();
            var nomes = velho.Keys.Union(novo.Keys).OrderBy(n => n, StringComparer.Ordinal);
            var mudancas = new List<string>();
            foreach (var nome in nomes)
            {
                velho.TryGetValue(nome, out var a);
                novo.TryGetValue(nome, out var d);
                if (string.Equals(a ?? string.Empty, d ?? string.Empty, StringComparison.Ordinal)) continue;
                mudancas.Add(Sigilosas.Any(s => nome.Contains(s, StringComparison.OrdinalIgnoreCase))
                    ? $"{nome} trocado"
                    : $"{nome} {Valor(a)} → {Valor(d)}");
            }
            return mudancas;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static Dictionary<string, string>? Campos(string json)
    {
        using var doc = JsonDocument.Parse(json);
        if (doc.RootElement.ValueKind != JsonValueKind.Object) return null;
        return doc.RootElement.EnumerateObject().ToDictionary(
            p => p.Name,
            p => p.Value.ValueKind switch
            {
                JsonValueKind.String => p.Value.GetString() ?? string.Empty,
                JsonValueKind.Null => string.Empty,
                _ => p.Value.GetRawText()
            },
            StringComparer.Ordinal);
    }

    private static string Valor(string? v)
    {
        if (string.IsNullOrEmpty(v)) return "(vazio)";
        return v.Length <= TetoDoValor ? $"\"{v}\"" : $"\"{v[..TetoDoValor]}…\"";
    }
}

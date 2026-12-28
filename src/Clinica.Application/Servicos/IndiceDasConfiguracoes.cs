using System.Globalization;
using System.Text;

namespace Clinica.Application.Servicos;

/// <summary>Um bloco das Configurações: o assunto que tem o próprio Salvar (ou o próprio botão).</summary>
/// <param name="Palavras">Como a pessoa procuraria isto; o título já entra sozinho na busca.</param>
public sealed record BlocoDasConfiguracoes(string Chave, string Titulo, string Palavras);

/// <summary>Uma seção do índice: rola a página até ela, não troca de tela.</summary>
public sealed record SecaoDasConfiguracoes(string Chave, string Titulo, IReadOnlyList<BlocoDasConfiguracoes> Blocos);

/// <summary>
/// O ÍNDICE da página de Configurações da Gestão (21/12/2026): as seções na ordem em que aparecem e a busca
/// "procure uma configuração". Eram seis abas aqui e outras seis nas Regras TISS, aba dentro de aba.
/// </summary>
public static class IndiceDasConfiguracoes
{
    /// <summary>A seção que vem das Regras TISS: a única de quem só configura o faturamento.</summary>
    public const string Convenios = "convenios";

    /// <summary>O cadastro das maquininhas (22/12/2026): era a tela "Taxas e impostos", que saiu do menu.</summary>
    public const string Maquininhas = "maquininhas";

    public static readonly IReadOnlyList<SecaoDasConfiguracoes> Secoes =
    [
        new("clinica", "A clínica",
        [
            new("clinica-dados", "Dados da clínica e do prestador",
                "razão social nome fantasia cnpj cnes endereço cidade telefone e-mail chave pix operadora registro ans importar pacientes planilha")
        ]),
        new("agenda", "Agenda e marcação",
        [
            new("operacao", "Regras da agenda e da marcação",
                "operação jornada ocupação recall dias sem vir faturamento na marcação registro trava de consulta liberação cobertura o que atende por convênio carimbadora carimbo do tempo act")
        ]),
        new("atendimentos", "Atendimentos",
        [
            new("conclusao", "Conclusão automática das sessões", "prazo horas concluir evolução de enfermagem bsv"),
            new("sessoes-pendentes", "Sessões que precisam de atenção", "pendências conclusão prazo vencido"),
            new("termos", "Termos assinados pelo paciente", "termo de consentimento procedimento tcle assinatura"),
            new("campos", "Campos personalizados do prontuário", "anotação sessão ficha")
        ]),
        new(Maquininhas, "Maquininhas e taxas",
        [
            new("taxas-maquininha", "Taxas da maquininha",
                "taxas e impostos cartão crédito débito parcelas prazo adquirente bandeira stone cielo rede mdr")
        ]),
        new(Convenios, "Convênios e códigos",
        [
            new("regras-faturamento", "Prazos do faturamento",
                "regras alerta de consulta recurso de glosa prazo de decisão rodada pendências carteirinha renovar"),
            new("convenios-lista", "Convênios atendidos", "tiss operadora catálogo web service credencial juntar números das regras validade particular"),
            new("modalidades", "Modalidades de atendimento", "tipos acupuntura eletro bsv nova modalidade"),
            new("especialidades", "Especialidades de consulta", "guia interna nova especialidade"),
            new("tuss", "Códigos TUSS", "tiss procedimento código lote eletro eletroacupuntura")
        ]),
        new("integracoes", "Mensagens e integrações",
        [
            new("crm", "WhatsApp da clínica (CRM)", "mensagem conversa endereço"),
            new("safeid", "Assinatura pelo SafeID", "certificado digital safeweb receita client_id"),
            new("publicacao", "Publicação de documentos assinados", "qr code domínio armazenamento s3 balde bucket farmácia")
        ]),
        new("copia", "Cópia de segurança",
        [
            new("copia-automatica", "Cópia automática", "backup pasta política dias"),
            new("copia-agora", "Copiar e conferir agora", "backup pendrive conferir arquivo")
        ])
    ];

    /// <summary>
    /// Os blocos que respondem à busca, entre os que a pessoa pode ver. Vazia devolve todos; com mais de uma
    /// palavra, todas têm de aparecer (no título da seção, no do bloco ou nas palavras dele), sem acento.
    /// </summary>
    public static IReadOnlySet<string> Achar(string? busca, Func<string, bool> podeVer)
    {
        var termos = SemAcento(busca).Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var achados = new HashSet<string>(StringComparer.Ordinal);
        foreach (var secao in Secoes)
            foreach (var bloco in secao.Blocos)
            {
                if (!podeVer(bloco.Chave)) continue;
                var onde = SemAcento($"{secao.Titulo} {bloco.Titulo} {bloco.Palavras}");
                if (termos.All(t => onde.Contains(t, StringComparison.Ordinal))) achados.Add(bloco.Chave);
            }
        return achados;
    }

    /// <summary>
    /// O que cada acesso vê: quem administra os acessos vê a clínica inteira; quem só configura o faturamento vê
    /// só a seção de convênios; o catálogo TISS continua exigindo o bit do faturamento, como na tela dele. As maquininhas
    /// seguem o bit de antes, o de ver o financeiro: quem só tem esse vê só elas.
    /// </summary>
    public static bool PodeVer(string bloco, bool administra, bool configuraFaturamento, bool veFinanceiro) => bloco switch
    {
        "taxas-maquininha" => veFinanceiro,
        "convenios-lista" or "modalidades" or "especialidades" or "tuss" => configuraFaturamento,
        "regras-faturamento" => administra || configuraFaturamento || !veFinanceiro,
        _ => administra || !(configuraFaturamento || veFinanceiro)
    };

    private static string SemAcento(string? texto)
    {
        if (string.IsNullOrWhiteSpace(texto)) return string.Empty;
        var decomposto = texto.Trim().ToLowerInvariant().Normalize(NormalizationForm.FormD);
        return new string(decomposto.Where(c => CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark).ToArray());
    }
}

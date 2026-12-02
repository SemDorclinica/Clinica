using System.Globalization;
using Clinica.Domain;
using Clinica.Domain.Entities;

namespace Clinica.Application.Grd;

/// <summary>O que comprova que a sessão cobrada pela operadora aconteceu.</summary>
public enum ProvaGrd
{
    /// <summary>Evolução do paciente no dia (não cancelada).</summary>
    Evolucao,
    /// <summary>Horário do paciente no dia, nem cancelado nem falta.</summary>
    Agenda,
    /// <summary>Execução confirmada no portal da operadora, por quem regulariza (declarado).</summary>
    Portal
}

/// <summary>
/// Uma guia que a operadora cobrou e que não tem atendimento no sistema, a regularizar: lançar o
/// atendimento pela regra do convênio e dar baixa com a senha da GRD. Vem de uma linha do CSV do
/// modo administrativo ou de uma linha da conferência da GRD.
/// </summary>
/// <param name="Convenio">Código ou nome do convênio da GRD ("Amil", "SulAmerica", "CVdb38f1f7").</param>
/// <param name="Modalidade">Código do catálogo (AcupunturaSimples, Consulta…), já traduzido do CSV.</param>
/// <param name="Especialidade">Da consulta; nula = o serviço deduz de quem escreveu a evolução/horário.</param>
/// <param name="Numero">O número da baixa: a senha; sem senha (consulta SulAmérica), o nº da guia na GRD.</param>
public sealed record PedidoRegularizacaoGrd(
    int Linha, string Convenio, int PacienteId, DateOnly Data, string Modalidade, string? Especialidade,
    string Numero, ProvaGrd Prova);

/// <summary>Uma guia que o motor geraria, para a prévia (nada gravado).</summary>
public sealed record CodigoPrevistoGrd(TipoCodigo Tipo, OrdemCodigo Ordem, StatusCodigo Status, DateOnly Prevista, bool RecebeABaixa);

/// <summary>
/// O que a regularização faria com UMA guia cobrada sem atendimento — ou por que não faz. Sai do
/// <c>--simular</c> e é refeita, dentro da transação, pelo <c>--aplicar</c>.
/// </summary>
public sealed record AnaliseRegularizacaoGrd(
    PedidoRegularizacaoGrd Pedido,
    bool Pode,
    string? Recusa,
    string Paciente,
    string ConvenioCodigo,
    string ConvenioNome,
    // A ficha está "A definir": o convênio da GRD é gravado nela antes de lançar.
    bool DefineConvenio,
    string Prova,
    string ModalidadeCodigo,
    string? Especialidade,
    string? OrigemDaEspecialidade,
    Categoria? Categoria,
    IReadOnlyList<CodigoPrevistoGrd> Codigos,
    IReadOnlyList<string> Avisos);

public sealed record ResultadoRegularizacaoGrd(PedidoRegularizacaoGrd Pedido, bool Sucesso, string Mensagem,
    string? Atendimento = null, int? CodigoId = null);

public sealed record LoteRegularizacaoGrd(IReadOnlyList<PedidoRegularizacaoGrd> Pedidos, IReadOnlyList<string> Erros);

/// <summary>
/// O CSV do modo administrativo (dez/2026): <c>convenio;paciente_id;data;modalidade;senha;prova</c>,
/// com cabeçalho, separado por ";" ou ",". Puro, com teste — o serviço confere cada linha no banco.
///
/// modalidade: <c>consulta</c>, <c>consulta:Psiquiatria</c>, <c>acupuntura</c>,
/// <c>acupuntura+eletro</c>, <c>bsv</c>, <c>bsv+acupuntura</c> ou o código do catálogo.
/// data: dd/MM/aaaa ou aaaa-MM-dd (o ano é obrigatório). prova: evolucao, agenda ou portal.
/// </summary>
public static class LeitorLoteRegularizacaoGrd
{
    public static readonly string[] Colunas = ["convenio", "paciente_id", "data", "modalidade", "senha", "prova"];

    public static LoteRegularizacaoGrd Ler(string texto)
    {
        var pedidos = new List<PedidoRegularizacaoGrd>();
        var erros = new List<string>();
        var linhas = (texto ?? "").Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
        int? cabecalho = null;
        char sep = ';';
        Dictionary<string, int> idx = new();
        for (var i = 0; i < linhas.Length; i++)
        {
            var bruta = linhas[i].Trim().TrimStart('﻿');
            if (bruta.Length == 0 || bruta.StartsWith('#')) continue;
            if (cabecalho is null)
            {
                sep = bruta.Contains(';') ? ';' : ',';
                var nomes = bruta.Split(sep).Select(c => LeitoresDeGrd.Normalizar(c).Replace(' ', '_').ToLowerInvariant()).ToList();
                foreach (var c in Colunas)
                {
                    var pos = nomes.FindIndex(n => n == c || n.StartsWith(c, StringComparison.Ordinal)
                        || (c == "modalidade" && n.StartsWith("especialidade", StringComparison.Ordinal))
                        || (c == "senha" && n.StartsWith("guia", StringComparison.Ordinal)));
                    if (pos < 0) { erros.Add($"Cabeçalho sem a coluna \"{c}\" (esperado: {string.Join(sep, Colunas)})."); }
                    else idx[c] = pos;
                }
                if (erros.Count > 0) return new LoteRegularizacaoGrd(pedidos, erros);
                cabecalho = i;
                continue;
            }

            var n = i + 1;
            var cel = bruta.Split(sep).Select(c => c.Trim().Trim('"').Trim()).ToArray();
            string Cel(string c) => idx[c] < cel.Length ? cel[idx[c]] : "";
            var problemas = new List<string>();

            var convenio = Cel("convenio");
            if (convenio.Length == 0) problemas.Add("convênio vazio");
            if (!int.TryParse(Cel("paciente_id"), NumberStyles.None, CultureInfo.InvariantCulture, out var pacienteId) || pacienteId <= 0)
                problemas.Add($"paciente_id inválido (\"{Cel("paciente_id")}\")");
            var data = Data(Cel("data"));
            if (data is null) problemas.Add($"data inválida (\"{Cel("data")}\"; use dd/MM/aaaa)");
            var (modalidade, especialidade) = Modalidade(Cel("modalidade"));
            if (modalidade is null) problemas.Add($"modalidade vazia");
            var numero = Cel("senha").Replace(" ", "");
            if (numero.Length == 0) problemas.Add("senha/guia vazia");
            var prova = Prova(Cel("prova"));
            if (prova is null) problemas.Add($"prova inválida (\"{Cel("prova")}\"; use evolucao, agenda ou portal)");

            if (problemas.Count > 0) erros.Add($"Linha {n}: {string.Join("; ", problemas)}.");
            else pedidos.Add(new PedidoRegularizacaoGrd(n, convenio, pacienteId, data!.Value, modalidade!, especialidade, numero, prova!.Value));
        }
        if (cabecalho is null) erros.Add("Arquivo vazio: falta o cabeçalho " + string.Join(";", Colunas) + ".");
        return new LoteRegularizacaoGrd(pedidos, erros);
    }

    public static DateOnly? Data(string? x)
    {
        var t = (x ?? "").Trim();
        foreach (var f in new[] { "dd/MM/yyyy", "d/M/yyyy", "yyyy-MM-dd" })
            if (DateOnly.TryParseExact(t, f, CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)) return d;
        return null;
    }

    /// <summary>A modalidade do CSV no código do catálogo, e a especialidade quando vem ("consulta:Psiquiatria").</summary>
    public static (string? Modalidade, string? Especialidade) Modalidade(string? x)
    {
        var t = (x ?? "").Trim();
        if (t.Length == 0) return (null, null);
        string? esp = null;
        var dois = t.IndexOf(':');
        if (dois >= 0) { esp = t[(dois + 1)..].Trim(); t = t[..dois].Trim(); if (esp.Length == 0) esp = null; }
        var n = LeitoresDeGrd.Normalizar(t).Replace(" ", "");
        string? cod = n switch
        {
            "CONSULTA" => nameof(ModalidadeAtendimento.Consulta),
            "ACUPUNTURA" or "ACUPUNTURASIMPLES" => nameof(ModalidadeAtendimento.AcupunturaSimples),
            "ACUPUNTURA+ELETRO" or "ACUPUNTURA+ELETROACUPUNTURA" or "ELETRO" or "ELETROACUPUNTURA" or "ACUPUNTURACOMELETRO"
                => nameof(ModalidadeAtendimento.AcupunturaComEletro),
            "BSV" or "BSVAPENAS" => nameof(ModalidadeAtendimento.BsvApenas),
            "BSV+ACUPUNTURA" or "ACUPUNTURA+BSV" or "BSVCOMACUPUNTURA" => nameof(ModalidadeAtendimento.BsvComAcupuntura),
            _ => t // código do catálogo (variante criada pela clínica): o serviço confere
        };
        return (cod, cod == nameof(ModalidadeAtendimento.Consulta) ? esp : null);
    }

    public static ProvaGrd? Prova(string? x) => LeitoresDeGrd.Normalizar(x).Trim() switch
    {
        "EVOLUCAO" or "EVOLUCOES" => ProvaGrd.Evolucao,
        "AGENDA" or "AGENDAMENTO" or "HORARIO" => ProvaGrd.Agenda,
        "PORTAL" => ProvaGrd.Portal,
        _ => null
    };

    /// <summary>O tipo de guia da GRD que a modalidade gera (consulta, ou tratamento).</summary>
    public static TipoGuiaGrd TipoDaGuia(ModalidadeAtendimento m)
        => m == ModalidadeAtendimento.Consulta ? TipoGuiaGrd.Consulta : TipoGuiaGrd.Tratamento;
}

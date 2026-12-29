using System.Globalization;
using System.Text;
using Clinica.Application.Grd;
using Clinica.Domain;
using Clinica.Domain.Regras;
using Clinica.Infrastructure;
using Clinica.Application.Formatacao;

namespace Clinica.Gestao.Web.Administracao;

/// <summary>
/// MODO ADMINISTRATIVO da regularização de GRD (dez/2026, pedido do dono): o MESMO binário da gestão,
/// chamado com <c>grd-regularizar</c>, roda uma vez e sai — não abre porta, não mexe no serviço que está
/// no ar. Lê o CSV (<see cref="LeitorLoteRegularizacaoGrd"/>), analisa cada linha no banco e:
/// <list type="bullet">
/// <item><c>--simular</c>: mostra o que faria (paciente, prova, guias que a regra gera, ordem, categoria,
///   qual recebe a baixa) e o que recusa — sem gravar nada;</item>
/// <item><c>--aplicar</c>: lança e baixa cada linha que passa, uma transação por linha, com o operador
///   "Servidor (GRD)" na trilha.</item>
/// </list>
/// Roteiro na VPS: docs/conferir-grd.md.
/// </summary>
public static class ComandoRegularizacaoGrd
{
    public const string Nome = "grd-regularizar";

    public const string Uso = """
        Uso: Clinica.Gestao.Web grd-regularizar (--simular | --aplicar) <lote.csv> [--data-baixa dd/MM/aaaa]
          CSV com cabeçalho: convenio;paciente_id;data;modalidade;senha;prova
          modalidade: consulta | consulta:Psiquiatria | acupuntura | acupuntura+eletro | bsv | bsv+acupuntura
          prova: evolucao | agenda | portal
        """;

    public static async Task<int> ExecutarAsync(string[] args, string conexao, TextWriter saida, CancellationToken ct = default)
    {
        var simular = args.Contains("--simular");
        var aplicar = args.Contains("--aplicar");
        var arquivo = args.FirstOrDefault(a => !a.StartsWith("--", StringComparison.Ordinal) && !EhValorDeOpcao(args, a));
        var dataBaixa = DateOnly.FromDateTime(DateTime.Now);
        var i = Array.IndexOf(args, "--data-baixa");
        if (i >= 0)
        {
            if (i + 1 >= args.Length || LeitorLoteRegularizacaoGrd.Data(args[i + 1]) is not { } d)
            {
                await saida.WriteLineAsync("--data-baixa inválida.\n" + Uso);
                return 2;
            }
            dataBaixa = d;
        }
        if (simular == aplicar || arquivo is null)
        {
            await saida.WriteLineAsync(Uso);
            return 2;
        }
        if (!File.Exists(arquivo))
        {
            await saida.WriteLineAsync($"Arquivo não encontrado: {arquivo}");
            return 2;
        }

        var lote = LeitorLoteRegularizacaoGrd.Ler(await File.ReadAllTextAsync(arquivo, Encoding.UTF8, ct));
        foreach (var e in lote.Erros) await saida.WriteLineAsync("ERRO " + e);
        if (lote.Erros.Count > 0)
        {
            await saida.WriteLineAsync("Corrija o CSV: nenhuma linha foi analisada.");
            return 1;
        }

        var construtor = Host.CreateApplicationBuilder();
        construtor.Logging.ClearProviders();
        construtor.Services.AddClinica(conexao);
        using var host = construtor.Build();
        await AberturaDoBanco.RecarregarCatalogosAsync(host.Services, ct);
        return await ExecutarAsync(host.Services, lote.Pedidos, aplicar, dataBaixa, saida, ct);
    }

    /// <summary>O laço, separado do host para o teste rodar sobre o banco dos testes.</summary>
    public static async Task<int> ExecutarAsync(IServiceProvider servicos, IReadOnlyList<PedidoRegularizacaoGrd> pedidos, bool aplicar,
        DateOnly dataBaixa, TextWriter saida, CancellationToken ct = default)
    {
        await saida.WriteLineAsync(aplicar
            ? $"APLICAR — {Plural.Contar(pedidos.Count, "linha", "linhas")}; operador \"{RegularizacaoGrdService.OperadorDoServidor}\"; baixa em {dataBaixa:dd/MM/yyyy}."
            : $"SIMULAR — {Plural.Contar(pedidos.Count, "linha", "linhas")}. Nada é gravado.");
        var (ok, recusadas) = (0, 0);
        foreach (var p in pedidos)
        {
            await using var escopo = servicos.CreateAsyncScope();
            var servico = escopo.ServiceProvider.GetRequiredService<RegularizacaoGrdService>();
            var a = await servico.AnalisarAsync(p, ct);
            await EscreverAsync(saida, a);
            if (!a.Pode) { recusadas++; continue; }
            if (!aplicar) { ok++; continue; }

            var r = await servico.AplicarAsync(p, RegularizacaoGrdService.OperadorDoServidor, dataBaixa, ct: ct);
            await saida.WriteLineAsync(r.Sucesso ? "  ✔ APLICADO: " + r.Mensagem : "  ✘ FALHOU (nada gravado): " + r.Mensagem);
            if (r.Sucesso) ok++; else recusadas++;
        }
        await saida.WriteLineAsync(aplicar
            ? $"\nResumo: {Plural.Contar(ok, "regularizada", "regularizadas")}, {Plural.Contar(recusadas, "recusada ou com falha", "recusadas ou com falha")}."
            : $"\nResumo: {Plural.Contar(ok, "pode ser aplicada", "podem ser aplicadas")}, {Plural.Contar(recusadas, "recusada", "recusadas")} (só listar).");
        return recusadas == 0 ? 0 : 1;
    }

    private static async Task EscreverAsync(TextWriter s, AnaliseRegularizacaoGrd a)
    {
        var p = a.Pedido;
        var pt = CultureInfo.GetCultureInfo("pt-BR");
        await s.WriteLineAsync($"\nLinha {p.Linha} · {a.Paciente} (#{p.PacienteId}) · {p.Data:dd/MM/yyyy} · {CatalogoModalidades.Nome(a.ModalidadeCodigo)} · nº {p.Numero}");
        if (a.ConvenioNome.Length > 0)
            await s.WriteLineAsync("  convênio: " + a.ConvenioNome + (a.DefineConvenio ? $" (a ficha está A DEFINIR: passa a {a.ConvenioNome})" : ""));
        if (a.Prova.Length > 0) await s.WriteLineAsync("  prova: " + a.Prova);
        if (a.Especialidade is not null)
            await s.WriteLineAsync($"  especialidade: {CatalogoEspecialidades.Nome(a.Especialidade)} ({a.OrigemDaEspecialidade})");
        if (a.Categoria is { } cat) await s.WriteLineAsync("  categoria: " + cat);
        foreach (var c in a.Codigos)
            await s.WriteLineAsync(string.Create(pt, $"  guia: {c.Tipo} · {(c.Ordem == OrdemCodigo.Primeiro ? "1º código" : "2º código")} · {c.Status} · prevista {c.Prevista:dd/MM/yyyy}")
                                   + (c.RecebeABaixa ? $"  ← baixa com {p.Numero}" : ""));
        foreach (var aviso in a.Avisos) await s.WriteLineAsync("  aviso: " + aviso);
        await s.WriteLineAsync(a.Pode ? "  → PODE: lança o atendimento e dá a baixa" : "  → RECUSADA: " + a.Recusa);
    }

    private static bool EhValorDeOpcao(string[] args, string a)
    {
        var i = Array.IndexOf(args, a);
        return i > 0 && args[i - 1] == "--data-baixa";
    }
}

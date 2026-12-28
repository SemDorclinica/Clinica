using Clinica.Domain;
using Clinica.Domain.Regras;
using Clinica.Infrastructure;
using Clinica.Application.Formatacao;

namespace Clinica.Gestao.Web.Administracao;

/// <summary>
/// MODO ADMINISTRATIVO da correção dos atendimentos lançados por fora do motor na conferência das GRDs
/// (dez/2026): <c>grd-corrigir-lancados --simular</c> mostra, por atendimento, o que a regra geraria e o que
/// mudaria (categoria, códigos, horário, evoluções); <c>--aplicar</c> corrige um a um, mantendo baixa e senha,
/// com o operador "Servidor (GRD)". Roteiro na VPS: docs/conferir-grd.md.
/// </summary>
public static class ComandoCorrecaoLancadosGrd
{
    public const string Nome = "grd-corrigir-lancados";

    public const string Uso = """
        Uso: Clinica.Gestao.Web grd-corrigir-lancados (--simular | --aplicar) [--atendimento <id>]
          Confere os atendimentos com a trilha "AtendimentoLancadoPelaGrd" (o lançamento por SQL da conferência)
          contra a regra do convênio. Baixa e senha ficam como estão.
        """;

    public static async Task<int> ExecutarAsync(string[] args, string conexao, TextWriter saida, CancellationToken ct = default)
    {
        var simular = args.Contains("--simular");
        var aplicar = args.Contains("--aplicar");
        int? so = null;
        var i = Array.IndexOf(args, "--atendimento");
        if (i >= 0)
        {
            if (i + 1 >= args.Length || !int.TryParse(args[i + 1], out var id)) { await saida.WriteLineAsync(Uso); return 2; }
            so = id;
        }
        if (simular == aplicar) { await saida.WriteLineAsync(Uso); return 2; }

        var construtor = Host.CreateApplicationBuilder();
        construtor.Logging.ClearProviders();
        construtor.Services.AddClinica(conexao);
        using var host = construtor.Build();
        await AberturaDoBanco.RecarregarCatalogosAsync(host.Services, ct);
        return await ExecutarAsync(host.Services, aplicar, so, saida, ct);
    }

    /// <summary>O laço, separado do host para o teste rodar sobre o banco dos testes.</summary>
    public static async Task<int> ExecutarAsync(IServiceProvider servicos, bool aplicar, int? so, TextWriter saida, CancellationToken ct = default)
    {
        IReadOnlyList<int> ids;
        await using (var escopo = servicos.CreateAsyncScope())
            ids = await escopo.ServiceProvider.GetRequiredService<CorrecaoLancadosGrdService>().CandidatosAsync(ct);
        if (so is { } um) ids = ids.Where(x => x == um).ToList();
        await saida.WriteLineAsync(aplicar
            ? $"APLICAR — {Plural.Contar(ids.Count, "atendimento", "atendimentos")}; operador \"{RegularizacaoGrdService.OperadorDoServidor}\". Baixa e senha ficam."
            : $"SIMULAR — {Plural.Contar(ids.Count, "atendimento", "atendimentos")}. Nada é gravado.");
        var (corrigir, iguais, recusados, falhas) = (0, 0, 0, 0);
        foreach (var id in ids)
        {
            await using var escopo = servicos.CreateAsyncScope();
            var servico = escopo.ServiceProvider.GetRequiredService<CorrecaoLancadosGrdService>();
            var a = await servico.AnalisarAsync(id, ct);
            await EscreverAsync(saida, a);
            if (!a.Pode) { recusados++; continue; }
            if (!a.MudaAlgo) { iguais++; continue; }
            corrigir++;
            if (!aplicar) continue;
            var (ok, msg) = await servico.AplicarAsync(id, RegularizacaoGrdService.OperadorDoServidor, ct);
            await saida.WriteLineAsync(ok ? "  ✔ CORRIGIDO: " + msg : "  ✘ FALHOU (nada gravado): " + msg);
            if (!ok) falhas++;
        }
        await saida.WriteLineAsync($"\nResumo: {corrigir} a corrigir{(aplicar ? $" ({falhas} com falha)" : "")}, {iguais} já de acordo com a regra, {Plural.Contar(recusados, "recusado", "recusados")}.");
        return recusados + falhas == 0 ? 0 : 1;
    }

    private static async Task EscreverAsync(TextWriter s, AnaliseCorrecaoGrd a)
    {
        await s.WriteLineAsync($"\nAtendimento #{a.AtendimentoId} ({a.Numero}) · {a.Paciente} (#{a.PacienteId}) · {a.Data:dd/MM/yyyy} · {CatalogoModalidades.Nome(a.ModalidadeCodigo)}");
        if (!a.Pode) { await s.WriteLineAsync("  → RECUSADO: " + a.Recusa); return; }
        await s.WriteLineAsync(a.CategoriaAtual == a.CategoriaDaRegra ? $"  categoria: {a.CategoriaAtual} (igual à regra)" : $"  categoria: {a.CategoriaAtual} → {a.CategoriaDaRegra}");
        if (a.FichaPara is { } f) await s.WriteLineAsync($"  ficha: {a.FichaDe} → {f} (este é o atendimento mais recente)");
        await s.WriteLineAsync(a.RealizadoNovo == a.RealizadoAtual
            ? $"  realizado: {a.RealizadoAtual:dd/MM HH:mm} ({a.OrigemDoHorario})"
            : $"  realizado: {a.RealizadoAtual:dd/MM HH:mm} → {a.RealizadoNovo:dd/MM HH:mm} ({a.OrigemDoHorario})");
        foreach (var c in a.Codigos)
        {
            var ordem = c.Ordem == OrdemCodigo.Primeiro ? "1º código" : "2º código";
            var linha = c.Acao switch
            {
                "ok" => $"  guia #{c.Id}: {c.Tipo} · {ordem} · {c.Status} · senha {c.Senha} — igual à regra",
                "ajustar" => $"  guia #{c.Id}: {c.Tipo} · {ordem} · {c.Status} · senha {c.Senha} — ajustar: {c.Diferenca}",
                "criar" => $"  guia NOVA: {c.Tipo} · {ordem} · {c.Status} · prevista {c.Prevista:dd/MM/yyyy} (a regra pede; o lançamento por SQL não criou)",
                _ => $"  guia #{c.Id}: {c.Tipo} · {c.Status} · senha {c.Senha} — {c.Diferenca}"
            };
            await s.WriteLineAsync(linha);
        }
        if (a.HorarioParaLigar is { } h) await s.WriteLineAsync($"  horário #{h}: liga a este atendimento (Agendado → Realizado)");
        if (a.EvolucoesParaLigar.Count > 0) await s.WriteLineAsync($"  evolução #{string.Join(", #", a.EvolucoesParaLigar)}: liga a este atendimento");
        foreach (var aviso in a.Avisos) await s.WriteLineAsync("  aviso: " + aviso);
        await s.WriteLineAsync(a.MudaAlgo ? "  → CORRIGIR" : "  → JÁ DE ACORDO COM A REGRA");
    }
}

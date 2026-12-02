using Clinica.Application.Abstracoes;
using Clinica.Application.Grd;
using Clinica.Application.Servicos;
using Clinica.Domain;
using Clinica.Domain.Entities;
using Clinica.Domain.Regras;
using Microsoft.EntityFrameworkCore;

namespace Clinica.Infrastructure;

/// <summary>
/// "Conferir GRD" (dez/2026, pedido do dono): importa a GRD que a operadora devolveu, confere
/// contra o sistema (<see cref="ConciliacaoGrd"/>, a regra pura) e dá as baixas prontas — sempre
/// pelo caminho único da baixa (<see cref="FaturamentoService.DarBaixaAsync"/>, com a crítica do
/// número e a trilha). A conferência é refeita a cada abertura: o que foi resolvido noutra tela
/// aparece resolvido. Nada é baixado sem o clique; o que é duvidoso só lista.
/// </summary>
public sealed class ConferenciaGrdService(ClinicaDbContext db, IClinicaRepositorio repo, FaturamentoService faturamento, IExtratorTextoPdf pdf,
    RegularizacaoGrdService regularizacao) : IConferenciaGrdService
{
    /// <summary>Lê o arquivo sem gravar nada: o formato, o lote, o total e o convênio sugerido.</summary>
    public async Task<GrdPrevista> PreverAsync(string nomeArquivo, byte[] conteudo, CancellationToken ct = default)
    {
        var (leitor, grd) = LeitoresDeGrd.Ler(nomeArquivo, conteudo, pdf);
        var ja = await db.GrdsImportadas.AsNoTracking().Where(g => g.HashArquivo == grd.HashArquivo)
            .Select(g => new { g.Id, g.ImportadaEm, g.ImportadaPor }).FirstOrDefaultAsync(ct);
        // O catálogo completo: os embutidos (Amil…) existem mesmo sem linha na tabela.
        var convenios = (await new ConvenioCatalogoService(repo).ListarAsync(ct)).Where(c => c.Ativo && c.Codigo != ConvenioCadastro.CodigoADefinir).ToList();
        var sugerido = convenios.FirstOrDefault(c => LeitoresDeGrd.Normalizar(c.Nome).Replace(" ", "")
            .Contains(leitor.ConvenioSugerido, StringComparison.Ordinal))?.Codigo;
        return new GrdPrevista(leitor.Formato, leitor.Descricao, grd.NomeArquivo, grd.Lote, grd.DataFechamento, grd.ValorTotal,
            grd.Guias.Count, sugerido, ja?.Id, ja is null ? null : $"{ja.ImportadaEm:dd/MM/yyyy HH:mm} por {ja.ImportadaPor}");
    }

    /// <summary>
    /// Guarda a GRD (lote, data, total e guias). O mesmo arquivo não entra duas vezes (devolve a já
    /// importada); o mesmo lote do mesmo convênio, num arquivo diferente, é recusado.
    /// </summary>
    public async Task<int> ImportarAsync(string nomeArquivo, byte[] conteudo, string convenioCodigo, string? operador, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(operador))
            throw new InvalidOperationException("A importação da GRD leva quem importou: faça login antes.");
        if (string.IsNullOrWhiteSpace(convenioCodigo) || convenioCodigo == ConvenioCadastro.CodigoADefinir
            || !(await new ConvenioCatalogoService(repo).ListarAsync(ct)).Any(c => c.Codigo == convenioCodigo))
            throw new InvalidOperationException("Escolha o convênio desta GRD.");
        var (_, grd) = LeitoresDeGrd.Ler(nomeArquivo, conteudo, pdf);
        if (await db.GrdsImportadas.Where(g => g.HashArquivo == grd.HashArquivo).Select(g => (int?)g.Id).FirstOrDefaultAsync(ct) is { } id)
            return id;
        if (grd.Lote is { } lote && await db.GrdsImportadas.AnyAsync(g => g.ConvenioCodigo == convenioCodigo && g.Lote == lote, ct))
            throw new InvalidOperationException($"O lote {lote} deste convênio já foi importado, de outro arquivo. Abra-o na lista de GRDs importadas.");

        grd.ConvenioCodigo = convenioCodigo;
        grd.ImportadaEm = DateTime.Now;
        grd.ImportadaPor = operador.Trim();
        db.GrdsImportadas.Add(grd);
        db.Auditoria.Add(new EventoAuditoria
        {
            Operador = grd.ImportadaPor,
            Acao = "GrdImportada",
            Detalhe = $"GRD {grd.Lote ?? grd.NomeArquivo} ({CatalogoConvenios.NomeOuCodigo(convenioCodigo)}): {grd.Guias.Count} guia(s), R$ {grd.ValorTotal:N2}"
        });
        await db.SaveChangesAsync(ct);
        return grd.Id;
    }

    public async Task<IReadOnlyList<GrdResumo>> ListarAsync(CancellationToken ct = default)
        => (await db.GrdsImportadas.AsNoTracking().OrderByDescending(g => g.ImportadaEm)
                .Select(g => new { g.Id, g.ConvenioCodigo, g.NomeArquivo, g.Lote, g.DataFechamento, g.ValorTotal, Guias = g.Guias.Count, g.ImportadaEm, g.ImportadaPor })
                .Take(200).ToListAsync(ct))
            .Select(g => new GrdResumo(g.Id, CatalogoConvenios.NomeOuCodigo(g.ConvenioCodigo), g.NomeArquivo, g.Lote, g.DataFechamento,
                g.ValorTotal, g.Guias, g.ImportadaEm, g.ImportadaPor))
            .ToList();

    /// <summary>A conferência da GRD com o sistema de AGORA.</summary>
    public async Task<GrdConferida> ConferirAsync(int grdId, CancellationToken ct = default)
    {
        var grd = await db.GrdsImportadas.AsNoTracking().Include(g => g.Guias).SingleOrDefaultAsync(g => g.Id == grdId, ct)
            ?? throw new InvalidOperationException("Esta GRD não existe mais.");
        var conferencia = ConciliacaoGrd.Conferir(grd, await DadosAsync(grd, ct));
        return new GrdConferida(Resumo(grd), conferencia, await ProvasAsync(conferencia, ct));
    }

    /// <summary>
    /// A prova de cada guia "cobrada sem atendimento" que pode ser lançada: evolução do dia (não cancelada,
    /// sem atendimento) ou horário do dia nem cancelado nem falta. Sem prova no sistema, a tela ainda deixa
    /// lançar declarando a execução no portal — a regularização confere de novo na hora de gravar.
    /// </summary>
    private async Task<IReadOnlyDictionary<int, ProvaNoSistema>> ProvasAsync(ConferenciaGrd c, CancellationToken ct)
    {
        var linhas = c.Linhas.Where(ConferenciaGrdNaTela.PodeLancar).ToList();
        if (linhas.Count == 0) return new Dictionary<int, ProvaNoSistema>();
        var ids = linhas.Select(l => l.PacienteId!.Value).Distinct().ToList();
        var (de, ate) = (linhas.Min(l => l.Data), linhas.Max(l => l.Data));
        var evolucoes = await db.Evolucoes.AsNoTracking()
            .Where(e => ids.Contains(e.PacienteId) && e.Data >= de && e.Data <= ate && e.CanceladaEm == null && e.AtendimentoId == null)
            .Select(e => new { e.Id, e.PacienteId, e.Data }).ToListAsync(ct);
        var (inicio, fim) = (de.ToDateTime(TimeOnly.MinValue), ate.AddDays(1).ToDateTime(TimeOnly.MinValue));
        var agenda = (await db.Agendamentos.AsNoTracking()
                .Where(a => ids.Contains(a.PacienteId) && a.DataHora >= inicio && a.DataHora < fim
                            && a.Status != StatusAgendamento.Cancelado && a.Status != StatusAgendamento.Faltou)
                .Select(a => new { a.PacienteId, a.DataHora }).ToListAsync(ct))
            .Select(a => (a.PacienteId, Data: DateOnly.FromDateTime(a.DataHora), a.DataHora)).ToList();
        var provas = new Dictionary<int, ProvaNoSistema>();
        foreach (var l in linhas)
        {
            if (evolucoes.FirstOrDefault(e => e.PacienteId == l.PacienteId && e.Data == l.Data) is { } e)
                provas[l.Guia!.Id] = new ProvaNoSistema(ProvaGrd.Evolucao, $"Evolução #{e.Id} do dia");
            else if (agenda.Where(a => a.PacienteId == l.PacienteId && a.Data == l.Data).Select(a => (DateTime?)a.DataHora).FirstOrDefault() is { } h)
                provas[l.Guia!.Id] = new ProvaNoSistema(ProvaGrd.Agenda, $"Horário das {h:HH:mm} no dia");
        }
        return provas;
    }

    /// <summary>O pedido de regularização de UMA guia da GRD (a modalidade e a prova vêm da pessoa).</summary>
    private async Task<(GrdImportada Grd, PedidoRegularizacaoGrd Pedido)> PedidoAsync(int grdId, int guiaDaGrdId, string modalidade,
        string? especialidade, ProvaGrd prova, CancellationToken ct)
    {
        var (grd, conferencia) = await RefazerAsync(grdId, ct);
        var linha = conferencia.Linhas.FirstOrDefault(l => l.Guia?.Id == guiaDaGrdId && ConferenciaGrdNaTela.PodeLancar(l))
            ?? throw new InvalidOperationException("Esta guia não está mais como cobrada sem atendimento. Atualize a conferência.");
        return (grd, new PedidoRegularizacaoGrd(0, grd.ConvenioCodigo, linha.PacienteId!.Value, linha.Data, modalidade, especialidade,
            linha.Guia!.NumeroParaBaixa, prova));
    }

    /// <summary>O que "Lançar e dar baixa" faria com a guia — sem gravar.</summary>
    public async Task<AnaliseRegularizacaoGrd> PreverLancamentoAsync(int grdId, int guiaDaGrdId, string modalidade, string? especialidade,
        ProvaGrd prova, CancellationToken ct = default)
        => await regularizacao.AnalisarAsync((await PedidoAsync(grdId, guiaDaGrdId, modalidade, especialidade, prova, ct)).Pedido, ct);

    /// <summary>
    /// "Lançar atendimento e dar baixa" (dez/2026): a regularização (motor de regras + baixa, uma transação) e,
    /// na MESMA transação, o vínculo da guia da GRD com o código baixado.
    /// </summary>
    public async Task<ResultadoRegularizacaoGrd> LancarEDarBaixaAsync(int grdId, int guiaDaGrdId, string modalidade, string? especialidade,
        ProvaGrd prova, string? operador, DateOnly dataBaixa, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(operador))
            throw new InvalidOperationException("O lançamento leva quem lançou: faça login antes.");
        var (_, pedido) = await PedidoAsync(grdId, guiaDaGrdId, modalidade, especialidade, prova, ct);
        return await regularizacao.AplicarAsync(pedido, operador.Trim(), dataBaixa,
            async (r, c) =>
            {
                if (r.CodigoId is { } id)
                    await db.GuiasDaGrd.Where(g => g.Id == guiaDaGrdId).ExecuteUpdateAsync(x => x.SetProperty(g => g.CodigoId, id), c);
            }, ct);
    }

    /// <summary>
    /// Dá baixa em TODAS as prontas desta GRD, uma a uma, pelo caminho único — a crítica que recusar
    /// uma não impede as outras, e a falha volta com o nome do paciente. A conferência é refeita aqui
    /// (não vem da tela): o que mudou desde que a tela abriu não é baixado às cegas.
    /// </summary>
    public async Task<ResultadoBaixasGrd> DarBaixaNasProntasAsync(int grdId, string? operador, DateOnly dataBaixa, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(operador))
            throw new InvalidOperationException("A baixa leva quem baixou: faça login antes.");
        var (grd, conferencia) = await RefazerAsync(grdId, ct);
        var baixadas = 0;
        var falhas = new List<string>();
        foreach (var linha in conferencia.Do(GrupoGrd.ProntaParaBaixa).ToList())
        {
            try
            {
                await faturamento.DarBaixaAsync(linha.CodigoId!.Value, dataBaixa, linha.NumeroParaGravar, operador.Trim(), Observacao(grd), ct);
                await VincularAsync(linha, ct);
                baixadas++;
            }
            catch (Exception ex) when (ex is InvalidOperationException or DbUpdateException)
            {
                db.ChangeTracker.Clear();
                falhas.Add($"{linha.Paciente} ({linha.Data:dd/MM/yyyy}): {ex.Message}");
            }
        }
        return new ResultadoBaixasGrd(baixadas, falhas);
    }

    /// <summary>Corrige o número de UMA guia baixada com outra senha (a pessoa confirmou a linha).</summary>
    public async Task CorrigirSenhaAsync(int grdId, int guiaDaGrdId, string? operador, CancellationToken ct = default)
    {
        var (grd, conferencia) = await RefazerAsync(grdId, ct);
        var linha = conferencia.Do(GrupoGrd.BaixadaComOutraSenha).FirstOrDefault(l => l.Guia?.Id == guiaDaGrdId)
            ?? throw new InvalidOperationException("Esta guia não está mais com a senha divergente. Atualize a conferência.");
        await faturamento.CorrigirNumeroGuiaAsync(linha.CodigoId!.Value, linha.NumeroParaGravar!, operador, Observacao(grd), ct);
        await VincularAsync(linha, ct);
    }

    private async Task<(GrdImportada Grd, ConferenciaGrd Conferencia)> RefazerAsync(int grdId, CancellationToken ct)
    {
        var grd = await db.GrdsImportadas.AsNoTracking().Include(g => g.Guias).SingleOrDefaultAsync(g => g.Id == grdId, ct)
            ?? throw new InvalidOperationException("Esta GRD não existe mais.");
        return (grd, ConciliacaoGrd.Conferir(grd, await DadosAsync(grd, ct)));
    }

    /// <summary>O código que a guia da GRD pagou: o vínculo do recebível.</summary>
    private async Task VincularAsync(LinhaGrd linha, CancellationToken ct)
    {
        if (linha.Guia is null || linha.CodigoId is null) return;
        await db.GuiasDaGrd.Where(g => g.Id == linha.Guia.Id).ExecuteUpdateAsync(s => s.SetProperty(g => g.CodigoId, linha.CodigoId), ct);
    }

    private static string Observacao(GrdImportada grd)
        => $"Conferência da GRD {grd.Lote ?? grd.NomeArquivo} ({CatalogoConvenios.NomeOuCodigo(grd.ConvenioCodigo)})";

    private static GrdResumo Resumo(GrdImportada g) => new(g.Id, CatalogoConvenios.NomeOuCodigo(g.ConvenioCodigo), g.NomeArquivo, g.Lote,
        g.DataFechamento, g.ValorTotal, g.Guias.Count, g.ImportadaEm, g.ImportadaPor);

    /// <summary>
    /// O que a regra precisa do sistema, limitado à janela da GRD (± os dias de vizinhança). Leituras
    /// em FILA, no mesmo contexto (nunca Task.WhenAll sobre ele).
    /// </summary>
    private async Task<DadosDoSistemaParaGrd> DadosAsync(GrdImportada grd, CancellationToken ct)
    {
        var de = grd.Guias.Min(g => g.DataAtendimento).AddDays(-ConciliacaoGrd.DiasAoRedor);
        var ate = grd.Guias.Max(g => g.DataAtendimento).AddDays(ConciliacaoGrd.DiasAoRedor);
        var pacientes = await db.Pacientes.AsNoTracking()
            .Select(p => new PacienteParaGrd(p.Id, p.Nome, p.Carteirinha, p.ConvenioCodigo)).ToListAsync(ct);
        var atendimentos = (await db.Atendimentos.AsNoTracking().Where(a => a.Data >= de && a.Data <= ate)
                .Select(a => new
                {
                    a.Id, a.PacienteId, a.Data, a.Particular, Estornado = a.EstornadoEm != null,
                    Codigos = a.Codigos.Select(c => new CodigoParaGrd(c.Id, c.Tipo, c.Status, c.NumeroGuiaReal)).ToList()
                }).ToListAsync(ct))
            .Select(a => new AtendimentoParaGrd(a.Id, a.PacienteId, a.Data, a.Particular, a.Estornado, a.Codigos)).ToList();
        var (inicio, fim) = (de.ToDateTime(TimeOnly.MinValue), ate.AddDays(1).ToDateTime(TimeOnly.MinValue));
        var agenda = (await db.Agendamentos.AsNoTracking().Where(a => a.DataHora >= inicio && a.DataHora < fim)
                .Select(a => new { a.PacienteId, a.DataHora, a.Status }).ToListAsync(ct))
            .Select(a => new AgendaParaGrd(a.PacienteId, DateOnly.FromDateTime(a.DataHora), a.Status)).ToList();
        var senhas = grd.Guias.Where(g => !string.IsNullOrWhiteSpace(g.Senha)).Select(g => g.Senha!.Trim()).Distinct().ToList();
        var outras = await db.GuiasDaGrd.AsNoTracking()
            .Where(g => g.GrdImportadaId != grd.Id && g.Senha != null && senhas.Contains(g.Senha))
            .Select(g => new { g.Senha, g.NumeroGuia, g.Grd!.NomeArquivo, g.Grd.Lote }).ToListAsync(ct);
        var emOutras = outras.GroupBy(o => ConciliacaoGrd.Numero(o.Senha))
            .ToDictionary(x => x.Key, x => string.Join(", ", x.Select(o => $"{o.Lote ?? o.NomeArquivo} (guia {o.NumeroGuia})")));
        DateOnly? primeiro = await db.Atendimentos.AnyAsync(ct) ? await db.Atendimentos.MinAsync(a => a.Data, ct) : null;
        return new DadosDoSistemaParaGrd(pacientes, atendimentos, agenda, emOutras, primeiro);
    }
}

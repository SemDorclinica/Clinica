using System.Globalization;
using Clinica.Application.Abstracoes;
using Clinica.Application.CentroDeComando;
using Clinica.Application.Servicos;
using Clinica.Domain;
using Clinica.Domain.Entities;
using Clinica.Domain.Entities.CentroDeComando;
using Clinica.Domain.Regras;
using Microsoft.EntityFrameworkCore;

namespace Clinica.Infrastructure.CentroDeComando;

/// <summary>
/// Registro de recebimento por convênio — exclusivo do Gerente. Grava SÓ na tabela nova
/// (<see cref="RecebimentoConvenio"/>) e na auditoria, no mesmo SaveChanges. O Financeiro é
/// apenas LIDO, para avisar quando o mesmo dinheiro já parece lançado lá.
/// </summary>
public sealed class RecebimentoConvenioService(ClinicaDbContext db, IClinicaRepositorio repo) : IRecebimentoConvenioService
{
    /// <summary>Janela, em dias, em que o mesmo valor do mesmo convênio é tratado como possível duplicidade.</summary>
    public const int JanelaDuplicidadeDias = 3;
    public const int TetoComprovanteBytes = 5 * 1024 * 1024;

    private static readonly CultureInfo PtBr = CultureInfo.GetCultureInfo("pt-BR");

    private static DateTime Agora => DateTime.SpecifyKind(TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow,
        TimeZoneInfo.FindSystemTimeZoneById("America/Sao_Paulo")), DateTimeKind.Unspecified);

    private DbSet<RecebimentoConvenio> Recebimentos => db.Set<RecebimentoConvenio>();

    public IReadOnlyList<(string Codigo, string Nome)> Convenios()
        => CatalogoConvenios.Ativos.Where(e => e.GeraGuia).Select(e => (e.Codigo, e.Nome)).ToList();

    public async Task<IReadOnlyList<PossivelDuplicidade>> ConferirDuplicidadeAsync(
        NovoRecebimentoConvenio pedido, CancellationToken ct = default)
    {
        var p = Normalizar(pedido);
        var de = p.DataRecebimento.AddDays(-JanelaDuplicidadeDias);
        var ate = p.DataRecebimento.AddDays(JanelaDuplicidadeDias);
        var nome = CatalogoConvenios.NomeOuCodigo(p.ConvenioCodigo);
        var achados = new List<PossivelDuplicidade>();

        // 1. Já registrado aqui (mesmo convênio e valor, dias próximos). O valor é filtrado em
        //    memória: a janela é pequena e o SQLite dos testes não compara decimal.
        var registrados = await Recebimentos.AsNoTracking()
            .Where(r => r.CanceladoEm == null && r.ConvenioCodigo == p.ConvenioCodigo
                        && r.DataRecebimento >= de && r.DataRecebimento <= ate)
            .ToListAsync(ct);
        achados.AddRange(registrados.Where(r => r.Valor == p.Valor).Select(r => new PossivelDuplicidade(
            OrigemDuplicidade.RecebimentoRegistrado, r.DataRecebimento, r.Valor,
            $"Recebimento de {r.ConvenioNome} registrado por {r.RegistradoPor} em {r.RegistradoEm:dd/MM/yyyy HH:mm}"
            + (r.Competencia is { } c ? $" (competência {c:MM/yyyy})" : " (sem competência)"))));

        // 2. Lançamentos de entrada vivos no Financeiro — SÓ LEITURA.
        var entradas = await db.Lancamentos.AsNoTracking()
            .Where(l => l.Tipo == TipoLancamento.Entrada && l.Status != StatusLancamento.Cancelado
                        && ((l.DataPagamento != null && l.DataPagamento >= de && l.DataPagamento <= ate)
                            || (l.DataPagamento == null && l.Data >= de && l.Data <= ate)))
            .Select(l => new
            {
                l.Id, l.Data, l.DataPagamento, l.Valor, l.Status, l.Descricao, l.Contraparte, l.DocumentoReferencia,
                l.CodigoFaturamentoId, l.AtendimentoId, l.PacienteId,
                FichaCodigo = l.CodigoFaturamento != null ? l.CodigoFaturamento.Atendimento!.Paciente!.ConvenioCodigo : null,
                FichaFamilia = l.CodigoFaturamento != null ? (Convenio?)l.CodigoFaturamento.Atendimento!.Paciente!.Convenio : null
            })
            .ToListAsync(ct);

        bool DoConvenio(string? codigoFicha, Convenio? familia)
            => string.Equals(codigoFicha ?? familia?.ToString(), p.ConvenioCodigo, StringComparison.OrdinalIgnoreCase);
        bool Cita(string? texto)
            => !string.IsNullOrWhiteSpace(texto)
               && (texto.Contains(nome, StringComparison.OrdinalIgnoreCase)
                   || texto.Contains(p.ConvenioCodigo, StringComparison.OrdinalIgnoreCase));

        foreach (var l in entradas.Where(l => l.Valor == p.Valor))
        {
            var ligadoAGuia = l.CodigoFaturamentoId is not null;
            var avulso = !ligadoAGuia && l.AtendimentoId is null && l.PacienteId is null;
            if ((ligadoAGuia && DoConvenio(l.FichaCodigo, l.FichaFamilia))
                || (avulso && (Cita(l.Contraparte) || Cita(l.Descricao) || Cita(l.DocumentoReferencia))))
                achados.Add(new PossivelDuplicidade(OrigemDuplicidade.LancamentoNoFinanceiro, l.DataPagamento ?? l.Data, l.Valor,
                    $"Lançamento no Financeiro: \"{l.Descricao}\" ({(l.Status == StatusLancamento.Realizado ? "realizado" : "previsto")})"));
        }

        // 3. As baixas realizadas do dia, guia a guia, que SOMAM o depósito.
        var doDia = entradas
            .Where(l => l.Status == StatusLancamento.Realizado && l.DataPagamento == p.DataRecebimento
                        && l.CodigoFaturamentoId is not null && DoConvenio(l.FichaCodigo, l.FichaFamilia))
            .ToList();
        if (doDia.Count > 1 && doDia.Sum(l => l.Valor) == p.Valor)
            achados.Add(new PossivelDuplicidade(OrigemDuplicidade.BaixasDoDiaNoFinanceiro, p.DataRecebimento, p.Valor,
                $"{doDia.Count} guias de {nome} já foram conciliadas no Financeiro neste dia, somando {Dinheiro(p.Valor)}"));

        return achados;
    }

    public async Task<RecebimentoRegistrado> RegistrarAsync(NovoRecebimentoConvenio pedido, CancellationToken ct = default)
    {
        PainelDeRecebimentos.ExigirGerente(SessaoUsuario.Atual, "registrar recebimento por convênio");
        var p = Normalizar(pedido);
        var operador = SessaoUsuario.Atual.Operador;

        var duplicidades = await ConferirDuplicidadeAsync(p, ct);
        if (duplicidades.Count > 0 && p.JustificativaDuplicidade is null)
            throw new DuplicidadeDeRecebimentoException(duplicidades);

        var mesmos = await Recebimentos.AsNoTracking()
            .Where(r => r.CanceladoEm == null && r.ConvenioCodigo == p.ConvenioCodigo && r.DataRecebimento == p.DataRecebimento)
            .ToListAsync(ct);
        var iguais = mesmos.Where(r => r.Valor == p.Valor).ToList();
        var sequencia = iguais.Count == 0 ? 0 : iguais.Max(r => r.Sequencia) + 1;

        var r = new RecebimentoConvenio
        {
            ConvenioCodigo = p.ConvenioCodigo,
            ConvenioNome = CatalogoConvenios.NomeOuCodigo(p.ConvenioCodigo),
            DataRecebimento = p.DataRecebimento,
            Competencia = p.Competencia,
            Valor = p.Valor,
            Descontos = p.Descontos,
            ComprovanteReferencia = p.ComprovanteReferencia,
            ComprovanteArquivoNome = p.ComprovanteArquivo is null ? null : p.ComprovanteArquivoNome,
            ComprovanteArquivo = p.ComprovanteArquivo,
            Observacao = p.Observacao,
            Sequencia = sequencia,
            JustificativaDuplicidade = duplicidades.Count > 0 ? p.JustificativaDuplicidade : null,
            RegistradoEm = Agora,
            RegistradoPor = operador
        };
        Recebimentos.Add(r);
        db.Auditoria.Add(new EventoAuditoria
        {
            Operador = operador, Acao = "RecebimentoConvenioRegistrado",
            Detalhe = $"{r.ConvenioNome}: {Dinheiro(r.Valor)} em {r.DataRecebimento:dd/MM/yyyy}, descontos {Dinheiro(r.Descontos)}, "
                      + (r.Competencia is { } c ? $"competência {c:MM/yyyy}" : "sem competência")
                      + (r.JustificativaDuplicidade is { } j ? $". Registrado apesar de possível duplicidade: {j}" : "")
        });
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException)
        {
            // O índice único pegou o segundo clique (ou outra máquina no mesmo instante).
            db.ChangeTracker.Clear();
            throw new DuplicidadeDeRecebimentoException(await ConferirDuplicidadeAsync(p with { JustificativaDuplicidade = null }, ct));
        }
        return Ler(r);
    }

    public async Task CancelarAsync(int recebimentoId, string motivo, CancellationToken ct = default)
    {
        PainelDeRecebimentos.ExigirGerente(SessaoUsuario.Atual, "cancelar recebimento por convênio");
        if (string.IsNullOrWhiteSpace(motivo))
            throw new InvalidOperationException("Diga por que o recebimento está sendo cancelado.");
        if (motivo.Trim().Length > 500)
            throw new InvalidOperationException("O motivo passa de 500 caracteres.");
        var r = await Recebimentos.FirstOrDefaultAsync(x => x.Id == recebimentoId, ct)
                ?? throw new InvalidOperationException("Recebimento não encontrado.");
        if (r.CanceladoEm is not null)
            throw new InvalidOperationException("Este recebimento já foi cancelado.");
        var operador = SessaoUsuario.Atual.Operador;
        r.CanceladoEm = Agora;
        r.CanceladoPor = operador;
        r.MotivoCancelamento = motivo.Trim();
        db.Auditoria.Add(new EventoAuditoria
        {
            Operador = operador, Acao = "RecebimentoConvenioCancelado",
            Detalhe = $"{r.ConvenioNome}: {Dinheiro(r.Valor)} em {r.DataRecebimento:dd/MM/yyyy}. Motivo: {r.MotivoCancelamento}"
        });
        await db.SaveChangesAsync(ct);
    }

    public async Task<(string Nome, byte[] Conteudo)?> ComprovanteAsync(int recebimentoId, CancellationToken ct = default)
    {
        SessaoUsuario.Atual.Exigir(Permissao.VerFinanceiro, "ver comprovante de recebimento");
        var r = await Recebimentos.AsNoTracking()
            .Where(x => x.Id == recebimentoId && x.ComprovanteArquivo != null)
            .Select(x => new { x.ComprovanteArquivoNome, x.ComprovanteArquivo })
            .FirstOrDefaultAsync(ct);
        return r is null ? null : (r.ComprovanteArquivoNome ?? "comprovante", r.ComprovanteArquivo!);
    }

    public async Task<PainelRecebimentosConvenio> PainelAsync(DateOnly competencia, CancellationToken ct = default)
    {
        SessaoUsuario.Atual.Exigir(Permissao.VerFinanceiro, "ver os recebimentos por convênio");
        var (inicio, fim) = FechamentoRepasseService.Mes(competencia);

        var lida = await new ProducaoDoMes(db, repo).LerAsync(inicio, ct);
        var produzido = lida.Producao
            .Where(s => s.Origem == OrigemItemRepasse.Convenio)
            .GroupBy(s => s.ConvenioCodigo, StringComparer.OrdinalIgnoreCase)
            .Select(g => new ProduzidoDoConvenio(g.Key, g.First().ConvenioNome, g.Count(),
                g.Sum(s => s.Base ?? 0m), g.Count(s => s.Base is null)))
            .ToList();

        var registros = await Recebimentos.AsNoTracking()
            .Where(r => r.CanceladoEm == null
                        && (r.Competencia == inicio
                            || (r.Competencia == null && r.DataRecebimento >= inicio && r.DataRecebimento <= fim)))
            .OrderBy(r => r.DataRecebimento).ThenBy(r => r.Id)
            .Select(r => new RecebimentoRegistrado(r.Id, r.ConvenioCodigo, r.ConvenioNome, r.DataRecebimento, r.Competencia,
                r.Valor, r.Descontos, r.ComprovanteReferencia, r.ComprovanteArquivoNome, r.Observacao, r.RegistradoPor,
                r.RegistradoEm, r.JustificativaDuplicidade))
            .ToListAsync(ct);

        return PainelDeRecebimentos.Montar(inicio, produzido,
            registros.Where(r => r.Competencia is not null).ToList(),
            registros.Where(r => r.Competencia is null).ToList());
    }

    /// <summary>Valida e limpa o pedido. As mensagens são o que a pessoa lê no formulário.</summary>
    public static NovoRecebimentoConvenio Normalizar(NovoRecebimentoConvenio p)
    {
        var codigo = p.ConvenioCodigo?.Trim() ?? string.Empty;
        if (codigo.Length == 0) throw new InvalidOperationException("Escolha o convênio.");
        if (!CatalogoConvenios.GeraGuia(codigo))
            throw new InvalidOperationException("Recebimento por convênio é só de convênio que gera guia; o particular entra pelo caixa.");
        var hoje = DateOnly.FromDateTime(Agora);
        if (p.DataRecebimento > hoje) throw new InvalidOperationException("A data do recebimento não pode ser no futuro.");
        if (p.DataRecebimento.Year < 2000) throw new InvalidOperationException("Confira a data do recebimento.");
        if (p.Valor <= 0m) throw new InvalidOperationException("Informe o valor que caiu na conta (maior que zero).");
        if (p.Descontos < 0m) throw new InvalidOperationException("Descontos e retenções não podem ser negativos.");
        if (decimal.Round(p.Valor, 2) != p.Valor || decimal.Round(p.Descontos, 2) != p.Descontos)
            throw new InvalidOperationException("Use no máximo dois dígitos de centavos.");
        if (p.Valor > 99_999_999m || p.Descontos > 99_999_999m) throw new InvalidOperationException("Confira o valor digitado.");
        if (p.ComprovanteArquivo is { Length: > TetoComprovanteBytes })
            throw new InvalidOperationException("O comprovante passa de 5 MB.");
        var competencia = p.Competencia is { } c ? new DateOnly(c.Year, c.Month, 1) : (DateOnly?)null;
        if (competencia is { } m && m > new DateOnly(p.DataRecebimento.Year, p.DataRecebimento.Month, 1))
            throw new InvalidOperationException("A competência não pode ser depois do mês do recebimento.");
        return p with
        {
            ConvenioCodigo = codigo,
            Competencia = competencia,
            ComprovanteReferencia = Limpo(p.ComprovanteReferencia, 120, "A referência do comprovante"),
            ComprovanteArquivoNome = Limpo(p.ComprovanteArquivoNome, 200, "O nome do arquivo"),
            ComprovanteArquivo = p.ComprovanteArquivo is { Length: > 0 } a ? a : null,
            Observacao = Limpo(p.Observacao, 500, "A observação"),
            JustificativaDuplicidade = Limpo(p.JustificativaDuplicidade, 500, "A justificativa")
        };
    }

    private static string? Limpo(string? texto, int teto, string campo)
    {
        if (string.IsNullOrWhiteSpace(texto)) return null;
        var t = texto.Trim();
        if (t.Length > teto) throw new InvalidOperationException($"{campo} passa de {teto} caracteres.");
        return t;
    }

    private static RecebimentoRegistrado Ler(RecebimentoConvenio r) => new(
        r.Id, r.ConvenioCodigo, r.ConvenioNome, r.DataRecebimento, r.Competencia, r.Valor, r.Descontos,
        r.ComprovanteReferencia, r.ComprovanteArquivoNome, r.Observacao, r.RegistradoPor, r.RegistradoEm,
        r.JustificativaDuplicidade);

    private static string Dinheiro(decimal v) => v.ToString("C", PtBr);
}

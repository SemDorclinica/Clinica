using System.Data;
using System.Globalization;
using System.Text.Json;
using Clinica.Application.Modelos;
using Clinica.Application.Servicos;
using Clinica.Application.Tablet;
using Clinica.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace Clinica.Infrastructure.Tablet;

/// <summary>
/// AS TELAS DO CONSULTÓRIO NO PORTAL (dez/2026, issue #196): o médico que entrava pelo portal não
/// achava a semana, os números, os exames, os prontuários, os medicamentos, a curva da dor e as
/// escalas que o app Clinica.Clinico mostra. Nada de regra nova mora aqui: cada leitura chama o
/// MESMO serviço da Application e o MESMO modelo *NaTela que a tela Blazor usa, e de quem é a lista
/// sai de <see cref="PostoDoConsultorioNaTela"/>. O que este arquivo acrescenta é só o que o portal
/// exige a mais — sessão do posto, permissão relida a cada pedido, auditoria e idempotência.
/// </summary>
public sealed partial class PostoTabletService
{
    private static readonly CultureInfo PtBr = CultureInfo.GetCultureInfo("pt-BR");

    private static int? ProfissionalDaLista(UsuarioSistema u)
        => PostoDoConsultorioNaTela.ProfissionalDaLista(u.Perfil, u.Efetivas, u.ProfissionalId);

    /// <summary>Minha semana: a mesma <see cref="ConsultorioService.DaSemanaAsync"/> do app, com os bloqueios do período.</summary>
    public async Task<object> SemanaAsync(SessaoTablet s, DateOnly? data, CancellationToken ct)
    {
        var u = await Autorizar(s, ct, Permissao.VerAgenda);
        var hoje = acesso.Hoje;
        var escolhido = MinhaSemanaNaTela.Limitar(data ?? hoje, hoje);
        var profissionalId = ProfissionalDaLista(u);
        var semana = await FraseDoServico(() => new ConsultorioService(repo).DaSemanaAsync(escolhido.Dia, profissionalId, ct));
        var bloqueios = await new BloqueioAgendaService(repo, agenda).NoPeriodoAsync(
            semana.Inicio.ToDateTime(TimeOnly.MinValue), semana.Fim.AddDays(1).ToDateTime(TimeOnly.MinValue), ct);
        var cabecalhos = MinhaSemanaNaTela.Cabecalhos(semana, hoje);
        return new
        {
            semana.Inicio, semana.Fim,
            Referencia = escolhido.Dia, escolhido.Aviso,
            Anterior = MinhaSemanaNaTela.Andar(escolhido.Dia, -1, hoje),
            Proxima = MinhaSemanaNaTela.Andar(escolhido.Dia, 1, hoje),
            Periodo = MinhaSemanaNaTela.Periodo(semana),
            Resumo = MinhaSemanaNaTela.Resumo(semana),
            Profissional = semana.ProfissionalNome,
            DaClinica = profissionalId is null,
            Motivo = PostoDoConsultorioNaTela.MotivoDaLista(u.Efetivas, u.ProfissionalId),
            Dias = semana.Dias.Select((d, i) => new
            {
                d.Dia, cabecalhos[i].Titulo, cabecalhos[i].Subtitulo, cabecalhos[i].EhHoje, cabecalhos[i].Resumo,
                Bloqueios = BloqueiosDoDia(bloqueios, d.Dia, profissionalId),
                Sessoes = d.Sessoes.Select(x => new
                {
                    x.AgendamentoId, x.DataHora, x.PacienteId, Paciente = x.PacienteNome, x.Modalidade, x.Sala,
                    Grupo = x.GrupoVisual, x.RegistroPendente, x.ForaDoDia
                })
            })
        };
    }

    /// <summary>"Férias (dia inteiro)", "Reunião 14:00–15:00": só os da clínica e os de quem é a lista.</summary>
    private static IReadOnlyList<string> BloqueiosDoDia(IReadOnlyList<BloqueioAgenda> bloqueios, DateOnly dia, int? profissionalId)
    {
        var inicio = dia.ToDateTime(TimeOnly.MinValue); var fim = inicio.AddDays(1);
        return bloqueios
            .Where(b => b.ColideCom(inicio, fim) && (b.DaClinica || (profissionalId is { } p && b.ProfissionalId == p)))
            .OrderBy(b => b.Inicio)
            .Select(b => b.Inicio <= inicio && b.Fim >= fim
                ? $"{b.Motivo} (dia inteiro)"
                : $"{b.Motivo} {Max(b.Inicio, inicio):HH:mm}–{(b.Fim >= fim ? "24:00" : b.Fim.ToString("HH:mm", PtBr))}")
            .ToList();
        static DateTime Max(DateTime a, DateTime b) => a > b ? a : b;
    }

    /// <summary>Meus números: o <see cref="IndicadoresService"/> do app, montado pelo <see cref="MeusNumerosNaTela"/>.</summary>
    public async Task<object> NumerosAsync(SessaoTablet s, string? periodo, CancellationToken ct)
    {
        var u = await Autorizar(s, ct, Permissao.VerAgenda);
        var escolhido = periodo is { } p && MeusNumerosNaTela.Periodos.Contains(p) ? p : MeusNumerosNaTela.PeriodoPadrao;
        var hoje = acesso.Hoje;
        var profissionalId = ProfissionalDaLista(u);
        var (inicio, fim) = MeusNumerosNaTela.Intervalo(escolhido, hoje);
        var trecho = TrechoAnterior.De(inicio, fim);
        // SEQUENCIAIS: é o mesmo DbContext (regra 3 do CLAUDE.md).
        var indicadores = new IndicadoresService(repo, new ParametrosService(repo));
        var todos = await indicadores.ProdutividadeAsync(inicio, fim, ct);
        IReadOnlyList<ProdutividadeProfissional> anteriores = trecho is { } t ? await indicadores.ProdutividadeAsync(t.Inicio, t.Fim, ct) : [];
        var pendentes = await new ConsultorioService(repo).RegistrosPendentesAsync(hoje, profissionalId, ct: ct);
        var meu = MeusNumerosNaTela.Escolher(todos, profissionalId);
        var n = MeusNumerosNaTela.ConferirComPendentes(
            MeusNumerosNaTela.Montar(meu, MeusNumerosNaTela.Escolher(anteriores, profissionalId), MeusNumerosNaTela.DetalheDoTrecho(trecho)),
            pendentes.Count);
        return new
        {
            Periodo = escolhido, MeusNumerosNaTela.Periodos,
            Intervalo = MeusNumerosNaTela.TextoDoIntervalo(inicio, fim),
            Profissional = MeusNumerosNaTela.NomeDoProfissional(profissionalId, meu),
            DaClinica = profissionalId is null,
            Nota = MeusNumerosNaTela.NotaDoEscopo(profissionalId is null),
            Divida = MeusNumerosNaTela.Divida(pendentes.Count), Pendentes = pendentes.Count,
            n.SemMovimento, n.LeituraCompletude, n.NotaOcupacao, n.DicaOcupacao,
            Cartoes = new[]
            {
                Cartao("Atendidos", n.Atendidos, null, n.VariacaoAtendidos),
                Cartao("Pacientes", n.Pacientes, null, n.VariacaoPacientes),
                Cartao("Faltas", n.Faltas, null, n.VariacaoFaltas),
                Cartao("No-show", n.NoShow, n.NoShowFracao, n.VariacaoNoShow),
                Cartao("Ocupação", n.Ocupacao, n.OcupacaoFracao, n.VariacaoOcupacao),
                Cartao("Prontuário completo", n.Completude, n.CompletudeFracao, n.VariacaoCompletude),
                Cartao("Evoluções", n.Evolucoes, null, n.VariacaoEvolucoes),
                Cartao("Melhora da dor", n.MelhoraDor, null, n.VariacaoMelhoraDor)
            }
        };
        static object Cartao(string rotulo, string valor, double? fracao, VariacaoKpi? v) => new
        {
            Rotulo = rotulo, Valor = valor, Fracao = fracao,
            Variacao = v is null ? null : new { v.Texto, Leitura = v.Leitura.ToString(), v.Rotulo, v.Detalhe }
        };
    }

    /// <summary>Exames: os pedidos dos últimos 90 dias, com a situação derivada dos resultados vinculados.</summary>
    public async Task<object> PedidosDeExameAsync(SessaoTablet s, CancellationToken ct)
    {
        var u = await Autorizar(s, ct);
        var hoje = acesso.Hoje;
        var profissionalId = ProfissionalDaLista(u);
        var pedidos = await repo.PedidosDeExameAsync(hoje.AddDays(-PedidosDeExameNaTela.JanelaDias), hoje, profissionalId, ct: ct);
        return new
        {
            Resumo = PedidosDeExameNaTela.Resumo(pedidos), PedidosDeExameNaTela.JanelaDias,
            DaClinica = profissionalId is null,
            Pedidos = pedidos.Select(p => new
            {
                p.DocumentoId, p.Numero, p.PacienteId, p.Paciente, p.Data, Exame = p.ExameRotulo,
                Situacao = p.SituacaoRotulo, Tom = PedidosDeExameNaTela.Tom(p), p.Cancelado, p.Profissional
            })
        };
    }

    /// <summary>
    /// Prontuários: evoluções e anamneses dos últimos 90 dias e as sessões ainda sem evolução —
    /// a lista do <see cref="ListaDeProntuarios"/>, que é também a resposta do "Sem evolução" do app.
    /// </summary>
    public async Task<object> ProntuariosAsync(SessaoTablet s, CancellationToken ct)
    {
        var u = await Autorizar(s, ct);
        var hoje = acesso.Hoje;
        var desde = hoje.AddDays(-ProntuariosNaTela.JanelaDias);
        var profissionalId = ProfissionalDaLista(u);
        var pendentes = await new ConsultorioService(repo).RegistrosPendentesAsync(hoje, profissionalId, ct: ct);
        var evolucoes = await repo.EvolucoesParaProntuariosAsync(desde, hoje, profissionalId, ct: ct);
        IReadOnlyList<DocumentoClinico> anamneses = await repo.DocumentosClinicosNoPeriodoAsync(desde, hoje, TipoDocumentoClinico.Anamnese, ct: ct);
        if (profissionalId is { } id) anamneses = anamneses.Where(d => d.ProfissionalId == id || d.ProfissionalId == null).ToList();
        var linhas = ListaDeProntuarios.Montar(pendentes, evolucoes, anamneses);
        return new
        {
            Resumo = ProntuariosNaTela.Resumo(linhas.Count, linhas.Count, false, PoliticaRegistroPendente.DataInicio),
            AEscrever = linhas.Count(l => l.Situacao == SituacaoLinhaProntuario.AEscrever),
            DaClinica = profissionalId is null,
            Motivo = PostoDoConsultorioNaTela.MotivoDaLista(u.Efetivas, u.ProfissionalId),
            Linhas = linhas.Select(l => new
            {
                Natureza = l.Natureza.ToString(), l.PacienteId, l.Paciente, l.Data, l.Detalhe, Tipo = l.TipoRotulo,
                Situacao = l.Situacao.ToString(), l.SituacaoRotulo, Tom = ProntuariosNaTela.Tom(l),
                l.EvolucaoId, l.AgendamentoId, l.DocumentoId, l.Numero, l.Profissional
            })
        };
    }

    /// <summary>Evolução da dor: a curva EVA antes/depois e a leitura do <see cref="EvolucaoDaDorNaTela"/>.</summary>
    public async Task<object> EvolucaoDaDorAsync(SessaoTablet s, int paciente, CancellationToken ct)
    {
        var u = await Autorizar(s, ct); await Paciente(paciente, ct);
        var tela = EvolucaoDaDorNaTela.Montar(await new ProntuarioService(repo).EvolucaoDaDorAsync(paciente, ct));
        await Auditar(u, paciente, "TabletEvolucaoDorConsultada", ct); await db.SaveChangesAsync(ct);
        return tela;
    }

    /// <summary>
    /// Avaliações: as escalas oferecidas (as da especialidade de quem atende, ou todas), as já
    /// aplicadas e a leitura do escore da escala escolhida — <see cref="AvaliacoesNaTela"/> do app.
    /// </summary>
    public async Task<object> AvaliacoesAsync(SessaoTablet s, int paciente, string? instrumento, bool todos, CancellationToken ct)
    {
        var u = await Autorizar(s, ct); await Paciente(paciente, ct);
        var oferecidos = AvaliacoesNaTela.Oferecidos(todos, u.Profissional?.EspecialidadeCodigo);
        var escolhido = oferecidos.FirstOrDefault(i => i.Codigo == instrumento) ?? oferecidos.FirstOrDefault();
        var servico = new AvaliacaoClinicaService(repo);
        var aplicadas = await servico.DoPacienteAsync(paciente, ct: ct);
        var leitura = escolhido is null ? null : AvaliacoesNaTela.Ler(await servico.EvolucaoDoEscoreAsync(paciente, escolhido.Codigo, ct), escolhido.Nome);
        await Auditar(u, paciente, "TabletAvaliacoesConsultadas", ct); await db.SaveChangesAsync(ct);
        return new
        {
            AvaliacoesNaTela.Ressalva, Resumo = AvaliacoesNaTela.Resumo(aplicadas.Count),
            PodeAplicar = u.Pode(Permissao.EditarProntuario), Todos = todos,
            Escolhido = escolhido?.Codigo, Leitura = leitura,
            Instrumentos = oferecidos.Select(i => new
            {
                i.Codigo, i.Nome, i.Descricao, i.Fonte, i.Janela, i.Unidade, i.PontuacaoMaxima, i.AceitaItemOmitido,
                Itens = i.Itens.Select(x => new { x.Codigo, x.Enunciado, Opcoes = x.Opcoes.Select(o => new { o.Valor, o.Rotulo }) })
            }),
            Aplicadas = aplicadas.Select(a => new { Linha = AvaliacoesNaTela.LinhaDe(a), Cancelada = a.CanceladaEm != null, Versao = VersaoAvaliacao(a) })
        };
    }

    private static string VersaoAvaliacao(AvaliacaoClinica a) => Hash(new { a.Id, a.Data, a.InstrumentoCodigo, a.Pontuacao, a.CanceladaEm });

    public Task<ResultadoAvaliacaoTablet> AplicarAvaliacaoAsync(SessaoTablet s, int paciente, AvaliacaoTablet p, CancellationToken ct)
        => Escrever(s, paciente, p.Idempotencia, p, "TabletAvaliacaoAplicada", Permissao.EditarProntuario, async u =>
        {
            Textos(2000, p.Observacoes); Textos(40, p.InstrumentoCodigo);
            if (p.Data > acesso.Hoje) throw ErroFormularioTablet.Criar("A data da avaliação não pode ser futura.");
            if (p.Data < acesso.Hoje.AddYears(-1)) throw ErroFormularioTablet.Criar("Escolha uma data dentro do último ano.");
            if (p.Respostas is null || p.Respostas.Count > 200) throw ErroFormularioTablet.Criar("Responda os itens da escala.");
            var a = await FraseDoServico(() => new AvaliacaoClinicaService(repo).AplicarAsync(paciente, p.InstrumentoCodigo, p.Respostas,
                p.Data, u.ProfissionalId, null, u.Profissional?.EspecialidadeCodigo, p.Observacoes, u.Login, ct));
            return new ResultadoAvaliacaoTablet(a.Id, a.PontuacaoFormatada, a.FaixaNome, a.AlertaItem);
        }, ct);

    public Task<ResultadoFichaTablet> CancelarAvaliacaoAsync(SessaoTablet s, int paciente, int id, CancelarRegistroTablet p, CancellationToken ct)
        => Escrever(s, paciente, p.Idempotencia, new { id, p }, "TabletAvaliacaoCancelada", Permissao.EditarProntuario, async u =>
        {
            Textos(500, p.Motivo);
            var a = await db.AvaliacoesClinicas.AsNoTracking().SingleOrDefaultAsync(x => x.Id == id && x.PacienteId == paciente, ct)
                ?? throw new RecursoClinicoIndisponivel();
            ConferirVersao(p.Versao, VersaoAvaliacao(a));
            await FraseDoServico(async () => { await new AvaliacaoClinicaService(repo).CancelarAsync(id, p.Motivo ?? "", u.Login, ct); return 0; });
            return new ResultadoFichaTablet(id);
        }, ct);

    /// <summary>Medicamentos: o catálogo do app (base Anvisa + o da clínica), com o mesmo filtro e o mesmo teto.</summary>
    public async Task<object> MedicamentosAsync(SessaoTablet s, string? busca, CancellationToken ct)
    {
        var u = await Autorizar(s, ct, Permissao.Prescrever);
        if (busca?.Length > 80) throw ErroFormularioTablet.Criar("Use no máximo 80 caracteres na busca.");
        var todos = await new MedicamentoCatalogoService(repo).ListarAsync(ct);
        var achados = MedicamentosNaTela.Filtrar(todos, busca);
        return new
        {
            Resumo = MedicamentosNaTela.Resumo(achados.Count, todos.Count, !string.IsNullOrWhiteSpace(busca)),
            Total = todos.Count, Encontrados = achados.Count, MedicamentosNaTela.Teto,
            PodeEditar = u.Pode(Permissao.Prescrever),
            Medicamentos = achados.Take(MedicamentosNaTela.Teto).Select(m => new
            {
                m.Codigo, m.Nome, m.PrincipioAtivo, m.Apresentacao, m.Fabricante, m.Fonte, m.Ativo,
                DaClinica = MedicamentosNaTela.DaClinica(m)
            })
        };
    }

    /// <summary>
    /// O cadastro é da clínica, não de um paciente: o recibo de idempotência fica sem paciente, e o
    /// duplo toque em "Salvar" devolve o mesmo resultado em vez de recusar pela regra de duplicidade.
    /// </summary>
    public Task<ResultadoMedicamentoTablet> SalvarMedicamentoAsync(SessaoTablet s, MedicamentoTablet p, CancellationToken ct)
        => TransacaoResiliente.ExecutarAsync(db, c => SalvarMedicamentoNaTransacao(s, p, c), ct);

    private async Task<ResultadoMedicamentoTablet> SalvarMedicamentoNaTransacao(SessaoTablet s, MedicamentoTablet p, CancellationToken ct)
    {
        if (p.Idempotencia == Guid.Empty) throw ErroFormularioTablet.Criar("Atualize antes de enviar.");
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        var u = await Autorizar(s, ct, Permissao.Prescrever);
        var hash = ContratoTablet.Hash(ContratoTablet.Serializar(new { acao = "TabletMedicamento", p }));
        var recibo = await db.Set<OperacaoClinicaTablet>().SingleOrDefaultAsync(o => o.Id == p.Idempotencia, ct);
        if (recibo != null)
        {
            if (recibo.UsuarioId != u.Id || recibo.PacienteId != null || recibo.PedidoHash != hash)
                throw new ConflitoClinicoTablet("Este envio já foi utilizado. Atualize antes de continuar.");
            await tx.CommitAsync(ct);
            return JsonSerializer.Deserialize<ResultadoMedicamentoTablet>(recibo.ResultadoJson, ContratoTablet.Json)!;
        }
        await FraseDoServico(async () =>
        {
            await new MedicamentoCatalogoService(repo).SalvarAsync(new MedicamentoCadastro
            {
                Codigo = p.Codigo?.Trim() ?? "", Nome = p.Nome ?? "", PrincipioAtivo = p.PrincipioAtivo,
                Apresentacao = p.Apresentacao, Fabricante = p.Fabricante, Ativo = p.Ativo
            }, u.Id, ct);
            return 0;
        });
        var resultado = new ResultadoMedicamentoTablet((p.Nome ?? "").Trim());
        db.Set<OperacaoClinicaTablet>().Add(new() { Id = p.Idempotencia, UsuarioId = u.Id, PedidoHash = hash,
            ResultadoJson = ContratoTablet.Serializar(resultado), CriadaEm = acesso.Agora });
        await db.SaveChangesAsync(ct); await tx.CommitAsync(ct);
        return resultado;
    }
}

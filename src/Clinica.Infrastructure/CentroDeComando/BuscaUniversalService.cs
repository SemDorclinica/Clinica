using System.Linq.Expressions;
using Clinica.Application.CentroDeComando;
using Clinica.Application.Modelos;
using Clinica.Domain;
using Clinica.Domain.Entities;
using Clinica.Domain.Entities.CentroDeComando;
using Microsoft.EntityFrameworkCore;
using static Clinica.Application.CentroDeComando.CatalogoDeRecursosDoGerente;
using static Clinica.Application.CentroDeComando.TipoDaBusca;
using Pessoa = Clinica.Domain.Entities.Paciente;

namespace Clinica.Infrastructure.CentroDeComando;

public sealed class BuscaUniversalService(ClinicaDbContext db) : IBuscaUniversal
{
    private const int Tamanho = 5;
    private const string Ficha = "ficha-balcao";
    private const string Equipe = "equipe";
    private const string Guias = "faturamento-guias";
    private const string Recebimentos = "recebimentos-convenio";

    // O banco deste escopo é o da clínica. Nunca aceitar unidade, perfil ou vínculo do navegador.
    private async Task<SessaoUsuario?> AcessoAsync(CancellationToken ct)
    {
        var s = SessaoUsuario.Atual;
        if (!s.Autenticado || s.Perfil != PerfilAcesso.Gerente || !s.Pode(Permissao.VerIndicadores)) return null;
        var u = await db.Usuarios.AsNoTracking()
            .Where(x => x.Id == s.UsuarioId && x.Ativo && x.Login == s.Login && x.Perfil == PerfilAcesso.Gerente
                && x.ProfissionalId == s.ProfissionalId && (x.ProfissionalId == null || x.Profissional!.Ativo))
            .Select(x => new UsuarioSistema
            {
                Id = x.Id, Perfil = x.Perfil, Login = x.Login, ProfissionalId = x.ProfissionalId,
                PermissoesExtras = x.PermissoesExtras, PermissoesNegadas = x.PermissoesNegadas,
                Profissional = x.ProfissionalId == null ? null : new Clinica.Domain.Entities.Profissional
                    { EspecialidadeCodigo = x.Profissional!.EspecialidadeCodigo }
            }).SingleOrDefaultAsync(ct);
        if (u is null || u.Efetivas != s.Efetivas) return null;
        return SessaoUsuario.Fotografar(u);
    }

    private static bool Permitido(SessaoUsuario s, Func<string, bool> tela, string chave)
        => chave != "consultorio-sessoes-enfermagem" && Buscar(chave) is { Agrupa: false } r && r.Chave == chave && tela(chave)
           && (r.Requer is null || Enum.TryParse<Permissao>(r.Requer, out var p) && s.Pode(p))
           && (!r.PeloPaciente || s.Pode(Permissao.VerFichaPaciente | Permissao.VerProntuario));

    private IQueryable<Pessoa> Pessoas(SessaoUsuario s)
    {
        var q = db.Pacientes.AsNoTracking();
        // Gerente sem profissional atua no escopo administrativo da clínica. Se vinculado,
        // só acessa pacientes com horário ativo ou realizado do próprio profissional.
        return s.ProfissionalId is null ? q : q.Where(p => db.Agendamentos.Any(a =>
            a.PacienteId == p.Id && a.ProfissionalId == s.ProfissionalId &&
            (a.Status == StatusAgendamento.Agendado || a.Status == StatusAgendamento.Realizado)));
    }

    private IQueryable<CodigoFaturamento> Baixadas => db.Codigos.AsNoTracking().Where(c =>
        c.Status == StatusCodigo.Baixado && c.NumeroGuiaReal != null && c.Atendimento!.EstornadoEm == null);
    private IQueryable<RecebimentoConvenio> Depositos => db.Set<RecebimentoConvenio>().AsNoTracking()
        .Where(r => r.CanceladoEm == null);

    public async Task<bool> ConferirAsync(DestinoDaBusca destino, Func<string, bool> temTela,
        string? escolhaPrivada = null, CancellationToken ct = default)
    {
        var s = await AcessoAsync(ct);
        var (tipo, chave, id) = destino;
        if (s is null || !Permitido(s, temTela, chave)) return false;
        if (tipo == Funcao) return id == 0 && escolhaPrivada is null;
        if (id < 1 || tipo != TipoDaBusca.Paciente && escolhaPrivada != null) return false;
        return tipo switch
        {
            TipoDaBusca.Paciente when escolhaPrivada == chave && Buscar(chave)!.PeloPaciente
                => await Pessoas(s).AnyAsync(p => p.Id == id, ct),
            TipoDaBusca.Profissional when chave == Equipe => await db.Profissionais.AnyAsync(p => p.Ativo && p.Id == id, ct),
            Guia when chave == Guias => await Baixadas.AnyAsync(c => c.Id == id, ct),
            Recebimento when chave == Recebimentos => await Depositos.AnyAsync(r => r.Id == id, ct),
            _ => false
        };
    }

    // Gera REPLACE no SQL dos dois bancos. O termo permanece parâmetro, inclusive nos erros.
    private static Expression<Func<T, string>> SemAcento<T>(Expression<Func<T, string>> campo)
    {
        Expression valor = Expression.Call(campo.Body, nameof(string.ToLower), null);
        foreach (var (de, para) in TextoDeBusca.Acentos)
            valor = Expression.Call(valor, nameof(string.Replace), null, Expression.Constant(de), Expression.Constant(para));
        return Expression.Lambda<Func<T, string>>(valor, campo.Parameters);
    }

    private sealed class Linha { public int Id { get; set; } public string Texto { get; set; } = ""; public string? Area { get; set; } public DateOnly? Dia { get; set; } }
    private static Task<List<Linha>> Paginar(IQueryable<Linha> fonte, string termo, int id,
        int pular, CancellationToken ct, bool privado = false)
        => Montar(fonte, termo, id, pular, privado).ToListAsync(ct);

    private static IQueryable<Linha> Montar(IQueryable<Linha> fonte, string termo, int id, int pular, bool privado)
    {
        var normal = SemAcento<Linha>(x => x.Texto);
        Expression<Func<Linha, string, bool>> contem = (x, nome) => x.Id == id || termo != "" && nome.Contains(termo);
        Expression<Func<Linha, string, int>> ordem = (x, nome) =>
            x.Id == id || nome == termo ? 0 : nome.StartsWith(termo) ? 1 : 2;
        Expression<Func<Linha, T>> Aplicar<T>(Expression<Func<Linha, string, T>> regra)
        {
            var texto = new Substituir(normal.Parameters[0], regra.Parameters[0]).Visit(normal.Body);
            return Expression.Lambda<Func<Linha, T>>(
                new Substituir(regra.Parameters[1], texto).Visit(regra.Body), regra.Parameters[0]);
        }
        var resultados = fonte.Where(Aplicar(contem)).OrderBy(Aplicar(ordem)).ThenBy(x => x.Id)
            .Skip(pular).Take(Tamanho + 1);
        if (privado) resultados = resultados.Select(x => new Linha { Id = x.Id, Texto = x.Texto.Substring(0, 1) });
        return resultados;
    }

    // Só para o teste de tradução no Npgsql: as mesmas consultas da busca, sem executar.
    internal IEnumerable<IQueryable> ConsultasParaTraducao(int? profissionalVinculado)
    {
        var vinculo = SessaoUsuario.Fotografar(new UsuarioSistema { Perfil = PerfilAcesso.Gerente, ProfissionalId = profissionalVinculado });
        yield return Montar(Pessoas(vinculo).Select(p => new Linha { Id = p.Id, Texto = p.Nome }), "agata", 0, 5, true);
        yield return Montar(db.Profissionais.AsNoTracking().Where(p => p.Ativo)
            .Select(p => new Linha { Id = p.Id, Texto = p.Nome, Area = p.EspecialidadeCodigo }), "medica", 0, 0, false);
        yield return Montar(Baixadas.Select(c => new Linha { Id = c.Id, Texto = c.NumeroGuiaReal!, Dia = c.DataBaixa }), "", 73, 0, false);
        yield return Montar(Depositos.Select(r => new Linha { Id = r.Id, Texto = r.ConvenioNome, Dia = r.DataRecebimento }), "amil", 0, 0, false);
    }

    private sealed class Substituir(ParameterExpression de, Expression por) : ExpressionVisitor
    {
        protected override Expression VisitParameter(ParameterExpression node) => node == de ? por : node;
    }

    public async Task<ResultadoDaBusca> BuscarAsync(string termo, Func<string, bool> temTela,
        string? escolhaPrivada = null, TipoDaBusca? somente = null, int pagina = 0,
        IReadOnlyList<string>? favoritos = null, CancellationToken ct = default)
    {
        var grupos = new List<GrupoDaBusca>();
        var s = await AcessoAsync(ct);
        if (s is null || termo.Length > 60 || pagina is < 0 or > 99 || pagina > 0 && somente is null)
            return new([], false);
        bool Pode(string chave) => Permitido(s, temTela, chave);
        var podeEscolher = Pode(Ficha);
        var texto = TextoDeBusca.SemAcento(termo.Trim().ToLowerInvariant());
        // "#73" ou "73" é o código interno; "000073" é número de guia digitado com zeros.
        var codigo = texto.TrimStart('#');
        if (codigo.StartsWith('0') || !int.TryParse(codigo, out var id)) id = 0;
        var pular = pagina * Tamanho;
        bool Incluir(TipoDaBusca tipo) => somente is null || somente == tipo;
        void Grupo(TipoDaBusca tipo, IEnumerable<ItemDaBusca> itens)
        {
            var lista = itens.Take(Tamanho + 1).ToList();
            if (lista.Count > 0) grupos.Add(new(tipo, lista.Take(Tamanho).ToList(), lista.Count > Tamanho));
        }

        if (escolhaPrivada != null)
        {
            if (!Pode(escolhaPrivada) || Buscar(escolhaPrivada)!.PeloPaciente == false) return new([], false);
            if (Incluir(TipoDaBusca.Paciente) && (texto.Length >= 3 && texto.Any(char.IsLetter) || id > 0))
            {
                var linhas = await Paginar(Pessoas(s).Select(p => new Linha { Id = p.Id, Texto = p.Nome }),
                    id > 0 ? string.Empty : texto, id, pular, ct, privado: true);
                Grupo(TipoDaBusca.Paciente, linhas.Select(p => new ItemDaBusca(
                    new(TipoDaBusca.Paciente, escolhaPrivada, p.Id), $"Ficha #{p.Id}", $"{p.Texto}•••")));
            }
            return new(grupos, podeEscolher);
        }

        if (texto.Length == 1) return new([], podeEscolher);
        if (Incluir(Funcao))
        {
            var funcoes = Filtrar(Todos.Where(r => Pode(r.Chave)), texto)
                .OrderBy(r => texto == "" && favoritos?.Contains(r.Chave) == true || r.Chave == texto ? 0 :
                    TextoDeBusca.SemAcento(r.Rotulo.ToLowerInvariant()).StartsWith(texto, StringComparison.Ordinal) ? 1 : 2);
            Grupo(Funcao, funcoes.Skip(pular).Select(r => new ItemDaBusca(new(Funcao, r.Chave), r.Rotulo,
                (favoritos?.Contains(r.Chave) == true ? "Favorito · " : "") + r.Area + (r.Pai == null ? "" : $" / {r.Pai}"))));
        }
        if (texto.Length < 2) return new(grupos, podeEscolher);
        if (Incluir(TipoDaBusca.Profissional) && Pode(Equipe))
        {
            var linhas = await Paginar(db.Profissionais.AsNoTracking().Where(p => p.Ativo)
                .Select(p => new Linha { Id = p.Id, Texto = p.Nome, Area = p.EspecialidadeCodigo }), texto, id, pular, ct);
            Grupo(TipoDaBusca.Profissional, linhas.Select(p => new ItemDaBusca(
                new(TipoDaBusca.Profissional, Equipe, p.Id), p.Texto, $"{p.Area ?? "Equipe"} · #{p.Id}")));
        }
        if (Incluir(Guia) && Pode(Guias))
        {
            var linhas = await Paginar(Baixadas.Select(c => new Linha { Id = c.Id, Texto = c.NumeroGuiaReal!, Dia = c.DataBaixa }),
                texto, id, pular, ct);
            Grupo(Guia, linhas.Select(g => new ItemDaBusca(new(Guia, Guias, g.Id),
                $"Guia {g.Texto}", $"Baixada · {g.Dia:dd/MM/yyyy} · #{g.Id}")));
        }
        if (Incluir(Recebimento) && Pode(Recebimentos))
        {
            var linhas = await Paginar(Depositos.Select(r => new Linha { Id = r.Id, Texto = r.ConvenioNome, Dia = r.DataRecebimento }),
                texto, id, pular, ct);
            Grupo(Recebimento, linhas.Select(r => new ItemDaBusca(new(Recebimento, Recebimentos, r.Id),
                $"Recebimento #{r.Id}", $"{r.Texto} · {r.Dia:dd/MM/yyyy}")));
        }
        ct.ThrowIfCancellationRequested();
        return new(grupos, podeEscolher);
    }
}

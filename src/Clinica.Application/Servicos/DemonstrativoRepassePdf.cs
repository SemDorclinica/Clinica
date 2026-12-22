using System.Globalization;
using Clinica.Application.Modelos;
using Clinica.Domain.Entities;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace Clinica.Application.Servicos;

/// <summary>
/// Uma linha do resumo do demonstrativo: o convênio e o atendimento, cada um na sua coluna (homologação 21/12/2026: a
/// coluna "Convênio" dizia "Amil · Consulta · Geriatria").
/// </summary>
public sealed record ResumoDoDemonstrativo(string Convenio, string Tipo, int Atendimentos, string RepassePorAtendimento, decimal Total);

/// <summary>Um atendimento no detalhe do demonstrativo.</summary>
public sealed record AtendimentoDoDemonstrativo(int Numero, string Paciente, DateOnly Data, string Tipo, decimal Valor);

/// <summary>O detalhe de um convênio: os atendimentos e o total dele.</summary>
public sealed record ConvenioDoDemonstrativo(string Convenio, IReadOnlyList<AtendimentoDoDemonstrativo> Atendimentos, decimal Total);

/// <summary>
/// O demonstrativo de repasse de um profissional num mês, já escrito: o que o PDF desenha. Sai do Repasse do mês
/// (<see cref="RepasseService.DoMesAsync"/>), pelo ATENDIMENTO — nada de guia.
/// </summary>
public sealed record DemonstrativoDeRepasse(
    string Profissional, DateOnly Competencia, DateOnly Conferencia, string Responsavel,
    IReadOnlyList<ResumoDoDemonstrativo> Resumo, string Observacao, IReadOnlyList<ConvenioDoDemonstrativo> Convenios)
{
    public int Atendimentos => Resumo.Sum(r => r.Atendimentos);
    public decimal Total => Resumo.Sum(r => r.Total);

    /// <summary>"vence 10/12/2026" ou "paga em 09/12/2026" (21/12/2026); nulo enquanto o mês não foi fechado.</summary>
    public string? ContaAPagar { get; init; }
}

/// <summary>
/// "Demonstrativo de Repasse Médico" (dez/2026, no modelo que a clínica já entregava ao médico): cabeçalho com o
/// profissional, a competência, a data e o responsável pela conferência; o resumo por convênio e atendimento (número
/// de atendimentos, repasse por atendimento, total e total geral); a observação com os valores; o detalhe de cada
/// convênio com os atendimentos; as assinaturas do profissional e do responsável pela conferência, com a data; e o
/// rodapé com o profissional e a página.
///
/// A decisão do que entra mora em <see cref="Montar"/> (pura, com teste); <see cref="Gerar"/> só desenha.
/// </summary>
public static class DemonstrativoRepassePdf
{
    private static readonly CultureInfo PtBr = CultureInfo.GetCultureInfo("pt-BR");
    // Os cinzas do design system (tokens/colors.css e Tokens.xaml), escritos aqui porque o PDF não lê CSS: um teste confere os dois lados.
    /// <summary><c>--cinza-900</c>.</summary>
    public const string TextoPrimario = "#111827";
    /// <summary><c>--cinza-500</c>.</summary>
    public const string TextoSecundario = "#6B7280";
    /// <summary><c>--cinza-200</c>.</summary>
    public const string Borda = "#E5E7EB";
    /// <summary><c>--cinza-100</c>.</summary>
    public const string FundoCabecalhoTabela = "#F1F5F9";

    /// <summary>
    /// Quem assina a conferência no papel: o NOME da pessoa, e não o usuário do login (D201: saía "gerente"). O
    /// usuário só entra quando o cadastro está sem nome, para a linha nunca sair vazia.
    /// </summary>
    public static string ResponsavelPelaConferencia(SessaoUsuario sessao)
        => string.IsNullOrWhiteSpace(sessao.Nome) ? sessao.Operador : sessao.Nome.Trim();

    /// <summary>
    /// O demonstrativo de uma linha do Repasse do mês. Entram os atendimentos que o repasse paga (com regra e sem
    /// motivo, os mesmos do Apurar). No resumo, uma linha por convênio e atendimento (consulta, acupuntura, consulta
    /// de geriatria), com o convênio e o atendimento em colunas próprias.
    /// </summary>
    public static DemonstrativoDeRepasse Montar(LinhaDoRepasseDoMes linha, DateOnly mes, DateOnly conferencia, string responsavel)
    {
        var pagos = linha.Itens.Where(i => i.Motivo is null && i.Regra is not null).ToList();
        var cmp = StringComparer.Create(PtBr, true);
        var porConvenio = pagos.GroupBy(i => i.Convenio).OrderBy(g => g.Key, cmp).ToList();

        var resumo = new List<ResumoDoDemonstrativo>();
        foreach (var g in porConvenio)
        {
            foreach (var t in g.GroupBy(i => i.Tipo).OrderBy(t => t.Key, cmp))
                resumo.Add(new ResumoDoDemonstrativo(g.Key, t.Key,
                    t.Select(i => i.AtendimentoId).Distinct().Count(), PorAtendimento(t), t.Sum(i => i.Valor)));
        }

        var valores = resumo.Where(r => r.RepassePorAtendimento != Variavel)
            .Select(r => $"{r.Convenio}, {r.Tipo}: {r.RepassePorAtendimento}").ToList();
        var observacao = valores.Count == 0 ? "Sem atendimentos com repasse neste mês."
            : $"Valores de repasse por atendimento: {string.Join("; ", valores)}.";

        var convenios = porConvenio.Select(g =>
        {
            var n = 0;
            var atendimentos = g.OrderBy(i => i.Data).ThenBy(i => i.Paciente, cmp)
                .Select(i => new AtendimentoDoDemonstrativo(++n, i.Paciente, i.Data, i.Tipo, i.Valor)).ToList();
            return new ConvenioDoDemonstrativo(g.Key, atendimentos, g.Sum(i => i.Valor));
        }).ToList();

        return new DemonstrativoDeRepasse(linha.Profissional, new DateOnly(mes.Year, mes.Month, 1), conferencia,
            string.IsNullOrWhiteSpace(responsavel) ? "—" : responsavel.Trim(), resumo, observacao, convenios)
        {
            ContaAPagar = FechamentoDoRepasse.TextoDaConta(linha) is { Length: > 1 } conta ? conta : null
        };
    }

    /// <summary>O rótulo debaixo da linha de assinatura do profissional.</summary>
    public const string AssinaturaDoProfissional = "Assinatura do profissional";

    /// <summary>O rótulo debaixo da linha de assinatura de quem conferiu.</summary>
    public const string AssinaturaDaConferencia = "Responsável pela conferência";

    /// <summary>O repasse por atendimento quando os itens variam (regra de percentual).</summary>
    public const string Variavel = "variável";

    private static string PorAtendimento(IEnumerable<ItemDoRepasseDoMes> itens)
    {
        var distintos = itens.Select(i => i.Valor).Distinct().ToList();
        return distintos.Count == 1 ? Dinheiro(distintos[0]) : Variavel;
    }

    public static string NomeArquivo(string profissional, DateOnly mes)
    {
        var limpo = new string(profissional.Where(c => char.IsLetterOrDigit(c) || c == ' ').ToArray()).Trim().Replace(' ', '-');
        return $"demonstrativo-repasse-{(limpo.Length == 0 ? "profissional" : limpo.ToLowerInvariant())}-{mes:yyyy-MM}.pdf";
    }

    /// <summary>O nome do arquivo com todos os demonstrativos do mês.</summary>
    public static string NomeArquivoDoMes(DateOnly mes) => $"demonstrativos-repasse-{mes:yyyy-MM}.pdf";

    public static byte[] Gerar(DemonstrativoDeRepasse d, string? nomeClinica = null) => Gerar([d], nomeClinica);

    /// <summary>Vários demonstrativos num PDF só (21/12/2026): cada profissional começa numa página nova.</summary>
    public static byte[] Gerar(IReadOnlyList<DemonstrativoDeRepasse> demonstrativos, string? nomeClinica = null)
    {
        if (demonstrativos.Count == 0) throw new InvalidOperationException("Não há demonstrativo para imprimir neste mês.");
        QuestPDF.Settings.License = LicenseType.Community;
        return Document.Create(container =>
        {
            foreach (var d in demonstrativos) Paginas(container, d, nomeClinica);
        }).GeneratePdf();
    }

    private static void Paginas(IDocumentContainer container, DemonstrativoDeRepasse d, string? nomeClinica)
    {
        container.Page(page =>
        {
            page.Size(PageSizes.A4);
            page.Margin(1.5f, Unit.Centimetre);
            page.DefaultTextStyle(t => t.FontSize(9).FontColor(TextoPrimario));

            page.Header().Column(col =>
            {
                col.Item().Row(row =>
                {
                    if (MarcaSemDor.Logo is { } logo)
                        row.ConstantItem(100).PaddingRight(12).AlignMiddle().Image(logo);
                    row.RelativeItem().Column(c =>
                    {
                        if (!string.IsNullOrWhiteSpace(nomeClinica))
                            c.Item().Text(nomeClinica).Bold().FontSize(11).FontColor(MarcaSemDor.Azul);
                        c.Item().Text("Demonstrativo de Repasse Médico").Bold().FontSize(14).FontColor(MarcaSemDor.Azul);
                    });
                });
                col.Item().PaddingTop(6).LineHorizontal(1).LineColor(Borda);
            });

            page.Content().PaddingTop(8).Column(col =>
            {
                col.Spacing(10);
                col.Item().Table(t =>
                {
                    t.ColumnsDefinition(c => { c.RelativeColumn(1); c.RelativeColumn(2); });
                    void Par(string rotulo, string valor)
                    {
                        t.Cell().PaddingVertical(2).Text(rotulo).FontColor(TextoSecundario);
                        t.Cell().PaddingVertical(2).Text(valor).Bold();
                    }
                    Par("Profissional", d.Profissional);
                    Par("Competência", d.Competencia.ToString("MM/yyyy", PtBr));
                    Par("Data de conferência", d.Conferencia.ToString("dd/MM/yyyy", PtBr));
                    Par("Responsável pela conferência", d.Responsavel);
                    if (d.ContaAPagar is { } conta) Par("Conta a pagar", conta);
                });

                col.Item().Text("Resumo do repasse").Bold().FontSize(10).FontColor(MarcaSemDor.Azul);
                col.Item().Table(t =>
                {
                    t.ColumnsDefinition(c => { c.RelativeColumn(1.8f); c.RelativeColumn(2.2f); c.RelativeColumn(1.4f); c.RelativeColumn(1.6f); c.RelativeColumn(1.4f); });
                    Cabecalho(t, ColunasDoResumo);
                    foreach (var r in d.Resumo)
                    {
                        Celula(t, r.Convenio);
                        Celula(t, r.Tipo);
                        Celula(t, r.Atendimentos.ToString(PtBr), direita: true);
                        Celula(t, r.RepassePorAtendimento, direita: true);
                        Celula(t, Dinheiro(r.Total), direita: true);
                    }
                    Rodape(t, ColunasDoResumo, "Total geral", "", d.Atendimentos.ToString(PtBr), "", Dinheiro(d.Total));
                });

                col.Item().Text(t =>
                {
                    t.Span("Observação: ").Bold();
                    t.Span(d.Observacao);
                });

                foreach (var c in d.Convenios)
                {
                    col.Item().Column(sec =>
                    {
                        sec.Item().PaddingBottom(3).Text(c.Convenio).Bold().FontSize(10).FontColor(MarcaSemDor.Azul);
                        sec.Item().Table(t =>
                        {
                            t.ColumnsDefinition(cd => { cd.ConstantColumn(28); cd.RelativeColumn(3); cd.RelativeColumn(1.4f); cd.RelativeColumn(1.6f); cd.RelativeColumn(1.2f); });
                            Cabecalho(t, ColunasDoDetalhe);
                            foreach (var a in c.Atendimentos)
                            {
                                Celula(t, a.Numero.ToString(PtBr));
                                Celula(t, a.Paciente);
                                Celula(t, a.Data.ToString("dd/MM/yyyy", PtBr));
                                Celula(t, a.Tipo);
                                Celula(t, Dinheiro(a.Valor), direita: true);
                            }
                            Rodape(t, ColunasDoDetalhe, "", $"Total {c.Convenio}", "", "", Dinheiro(c.Total));
                        });
                    });
                }

                // As duas assinaturas (homologação 21/12/2026: só havia a do responsável pela conferência) e a data.
                col.Item().PaddingTop(30).ShowEntire().Row(row =>
                {
                    void Assinatura(RowDescriptor r, string rotulo, string? nome)
                        => r.RelativeItem().Column(c =>
                        {
                            c.Item().LineHorizontal(1).LineColor(TextoSecundario);
                            c.Item().PaddingTop(2).Text(rotulo).FontSize(8).FontColor(TextoSecundario);
                            if (!string.IsNullOrWhiteSpace(nome)) c.Item().Text(nome).FontSize(8);
                        });
                    Assinatura(row, AssinaturaDoProfissional, d.Profissional);
                    row.ConstantItem(24);
                    Assinatura(row, AssinaturaDaConferencia, d.Responsavel == "—" ? null : d.Responsavel);
                    row.ConstantItem(24);
                    row.ConstantItem(110).Column(c =>
                    {
                        c.Item().LineHorizontal(1).LineColor(TextoSecundario);
                        c.Item().PaddingTop(2).Text("Data").FontSize(8).FontColor(TextoSecundario);
                    });
                });
            });

            page.Footer().AlignCenter().Text(t =>
            {
                t.Span($"{d.Profissional} · Página ").FontSize(7.5f).FontColor(TextoSecundario);
                t.CurrentPageNumber().FontSize(7.5f).FontColor(TextoSecundario);
                t.Span(" de ").FontSize(7.5f).FontColor(TextoSecundario);
                t.TotalPages().FontSize(7.5f).FontColor(TextoSecundario);
            });
        });
    }

    /// <summary>
    /// As colunas do resumo e do detalhe, com o lado de cada uma (D201): na coluna de número, o título e o total ficam à
    /// direita, como o número. O "Nº" do detalhe é a ordem da linha, e fica à esquerda.
    /// </summary>
    public static readonly IReadOnlyList<(string Titulo, bool Direita)> ColunasDoResumo =
        [("Convênio", false), ("Atendimento", false), ("Nº de atendimentos", true), ("Repasse por atendimento", true), ("Total", true)];

    /// <inheritdoc cref="ColunasDoResumo"/>
    public static readonly IReadOnlyList<(string Titulo, bool Direita)> ColunasDoDetalhe =
        [("Nº", false), ("Paciente", false), ("Data do atendimento", false), ("Tipo", false), ("Valor", true)];

    private static void Cabecalho(TableDescriptor t, IReadOnlyList<(string Titulo, bool Direita)> colunas)
    {
        t.Header(h =>
        {
            foreach (var (titulo, direita) in colunas)
            {
                var c = h.Cell().Background(FundoCabecalhoTabela).Padding(4);
                (direita ? c.AlignRight() : c).Text(titulo).Bold().FontSize(8).FontColor(TextoSecundario);
            }
        });
    }

    private static void Celula(TableDescriptor t, string texto, bool direita = false)
    {
        var c = t.Cell().BorderBottom(1).BorderColor(Borda).Padding(4);
        (direita ? c.AlignRight() : c).Text(texto).FontSize(8.5f);
    }

    private static void Rodape(TableDescriptor t, IReadOnlyList<(string Titulo, bool Direita)> colunas, params string[] textos)
    {
        for (var i = 0; i < textos.Length; i++)
        {
            var c = t.Cell().Background(FundoCabecalhoTabela).Padding(4);
            (colunas[i].Direita ? c.AlignRight() : c).Text(textos[i]).Bold().FontSize(8.5f);
        }
    }

    private static string Dinheiro(decimal v) => v.ToString("C", PtBr);
}

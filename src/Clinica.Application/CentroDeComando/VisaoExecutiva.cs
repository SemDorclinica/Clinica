namespace Clinica.Application.CentroDeComando;

/// <summary>Os seis números da visão executiva, na ordem em que a tela os mostra.</summary>
public enum IndicadorExecutivo
{
    Produzido,
    Projetado,
    AReceber,
    Recebido,
    Parado,
    RepasseDevido,
}

/// <summary>
/// Uma linha de origem de um número: de onde ele veio e qual tela da suíte a resolve. Nunca
/// carrega nome de paciente nem de profissional, documento ou dado clínico (isolamento.md, §5):
/// a linha diz "Sessão nº 812 · Acupuntura + eletro · Unimed", e quem precisa da pessoa abre a
/// tela dona pelo <see cref="Destino"/>.
/// </summary>
/// <param name="Valor">Nulo = não apurado (sem preço válido). Nunca zero no lugar de "não sei".</param>
/// <param name="Nota">O porquê de um valor incompleto ou de uma divergência ("sem preço na tabela").</param>
/// <param name="Destino">Chave da tela da suíte que mostra a origem (navegação por <c>Host.NavegarAsync</c>).</param>
public sealed record LinhaDaOrigem(
    DateOnly Data,
    string Origem,
    string Detalhe,
    string Pagador,
    decimal? Valor,
    string? Nota,
    string Destino);

/// <summary>
/// Um número apurado. <see cref="Conhecido"/> é a soma do que tem preço válido;
/// <see cref="NaoApurados"/> é quantas partes ficaram sem preço — a tela as DIZ ao lado do
/// número, porque somar só o que se sabe e calar o resto faz o total parecer completo.
/// </summary>
public sealed record IndicadorApurado(
    IndicadorExecutivo Tipo,
    decimal Conhecido,
    int Quantidade,
    int NaoApurados,
    IReadOnlyList<LinhaDaOrigem> Linhas)
{
    public bool Completo => NaoApurados == 0;
}

/// <summary>A produção do mês por quem paga (a área Convênios).</summary>
public sealed record ParteDoPagador(string Pagador, decimal Produzido, decimal Futuro, int Sessoes, int Agendadas, int NaoApurados)
{
    public decimal Projetado => Produzido + Futuro;
}

/// <summary>Contagens da agenda do mês (a área Desempenho e a de Pendências).</summary>
public sealed record ContagemDaAgenda(int Realizadas, int Futuras, int SemDesfecho, int Faltas, int Cancelados, int Substituidos)
{
    public int Marcados => Realizadas + Futuras + SemDesfecho + Faltas + Cancelados;

    /// <summary>Faltas sobre o que já devia ter acontecido. Nulo sem base (nada realizado nem faltado).</summary>
    public double? TaxaDeFalta => Realizadas + Faltas == 0 ? null : (double)Faltas / (Realizadas + Faltas);
}

/// <summary>A visão executiva de um mês, já apurada. Puro dado: a tela só desenha.</summary>
public sealed record VisaoExecutiva(
    DateOnly Mes,
    DateOnly Hoje,
    IReadOnlyDictionary<IndicadorExecutivo, IndicadorApurado> Indicadores,
    IReadOnlyList<ParteDoPagador> PorPagador,
    ContagemDaAgenda Agenda,
    int RecebidoAMais)
{
    public IndicadorApurado this[IndicadorExecutivo tipo] => Indicadores[tipo];
}

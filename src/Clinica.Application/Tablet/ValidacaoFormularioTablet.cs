using Clinica.Application.Servicos;
using Clinica.Domain.Entities;

namespace Clinica.Application.Tablet;

/// <summary>
/// Confere no portal, ANTES do serviço, as mesmas regras de preenchimento que os serviços da
/// Application já aplicam — para que a pessoa leia o campo que falta, e não o genérico
/// "Confira os dados informados." (homologação dez/2026, Clínico A1). Não cria regra nova:
/// cada frase repete a condição do serviço citado ao lado, que continua sendo a barreira final.
/// </summary>
public static class ValidacaoFormularioTablet
{
    /// <summary>O mesmo que <see cref="ProblemaPacienteService"/> recusa ao salvar.</summary>
    public static void Problema(string? descricao, DateOnly? inicio, DateOnly hoje)
    {
        if (string.IsNullOrWhiteSpace(descricao))
            throw ErroFormularioTablet.Criar("Descreva o problema. O CID é opcional; a descrição, não.");
        if (inicio is { } i && i > hoje)
            throw ErroFormularioTablet.Criar("O início não pode ser uma data futura.");
    }

    /// <summary>O mesmo que <see cref="ProblemaPacienteService"/> e <see cref="ProntuarioService"/> recusam: o CID que
    /// MUDA precisa ter a forma da CID-10 (R1-A9). O já gravado passa, para a linha antiga continuar editável.</summary>
    public static void Cid(string? cid, string? anterior)
    {
        var limpo = string.IsNullOrWhiteSpace(cid) ? null : cid.Trim().ToUpperInvariant();
        if (limpo != (string.IsNullOrWhiteSpace(anterior) ? null : anterior.Trim().ToUpperInvariant()) && !Clinica.Domain.CatalogoCid.FormatoValido(cid))
            throw ErroFormularioTablet.Criar(Clinica.Domain.CatalogoCid.FraseFormatoInvalido);
    }

    /// <summary>O mesmo que <see cref="ResultadoExameService"/> recusa no registro sem laudo.</summary>
    public static void Exame(string? nome, string? valor, DateOnly data, DateOnly hoje)
    {
        if (string.IsNullOrWhiteSpace(nome))
            throw ErroFormularioTablet.Criar("Diga qual exame é: o nome é obrigatório.");
        if (string.IsNullOrWhiteSpace(valor))
            throw ErroFormularioTablet.Criar("Escreva o resultado como o laudo o escreve.");
        if (data > hoje)
            throw ErroFormularioTablet.Criar("A data do exame não pode ser futura.");
        if (data.Year < 1900)
            throw ErroFormularioTablet.Criar("Confira a data do exame: o ano não é plausível.");
    }

    /// <summary>O mesmo que <see cref="DocumentoClinicoService"/> recusa no atestado (homologação
    /// 11/12/2026, R1-A4: o posto emitiu 400 dias; o campo da tela tem teto 365, o servidor não).</summary>
    public static void Atestado(int? dias)
    {
        if (dias is null)
            throw ErroFormularioTablet.Criar("Informe os dias de afastamento do atestado.");
        if (dias < 1 || dias > DocumentoClinicoService.DiasAfastamentoMaximo)
            throw ErroFormularioTablet.Criar(DocumentoClinicoService.FraseDiasAfastamento);
    }

    /// <summary>Janela do início do afastamento, em dias, para trás e para a frente de hoje (R2-A3).</summary>
    public const int JanelaInicioAfastamentoDias = 30;

    public static readonly string FraseInicioAfastamento =
        $"O início do afastamento precisa estar a até {JanelaInicioAfastamentoDias} dias de hoje, para trás ou para a frente.";

    /// <summary>
    /// O início do afastamento informado no posto (dez/2026, R2-A3/R6-D1). Data implausível (1900, o ano que vem)
    /// é erro de digitação num papel que o RH lê; vazio vale "hoje".
    /// </summary>
    public static void InicioAfastamento(DateOnly? inicio, DateOnly hoje)
    {
        if (inicio is { } i && Math.Abs(i.DayNumber - hoje.DayNumber) > JanelaInicioAfastamentoDias)
            throw ErroFormularioTablet.Criar(FraseInicioAfastamento);
    }

    /// <summary>Documento e prescrição recusam cancelamento sem motivo.</summary>
    public static void MotivoCancelamento(string? motivo)
    {
        if (string.IsNullOrWhiteSpace(motivo))
            throw ErroFormularioTablet.Criar("Diga por que o rascunho está sendo cancelado.");
    }

    /// <summary>O mesmo que <see cref="ProntuarioService.SalvarAsync"/> recusa.</summary>
    public static void EvolucaoClinica(Evolucao dados, MapaClinicoTablet? mapa)
    {
        if (!Evolucao.EvaValida(dados.EvaAntes) || !Evolucao.EvaValida(dados.EvaDepois))
            throw ErroFormularioTablet.Criar(
                $"A escala de dor (EVA) vai de {Evolucao.EvaMinima} a {Evolucao.EvaMaxima}.");
        var mapaVazio = mapa is null || ((mapa.Pontos?.Length ?? 0) == 0 && string.IsNullOrWhiteSpace(mapa.Observacoes));
        if (!ProntuarioService.TemRegistro(dados) && mapaVazio)
            throw ErroFormularioTablet.Criar("Registre ao menos a dor (EVA) ou um dos campos da evolução.");
    }
}

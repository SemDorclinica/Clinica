using FluentAssertions;
using Xunit;
using static Clinica.Tests.Homologacao20261222.ClassesSoCompactoTests;

namespace Clinica.Tests.Homologacao20261222;

/// <summary>
/// As correções de desenho da homologação do PR 112 (22/12/2026) que moram no CSS. O leiaute em si se confere nas fotos a
/// 390, 768, 1024 e 1366; aqui fica a regra que não pode voltar atrás.
/// </summary>
public class DesignDoPr112Tests
{
    [Fact]
    public void D222_a_reserva_da_bolinha_na_pagina_so_vale_na_janela_larga()
        => Css("telas/gestao-v2.css").Should().Contain(
            "@media (min-width:1025px){body:has(.navegacao-v2):has(.chat-flutuante) .pagina{padding-right:calc(48px + var(--space-4))}}");

    [Fact]
    public void D228_o_selo_do_atraso_nao_parte_no_cartao_do_celular()
    {
        var css = Css("telas/con-pendentes.css");
        css.Should().Contain("@media (min-width:641px){.con-pendentes .cp-col-atraso{width:calc(var(--space-12) * 3)}}");
        css.Should().NotContain("width:140px");
    }
}
